namespace Rush;

// Stand-ins for the parts of Rush that aren't public: starting the game, the anticheat and the
// connection to matches. They keep those out of the hands of cheaters. With this file the
// launcher builds and opens, but Play only shows the message below.
internal static class Closed
{
    public static LauncherException Error() =>
        new("This launcher was built from the public source, so it can't start the game. Get the official one from https://rush.ogfn.workers.dev.");
}

public sealed record Launch(Build Build, string ExchangeCode, string Server, string RedirectDll, string MatchDll, string Arguments, bool HideWindow = false);

#pragma warning disable CS0067 // only the official launcher raises these
public sealed class GameRunner
{
    public string? RunningId => null;
    public int ProcessId => 0;
    public event Action<string>? Stopped;
    public event Action? MatchDllLoaded;
    public event Action<string>? Failed;
    public event Action? SignInRefused;

    public static void CheckNoOtherFortnite() => throw Closed.Error();
    public void Start(Launch launch) => throw Closed.Error();
    public void Stop() { }
}
#pragma warning restore CS0067

public static class MatchSignIn
{
    public static Task<string> GetCodeAsync(RushApi api, string version) => throw Closed.Error();
}

public sealed class Anticheat : IDisposable
{
    public static Task<Anticheat> StartAsync() => throw Closed.Error();
    public Task WatchAsync(int game, Build build, string[] dlls, RushApi api, string server, Func<bool> stopGame) => throw Closed.Error();
    public void Dispose() { }
}

public sealed class MatchLink : IDisposable
{
    public static MatchLink Start(Func<string> server, Func<string> token) => throw Closed.Error();
    public void Dispose() { }
}
