using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OAO.Engine;

namespace OAO;

/// <summary>
/// The one window. It hosts the web UI (wwwroot/, shown in WebView2) and the native preview, and passes messages
/// between the UI and the engine. The message protocol is documented in docs/BRIDGE.md.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly LogFile _log = new();
    private readonly WebView2 _web = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 21, 19, 28) };
    private readonly ConcurrentQueue<(LogLevel Level, string Text)> _pendingLog = new();
    private readonly List<(LogLevel Level, string Text)> _recentLog = [];
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _meterTimer = new() { Interval = TimeSpan.FromMilliseconds(66) };
    private readonly DispatcherTimer _statsTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly StatsTracker _stats = new();

    private PreviewHost? _previewHost;
    private ObsPreview? _preview;
    private ObsEngine? _engine;
    private string? _engineError;
    private string? _lastRecording;
    private bool _uiReady;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public MainWindow()
    {
        Title = "OAO — Over and Out";
        Width = 1440;
        Height = 900;
        MinWidth = 900;
        MinHeight = 560;
        Background = new SolidColorBrush(Color.FromRgb(21, 19, 28));
        Content = _web;

        ObsLog.Message += (level, text) =>
        {
            _log.Write(level, text);
            if (level <= LogLevel.Info) _pendingLog.Enqueue((level, text));
        };
        _logTimer.Tick += (_, _) => FlushLog();
        _meterTimer.Tick += (_, _) => PostMeters();
        _saveTimer.Tick += (_, _) => SaveScenes();
        _statsTimer.Tick += (_, _) => PostStats();
        Loaded += async (_, _) => await InitWebAsync();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _previewHost = new PreviewHost(new WindowInteropHelper(this).Handle);
        WirePreviewEditing();
    }

    // ------------------------------------------------------------------ web UI

    private async Task InitWebAsync()
    {
        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(AppSettings.Dir, "WebView2"));
        await _web.EnsureCoreWebView2Async(env);
        var core = _web.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping("oao.ui", Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);
        core.Settings.AreDefaultContextMenusEnabled = Debugger.IsAttached;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson);
        core.Navigate("https://oao.ui/index.html");
    }

    private void Post(object message)
    {
        if (_uiReady) _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json));
    }

    private void OnMessage(string json)
    {
        JsonObject msg;
        try { msg = JsonNode.Parse(json)?.AsObject() ?? []; }
        catch { return; }
        var type = (string?)msg["type"];
        try
        {
            switch (type)
            {
                case "ready":
                    _uiReady = true;
                    if (_engine == null && _engineError == null) StartEngine();
                    PostState();
                    Post(new { type = "log", lines = _recentLog.Select(l => new { level = l.Level.ToString().ToLowerInvariant(), text = l.Text }) });
                    _logTimer.Start();
                    if (_engine != null) { _meterTimer.Start(); _statsTimer.Start(); }
                    break;
                case "previewRect":
                    PlacePreview(msg);
                    break;
                case "goLive":
                    Report("Stream", _engine?.StartStreaming(new StreamTarget(_settings.StreamKey ?? "", _settings.StreamServer)) ?? "The engine isn't running.");
                    break;
                case "stopStream":
                    _engine?.StopStreaming();
                    break;
                case "startRecording":
                    _lastRecording = Path.Combine(_settings.RecordFolder, $"OAO {DateTime.Now:yyyy-MM-dd HH-mm-ss}.mkv");
                    Report("Recording", _engine?.StartRecording(_lastRecording) ?? "The engine isn't running.");
                    break;
                case "stopRecording":
                    _engine?.StopRecording();
                    break;
                case "overAndOut":
                    // M0: just ends everything. M3: rolls the supporters credits first, *then* ends everything.
                    _engine?.StopStreaming();
                    _engine?.StopRecording();
                    break;
                case "setVolume":
                    if (Channel(msg) is { } vc) { var db = Math.Clamp((float?)msg["db"] ?? 0f, -100f, 20f); vc.VolumeDb = db <= -100 ? float.NegativeInfinity : db; _saveTimer.Stop(); _saveTimer.Start(); }
                    break;
                case "setMuted":
                    if (Channel(msg) is { } mc) { mc.Muted = (bool?)msg["muted"] ?? false; SceneChanged(); }
                    break;
                // ---- scenes (M2)
                case "switchScene":
                    if (_engine?.SwitchScene(Str(msg, "uuid")) == true) SceneChanged();
                    break;
                case "addScene":
                    _engine?.CreateScene(Str(msg, "name") is { Length: > 0 } sn ? sn : "Scene");
                    SceneChanged();
                    break;
                case "duplicateScene":
                    _engine?.DuplicateScene(Str(msg, "uuid"));
                    SceneChanged();
                    break;
                case "removeScene":
                    Report("Scene", _engine?.RemoveScene(Str(msg, "uuid")));
                    SceneChanged();
                    break;
                case "moveScene":
                    _engine?.MoveScene(Str(msg, "uuid"), (int?)msg["index"] ?? 0);
                    SceneChanged();
                    break;
                case "rename":
                    Report("Rename", _engine?.Rename(Str(msg, "uuid"), Str(msg, "name")));
                    SceneChanged();
                    break;
                case "addSource":
                    if (_engine?.AddSource(Str(msg, "scene"), Str(msg, "sourceType"), Str(msg, "name")) is { } added)
                    {
                        SceneChanged();
                        PostForm(_engine.SourceForm(added.SourceUuid), Str(msg, "scene"), added.ItemId);
                    }
                    else Report("Add source", "Couldn't create that source. Its plugin may not be loaded (see the log).");
                    break;
                case "removeItem":
                    _engine?.RemoveItem(Str(msg, "scene"), (long?)msg["id"] ?? -1);
                    SceneChanged();
                    break;
                case "setItemVisible":
                    _engine?.SetItemVisible(Str(msg, "scene"), (long?)msg["id"] ?? -1, (bool?)msg["visible"] ?? true);
                    SceneChanged();
                    break;
                case "selectItem":
                    OnSelectItem(msg);
                    break;
                case "setItemLocked":
                    _engine?.SetItemLocked(Str(msg, "scene"), (long?)msg["id"] ?? -1, (bool?)msg["locked"] ?? false);
                    SceneChanged();
                    break;
                case "moveItem":
                    _engine?.MoveItem(Str(msg, "scene"), (long?)msg["id"] ?? -1, (int?)msg["index"] ?? 0);
                    SceneChanged();
                    break;
                case "setTransform":
                    _engine?.SetTransform(Str(msg, "scene"), (long?)msg["id"] ?? -1, F(msg, "x"), F(msg, "y"), F(msg, "w"), F(msg, "h"), F(msg, "rot"));
                    SceneChanged();
                    break;
                case "quickTransform":
                    _engine?.QuickTransform(Str(msg, "scene"), (long?)msg["id"] ?? -1, Str(msg, "action"));
                    SceneChanged();
                    break;
                case "setTransition":
                    if (_engine != null) { _engine.TransitionMs = (uint)Math.Clamp((int?)msg["ms"] ?? 300, 0, 5000); SceneChanged(); }
                    break;
                case "openSourceForm":
                    PostForm(_engine?.SourceForm(Str(msg, "uuid")), (string?)msg["scene"], (long?)msg["id"]);
                    break;
                case "updateSource":
                    PostForm(_engine?.UpdateSource(Str(msg, "uuid"), msg["patch"] as JsonObject ?? [], (string?)msg["changed"]), (string?)msg["scene"], (long?)msg["id"], refresh: true);
                    SceneChanged();
                    break;
                case "pressButton":
                    PostForm(_engine?.PressButton(Str(msg, "uuid"), Str(msg, "name")), (string?)msg["scene"], (long?)msg["id"], refresh: true);
                    break;
                case "browsePath":
                    if (PickPath(Str(msg, "mode"), (string?)msg["filter"], (string?)msg["current"]) is { } picked)
                        Post(new { type = "pathPicked", uuid = Str(msg, "uuid"), prop = Str(msg, "prop"), path = picked });
                    break;
                case "saveSettings":
                    SaveSettings(msg["settings"]?.AsObject());
                    break;
                case "saveUi":
                    _settings.Ui = msg["ui"]?.DeepClone().AsObject();
                    _settings.Save();
                    break;
                case "openLogFolder":
                    Process.Start("explorer.exe", $"/select,\"{_log.Path}\"");
                    break;
                case "openRecordFolder":
                    Directory.CreateDirectory(_settings.RecordFolder);
                    Process.Start("explorer.exe", _lastRecording != null && File.Exists(_lastRecording) ? $"/select,\"{_lastRecording}\"" : $"\"{_settings.RecordFolder}\"");
                    break;
                case "exit":
                    Close();
                    break;
                case "restart":
                    Process.Start(Environment.ProcessPath!);
                    Close();
                    break;
            }
        }
        catch (Exception ex)
        {
            ObsLog_Write(LogLevel.Error, $"[OAO] '{type}' failed: {ex}");
            Post(new { type = "toast", kind = "error", text = ex.Message });
        }
    }

    private void Report(string what, string? error)
    {
        if (error != null) Post(new { type = "toast", kind = "error", text = $"{what}: {error}" });
        PostState();
    }

    private void PostState() => Post(new
    {
        type = "state",
        engine = new
        {
            running = _engine != null,
            error = _engineError,
            encoder = _engine?.VideoEncoderId,
            modules = _engine?.LoadedModules,
            failed = _engine?.MissingOrFailedModules,
            canvas = _engine == null ? null : $"{_engine.Video.BaseWidth}×{_engine.Video.BaseHeight} @ {_engine.Video.Fps}",
        },
        scenes = _engine?.Scenes ?? [],
        sourceTypes = _sourceTypes,
        transitionMs = _engine?.TransitionMs ?? 300,
        audio = _engine?.AudioChannels.Select(a => new { id = a.Id, name = a.Name, kind = a.Kind.ToString().ToLowerInvariant(), db = Finite(a.VolumeDb), muted = a.Muted }),
        streaming = _engine?.IsStreaming ?? false,
        recording = _engine?.IsRecording ?? false,
        settings = new
        {
            obsPath = _settings.ObsPath,
            server = _settings.StreamServer,
            hasKey = !string.IsNullOrEmpty(_settings.StreamKeyProtected),
            recordFolder = _settings.RecordFolder,
            bitrate = _settings.VideoBitrateKbps,
            fps = _settings.Fps,
        },
        ui = _settings.Ui,
        logFile = _log.Path,
    });

    private AudioChannel? Channel(JsonObject m) => _engine?.AudioChannels.FirstOrDefault(a => a.Id == (string?)m["id"]);

    /// <summary>JSON can't carry −∞; the UI treats anything at or below −100 dB as silence.</summary>
    private static double Finite(float db) => float.IsFinite(db) ? Math.Round(db, 1) : -100;

    private void PostMeters()
    {
        if (_engine == null) return;
        Post(new { type = "meters", levels = _engine.AudioChannels.Select(a => { var (l, r) = a.Peak; return new { id = a.Id, l = Finite(l), r = Finite(r) }; }) });
    }

    private void PostStats()
    {
        if (_engine == null) return;
        Post(new { type = "stats", stats = _stats.Next(_engine.GetStats(), _engine.IsStreaming) });
    }

    private void SaveSettings(JsonObject? s)
    {
        if (s == null) return;
        if (s["obsPath"] is { } p) _settings.ObsPath = string.IsNullOrWhiteSpace((string?)p) ? null : ((string?)p)!.Trim();
        if ((string?)s["server"] is { Length: > 0 } server) _settings.StreamServer = server.Trim();
        if ((string?)s["streamKey"] is { Length: > 0 } key) _settings.StreamKey = key;
        if ((bool?)s["clearKey"] == true) _settings.StreamKey = null;
        if ((string?)s["recordFolder"] is { Length: > 0 } folder) _settings.RecordFolder = folder.Trim();
        if ((int?)s["bitrate"] is { } br) _settings.VideoBitrateKbps = Math.Clamp(br, 500, 51000);
        if ((uint?)s["fps"] is { } fps) _settings.Fps = fps is 24 or 25 or 30 or 48 or 50 or 60 ? fps : 60;
        _settings.Save();
        Post(new { type = "toast", kind = "ok", text = "Saved. OBS folder, bitrate and FPS changes apply after a restart." });
        PostState();
    }

    // ------------------------------------------------------------------ engine

    private void StartEngine()
    {
        var runtime = ObsRuntime.Find(_settings.ObsPath, AppContext.BaseDirectory);
        if (runtime == null)
        {
            _engineError = "OBS Studio wasn't found. OAO uses OBS's engine (libobs), so install OBS Studio 33 or newer, " +
                           "or set its folder in Settings (the folder that contains bin\\64bit\\obs.dll).";
            ObsLog_Write(LogLevel.Error, "[OAO] " + _engineError);
            return;
        }
        try
        {
            ObsLog_Write(LogLevel.Info, $"[OAO] using OBS at {runtime.Root}");
            _engine = ObsEngine.Start(runtime, AppSettings.Dir,
                new VideoSettings(Fps: _settings.Fps),
                new EncoderSettings(VideoBitrateKbps: _settings.VideoBitrateKbps));
            _engine.OutputChanged += s => Dispatcher.BeginInvoke(() => OnOutputChanged(s));
            WireEngineEditing(_engine);
            _engine.InitScenes();
            _engine.CreateGlobalAudio();
            var extra = _engine.LoadCollection(ScenesPath);
            if (extra == null) _engine.BuildStarterScene();
            else RestoreAudio(extra["audio"] as JsonObject);
            _sourceTypes = _engine.SourceTypes();
            if (_previewHost != null) _preview = new ObsPreview(_previewHost.Hwnd, 16, 16, _engine.Video, _engine);
        }
        catch (Exception ex)
        {
            _engineError = ex.Message;
            ObsLog_Write(LogLevel.Error, $"[OAO] engine start failed: {ex}");
            _engine?.Dispose();
            _engine = null;
        }
    }

    // ------------------------------------------------------------------ scenes: helpers, saving

    private IReadOnlyList<SourceType> _sourceTypes = [];
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private static string ScenesPath => Path.Combine(AppSettings.Dir, "scenes.json");

    private static string Str(JsonObject m, string key) => (string?)m[key] ?? "";
    private static float F(JsonObject m, string key) => (float?)(double?)m[key] ?? 0f;

    /// <summary>Something in the scene collection changed: refresh the UI and save soon.</summary>
    private void SceneChanged()
    {
        PostState();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveScenes()
    {
        _saveTimer.Stop();
        if (_engine == null) return;
        try
        {
            var audio = new JsonObject();
            foreach (var a in _engine.AudioChannels)
                audio[a.Id] = new JsonObject { ["db"] = Finite(a.VolumeDb), ["muted"] = a.Muted };
            _engine.SaveCollection(ScenesPath, new JsonObject { ["audio"] = audio });
        }
        catch (Exception ex) { ObsLog_Write(LogLevel.Error, $"[OAO] saving scenes failed: {ex.Message}"); }
    }

    private void RestoreAudio(JsonObject? audio)
    {
        if (audio == null || _engine == null) return;
        foreach (var a in _engine.AudioChannels)
            if (audio[a.Id] is JsonObject o)
            {
                if ((double?)o["db"] is { } db) a.VolumeDb = db <= -100 ? float.NegativeInfinity : (float)db;
                if ((bool?)o["muted"] is { } muted) a.Muted = muted;
            }
    }

    private void PostForm(JsonObject? form, string? scene, long? itemId, bool refresh = false)
    {
        if (form == null) { Post(new { type = "toast", kind = "error", text = "That source no longer exists." }); return; }
        form["scene"] = scene;
        form["itemId"] = itemId;
        form["refresh"] = refresh;
        _web.CoreWebView2?.PostWebMessageAsJson(new JsonObject { ["type"] = "sourceForm", ["form"] = form }.ToJsonString());
    }

    /// <summary>File/folder picker for "path" settings (image file, media file, folder…).</summary>
    private string? PickPath(string mode, string? obsFilter, string? current)
    {
        var dir = string.IsNullOrEmpty(current) ? null : Directory.Exists(current) ? current : Path.GetDirectoryName(current);
        if (mode == "folder")
        {
            var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = dir ?? "" };
            return d.ShowDialog(this) == true ? d.FolderName : null;
        }
        Microsoft.Win32.FileDialog f = mode == "save" ? new Microsoft.Win32.SaveFileDialog() : new Microsoft.Win32.OpenFileDialog();
        f.Filter = PathFilter.ToWin32(obsFilter);
        if (dir != null) f.InitialDirectory = dir;
        return f.ShowDialog(this) == true ? f.FileName : null;
    }

    private void OnOutputChanged(OutputState s)
    {
        if (s.Error != null) Post(new { type = "toast", kind = "error", text = $"{s.Kind}: {s.Error}" });
        else if (s.Kind == OutputKind.Recording && !s.Active && _lastRecording != null)
            Post(new { type = "toast", kind = "ok", text = $"Saved {Path.GetFileName(_lastRecording)}", action = "openRecordFolder" });
        PostState();
    }

    private void PlacePreview(JsonObject m)
    {
        var dpr = (double?)m["dpr"] ?? 1.0;
        int Px(string k) => (int)Math.Round(((double?)m[k] ?? 0) * dpr);
        var visible = (bool?)m["visible"] ?? true;
        int x = Px("x"), y = Px("y"), w = Px("w"), h = Px("h");
        if (_engine != null) _engine.EditUiScale = dpr;
        _previewHost?.Place(x, y, w, h, visible && _engine != null);
        if (visible && w > 0 && h > 0) _preview?.Resize((uint)w, (uint)h);
    }

    // ------------------------------------------------------------------ log

    private void ObsLog_Write(LogLevel level, string text)
    {
        _log.Write(level, text);
        _pendingLog.Enqueue((level, text));
    }

    private void FlushLog()
    {
        if (_pendingLog.IsEmpty) return;
        var batch = new List<(LogLevel Level, string Text)>();
        while (batch.Count < 300 && _pendingLog.TryDequeue(out var line)) batch.Add(line);
        _recentLog.AddRange(batch);
        if (_recentLog.Count > 1000) _recentLog.RemoveRange(0, _recentLog.Count - 1000);
        Post(new { type = "log", lines = batch.Select(l => new { level = l.Level.ToString().ToLowerInvariant(), text = l.Text }) });
    }

    // ------------------------------------------------------------------ closing

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_engine is { IsStreaming: true } &&
            MessageBox.Show(this, "You're live! Close OAO and end the stream?", "OAO", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        SaveScenes();
        _logTimer.Stop();
        _meterTimer.Stop();
        _statsTimer.Stop();
        _preview?.Dispose();
        _engine?.Dispose();
        _previewHost?.Dispose();
        _web.Dispose();
        _log.Dispose();
        base.OnClosed(e);
    }
}
