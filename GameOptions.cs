using System.IO;

namespace Rush;

public sealed record SeriesSkin(string Id, string Name);
public sealed record PassReward(int Level, bool Free, string Item, string Path);

// What players can change about the game itself. The client DLL reads it once per
// second from a small file next to it, see ErbiumClient/Private/Client.cpp.
public sealed class GameOptions(Settings settings)
{
    // The lowest graphics possible. Works right away.
    public bool PotatoGraphics
    {
        get => settings.PotatoGraphics;
        set => Change(() => settings.PotatoGraphics = value);
    }

    // Other pictures on builds that are still going up. The game only reads them when it starts.
    public bool BubbleBuilds
    {
        get => settings.BubbleBuilds;
        set => Change(() => settings.BubbleBuilds = value);
    }

    private void Change(Action change)
    {
        change();
        Storage.Save(Settings.File, settings);
        Write();
        Changed?.Invoke();
    }

    public event Action? Changed;

    // The outfits that get the Rush Series background, from the server.
    public IReadOnlyList<SeriesSkin> SeriesSkins { get; set; } = [];

    // The battle pass from the server. The DLL puts it on the game's own pass page.
    public IReadOnlyList<PassReward> BattlePass { get; set; } = [];

    // The list is "id:name,id:name" on one line, so a name can't hold those marks or other alphabets.
    private static string Clean(string text) => string.Concat(text.Where(c => c is >= ' ' and <= '~' and not (',' or ':'))).Trim();

    private static string Plain(string text) => string.Concat(text.Where(c => c is > ' ' and <= '~'));

    public void Write()
    {
        var file = Path.ChangeExtension(Storage.FindMatchDll(MatchServer.Erbium.ClientDll), ".ini");
        try
        {
            // One reward a line: item, its file in the game, free (1/0), level. Names and paths have no tabs.
            File.WriteAllLines(Path.ChangeExtension(file, null) + "-pass.txt",
                BattlePass.Where(reward => reward.Path.StartsWith('/')).Select(reward => $"{Plain(reward.Item)}\t{Plain(reward.Path)}\t{(reward.Free ? 1 : 0)}\t{reward.Level}"));
            File.WriteAllText(file, $"[Rush]\r\nPotatoGraphics={(settings.PotatoGraphics ? 1 : 0)}\r\nBubbleBuilds={(settings.BubbleBuilds ? 1 : 0)}\r\nSeriesSkins={string.Join(',', SeriesSkins.Select(skin => Clean(skin.Id) + ":" + Clean(skin.Name)))}\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new LauncherException($"The setting couldn't be saved for the game. {e.Message}");
        }
    }
}
