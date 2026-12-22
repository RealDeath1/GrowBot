# GrowBot

An AFK helper for the grow room in Rob Run. It walks your recorded route, harvests your tables when they're ready, puts the bags in the safe, and keeps track of what you've made.

GrowBot only uses the keyboard and mouse, like a player would, and reads what's on the screen. It never touches the game's files or memory.

## Install

1. Download **GrowBot.exe** from the [latest release](../../releases/latest).
2. Put it in its own folder, for example `D:\GrowBot`. GrowBot keeps your profiles, stats and settings next to it.
3. Start it. Windows asks for administrator rights, which GrowBot needs so its key presses reach the game.

Windows SmartScreen may warn about an unknown app the first time. Choose **More info**, then **Run anyway**.

GrowBot checks for a new version when it starts and asks before it updates. You can turn this off, or check yourself, in **Settings, Game**.

## Run from source

Needs Python 3.12 on Windows.

```
py -m pip install -r requirements.txt
py growbot.py
```

`Start GrowBot.bat` does the same as administrator. `build_app.bat` builds your own `GrowBot.exe` into `dist`.

## Publishing a new version

Publish a new release on GitHub with a tag like `v1.0.1`. GitHub builds GrowBot.exe and adds it, with `growbot.py`, to that release. Running copies pick it up on their next check.

## Keys

| Key | What it does |
| --- | --- |
| F8 | Start or stop farming |
| F7 | Start or stop recording your route |
| F6 | Overlay on or off |
