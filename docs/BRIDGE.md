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
| `switchScene` | `uuid` | Make a scene the program (with the current transition). |
| `addScene` / `duplicateScene` / `removeScene` | `name` / `uuid` / `uuid` | Scene buttons. The last scene can't be removed. |
| `moveScene` | `uuid`, `index` | Drag to reorder scenes. |
| `rename` | `uuid`, `name` | Rename a scene or a source. Names must be unique (as in libobs). |
| `setTransition` | `ms` (0 = cut) | Fade length. |
| `addSource` | `scene`, `sourceType`, `name` | Host answers with `state`, then the new source's `sourceForm`. |
| `removeItem` | `scene`, `id` | Removes the item from that scene. |
| `setItemVisible` / `setItemLocked` | `scene`, `id`, `visible` / `locked` | Eye and lock buttons in Sources. |
| `selectItem` | `scene`, `id` (null = none) | The Sources selection changed; the preview draws it (M2b). Sent only on change. |
| `moveItem` | `scene`, `id`, `index` (0 = top) | Drag to reorder sources (z-order). |
| `setTransform` | `scene`, `id`, `x y w h rot` (canvas px, degrees) | Position & size fields. |
| `quickTransform` | `scene`, `id`, `action`: `fit\|cover\|stretch\|center\|reset` | Quick buttons. |
| `openSourceForm` | `uuid`, `scene?`, `id?` | Asks for the source's `sourceForm`. |
| `updateSource` | `uuid`, `patch {…}`, `changed?`, `scene?`, `id?` | Merges settings; host answers with a refreshed `sourceForm` (the form can change shape). |
| `pressButton` | `uuid`, `name`, `scene?`, `id?` | A button property (e.g. "Refresh cache"). |
| `browsePath` | `uuid`, `prop`, `mode: file\|save\|folder`, `filter`, `current` | Native file/folder picker; answers `pathPicked`. |
| `chatSend` | `text` | (M4) Send a YouTube chat message. Ignored for now. |
| `openLogFolder` / `openRecordFolder` / `restart` / `exit` | | What they say. |

## Host → UI

| type | fields |
|---|---|
| `state` | `engine { running, error, encoder, modules[], failed[], canvas }`, `scenes [{ uuid, name, active, items [{ id, name, sourceUuid, kind, visible, locked, transform { x, y, width, height, rotation, bounds, sourceWidth, sourceHeight } }] }]` (items top-first), `sourceTypes [{ id, name, kind }]`, `transitionMs`, `audio [{ id, name, kind, db, muted }]`, `chat?` (M4), `streaming`, `recording`, `settings { obsPath, server, hasKey, recordFolder, bitrate, fps }`, `ui`, `logFile` |
| `meters` | `levels: [{ id, l, r }]` peak dBFS, ~15×/s |
| `stats` | `stats { health: offline\|excellent\|good\|poor, kbps, dropped, totalFrames, cpu, fps, frameTimeMs, renderLagged }`, 1×/s |
| `log` | `lines: [{ level: error\|warning\|info, text }]` (batched every 250 ms) |
| `sourceForm` | `form { uuid, name, type, kind, props [...], settings {...}, scene?, itemId?, refresh }`. `props` come from libobs's property API (see `SourceProperties.cs`): `{ name, label, type, enabled, visible, help?, … }` with type `bool int float text path list color color-alpha button font group editable-list frame-rate` |
| `pathPicked` | `uuid`, `prop`, `path` |
| `previewSelect` | `scene`, `id` (null = none) — the user clicked in the preview; the Sources list (and an open Properties drawer) follow |
| `previewOpen` | `scene`, `id` — double-click in the preview: open Properties |
| `previewDelete` | Delete pressed in the preview: the UI confirms and removes the selected item |
| `toast` | `kind: ok\|error\|""`, `text`, `action?` (`openRecordFolder`) |

The stream key never goes to the UI. Only `hasKey` does.

In a normal browser (no WebView2) `fakehost.js` plays the host, so the UI can be worked on without Windows or OBS.
