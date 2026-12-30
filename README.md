# Rush Launcher

The launcher for Rush, a community-run private game server. It is written in C# with WPF, and its pages are HTML, CSS and JavaScript shown in WebView2.

We publish it so that players can see what the program on their PC does.

**Want to play?** Get the official launcher from <https://rush.ogfn.workers.dev>. A launcher built from this source can't start the game.

## What it does

| File | What it is for |
| --- | --- |
| `Bridge.cs` | Answers the pages: library, shop, settings and Play |
| `RushApi.cs` | Talks to the server and signs in with Discord in your browser |
| `Storage.cs` | Settings in `%LOCALAPPDATA%\Rush`. The sign-in is encrypted for your Windows user |
| `BuildScanner.cs`, `GameFiles.cs` | Read a game folder's version and look for damaged files |
| `ModSync.cs`, `DllSync.cs` | Get Rush's own files from the server and check each one's SHA-256 |
| `GameOptions.cs`, `GamePanel.xaml` | The settings panel inside the game |
| `CrashReport.cs` | Shows why the game crashed. It sends nothing |
| `DiscordStatus.cs` | Your Discord status while you play |
| `Updater.cs` | Updates the launcher |
| `ui` | The pages |

## What is not included

Some parts stay private, because they would help people cheat or are only for the staff:

- Rush Anticheat and how the launcher works with it
- the code that starts the game and loads Rush's DLLs into it
- the sign-in and connection for matches
- the tools of the staff, and the launcher's part in them, such as closing the game when a player is removed
- the server, its keys and its address

`NotIncluded.cs` takes their place, so the project still builds. The official launcher is this code together with those parts.

The trailer isn't here either, because it isn't ours to share. There are no game files in this repository.

## Build it

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build -c Release
```

`launcher.json` holds the server's address. Here it is only an example that points to your own PC.

## Found a problem?

Open an issue for normal bugs. For cheats and security problems, read [SECURITY.md](SECURITY.md) first.

## License

The code is under the [MIT License](LICENSE). The name Rush and its logo are not part of that license. The font Archivo is under the [SIL Open Font License](https://openfontlicense.org).

Rush is a fan project. It is not made, supported or approved by Epic Games. Fortnite is a trademark of Epic Games.
