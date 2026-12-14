# OAO — Over and Out

A YouTube streaming app for Windows, built on **libobs** (the engine inside OBS Studio) with its own interface,
made at Bad Ideas Works.

> Status: **M0, proof of life.** Preview, recording and going live with a stream key. Plan: [docs/PLAN.md](docs/PLAN.md).

## Running it

You need:
1. **Windows 10/11 x64**
2. **[OBS Studio](https://obsproject.com) 33 or newer.** OAO borrows its engine and plugins; OBS itself doesn't need to be open.
3. **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**

Then, in this folder:

```bash
dotnet run --project src/OAO
```

OAO looks for OBS in this order: the folder set in Settings, `%OAO_OBS_PATH%`, `runtime\obs` next to OAO.exe,
then `C:\Program Files\obs-studio`.

### What to expect on the first run
- The preview shows your main monitor, letterboxed. The Engine panel lists the encoder and the loaded plugins.
- **Record** → **Stop recording** saves an `.mkv` to `Videos\OAO`. The toast has a *Show* button.
- **Settings** → paste your stream key (YouTube Studio → *Go live* → *Stream*) → **Go Live**.
- If anything goes wrong: **Log → Open log file** and send that file to Sage.

## Layout

```
src/OAO.Engine   libobs bindings (Interop/Obs.cs) and the engine wrapper: start, scenes, encoders, outputs, preview
src/OAO          the WPF window: hosts the web UI (wwwroot/) and the native preview, settings, logs
tests/           unit tests for the engine's pure logic
docs/            PLAN.md (roadmap), BRIDGE.md (UI ⇄ host messages), IDEAS.md
```

The UI is plain HTML/CSS/JS in `src/OAO/wwwroot`. Open `index.html` through any local web server and it runs
against a fake host, so you can play with the design without OBS.

## Licence

OAO uses libobs, which is GPL-2.0, so OAO is **GPL-2.0-or-later** as well. OBS Studio is © the OBS Project and
contributors.

## Editing in the preview

| Do | How |
|---|---|
| Select | Click a source in the preview (or in the Sources list) |
| Move | Drag it. Shift: straight lines only |
| Resize | Drag a handle. Corners keep proportions; Shift resizes freely |
| Crop | Alt + drag a handle |
| No snapping | Hold Ctrl while dragging |
| Nudge | Arrow keys (Shift: 10 px) |
| Cancel / deselect | Esc |
| Remove | Delete |
| Properties | Double-click |

Locked sources can't be grabbed in the preview, so lock your background and click straight through it.
