# GrowBot

An AFK helper for the grow room in Rob Run. It walks your recorded route, harvests your tables when they're ready, puts the bags in the safe, and keeps track of what you've made.

GrowBot only uses the keyboard and mouse, like a player would, and reads what's on the screen. It never touches the game's files or memory.

While it farms, bumping the mouse doesn't turn the camera. Press F8 or Alt+Tab to get the mouse back. You can turn this off with **Lock mouse** in Settings.

## Install

1. Download **GrowBot.exe** from the [latest release](../../releases/latest).
2. Put it in its own folder, for example `D:\GrowBot`. GrowBot keeps your profiles, stats and settings next to it.
3. Start it. Windows asks for administrator rights, which GrowBot needs so its key presses reach the game.

Windows SmartScreen may warn about an unknown app the first time. Choose **More info**, then **Run anyway**.

GrowBot checks for a new version when it starts and asks before it updates. You can turn this off, or check yourself, in **Settings, Game**.

## Coming from GrowBot 1.0

Your profiles, stats, routes and settings carry over: 2.0 reads the same `growbot_profiles.json`. The first time, it keeps an untouched copy as `growbot_profiles.1.0-backup.json`.

## Build it yourself

GrowBot is written in C# with [Avalonia](https://avaloniaui.net). With the .NET 10 SDK installed, `build_app.bat` builds `GrowBot.exe` into `dist`.

| Folder | What's in it |
| --- | --- |
| `src/GrowBot/Core` | The bot: profiles, routes, reading the screen, keys, alerts, updates |
| `src/GrowBot/UI` | The windows and the overlay |
| `src/GrowBot.Tests` | Tests, run with `dotnet run --project src/GrowBot.Tests` |
| `src/smoke.ps1` | Starts the finished GrowBot.exe on Windows and clicks through it |

## Publishing a new version

Publish a new release on GitHub with a tag like `v2.0.1`. GitHub builds and tests GrowBot.exe, and adds it to that release if everything works. Running copies pick it up on their next check. A release marked as a pre-release isn't offered to them.

## Keys

| Key | What it does |
| --- | --- |
| F8 | Start or stop farming |
| F7 | Start or stop recording your route |
| F6 | Overlay on or off |
