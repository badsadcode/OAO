using System.Runtime.InteropServices;

namespace OAO.Engine.Interop;

// Raw libobs bindings. Signatures are copied from the OBS 33 headers (libobs/obs.h, obs-data.h, graphics/graphics.h,
// callback/*.h). Keep this file boring: one C function = one line, no logic. Anything clever goes in Engine.cs.
//
// Handles (obs_source_t*, obs_output_t* …) are plain nint. Strings are UTF-8, as libobs expects.
// "obs" resolves to obs.dll inside the OBS install; see ObsRuntime.Activate for how it is found.

internal static partial class Obs
{
    private const string Lib = "obs";

    // ---- core lifecycle (obs.h)
    [LibraryImport(Lib, EntryPoint = "obs_startup", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool obs_startup(string locale, string? moduleConfigPath, nint profilerNameStore);

    [LibraryImport(Lib)] internal static partial void obs_shutdown();
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_initialized();
    [LibraryImport(Lib)] internal static partial uint obs_get_version();
    [LibraryImport(Lib)] internal static partial int obs_reset_video(ref ObsVideoInfo ovi);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_reset_audio(ref ObsAudioInfo oai);
    [LibraryImport(Lib)] internal static partial nint obs_get_video();
    [LibraryImport(Lib)] internal static partial nint obs_get_audio();
    [LibraryImport(Lib)] internal static partial void obs_set_output_source(uint channel, nint source);

    // ---- modules (obs.h). We load an explicit list ourselves instead of obs_load_core_modules(), which also loads
    // OBS's own Qt UI modules (frontend-tools, decklink-output-ui…) that make no sense outside OBS.
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int obs_open_module(out nint module, string path, string dataPath);

    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_init_module(nint module);
    [LibraryImport(Lib)] internal static partial void obs_post_load_modules();
    [LibraryImport(Lib)] internal static partial void obs_log_loaded_modules();

    // ---- obs_data (settings bags)
    [LibraryImport(Lib)] internal static partial nint obs_data_create();
    [LibraryImport(Lib)] internal static partial void obs_data_release(nint data);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial void obs_data_set_string(nint data, string name, string val);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial void obs_data_set_int(nint data, string name, long val);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial void obs_data_set_double(nint data, string name, double val);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial void obs_data_set_bool(nint data, string name, [MarshalAs(UnmanagedType.U1)] bool val);

    // ---- sources & scenes
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_source_create(string id, string name, nint settings, nint hotkeyData);
    [LibraryImport(Lib)] internal static partial void obs_source_release(nint source);
    [LibraryImport(Lib)] internal static partial void obs_source_update(nint source, nint settings);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_scene_create(string name);
    [LibraryImport(Lib)] internal static partial void obs_scene_release(nint scene);
    [LibraryImport(Lib)] internal static partial nint obs_scene_get_source(nint scene);
    [LibraryImport(Lib)] internal static partial nint obs_scene_add(nint scene, nint source);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_set_bounds_type(nint item, ObsBoundsType type);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_set_bounds(nint item, ref Vec2 bounds);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_set_pos(nint item, ref Vec2 pos);

    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_sceneitem_set_visible(nint item, [MarshalAs(UnmanagedType.U1)] bool visible);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_sceneitem_visible(nint item);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_sceneitem_set_locked(nint item, [MarshalAs(UnmanagedType.U1)] bool locked);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_sceneitem_locked(nint item);

    // ---- audio: volume, mute, meters (obs-audio-controls.h). Volmeter values arrive in dB.
    [LibraryImport(Lib)] internal static partial void obs_source_set_volume(nint source, float mul);
    [LibraryImport(Lib)] internal static partial float obs_source_get_volume(nint source);
    [LibraryImport(Lib)] internal static partial void obs_source_set_muted(nint source, [MarshalAs(UnmanagedType.U1)] bool muted);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_source_muted(nint source);
    [LibraryImport(Lib)] internal static partial nint obs_volmeter_create(ObsFaderType type);
    [LibraryImport(Lib)] internal static partial void obs_volmeter_destroy(nint volmeter);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_volmeter_attach_source(nint volmeter, nint source);
    [LibraryImport(Lib)] internal static unsafe partial void obs_volmeter_add_callback(nint volmeter, delegate* unmanaged[Cdecl]<nint, float*, float*, float*, void> callback, nint param);
    [LibraryImport(Lib)] internal static unsafe partial void obs_volmeter_remove_callback(nint volmeter, delegate* unmanaged[Cdecl]<nint, float*, float*, float*, void> callback, nint param);

    // ---- stats
    [LibraryImport(Lib)] internal static partial double obs_get_active_fps();
    [LibraryImport(Lib)] internal static partial ulong obs_get_average_frame_time_ns();
    [LibraryImport(Lib)] internal static partial uint obs_get_total_frames();
    [LibraryImport(Lib)] internal static partial uint obs_get_lagged_frames();
    [LibraryImport(Lib)] internal static partial ulong obs_output_get_total_bytes(nint output);
    [LibraryImport(Lib)] internal static partial int obs_output_get_frames_dropped(nint output);
    [LibraryImport(Lib)] internal static partial int obs_output_get_total_frames(nint output);
    [LibraryImport(Lib)] internal static partial float obs_output_get_congestion(nint output);

    // ---- encoders, services, outputs
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_video_encoder_create(string id, string name, nint settings, nint hotkeyData);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_audio_encoder_create(string id, string name, nint settings, nuint mixerIdx, nint hotkeyData);
    [LibraryImport(Lib)] internal static partial void obs_encoder_release(nint encoder);
    [LibraryImport(Lib)] internal static partial void obs_encoder_set_video(nint encoder, nint video);
    [LibraryImport(Lib)] internal static partial void obs_encoder_set_audio(nint encoder, nint audio);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_service_create(string id, string name, nint settings, nint hotkeyData);
    [LibraryImport(Lib)] internal static partial void obs_service_release(nint service);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_output_create(string id, string name, nint settings, nint hotkeyData);
    [LibraryImport(Lib)] internal static partial void obs_output_release(nint output);
    [LibraryImport(Lib)] internal static partial void obs_output_update(nint output, nint settings);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_output_start(nint output);
    [LibraryImport(Lib)] internal static partial void obs_output_stop(nint output);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_output_active(nint output);
    [LibraryImport(Lib)] internal static partial void obs_output_set_video_encoder(nint output, nint encoder);
    [LibraryImport(Lib)] internal static partial void obs_output_set_audio_encoder(nint output, nint encoder, nuint idx);
    [LibraryImport(Lib)] internal static partial void obs_output_set_service(nint output, nint service);
    [LibraryImport(Lib)] internal static partial nint obs_output_get_last_error(nint output); // const char*, UTF-8, may be null
    [LibraryImport(Lib)] internal static partial nint obs_output_get_signal_handler(nint output);

    // ---- signals (callback/signal.h, calldata.h)
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial void signal_handler_connect(nint handler, string signal, delegate* unmanaged[Cdecl]<nint, nint, void> callback, nint data);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial void signal_handler_disconnect(nint handler, string signal, delegate* unmanaged[Cdecl]<nint, nint, void> callback, nint data);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static unsafe partial bool calldata_get_data(nint calldata, string name, void* output, nuint size);

    // ---- display (preview) and graphics (graphics.h)
    [LibraryImport(Lib)] internal static partial nint obs_display_create(ref GsInitData data, uint backgroundColor);
    [LibraryImport(Lib)] internal static partial void obs_display_destroy(nint display);
    [LibraryImport(Lib)] internal static partial void obs_display_resize(nint display, uint cx, uint cy);
    [LibraryImport(Lib)] internal static unsafe partial void obs_display_add_draw_callback(nint display, delegate* unmanaged[Cdecl]<nint, uint, uint, void> draw, nint param);
    [LibraryImport(Lib)] internal static unsafe partial void obs_display_remove_draw_callback(nint display, delegate* unmanaged[Cdecl]<nint, uint, uint, void> draw, nint param);
    [LibraryImport(Lib)] internal static partial void obs_render_main_texture();
    [LibraryImport(Lib)] internal static partial void gs_viewport_push();
    [LibraryImport(Lib)] internal static partial void gs_viewport_pop();
    [LibraryImport(Lib)] internal static partial void gs_projection_push();
    [LibraryImport(Lib)] internal static partial void gs_projection_pop();
    [LibraryImport(Lib)] internal static partial void gs_ortho(float left, float right, float top, float bottom, float znear, float zfar);
    [LibraryImport(Lib)] internal static partial void gs_set_viewport(int x, int y, int width, int height);

    // ---- logging (util/base.h). The handler gets a printf format + va_list; see ObsLog.
    [LibraryImport(Lib)] internal static unsafe partial void base_set_log_handler(delegate* unmanaged[Cdecl]<int, byte*, nint, nint, void> handler, nint param);

    internal const int MODULE_SUCCESS = 0;
    internal const int OBS_VIDEO_SUCCESS = 0;
}

// ---- structs. Layouts mirror the C structs exactly (x64). Bools are bytes to keep everything blittable.

[StructLayout(LayoutKind.Sequential)]
internal struct ObsVideoInfo
{
    public nint GraphicsModule;   // const char*
    public uint FpsNum, FpsDen;
    public uint BaseWidth, BaseHeight;
    public uint OutputWidth, OutputHeight;
    public VideoFormat OutputFormat;
    public uint Adapter;
    public byte GpuConversion;    // bool
    public VideoColorspace Colorspace;
    public VideoRange Range;
    public ObsScaleType ScaleType;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ObsAudioInfo
{
    public uint SamplesPerSec;
    public SpeakerLayout Speakers;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GsInitData
{
    public nint Hwnd;             // struct gs_window { void *hwnd; } on Windows
    public uint Cx, Cy;
    public uint NumBackbuffers;
    public GsColorFormat Format;
    public GsZStencilFormat ZsFormat;
    public uint Adapter;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Vec2(float x, float y)
{
    public float X = x, Y = y;
}

internal enum VideoFormat { None = 0, I420 = 1, NV12 = 2 }
internal enum VideoColorspace { Default = 0, Cs601 = 1, Cs709 = 2, Srgb = 3 }
internal enum VideoRange { Default = 0, Partial = 1, Full = 2 }
internal enum ObsScaleType { Disable = 0, Point = 1, Bicubic = 2, Bilinear = 3, Lanczos = 4, Area = 5 }
internal enum SpeakerLayout { Unknown = 0, Mono = 1, Stereo = 2 }
internal enum GsColorFormat { Unknown = 0, BGRA = 5 }
internal enum GsZStencilFormat { None = 0 }
internal enum ObsFaderType { Cubic = 0, Iec = 1, Log = 2 }
internal enum ObsBoundsType { None = 0, Stretch = 1, ScaleInner = 2 }
