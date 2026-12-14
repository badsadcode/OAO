using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OAO.Engine.Interop;

namespace OAO.Engine;

public sealed record VideoSettings(uint BaseWidth = 1920, uint BaseHeight = 1080, uint OutputWidth = 1920, uint OutputHeight = 1080, uint Fps = 60);

public sealed record EncoderSettings(int VideoBitrateKbps = 6000, int AudioBitrateKbps = 160, int KeyframeSeconds = 2, bool PreferHardware = true);

/// <summary>An RTMP(S) destination. YouTube's default ingest is the default here.</summary>
public sealed record StreamTarget(string Key, string Server = StreamTarget.YouTubeRtmps)
{
    public const string YouTubeRtmps = "rtmps://a.rtmps.youtube.com:443/live2";
}

public enum OutputKind { Stream, Recording }

public sealed record SceneItemInfo(int Id, string Name, string Kind, bool Visible, bool Locked);
public sealed record SceneInfo(string Name, bool Active, IReadOnlyList<SceneItemInfo> Items);

/// <summary>A snapshot of engine health. Stream fields are 0 when not streaming.</summary>
public sealed record EngineStats(double Fps, double FrameTimeMs, uint RenderLagged, uint RenderTotal,
    int StreamDropped, int StreamTotal, ulong StreamBytes, float Congestion);

/// <summary>What happened to an output. <see cref="Error"/> is null on a normal stop.</summary>
public sealed record OutputState(OutputKind Kind, bool Active, string? Error = null);

/// <summary>
/// OAO's engine: a thin, friendly wrapper around libobs. One instance per process (libobs is a global singleton).
///
/// Threading: call everything from one thread (the UI thread is fine). <see cref="OutputChanged"/> is raised on
/// libobs's threads; marshal to the UI yourself.
/// </summary>
public sealed unsafe class ObsEngine : IDisposable
{
    private static ObsEngine? _instance;

    public VideoSettings Video { get; }
    public EncoderSettings Encoding { get; }
    public IReadOnlyList<string> LoadedModules => _loaded;
    public IReadOnlyList<string> MissingOrFailedModules => _failed;
    public string? VideoEncoderId { get; private set; }

    public event Action<OutputState>? OutputChanged;

    private readonly List<string> _loaded = [], _failed = [];
    private readonly List<nint> _sources = [];
    private nint _scene, _videoEncoder, _audioEncoder, _service;
    private readonly OutputSlot _stream, _record;
    private bool _disposed;

    private ObsEngine(VideoSettings video, EncoderSettings encoding)
    {
        Video = video;
        Encoding = encoding;
        _stream = new OutputSlot(OutputKind.Stream);
        _record = new OutputSlot(OutputKind.Recording);
    }

    /// <summary>Starts libobs: video + audio pipelines and the plugins OAO uses. Throws with a readable message on failure.</summary>
    public static ObsEngine Start(ObsRuntime runtime, string configDir, VideoSettings? video = null, EncoderSettings? encoding = null)
    {
        if (_instance != null) throw new InvalidOperationException("The engine is already running.");
        runtime.Activate();
        ObsLog.Install();

        Directory.CreateDirectory(configDir);
        if (!Obs.obs_startup("en-US", Path.Combine(configDir, "plugin_config"), 0))
            throw new InvalidOperationException("libobs failed to start (obs_startup).");

        var engine = new ObsEngine(video ?? new VideoSettings(), encoding ?? new EncoderSettings());
        _instance = engine;
        try
        {
            engine.ResetVideo();
            engine.ResetAudio();
            engine.LoadModules(runtime);
        }
        catch
        {
            engine.Dispose();
            throw;
        }
        return engine;
    }

    private void ResetVideo()
    {
        var module = Marshal.StringToCoTaskMemUTF8("libobs-d3d11.dll");
        try
        {
            var ovi = new ObsVideoInfo
            {
                GraphicsModule = module,
                FpsNum = Video.Fps, FpsDen = 1,
                BaseWidth = Video.BaseWidth, BaseHeight = Video.BaseHeight,
                OutputWidth = Video.OutputWidth, OutputHeight = Video.OutputHeight,
                OutputFormat = VideoFormat.NV12,
                Adapter = 0,
                GpuConversion = 1,
                Colorspace = VideoColorspace.Cs709,
                Range = VideoRange.Partial,
                ScaleType = ObsScaleType.Bicubic,
            };
            var rc = Obs.obs_reset_video(ref ovi);
            if (rc != Obs.OBS_VIDEO_SUCCESS)
                throw new InvalidOperationException(rc switch
                {
                    -5 => "Direct3D 11 module not found (libobs-d3d11.dll).",
                    -2 => "Your graphics card/driver doesn't support what libobs needs (Direct3D 11).",
                    -3 => "Invalid video settings.",
                    _ => $"Video init failed (code {rc}).",
                });
        }
        finally { Marshal.FreeCoTaskMem(module); }
    }

    private void ResetAudio()
    {
        var oai = new ObsAudioInfo { SamplesPerSec = 48000, Speakers = SpeakerLayout.Stereo };
        if (!Obs.obs_reset_audio(ref oai)) throw new InvalidOperationException("Audio init failed.");
    }

    private void LoadModules(ObsRuntime runtime)
    {
        foreach (var name in ObsRuntime.WantedModules)
        {
            var loc = runtime.Locate(name);
            if (loc == null) { _failed.Add(name + " (not installed)"); continue; }
            var rc = Obs.obs_open_module(out var module, loc.BinaryPath, loc.DataPath);
            if (rc != Obs.MODULE_SUCCESS) { _failed.Add($"{name} (open failed, code {rc})"); continue; }
            if (!Obs.obs_init_module(module)) { _failed.Add(name + " (init failed)"); continue; }
            _loaded.Add(name);
        }
        Obs.obs_log_loaded_modules();
        Obs.obs_post_load_modules();
        ObsLog.Write(LogLevel.Info, $"[OAO] modules loaded: {string.Join(", ", _loaded)}");
        if (_failed.Count > 0) ObsLog.Write(LogLevel.Warning, $"[OAO] modules missing/failed: {string.Join(", ", _failed)}");
    }

    // ------------------------------------------------------------------ scenes (M0: one hard-coded starter scene)

    /// <summary>Main display, desktop audio and default mic. Real scene building arrives in M2.</summary>
    public void BuildStarterScene()
    {
        if (_scene != 0) return;
        _scene = Obs.obs_scene_create("Main");

        var display = CreateSource("monitor_capture", "Display", s => Obs.obs_data_set_bool(s, "capture_cursor", true));
        if (display != 0)
        {
            var item = Obs.obs_scene_add(_scene, display);
            var bounds = new Vec2(Video.BaseWidth, Video.BaseHeight);
            var origin = new Vec2(0, 0);
            Obs.obs_sceneitem_set_pos(item, ref origin);
            Obs.obs_sceneitem_set_bounds_type(item, ObsBoundsType.ScaleInner);
            Obs.obs_sceneitem_set_bounds(item, ref bounds);
            _items.Add(new Item(_items.Count + 1, "Display", "display", item));
        }

        Obs.obs_set_output_source(0, Obs.obs_scene_get_source(_scene));
        // Channels 1 and 3 are where OBS itself puts desktop audio and the mic; we follow its convention.
        var desktop = CreateSource("wasapi_output_capture", "Desktop Audio", s => Obs.obs_data_set_string(s, "device_id", "default"));
        if (desktop != 0)
        {
            Obs.obs_set_output_source(1, desktop);
            _audio.Add(new AudioChannel("desktop", "Desktop Audio", AudioKind.Desktop, desktop));
        }
        var mic = CreateSource("wasapi_input_capture", "Mic", s => Obs.obs_data_set_string(s, "device_id", "default"));
        if (mic != 0)
        {
            Obs.obs_set_output_source(3, mic);
            _audio.Add(new AudioChannel("mic", "Mic / Aux", AudioKind.Mic, mic));
        }
    }

    // ------------------------------------------------------------------ scene info (read by the UI)

    private sealed record Item(int Id, string Name, string Kind, nint Handle);
    private readonly List<Item> _items = [];
    private readonly List<AudioChannel> _audio = [];

    public IReadOnlyList<AudioChannel> AudioChannels => _audio;

    /// <summary>The scenes and their items, as the UI shows them. M0 has exactly one scene.</summary>
    public IReadOnlyList<SceneInfo> Scenes => _scene == 0 ? [] :
    [
        new SceneInfo("Main", true, _items.Select(i => new SceneItemInfo(i.Id, i.Name, i.Kind,
            Obs.obs_sceneitem_visible(i.Handle), Obs.obs_sceneitem_locked(i.Handle))).Reverse().ToList()),
    ];

    public bool SetItemVisible(int id, bool visible) => _items.Find(i => i.Id == id) is { } i && Obs.obs_sceneitem_set_visible(i.Handle, visible);
    public bool SetItemLocked(int id, bool locked) => _items.Find(i => i.Id == id) is { } i && Obs.obs_sceneitem_set_locked(i.Handle, locked);

    // ------------------------------------------------------------------ stats

    public EngineStats GetStats() => new(
        Obs.obs_get_active_fps(),
        Obs.obs_get_average_frame_time_ns() / 1_000_000.0,
        Obs.obs_get_lagged_frames(),
        Obs.obs_get_total_frames(),
        _stream.Handle == 0 ? 0 : Obs.obs_output_get_frames_dropped(_stream.Handle),
        _stream.Handle == 0 ? 0 : Obs.obs_output_get_total_frames(_stream.Handle),
        _stream.Handle == 0 ? 0 : Obs.obs_output_get_total_bytes(_stream.Handle),
        _stream.Handle == 0 || !IsStreaming ? 0 : Obs.obs_output_get_congestion(_stream.Handle));

    private nint CreateSource(string id, string name, Action<nint>? configure = null)
    {
        var settings = Obs.obs_data_create();
        try
        {
            configure?.Invoke(settings);
            var src = Obs.obs_source_create(id, name, settings, 0);
            if (src == 0) ObsLog.Write(LogLevel.Warning, $"[OAO] couldn't create source '{name}' ({id}). Is its plugin loaded?");
            else _sources.Add(src);
            return src;
        }
        finally { Obs.obs_data_release(settings); }
    }

    // ------------------------------------------------------------------ encoders

    private void EnsureEncoders()
    {
        if (_videoEncoder != 0) return;
        var settings = Obs.obs_data_create();
        try
        {
            Obs.obs_data_set_string(settings, "rate_control", "CBR");
            Obs.obs_data_set_int(settings, "bitrate", Encoding.VideoBitrateKbps);
            Obs.obs_data_set_int(settings, "keyint_sec", Encoding.KeyframeSeconds);

            if (Encoding.PreferHardware)
            {
                Obs.obs_data_set_string(settings, "preset", "p5");
                _videoEncoder = Obs.obs_video_encoder_create("obs_nvenc_h264_tex", "OAO video (NVENC)", settings, 0);
                if (_videoEncoder != 0) VideoEncoderId = "obs_nvenc_h264_tex";
            }
            if (_videoEncoder == 0)
            {
                Obs.obs_data_set_string(settings, "preset", "veryfast");
                _videoEncoder = Obs.obs_video_encoder_create("obs_x264", "OAO video (x264)", settings, 0);
                if (_videoEncoder != 0) VideoEncoderId = "obs_x264";
            }
            if (_videoEncoder == 0) throw new InvalidOperationException("No H.264 encoder available (neither NVENC nor x264 loaded).");
            Obs.obs_encoder_set_video(_videoEncoder, Obs.obs_get_video());
        }
        finally { Obs.obs_data_release(settings); }

        var audio = Obs.obs_data_create();
        try
        {
            Obs.obs_data_set_int(audio, "bitrate", Encoding.AudioBitrateKbps);
            _audioEncoder = Obs.obs_audio_encoder_create("ffmpeg_aac", "OAO audio (AAC)", audio, 0, 0);
            if (_audioEncoder == 0) throw new InvalidOperationException("AAC encoder unavailable (obs-ffmpeg not loaded).");
            Obs.obs_encoder_set_audio(_audioEncoder, Obs.obs_get_audio());
        }
        finally { Obs.obs_data_release(audio); }
        ObsLog.Write(LogLevel.Info, $"[OAO] video encoder: {VideoEncoderId}");
    }

    // ------------------------------------------------------------------ recording

    public bool IsRecording => _record.Handle != 0 && Obs.obs_output_active(_record.Handle);
    public bool IsStreaming => _stream.Handle != 0 && Obs.obs_output_active(_stream.Handle);

    /// <summary>Records to a file (.mkv is safest: a crash doesn't ruin it). Returns an error message, or null.</summary>
    public string? StartRecording(string path)
    {
        try
        {
            EnsureEncoders();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var settings = Obs.obs_data_create();
            try
            {
                Obs.obs_data_set_string(settings, "path", path);
                if (_record.Handle == 0)
                {
                    _record.Handle = Obs.obs_output_create("ffmpeg_muxer", "OAO recording", settings, 0);
                    if (_record.Handle == 0) return "Couldn't create the recording output (obs-ffmpeg missing?).";
                    Connect(_record);
                }
                else Obs.obs_output_update(_record.Handle, settings);
            }
            finally { Obs.obs_data_release(settings); }

            Obs.obs_output_set_video_encoder(_record.Handle, _videoEncoder);
            Obs.obs_output_set_audio_encoder(_record.Handle, _audioEncoder, 0);
            return Obs.obs_output_start(_record.Handle) ? null : LastError(_record.Handle, "Recording failed to start.");
        }
        catch (Exception ex) { return ex.Message; }
    }

    public void StopRecording() { if (_record.Handle != 0) Obs.obs_output_stop(_record.Handle); }

    // ------------------------------------------------------------------ streaming

    /// <summary>Goes live. Returns an error message, or null when the output started (connecting happens async).</summary>
    public string? StartStreaming(StreamTarget target)
    {
        if (string.IsNullOrWhiteSpace(target.Key)) return "No stream key set.";
        try
        {
            EnsureEncoders();
            var settings = Obs.obs_data_create();
            try
            {
                Obs.obs_data_set_string(settings, "server", target.Server);
                Obs.obs_data_set_string(settings, "key", target.Key.Trim());
                if (_service != 0) Obs.obs_service_release(_service);
                _service = Obs.obs_service_create("rtmp_custom", "OAO service", settings, 0);
                if (_service == 0) return "Couldn't create the RTMP service (rtmp-services missing?).";
            }
            finally { Obs.obs_data_release(settings); }

            if (_stream.Handle == 0)
            {
                _stream.Handle = Obs.obs_output_create("rtmp_output", "OAO stream", 0, 0);
                if (_stream.Handle == 0) return "Couldn't create the RTMP output (obs-outputs missing?).";
                Connect(_stream);
            }
            Obs.obs_output_set_service(_stream.Handle, _service);
            Obs.obs_output_set_video_encoder(_stream.Handle, _videoEncoder);
            Obs.obs_output_set_audio_encoder(_stream.Handle, _audioEncoder, 0);
            return Obs.obs_output_start(_stream.Handle) ? null : LastError(_stream.Handle, "Stream failed to start.");
        }
        catch (Exception ex) { return ex.Message; }
    }

    public void StopStreaming() { if (_stream.Handle != 0) Obs.obs_output_stop(_stream.Handle); }

    // ------------------------------------------------------------------ output signals

    private sealed class OutputSlot(OutputKind kind)
    {
        public OutputKind Kind { get; } = kind;
        public nint Handle;
        public GCHandle Self;
    }

    private void Connect(OutputSlot slot)
    {
        slot.Self = GCHandle.Alloc(slot);
        var sh = Obs.obs_output_get_signal_handler(slot.Handle);
        Obs.signal_handler_connect(sh, "start", &OnOutputStart, GCHandle.ToIntPtr(slot.Self));
        Obs.signal_handler_connect(sh, "stop", &OnOutputStop, GCHandle.ToIntPtr(slot.Self));
    }

    private void Disconnect(OutputSlot slot)
    {
        if (slot.Handle == 0) return;
        var sh = Obs.obs_output_get_signal_handler(slot.Handle);
        Obs.signal_handler_disconnect(sh, "start", &OnOutputStart, GCHandle.ToIntPtr(slot.Self));
        Obs.signal_handler_disconnect(sh, "stop", &OnOutputStop, GCHandle.ToIntPtr(slot.Self));
        slot.Self.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnOutputStart(nint data, nint calldata)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is OutputSlot slot) _instance?.OutputChanged?.Invoke(new OutputState(slot.Kind, true));
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnOutputStop(nint data, nint calldata)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is not OutputSlot slot) return;
            long code = 0;
            Obs.calldata_get_data(calldata, "code", &code, sizeof(long));
            string? error = code == 0 ? null : DescribeStopCode((int)code, slot.Handle);
            _instance?.OutputChanged?.Invoke(new OutputState(slot.Kind, false, error));
        }
        catch { }
    }

    /// <summary>Turns an OBS_OUTPUT_* code into something a human streamer can act on.</summary>
    public static string DescribeStopCode(int code, string? detail = null) => code switch
    {
        0 => "Stopped.",
        -1 => "Invalid path or stream URL.",
        -2 => "Couldn't connect to the server. Check your internet and stream key.",
        -3 => "The server rejected the stream (invalid stream key?).",
        -4 => "Output error.",
        -5 => "Disconnected from the server.",
        -6 => "Unsupported settings for this output.",
        -7 => "The disk is full.",
        -8 => "The encoder failed.",
        _ => $"Stopped with code {code}.",
    } + (string.IsNullOrWhiteSpace(detail) ? "" : $" ({detail})");

    private static string DescribeStopCode(int code, nint output) =>
        DescribeStopCode(code, output == 0 ? null : Marshal.PtrToStringUTF8(Obs.obs_output_get_last_error(output)));

    private static string LastError(nint output, string fallback) =>
        Marshal.PtrToStringUTF8(Obs.obs_output_get_last_error(output)) is { Length: > 0 } e ? e : fallback;

    // ------------------------------------------------------------------ shutdown

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var slot in new[] { _stream, _record })
        {
            if (slot.Handle == 0) continue;
            if (Obs.obs_output_active(slot.Handle)) Obs.obs_output_stop(slot.Handle);
            Disconnect(slot);
            Obs.obs_output_release(slot.Handle);
            slot.Handle = 0;
        }
        if (_service != 0) Obs.obs_service_release(_service);
        if (_videoEncoder != 0) Obs.obs_encoder_release(_videoEncoder);
        if (_audioEncoder != 0) Obs.obs_encoder_release(_audioEncoder);
        for (uint ch = 0; ch < 6; ch++) Obs.obs_set_output_source(ch, 0);
        foreach (var a in _audio) a.Dispose();
        foreach (var s in _sources) Obs.obs_source_release(s);
        if (_scene != 0) Obs.obs_scene_release(_scene);
        Obs.obs_shutdown();
        _instance = null;
    }
}
