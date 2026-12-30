using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rush;

public sealed class Build
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Folder { get; set; } = "";
    public string Cover { get; set; } = "";
    public DateTime? LastPlayed { get; set; }
}

public sealed class Settings
{
    public const string File = "settings.json";

    public string Server { get; set; } = "";
    public string LaunchArguments { get; set; } = "";
    public string Token { get; set; } = "";
    public bool PotatoGraphics { get; set; }
    public bool BubbleBuilds { get; set; }
    public bool DiscordStatus { get; set; } = true;
    public string Website { get; set; } = ""; // the server's website, which knows its newest address
    public List<Build> Builds { get; set; } = [];
}

// Everything the launcher remembers lives in %LOCALAPPDATA%\Rush.
public static class Storage
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rush");
    public static readonly string CoversFolder = Directory.CreateDirectory(Path.Combine(Folder, "covers")).FullName;
    public static readonly string BundledRedirect = Path.Combine(AppContext.BaseDirectory, "redirect", "Tellurium.dll");

    public static T Load<T>(string name) where T : new()
    {
        var file = Path.Combine(Folder, name);
        try
        {
            if (File.Exists(file)) return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json) ?? new();
        }
        catch (JsonException)
        {
            File.Copy(file, file + ".broken", true);
        }
        return new();
    }

    public static void Save<T>(string name, T settings)
    {
        var file = Path.Combine(Folder, name);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
        File.Move(temp, file, true);
    }

    // Where players' launchers keep their DLLs.
    public static readonly string MatchDllFolder = Path.Combine(AppContext.BaseDirectory, "gameserver");

    public static string FindMatchDll(string file) => Path.Combine(MatchDllFolder, file);

    // The address shipped with the launcher, set by whoever hosts Rush.
    public static string DefaultServer()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "launcher.json")));
        return file.RootElement.GetProperty("server").GetString()!.TrimEnd('/');
    }

    // The sign-in token is encrypted for this Windows user.
    public static string Protect(string token) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string value)
    {
        if (value == "") return "";

        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return "";
        }
    }
}

// An error whose message is written for the player.
public sealed class LauncherException(string message, string code = "error") : Exception(message)
{
    public string Code { get; } = code;
}
