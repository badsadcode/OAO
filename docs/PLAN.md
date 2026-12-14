# OAO — Over and Out: the plan

*A streaming app made by Bad Ideas Works, because it seemed interesting.*

## What OAO is

A Windows desktop app for streaming to YouTube. It runs on **libobs**, OBS Studio's engine, with our own interface
around it. OBS does the hard real-time work (capture, compositing, encoding, RTMP). OAO decides what the app feels
like.

- **Solo streamer, Windows, YouTube first.** No guests or co-streaming for now.
- **Desktop app only.** No phone remote.
- **The UI will change a lot,** and is meant to be customizable by Tom (themes, layout, later panels and hotkeys).
- **Not for sale.** libobs is GPL-2.0, so OAO is GPL-2.0-or-later too, and that's fine.

## Architecture

```
┌──────────────────────── OAO.exe (C# .NET 10, WPF window) ───────────────────────┐
│                                                                                  │
│  Web UI (WebView2: wwwroot/*.html|css|js)      Native preview window (HWND)      │
│   panels · themes · layout · dialogs    ◄──►    libobs draws the program here;   │
│          ▲  JSON messages (BRIDGE.md)           moved over the "Preview" panel   │
│          ▼                                                                       │
│  MainWindow.cs: settings, logs, message routing                                  │
│          │                                                                       │
│  OAO.Engine: ObsEngine (scenes, encoders, outputs) · ObsPreview · ObsLog         │
│          │  P/Invoke (Interop/Obs.cs)                                            │
└──────────┼───────────────────────────────────────────────────────────────────────┘
           ▼
   OBS Studio install:  bin/64bit/obs.dll (libobs) + libobs-d3d11.dll
                        core/<plugin>/  (OBS 33+)  or  obs-plugins/64bit/  (older)
                        win-capture · win-wasapi · obs-ffmpeg · obs-nvenc · obs-x264
                        obs-outputs · rtmp-services · obs-browser · …
```

### Decisions (and why)

| Decision | Why |
|---|---|
| **Borrow libobs from an installed OBS** (33+) instead of building it | Building OBS from source on Windows is a project of its own. Using the official binaries gets us the real engine on day one. Later we can ship a trimmed copy in `runtime/obs` (the locator already checks there). |
| **Our own module list** instead of `obs_load_core_modules()` | That call also loads OBS's Qt UI plugins (frontend-tools, decklink UI…), which expect OBS's window. We load only what OAO uses (`ObsRuntime.WantedModules`). |
| **Web UI in WebView2** | The UI is going to change constantly. HTML/CSS is the fastest thing to restyle, themes are just CSS variables, and a layout is just JSON. It's also the stack used in Tom's other apps. |
| **Native preview window placed over the web panel** | libobs needs a real HWND to draw into. Downside: HTML can't draw *over* it ("airspace"), so the UI hides the preview while a dialog is open or the layout is being edited. The editor's selection, handles and snap guides are drawn by libobs itself, inside the preview (as OBS does), and the preview window takes the mouse directly (M2b). |
| **Overlays = browser sources** | Supporters credits, alerts and the like are HTML pages rendered by obs-browser in a scene. That's easy to design, and they're animated for free. |
| **Stream key encrypted with DPAPI** | Only Tom's Windows account can decrypt `settings.json`'s key. |
| **One log file per run** in `%APPDATA%\OAO\logs` | Contains libobs's own log too. When something breaks, send that file to Sage. |

## Milestones

### M0 — Proof of life ✅ code written, ⏳ first run on Tom's PC
- [x] Find OBS, load libobs and plugins, start video (1080p60) and audio
- [x] Starter scene: main display + desktop audio + default mic
- [x] Live preview inside the window, letterboxed
- [x] Record to `.mkv` (Videos\OAO)
- [x] Go live on YouTube with a stream key (NVENC, else x264; AAC 160k)
- [x] UI v2 (from Tom's mockup): OBS-style studio with menu bar, Scenes, Sources, Program, Audio Mixer,
      Live Chat, Controls, status bar; resizable and rearrangeable docks; themes (Evergreen default)
- [x] Real audio mixer for the starter scene: volume, mute, live peak meters
- [x] Status bar: stream health, upload kb/s, dropped frames, CPU, FPS
- [x] Source eye/lock buttons are real
- [x] Settings, toasts, log panel, log file
- [ ] **Tom runs it.** We fix whatever the first real run reveals (there will be something)

### M1 — A real streaming setup
- Pick capture sources: which monitor, window capture, game capture, webcam
- Audio mixer panel: volume meters, mute, per-source gain, mic noise suppression filter
- Encoder settings (NVENC preset, bitrate, keyframes), output resolution (e.g. 1440p canvas → 1080p out)
- Stream health: dropped frames, bitrate, CPU, render lag

### M2 — Scene & overlay builder ⭐
**M2a — scenes and sources ✅ code written, ⏳ first run on Tom's PC**
- [x] Scenes list: add, rename (double-click), duplicate, delete, drag to reorder; switch with a fade (cut / 0.3 / 0.6 / 1 s)
- [x] Sources list per scene: add any installed source type, rename, remove, visibility, lock, drag for z-order
- [x] Properties drawer: position/size/rotation numbers, quick Fit / Fill / Stretch / Center / Reset, and a settings
      form generated from libobs's own property descriptions (so every source type works, including plugins)
- [x] Save and load the scene collection (`%APPDATA%\OAO\scenes.json`, libobs's format + our `oao` block, autosaved)

**M2b — edit in the preview ✅ code written, ⏳ first run on Tom's PC**
- [x] Click to select (topmost wins; clicking inside the selected item keeps it), hover outline, synced with Sources
- [x] Drag to move (Shift = straight line), 8 handles to resize (corners keep proportions, Shift = free),
      Alt+drag a handle to crop, works on rotated items too
- [x] Snapping to the canvas edges and centre and to other items, with pink guides (hold Ctrl to not snap)
- [x] Arrow keys nudge 1 px (Shift: 10), Esc cancels a drag or deselects, Delete removes, double-click = Properties
- [x] Locked and hidden items can't be picked in the preview, so you can click through a locked background
- Drawn by libobs inside the preview (selection, handles, guides), because HTML can't draw over it
- Later: rotate handle, copy/paste between scenes, filters (chroma key, noise suppression), groups, right-click menu

### M3 — Supporters & the "Over and Out" ending ⭐
- Supporters list editor inside OAO: add and remove names, tiers, "since", and a history of who left
- Import from a pasted YouTube members / Patreon / Ko-fi export (CSV), with a preview of what changes
- Credits roll overlay (browser source) with styles and effects, plus a live preview inside OAO
- **The Over and Out button**: switch to the ending scene → roll the credits → stop the stream when they finish
  (with a cancel window, in case you change your mind)

### M4 — YouTube integration
**M4a — stats with an API key (read-only, public data)**
- Stats dock: concurrent viewers (now + a graph over the stream), likes, subscriber count, peak viewers, stream length
- Polls `videos.list` (liveStreamingDetails) about every 30 s; costs ~1 quota unit per call, so it's cheap
- The key is stored encrypted in Settings (DPAPI, like the stream key), never committed, never shown in the UI

**M4b — signed in (OAuth, installed-app flow)**
- Get the stream key automatically; set title, description, category and thumbnail; schedule streams
- Live chat panel (liveChatMessages.streamList, 5 units per call: careful with quota) and chat on stream as an overlay
- Chat activity stats (messages per minute, unique chatters, new members / Super Chats), YouTube's own stream health

### M5 — Make it mine (customization, round two)
- Free-form dockable panels (split, tab, float onto a second monitor)
- Global hotkeys for everything (scene switch, mute, Over and Out…)
- Custom "action buttons" (macro: switch scene + mute mic + start recording)
- Theme editor: every colour, fonts; import/export themes and layouts

### Later / maybe
- Replay buffer ("clip that!"), vertical canvas for Shorts (libobs canvases make this possible), ship a bundled
  OBS runtime so a separate OBS install isn't needed, auto-update.

## How we work
- Sage writes code in a Linux cloud container: it **compiles** there, but **runs only on Tom's Windows PC**.
  The loop is: Sage pushes → Tom pulls and runs → Tom sends the log file / a screenshot → Sage fixes.
- The web UI can be opened in any browser (`src/OAO/wwwroot/index.html` through a local web server). It falls back
  to a fake host, so the design can be checked without OBS.
- Ideas go into `docs/IDEAS.md` first. Noor is especially welcome there. 💜
