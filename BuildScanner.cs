using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Rush;

// Version is "" from a server that takes every version of the season.
public sealed record Season(int Number, string Name, string Version = "");

public static partial class BuildScanner
{
    public const string ClientPath = @"FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe";

    private const string EditorPath = @"FortniteGame\Binaries\Win64\UnrealEditorFortnite-Win64-Shipping.exe";

    // Rush never starts anything newer than this, so it can't be pointed at
    // the live game by mistake (which would risk the player's Epic account).
    private const int NewestSeason = 28;

    public static string ClientExe(string folder) => Path.Combine(folder, ClientPath);
    public static string SplashOf(string folder) => Path.Combine(folder, @"FortniteGame\Content\Splash\Splash.bmp");

    // Players often pick the folder above the build, so look a little deeper too.
    public static string FindRoot(string folder)
    {
        if (File.Exists(ClientExe(folder))) return folder;

        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
        var folders = Directory.EnumerateDirectories(folder, "*", options).Prepend(folder).ToList();
        if (folders.Find(sub => File.Exists(ClientExe(sub))) is { } found) return found;

        // UEFN has the same "FortniteGame" and "Engine" folders, but only the editor in them.
        if (folders.Exists(sub => File.Exists(Path.Combine(sub, EditorPath))))
            throw new LauncherException("This is UEFN, the map editor, not the game. Pick a full Fortnite folder, with FortniteClient-Win64-Shipping.exe in it.");

        throw new LauncherException("That folder has no Fortnite game in it. Pick the one with \"FortniteGame\" and \"Engine\" inside.");
    }

    // The client stores its own version as "++Fortnite+Release-26.30" (UTF-16).
    public static string ReadVersion(string folder)
    {
        const int overlap = 128;
        var marker = Encoding.Unicode.GetBytes("++Fortnite+Release-");
        var buffer = new byte[4 * 1024 * 1024];

        using var file = File.OpenRead(ClientExe(folder));
        var kept = 0;
        int read;

        while ((read = file.Read(buffer, kept, buffer.Length - kept)) > 0)
        {
            var data = buffer.AsSpan(0, kept + read);
            var rest = data;

            while (rest.IndexOf(marker) is var at and >= 0)
            {
                rest = rest[(at + marker.Length)..];
                var text = Encoding.Unicode.GetString(rest[..(Math.Min(rest.Length, 24) & ~1)]);
                if (VersionText().Match(text) is { Success: true } match) return match.Value;
            }

            // Keep the end of this chunk in case the marker is split across two.
            kept = Math.Min(overlap, data.Length);
            data[^kept..].CopyTo(buffer);
        }

        throw new LauncherException("Couldn't read this build's version. The game files may be damaged or incomplete.");
    }

    // Returns the season this version belongs to, if the server has it turned on.
    public static Season CheckSeason(string version, IReadOnlyList<Season> seasons)
    {
        var number = int.Parse(version.Split('.')[0]);
        var season = seasons.FirstOrDefault(season => season.Number == number);

        if (number > NewestSeason || season is null || season.Version is { Length: > 0 } exact && exact != version)
            throw new LauncherException($"This build is {version}. Rush only runs {string.Join(", ", seasons.Select(s => $"{(s.Version is { Length: > 0 } needed ? needed : s.Number + ".xx")} ({s.Name})"))}.", "wrong_season");
        return season;
    }

    public static string SaveCover(string id, string source)
    {
        if (!File.Exists(source)) return "";

        try
        {
            var image = BitmapFrame.Create(new Uri(source), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var name = $"{id}-{DateTime.Now.Ticks}.jpg";

            using var output = File.Create(Path.Combine(Storage.CoversFolder, name));
            var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(output);
            return name;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException)
        {
            return "";
        }
    }

    public static void DeleteCover(string name)
    {
        if (name != "") File.Delete(Path.Combine(Storage.CoversFolder, Path.GetFileName(name)));
    }

    [GeneratedRegex(@"^\d{1,2}\.\d{2}")]
    private static partial Regex VersionText();
}
