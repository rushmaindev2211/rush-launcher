using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace Rush;

public sealed record SharedDll(string Name, string Sha256);

// Gets the DLLs a game needs from the server when they're missing or out of date,
// so nobody has to install them by hand. The video behind the lobby comes the same way.
public sealed class DllSync(RushApi api)
{
    private const string LobbyVideo = "RushLobby.mp4";

    private static string Find(string name) => name == Path.GetFileName(Storage.BundledRedirect) ? Storage.BundledRedirect : Storage.FindMatchDll(name);

    public async Task RunAsync(string[] names)
    {
        JsonElement answer;
        try
        {
            answer = (await api.SendAsync(HttpMethod.Get, "/rush/api/dlls"))!.Value;
        }
        catch (LauncherException e) when (e.Code != "offline" && names.All(name => File.Exists(Find(name))))
        {
            return; // a server from before this existed: the ones that came with the launcher still work
        }

        foreach (var dll in answer.GetProperty("dlls").Deserialize<List<SharedDll>>(Storage.Json)!)
        {
            if (dll.Name == LobbyVideo) await GetLobbyAsync(dll);
            if (!names.Contains(dll.Name)) continue;

            var file = Find(dll.Name);
            if (await HashAsync(file) != dll.Sha256) await GetAsync(dll, file);
        }
    }

    // Next to the DLL that plays it. Without it the lobby shows a still picture, so a problem here never stops the game.
    private async Task GetLobbyAsync(SharedDll video)
    {
        var file = Path.Combine(Path.GetDirectoryName(Find(MatchServer.Erbium.ClientDll))!, LobbyVideo);
        var draft = file + ".new";
        try
        {
            if (await HashAsync(file) == video.Sha256) return;

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await using (var download = await api.DownloadAsync("/rush/api/dlls/" + LobbyVideo))
            await using (var output = File.Create(draft)) await download.CopyToAsync(output);

            if (await HashAsync(draft) == video.Sha256) File.Move(draft, file, true);
            else File.Delete(draft);
        }
        catch (Exception e) when (e is LauncherException or HttpRequestException or IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task GetAsync(SharedDll dll, string current)
    {
        var file = current == Storage.BundledRedirect ? current : Path.Combine(Storage.MatchDllFolder, dll.Name);
        var draft = file + ".new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await using (var download = await api.DownloadAsync("/rush/api/dlls/" + dll.Name))
            await using (var output = File.Create(draft)) await download.CopyToAsync(output);

            if (await HashAsync(draft) != dll.Sha256) throw new LauncherException($"{MatchServer.Shown(dll.Name)} didn't arrive complete. Press Play again.");
            File.Move(draft, file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var isBlocked = (uint)e.HResult is 0x800700E1 or 0x800700E2; // Windows: the file contains a virus, or was removed for it
            throw new LauncherException($"{MatchServer.Shown(dll.Name)} couldn't be installed. " + (isBlocked
                ? "Your antivirus blocked it. Open Windows Security, then Protection history, to see it."
                : "Close Fortnite, check that this PC has free space, then press Play again."));
        }
        finally
        {
            File.Delete(draft);
        }
    }

    private static async Task<string> HashAsync(string file)
    {
        if (!File.Exists(file)) return "";

        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }
}
