# Web UI ⇄ host messages

The web UI (`src/OAO/wwwroot`) and the C# host (`src/OAO/MainWindow.cs`) talk through WebView2's `postMessage`
using JSON objects with a `type`. The UI never touches libobs directly.

## UI → host

| type | fields | does |
|---|---|---|
| `ready` | | UI loaded. Host starts the engine (first time only), then sends `state` and the recent `log`. |
| `previewRect` | `x y w h` (CSS px), `dpr`, `visible` | Where the preview panel is. Host moves the native preview window there (`× dpr` = physical px). |
| `goLive` / `stopStream` | | Start or stop streaming. |
| `startRecording` / `stopRecording` | | Start or stop recording. |
| `overAndOut` | | Ends stream + recording. (M3: rolls the credits first.) |
| `saveSettings` | `settings: { streamKey?, clearKey?, server?, bitrate?, fps?, recordFolder?, obsPath? }` | Saves. An empty `streamKey` keeps the old one. |
| `saveUi` | `ui: { theme, layout }` | Stores the UI's own preferences. The host doesn't interpret them. |
| `setVolume` | `id`, `db` (≤ −100 = silent) | Mixer fader. |
| `setMuted` | `id`, `muted` | Mixer mute button. |
| `setItemVisible` / `setItemLocked` | `id`, `visible` / `locked` | Eye and lock buttons in Sources. |
| `chatSend` | `text` | (M4) Send a YouTube chat message. Ignored for now. |
| `openLogFolder` / `openRecordFolder` / `restart` / `exit` | | What they say. |

## Host → UI

| type | fields |
|---|---|
| `state` | `engine { running, error, encoder, modules[], failed[], canvas }`, `scenes [{ name, active, items [{ id, name, kind, visible, locked }] }]`, `audio [{ id, name, kind, db, muted }]`, `chat?` (M4), `streaming`, `recording`, `settings { obsPath, server, hasKey, recordFolder, bitrate, fps }`, `ui`, `logFile` |
| `meters` | `levels: [{ id, l, r }]` peak dBFS, ~15×/s |
| `stats` | `stats { health: offline\|excellent\|good\|poor, kbps, dropped, totalFrames, cpu, fps, frameTimeMs, renderLagged }`, 1×/s |
| `log` | `lines: [{ level: error\|warning\|info, text }]` (batched every 250 ms) |
| `toast` | `kind: ok\|error\|""`, `text`, `action?` (`openRecordFolder`) |

The stream key never goes to the UI. Only `hasKey` does.
