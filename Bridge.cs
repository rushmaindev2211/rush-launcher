using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace Rush;

// Answers requests from the interface: { id, method, args } -> { id, result | error }.
public sealed class Bridge
{
    public const string WebFolder = "webview";

    private static readonly string[] ReadablePaths = ["status", "shop", "packs", "leaderboard", "me"];

    private readonly Window _window;
    private readonly Action<string> _post;
    private readonly Settings _settings = Storage.Load<Settings>(Settings.File);
    private readonly RushApi _api;
    private readonly GameRunner _game = new();
    private readonly GameOptions _options;
    private GamePanel? _panel;
    private DiscordStatus? _discord;
    private MatchLink? _link;
    private CancellationTokenSource? _signIn;

    public Bridge(Window window, Action<string> post)
    {
        _window = window;
        _post = post;
        _api = new RushApi(() => Server) { Token = Storage.Unprotect(_settings.Token), FindServerAgain = FindServerAgainAsync };
        _api.WebsiteSeen += website =>
        {
            if (website == _settings.Website) return;
            _settings.Website = website;
            Storage.Save(Settings.File, _settings);
        };
        _options = new GameOptions(_settings);
        _options.Changed += () => Post(new { @event = "optionsChanged", data = new { potatoGraphics = _options.PotatoGraphics, bubbleBuilds = _options.BubbleBuilds } });

        _game.Stopped += id =>
        {
            Post(new { @event = "gameStopped", data = new { id } });
            _window.Dispatcher.InvokeAsync(HideExtrasAsync);
            _ = TellCrashAsync(_played);
        };
        _game.MatchDllLoaded += () => _window.Dispatcher.InvokeAsync(() => _panel?.ShowHint());
        _window.Closing += (_, _) => _panel?.Close();
        _game.Failed += message => Post(new { @event = "problem", data = new { message } });
        _game.SignInRefused += () => Post(new { @event = "problem", data = new { message = "The game couldn't sign in, so it can't join matches. Close it, then press Play again." } });
    }

    private string Server => _settings.Server != "" ? _settings.Server : Storage.DefaultServer();

    private DateTime _askedWebsite;
    private Task<bool>? _finding;

    // The server got a new Internet link. Its website knows it, and it's the same server,
    // so the player stays signed in. Requests that fail together wait for the same answer.
    private Task<bool> FindServerAgainAsync()
    {
        if (_finding is { IsCompleted: false }) return _finding;

        var recent = DateTime.UtcNow - _askedWebsite < TimeSpan.FromSeconds(20);
        if (recent) return Task.FromResult(_finding is { IsCompletedSuccessfully: true, Result: true });

        if (!Uri.TryCreate(_settings.Website, UriKind.Absolute, out var website) || website.Scheme is not ("https" or "http")) return Task.FromResult(false);
        _askedWebsite = DateTime.UtcNow;
        return _finding = AskWebsiteAsync();
    }

    private async Task<bool> AskWebsiteAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var answer = JsonDocument.Parse(await http.GetStringAsync(_settings.Website + "/rush/api/server-address"));
            var address = answer.RootElement.GetProperty("address").GetString() ?? "";
            if (!Uri.TryCreate(address, UriKind.Absolute, out var found) || found.Scheme is not ("https" or "http") || address == Server) return false;

            _settings.Server = address == Storage.DefaultServer() ? "" : address;
            Storage.Save(Settings.File, _settings);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    public async Task HandleAsync(JsonElement message)
    {
        var id = message.GetProperty("id").GetInt32();
        try
        {
            var result = await RunAsync(message.GetProperty("method").GetString()!, message.GetProperty("args"));
            Post(new { id, result });
        }
        catch (LauncherException e)
        {
            Post(new { id, error = new { message = e.Message, code = e.Code } });
        }
        catch (Exception e)
        {
            Post(new { id, error = new { message = $"Something went wrong: {e.Message}", code = "error" } });
        }
    }

    private void Post(object message) => _post(JsonSerializer.Serialize(message, Storage.Json));

    private async Task<object?> RunAsync(string method, JsonElement args)
    {
        string Text(string name) => args.GetProperty(name).GetString() ?? "";

        switch (method)
        {
            case "state":
                return State();

            case "get":
                var path = Text("path");
                if (!ReadablePaths.Contains(path)) throw new LauncherException("Unknown request.");
                return await _api.SendAsync(HttpMethod.Get, "/rush/api/" + path);

            case "signIn":
                await SignInAsync();
                return State();
            case "cancelSignIn":
                _signIn?.Cancel();
                return null;
            case "signOut":
                await SignOutAsync();
                return State();

            case "addBuild":
                return await AddBuildAsync();
            case "renameBuild":
                var name = Text("name").Trim();
                if (name.Length is 0 or > 40) throw new LauncherException("Use a name between 1 and 40 characters.");
                Find(Text("id")).Name = name;
                return SaveAndReturnState();
            case "changeCover":
                return ChangeCover(Find(Text("id")));
            case "removeBuild":
                return RemoveBuild(Find(Text("id")));
            case "checkFiles":
                return await CheckFilesAsync(Find(Text("id")), args.GetProperty("sync").GetBoolean());
            case "openFolder":
                Process.Start(new ProcessStartInfo(Find(Text("id")).Folder) { UseShellExecute = true });
                return null;

            case "play":
                await PlayAsync(Find(Text("id")));
                return State();
            case "stop":
                _game.Stop();
                return null;

            case "buyPack":
                return await _api.SendAsync(HttpMethod.Post, $"/rush/api/packs/{Uri.EscapeDataString(Text("id"))}/buy");
            case "giftPack":
                return await _api.SendAsync(HttpMethod.Post, $"/rush/api/packs/{Uri.EscapeDataString(Text("id"))}/gift", new { to = Text("to") });

            case "update":
                await UpdateAsync();
                return null;

            case "saveSettings":
                return await SaveSettingsAsync(Text("server"), Text("launchArguments"), args.GetProperty("discordStatus").GetBoolean());
            case "potatoGraphics":
                _options.PotatoGraphics = args.GetProperty("on").GetBoolean();
                return State();
            case "bubbleBuilds":
                _options.BubbleBuilds = args.GetProperty("on").GetBoolean();
                return State();

            case "openAccount":
                MainWindow.OpenInBrowser(Server + "/account");
                return null;
            case "openLink":
                MainWindow.OpenInBrowser(Text("url"));
                return null;
            case "minimize":
                _window.WindowState = WindowState.Minimized;
                return null;
            case "close":
                _window.Close();
                return null;

            default:
                throw new LauncherException("Unknown request.");
        }
    }

    private object State() => new
    {
        signedIn = _api.Token != "",
        runningId = _game.RunningId,
        version = typeof(Bridge).Assembly.GetName().Version!.ToString(3),
        builds = _settings.Builds,
        settings = new { server = Server, launchArguments = _settings.LaunchArguments, discordStatus = _settings.DiscordStatus, potatoGraphics = _settings.PotatoGraphics, bubbleBuilds = _settings.BubbleBuilds }
    };

    private object SaveAndReturnState()
    {
        Storage.Save(Settings.File, _settings);
        return State();
    }

    private Build Find(string id) =>
        _settings.Builds.Find(build => build.Id == id) ?? throw new LauncherException("That build isn't in your library any more.");

    // --- Account ---

    private async Task SignInAsync()
    {
        _signIn?.Cancel();
        using var attempt = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        _signIn = attempt;

        try
        {
            await _api.SignInAsync(attempt.Token);
        }
        catch (OperationCanceledException)
        {
            throw new LauncherException("Sign-in cancelled.", "cancelled");
        }
        finally
        {
            if (_signIn == attempt) _signIn = null;
        }

        _settings.Token = Storage.Protect(_api.Token);
        Storage.Save(Settings.File, _settings);
        _window.Activate();
    }

    private async Task SignOutAsync()
    {
        try
        {
            await _api.SendAsync(HttpMethod.Post, "/rush/api/logout");
        }
        catch (LauncherException)
        {
            // Signing out here still works while the server is down.
        }

        ForgetToken();
        Storage.Save(Settings.File, _settings);
    }

    private void ForgetToken()
    {
        _api.Token = "";
        _settings.Token = "";
    }

    // --- Library ---

    private async Task<object?> AddBuildAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Choose your Fortnite folder" };
        if (dialog.ShowDialog(_window) != true) return null;

        var seasons = await SeasonsAsync();
        var (folder, version) = await Task.Run(() =>
        {
            var root = BuildScanner.FindRoot(dialog.FolderName);
            return (root, BuildScanner.ReadVersion(root));
        });

        var season = BuildScanner.CheckSeason(version, seasons);
        if (_settings.Builds.Exists(b => string.Equals(b.Folder, folder, StringComparison.OrdinalIgnoreCase)))
            throw new LauncherException("This build is already in your library.");

        // The build's own splash screen makes a good library cover.
        var build = new Build { Name = season.Name, Version = version, Folder = folder };
        build.Cover = BuildScanner.SaveCover(build.Id, BuildScanner.SplashOf(folder));
        _settings.Builds.Add(build);

        return SaveAndReturnState();
    }

    private async Task<List<Season>> SeasonsAsync()
    {
        var status = (await _api.SendAsync(HttpMethod.Get, "/rush/api/status"))!.Value;
        return status.GetProperty("seasons").Deserialize<List<Season>>(Storage.Json)!;
    }

    private object? ChangeCover(Build build)
    {
        var dialog = new OpenFileDialog { Title = "Choose a cover picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(_window) != true) return null;

        var cover = BuildScanner.SaveCover(build.Id, dialog.FileName);
        if (cover == "") throw new LauncherException("That picture couldn't be opened. Try a PNG or JPG.");

        BuildScanner.DeleteCover(build.Cover);
        build.Cover = cover;
        return SaveAndReturnState();
    }

    private object RemoveBuild(Build build)
    {
        if (_game.RunningId == build.Id) throw new LauncherException("Stop the game before removing it.");

        // Only what Rush added. The game files stay.
        ModSync.Clear(build.Folder);
        NvidiaHelper.Restore(build.Folder);
        BuildScanner.DeleteCover(build.Cover);
        _settings.Builds.Remove(build);
        return SaveAndReturnState();
    }

    private async Task PlayAsync(Build build)
    {
        if (_game.RunningId is not null) throw new LauncherException("The game is already running.");

        var code = await PrepareAsync(build);
        _options.Write();
        var anticheat = await Anticheat.StartAsync();
        try
        {
            await Task.Run(() => _game.Start(new(build, code, Server, Storage.BundledRedirect, Storage.FindMatchDll(MatchServer.For(build.Version).ClientDll), _settings.LaunchArguments)));
        }
        catch
        {
            anticheat.Dispose();
            throw;
        }
        _link?.Dispose();
        _link = _game.ProcessId == 0 ? null : MatchLink.Start(() => Server, () => _api.Token);
        _played = (_game.ProcessId, DateTime.Now.AddSeconds(-30), build.Version);
        Protect(anticheat, build);

        build.LastPlayed = DateTime.UtcNow;
        Storage.Save(Settings.File, _settings);
        ShowExtras(build);
    }

    // --- While the game runs ---

    private (int ProcessId, DateTime Started, string Version) _played;

    private async Task TellCrashAsync((int ProcessId, DateTime Started, string Version) game)
    {
        if (game.ProcessId == 0) return;
        var report = await Task.Run(() => CrashReport.WaitForAsync(game.ProcessId, game.Started, game.Version));
        if (report is not null) Post(new { @event = "crashed", data = new { report } });
    }

    private void Protect(Anticheat anticheat, Build build)
    {
        var id = _game.ProcessId;
        if (id == 0) // it closed again already
        {
            anticheat.Dispose();
            return;
        }

        string[] dlls = [Storage.BundledRedirect, Storage.FindMatchDll(MatchServer.For(build.Version).ClientDll)];
        _ = anticheat.WatchAsync(id, build, dlls, _api, Server, () =>
        {
            if (_game.ProcessId != id) return false;
            _game.Stop();
            Post(new { @event = "problem", data = new { message = "Rush Anticheat stopped, so the game was closed. Press Play to start both again." } });
            return true;
        });
    }

    private void ShowExtras(Build build)
    {
        var id = _game.ProcessId;
        if (id == 0) return; // it closed again already

        if (MatchServer.For(build.Version) == MatchServer.Erbium)
        {
            _panel = new GamePanel(id, _options);
            _ = OfferMapPostingAsync(_panel);
        }
        if (_settings.DiscordStatus) _discord = new DiscordStatus(id, () => ActivityAsync(build));
    }

    private async Task HideExtrasAsync()
    {
        _link?.Dispose();
        _link = null;
        _panel?.Close();
        _panel = null;

        if (_discord is null) return;
        var discord = _discord;
        _discord = null;
        await discord.DisposeAsync();
    }

    // Only some players may post the Creative island they're on as a map. The server decides.
    private async Task OfferMapPostingAsync(GamePanel panel)
    {
        try
        {
            var me = (await _api.SendAsync(HttpMethod.Get, "/rush/api/me"))!.Value;
            if (me.TryGetProperty("canPostMaps", out var can) && can.GetBoolean() && panel == _panel) panel.AllowMapPosting(PostMapAsync);
        }
        catch (Exception e) when (e is LauncherException or KeyNotFoundException or InvalidOperationException)
        {
            // An older server, or it's off for a moment: no posting this time.
        }
    }

    private async Task<(bool Posted, string Message)> PostMapAsync(string name, string text)
    {
        try
        {
            var id = (await _api.SendAsync(HttpMethod.Post, "/rush/api/maps", new { name, text }))!.Value.GetProperty("id").GetString();
            for (var tries = 0; tries < 40; tries++)
            {
                await Task.Delay(1500);
                var now = (await _api.SendAsync(HttpMethod.Get, $"/rush/api/maps/{id}"))!.Value;
                var state = now.GetProperty("state").GetString();
                if (state != "waiting") return (state == "posted", now.GetProperty("message").GetString()!);
            }
            return (false, "The server didn't finish in time. Look in the lobby in a minute; if the map isn't there, try again.");
        }
        catch (LauncherException e)
        {
            return (false, e.Message);
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException)
        {
            return (false, "The server answered something unexpected. Is it up to date?");
        }
    }

    // Like other servers' launchers: "Battle Royale - In Match", "Playing Solo (1 of 1)".
    private async Task<DiscordActivity> ActivityAsync(Build build)
    {
        try
        {
            var now = (await _api.SendAsync(HttpMethod.Get, "/rush/api/playing"))!.Value;
            string Text(string name) => now.GetProperty(name).GetString()!;

            var where = now.GetProperty("inMatch").GetBoolean() ? "In Match" : "In Lobby";
            return new($"{Text("kind")} - {where}", $"Playing {Text("mode")}", now.GetProperty("team").GetInt32(),
                Text("picture"), $"Rush {build.Version}", Text("link"));
        }
        catch (Exception e) when (e is LauncherException or KeyNotFoundException or InvalidOperationException)
        {
            return new("In Lobby", "Playing Rush", 1, "", "", ""); // the server is off for a moment
        }
    }

    // Checks the build, then gets a one-time sign-in code for it.
    private async Task<string> PrepareAsync(Build build)
    {
        if (!File.Exists(BuildScanner.ClientExe(build.Folder)))
            throw new LauncherException("This build's files are missing. Were they moved? Remove it from the library and add it again.");

        GameRunner.CheckNoOtherFortnite();

        // Check again at launch, in case the files were swapped since they were added.
        build.Version = await Task.Run(() => BuildScanner.ReadVersion(build.Folder));
        var season = BuildScanner.CheckSeason(build.Version, await SeasonsAsync());

        // The sign-in code only works for 5 minutes, so update the game before asking for it.
        await GetRushFilesAsync(build, season);
        if (await Task.Run(() => NvidiaHelper.TurnOff(build.Folder)))
            Post(new { @event = "problem", data = new { message = "This build had a file from someone else that crashes the game (GFSDK_Aftermath_Lib.x64.dll). Rush turned it off." } });

        return await MatchSignIn.GetCodeAsync(_api, build.Version);
    }

    // Looks for damage in the game's own files, which can't be fixed from here. With `sync` it also
    // gets every Rush file that is missing or out of date.
    private async Task<object> CheckFilesAsync(Build build, bool sync)
    {
        if (_game.RunningId is not null) throw new LauncherException("Close the game first, then check its files.");
        if (!File.Exists(BuildScanner.ClientExe(build.Folder)))
            throw new LauncherException("This build's files are missing. Were they moved? Remove it from the library and add it again.");

        var broken = await Task.Run(() => GameFiles.Check(build.Folder, build.Version));
        if (sync) await GetRushFilesAsync(build, BuildScanner.CheckSeason(build.Version, await SeasonsAsync()));
        return new { known = broken is not null, broken = broken ?? [] };
    }

    // The skins, the DLLs and the lobby scene: only what is missing or out of date is downloaded.
    private async Task GetRushFilesAsync(Build build, Season season)
    {
        var answer = (await _api.SendAsync(HttpMethod.Get, "/rush/api/mods"))!.Value;
        var mods = answer.GetProperty("mods").Deserialize<List<Mod>>(Storage.Json)!.Where(mod => mod.Season == season.Number);
        await ModSync.ApplyAsync(build.Folder, mods,
            (mod, file) => _api.DownloadAsync($"/rush/api/mods/{mod.Id}/{Uri.EscapeDataString(file.Name)}"),
            percent => Post(new { @event = "updating", data = new { percent } }));

        // A server from before the Rush Series doesn't send this.
        _options.SeriesSkins = answer.TryGetProperty("series", out var series) ? series.Deserialize<List<SeriesSkin>>(Storage.Json)! : [];
        _options.BattlePass = answer.TryGetProperty("battlePass", out var pass) ? pass.Deserialize<List<PassReward>>(Storage.Json)! : [];

        await new DllSync(_api).RunAsync(["Tellurium.dll", MatchServer.For(build.Version).ClientDll]);
        await LobbyScene.SetAsync(_api, build.Version);
    }

    // --- Launcher update ---

    private async Task UpdateAsync()
    {
        if (_game.RunningId is not null) throw new LauncherException("Close the game first, then update.");

        var (download, size) = await _api.OpenAsync("/download/Rush-Launcher.zip");
        await Updater.InstallAsync(download, size, percent => Post(new { @event = "updatingLauncher", data = new { percent } }));
        Updater.StartNew();
        _window.Close();
    }

    // --- Settings ---

    private async Task<object> SaveSettingsAsync(string address, string launchArguments, bool discordStatus)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.PathAndQuery != "/")
            throw new LauncherException("Enter the server address like http://127.0.0.1:3552.");
        if (launchArguments.Contains("-backend=", StringComparison.OrdinalIgnoreCase))
            throw new LauncherException("Remove -backend from the launch options. The server address is used for that.");

        var server = uri.GetLeftPart(UriPartial.Authority);
        if (server != Server) ForgetToken(); // a different server means a different account

        _settings.Server = server == Storage.DefaultServer() ? "" : server;
        _settings.LaunchArguments = launchArguments.Trim();
        _settings.DiscordStatus = discordStatus;

        if (!discordStatus && _discord is { } discord)
        {
            _discord = null;
            await discord.DisposeAsync();
        }
        else if (discordStatus && _discord is null && _settings.Builds.Find(build => build.Id == _game.RunningId) is { } running)
        {
            _discord = new DiscordStatus(_game.ProcessId, () => ActivityAsync(running));
        }
        return SaveAndReturnState();
    }
}
