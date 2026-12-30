using System.IO;
using System.Net.Http;
using System.Text;

namespace Rush;

// The game opens its lobby with the scene it used last, from a settings file that
// every Fortnite version on this PC shares. Without this, Chapter 4 can open with
// the Chapter 2 lobby after someone played that.
public static class LobbyScene
{
    private const string Section = "[/Script/FortniteGame.FortGameUserSettings]";
    private const string Key = "LastFrontEndBackPlateStageUsed";

    private static readonly string GameSettings = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FortniteGame", "Saved", "Config", "WindowsClient", "GameUserSettings.ini");

    // Only the background depends on this, so a problem here never stops the game.
    public static async Task SetAsync(RushApi api, string version)
    {
        try
        {
            var answer = await api.SendAsync(HttpMethod.Get, $"/rush/api/lobby?version={Uri.EscapeDataString(version)}");
            Write(GameSettings, answer!.Value.GetProperty("stage").GetString()!);
        }
        catch (Exception e) when (e is LauncherException or IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void Write(string file, string stage)
    {
        Encoding encoding = new UTF8Encoding(false);
        List<string> lines = [];

        if (File.Exists(file))
        {
            using var reader = new StreamReader(file, encoding);
            lines = [.. reader.ReadToEnd().Split("\r\n")];
            encoding = reader.CurrentEncoding;
        }

        // 0 is the lobby, 1 is the locker.
        string[] wanted = [$"{Key}[0]={stage}", $"{Key}[1]={stage}"];
        if (wanted.All(lines.Contains)) return;

        lines.RemoveAll(line => line.StartsWith(Key));
        if (!lines.Contains(Section)) lines.InsertRange(0, [Section, ""]);
        lines.InsertRange(lines.IndexOf(Section) + 1, wanted);

        // Through a second file, so a crash halfway can't lose the player's settings.
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", string.Join("\r\n", lines), encoding);
        File.Move(file + ".tmp", file, true);
    }
}
