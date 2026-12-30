using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rush;

public sealed record ModFile(string Name, long Size, string Sha256);
public sealed record Mod(string Id, string Name, int Season, List<ModFile> Files);

// Puts the server's custom skins into a build before it starts. They get their
// own folder, so the game's original files are never changed.
public static partial class ModSync
{
    private const string Notes = "rush-mods.json"; // what was checked before, so big files aren't read every time

    private sealed record Checked(long Size, DateTime Written, string Sha256);

    private static string FolderOf(string build) => Path.Combine(build, "FortniteGame", "Content", "Paks", "Rush");

    public static void Clear(string build)
    {
        try
        {
            if (Directory.Exists(FolderOf(build))) Directory.Delete(FolderOf(build), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new LauncherException("This build is in use. Close Fortnite and any running match, then try again.");
        }
    }

    // `open` gives a file's contents; `progress` gets 0 to 100 while files arrive.
    public static async Task ApplyAsync(string build, IEnumerable<Mod> mods, Func<Mod, ModFile, Task<Stream>> open, Action<int> progress)
    {
        var folder = FolderOf(build);
        var wanted = new Dictionary<string, (Mod Mod, ModFile File)>(StringComparer.OrdinalIgnoreCase);

        foreach (var mod in mods)
        foreach (var file in mod.Files)
        {
            // The server checks this too, but a player's PC shouldn't depend on that.
            if (!ModId().IsMatch(mod.Id) || !FileName().IsMatch(file.Name) || file.Size < 0)
                throw new LauncherException($"The custom files for {mod.Name} aren't safe to use, so the game wasn't started.");
            wanted[Path.Combine(mod.Id, file.Name)] = (mod, file);
        }

        if (wanted.Count == 0 && !Directory.Exists(folder)) return;

        try
        {
            Directory.CreateDirectory(folder);
            var known = ReadNotes(folder);

            foreach (var path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(folder, path);
                if (name != Notes && !wanted.ContainsKey(name)) File.Delete(path);
            }

            var missing = wanted.Where(pair => !IsCurrent(Path.Combine(folder, pair.Key), pair.Value.File, known.GetValueOrDefault(pair.Key))).ToList();
            var total = missing.Sum(pair => pair.Value.File.Size);
            if (new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace < total + 100_000_000)
                throw new LauncherException($"The game update needs {total / 1_000_000:N0} MB, and this drive doesn't have enough free space.");

            long done = 0;
            var shown = -1;
            foreach (var (name, (mod, file)) in missing)
            {
                await FetchAsync(Path.Combine(folder, name), file, await open(mod, file), read =>
                {
                    done += read;
                    var percent = (int)(done * 100 / Math.Max(total, 1));
                    if (percent != shown) progress(shown = percent);
                });
            }

            WriteNotes(folder, wanted);
            foreach (var sub in Directory.GetDirectories(folder))
                if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new LauncherException($"The game couldn't be updated. Close Fortnite and any running match, then try again. ({e.Message})");
        }
    }

    private static bool IsCurrent(string path, ModFile file, Checked? known)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length == file.Size && known is not null && known.Size == file.Size
            && known.Written == info.LastWriteTimeUtc && Same(known.Sha256, file.Sha256);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Saves under another name first, so a broken download is never loaded.
    private static async Task FetchAsync(string path, ModFile file, Stream source, Action<int> arrived)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        await using (source)
        await using (var output = File.Create(part))
        {
            var buffer = new byte[1 << 17];
            long size = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0 && (size += read) <= file.Size)
            {
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read));
                arrived(read);
            }
        }

        if (!Same(Convert.ToHexString(hash.GetHashAndReset()), file.Sha256))
        {
            File.Delete(part);
            throw new LauncherException($"{file.Name} didn't arrive correctly. Press Play to try again.");
        }
        File.Move(part, path, true);
    }

    private static Dictionary<string, Checked> ReadNotes(string folder)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, Checked>>(File.ReadAllText(Path.Combine(folder, Notes)), Storage.Json) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return []; // everything is fetched again
        }
    }

    private static void WriteNotes(string folder, Dictionary<string, (Mod Mod, ModFile File)> wanted)
    {
        var notes = wanted.ToDictionary(pair => pair.Key, pair =>
            new Checked(pair.Value.File.Size, File.GetLastWriteTimeUtc(Path.Combine(folder, pair.Key)), pair.Value.File.Sha256));
        File.WriteAllText(Path.Combine(folder, Notes), JsonSerializer.Serialize(notes, Storage.Json));
    }

    [GeneratedRegex(@"^[a-z0-9]{8,32}\z")]
    private static partial Regex ModId();

    // Unreal's data files only: never a program or a DLL.
    [GeneratedRegex(@"^[A-Za-z0-9][\w.+-]{0,100}\.(pak|ucas|utoc|sig)\z", RegexOptions.IgnoreCase | RegexOptions.ECMAScript)]
    private static partial Regex FileName();
}
