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
| `openLogFolder` / `openRecordFolder` / `restart` | | What they say. |

## Host → UI

| type | fields |
|---|---|
| `state` | `engine { running, error, encoder, modules[], failed[], canvas }`, `streaming`, `recording`, `settings { obsPath, server, hasKey, recordFolder, bitrate, fps }`, `ui`, `logFile` |
| `log` | `lines: [{ level: error\|warning\|info, text }]` (batched every 250 ms) |
| `toast` | `kind: ok\|error\|""`, `text`, `action?` (`openRecordFolder`) |

The stream key never goes to the UI. Only `hasKey` does.
