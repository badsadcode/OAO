using System.Runtime.InteropServices;

namespace OAO.Engine.Interop;

// Raw libobs bindings. Signatures are copied from the OBS 33 headers (libobs/obs.h, obs-data.h, graphics/graphics.h,
// callback/*.h). Keep this file boring: one C function = one line, no logic. Anything clever goes in Engine.cs.
//
// Handles (obs_source_t*, obs_output_t* …) are plain nint. Strings are UTF-8, as libobs expects.
// "obs" resolves to obs.dll inside the OBS install; see ObsRuntime.Activate for how it is found.

internal static partial class Obs
{
    internal const uint OBS_SOURCE_VIDEO = 1 << 0, OBS_SOURCE_AUDIO = 1 << 1, OBS_SOURCE_DEPRECATED = 1 << 8, OBS_SOURCE_CAP_DISABLED = 1 << 10;

    /// <summary>Copies a libobs-owned UTF-8 string (null stays null).</summary>
    internal static string? Str(nint p) => p == 0 ? null : Marshal.PtrToStringUTF8(p);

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

    // ---- M2: scenes, sources, transitions, persistence
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_source_create_private(string id, string name, nint settings);
    [LibraryImport(Lib)] internal static partial nint obs_source_get_ref(nint source);
    [LibraryImport(Lib)] internal static partial nint obs_source_get_uuid(nint source);   // const char*
    [LibraryImport(Lib)] internal static partial nint obs_source_get_name(nint source);   // const char*
    [LibraryImport(Lib)] internal static partial nint obs_source_get_unversioned_id(nint source); // const char*
    [LibraryImport(Lib)] internal static partial nint obs_source_get_id(nint source); // const char*
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial void obs_source_set_name(nint source, string name);
    [LibraryImport(Lib)] internal static partial void obs_source_remove(nint source);
    [LibraryImport(Lib)] internal static partial uint obs_source_get_width(nint source);
    [LibraryImport(Lib)] internal static partial uint obs_source_get_height(nint source);
    [LibraryImport(Lib)] internal static partial uint obs_source_get_output_flags(nint source);
    [LibraryImport(Lib)] internal static partial nint obs_source_get_settings(nint source); // new ref
    [LibraryImport(Lib)] internal static partial nint obs_source_properties(nint source);   // caller destroys
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_get_source_by_uuid(string uuid); // new ref
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_get_source_by_name(string name); // new ref
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial uint obs_get_source_output_flags(string id);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_source_get_display_name(string id);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial ObsIconType obs_source_get_icon_type(string id);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_enum_input_types2(nuint idx, out nint id, out nint unversionedId);

    [LibraryImport(Lib)] internal static partial nint obs_scene_from_source(nint source);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_scene_duplicate(nint scene, string name, ObsSceneDuplicateType type);
    [LibraryImport(Lib)] internal static unsafe partial void obs_scene_enum_items(nint scene, delegate* unmanaged[Cdecl]<nint, nint, nint, byte> callback, nint param);
    [LibraryImport(Lib)] internal static partial nint obs_scene_find_sceneitem_by_id(nint scene, long id);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_remove(nint item);
    [LibraryImport(Lib)] internal static partial nint obs_sceneitem_get_source(nint item);
    [LibraryImport(Lib)] internal static partial long obs_sceneitem_get_id(nint item);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_get_info2(nint item, out ObsTransformInfo info);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_set_info2(nint item, ref ObsTransformInfo info);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_set_order_position(nint item, int position);
    /// <summary>struct matrix4 (4 × vec4). libobs copies it with aligned SSE stores: <paramref name="matrix4"/> MUST be 16-byte aligned.</summary>
    [LibraryImport(Lib)] internal static unsafe partial void obs_sceneitem_get_box_transform(nint item, float* matrix4);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_get_crop(nint item, out ObsCrop crop);
    [LibraryImport(Lib)] internal static partial void obs_sceneitem_set_crop(nint item, ref ObsCrop crop);

    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_transition_start(nint transition, ObsTransitionMode mode, uint durationMs, nint dest);
    [LibraryImport(Lib)] internal static partial void obs_transition_set(nint transition, nint source);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_data_create_from_json(string json);
    [LibraryImport(Lib)] internal static partial nint obs_data_get_json(nint data);               // owned by data
    [LibraryImport(Lib)] internal static partial nint obs_data_get_json_with_defaults(nint data); // owned by data
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial void obs_data_set_array(nint data, string name, nint array);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_data_get_array(nint data, string name);
    [LibraryImport(Lib)] internal static partial void obs_data_array_release(nint array);
    [LibraryImport(Lib)] internal static partial nint obs_save_sources();
    [LibraryImport(Lib)] internal static unsafe partial void obs_load_sources(nint array, delegate* unmanaged[Cdecl]<nint, nint, void> callback, nint param);

    // ---- source properties (obs-properties.h): the generic settings forms
    [LibraryImport(Lib)] internal static partial void obs_properties_destroy(nint props);
    [LibraryImport(Lib)] internal static partial nint obs_properties_first(nint props);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint obs_properties_get(nint props, string name);
    [LibraryImport(Lib)] internal static partial void obs_properties_apply_settings(nint props, nint settings);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_property_next(ref nint p);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_property_modified(nint p, nint settings);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_property_button_clicked(nint p, nint obj);
    [LibraryImport(Lib)] internal static partial nint obs_property_name(nint p);
    [LibraryImport(Lib)] internal static partial nint obs_property_description(nint p);
    [LibraryImport(Lib)] internal static partial nint obs_property_long_description(nint p);
    [LibraryImport(Lib)] internal static partial ObsPropertyType obs_property_get_type(nint p);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_property_enabled(nint p);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_property_visible(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_int_min(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_int_max(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_int_step(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_int_type(nint p);
    [LibraryImport(Lib)] internal static partial nint obs_property_int_suffix(nint p);
    [LibraryImport(Lib)] internal static partial double obs_property_float_min(nint p);
    [LibraryImport(Lib)] internal static partial double obs_property_float_max(nint p);
    [LibraryImport(Lib)] internal static partial double obs_property_float_step(nint p);
    [LibraryImport(Lib)] internal static partial nint obs_property_float_suffix(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_float_type(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_text_type(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_path_type(nint p);
    [LibraryImport(Lib)] internal static partial nint obs_property_path_filter(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_list_type(nint p);
    [LibraryImport(Lib)] internal static partial int obs_property_list_format(nint p);
    [LibraryImport(Lib)] internal static partial nuint obs_property_list_item_count(nint p);
    [LibraryImport(Lib)] internal static partial nint obs_property_list_item_name(nint p, nuint idx);
    [LibraryImport(Lib)] internal static partial nint obs_property_list_item_string(nint p, nuint idx);
    [LibraryImport(Lib)] internal static partial long obs_property_list_item_int(nint p, nuint idx);
    [LibraryImport(Lib)] internal static partial double obs_property_list_item_float(nint p, nuint idx);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool obs_property_list_item_disabled(nint p, nuint idx);
    [LibraryImport(Lib)] internal static partial nint obs_property_group_content(nint p);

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
    [LibraryImport(Lib)] internal static partial nint obs_get_base_effect(ObsBaseEffect effect);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint gs_effect_get_param_by_name(nint effect, string name);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] [return: MarshalAs(UnmanagedType.U1)] internal static partial bool gs_effect_loop(nint effect, string technique);
    [LibraryImport(Lib)] internal static unsafe partial void gs_effect_set_vec4(nint param, Vec4* value);
    [LibraryImport(Lib)] internal static partial void gs_render_start([MarshalAs(UnmanagedType.U1)] bool newBuffer);
    [LibraryImport(Lib)] internal static partial void gs_render_stop(GsDrawMode mode);
    [LibraryImport(Lib)] internal static partial void gs_vertex2f(float x, float y);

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

[StructLayout(LayoutKind.Sequential)]
internal struct Vec4(float x, float y, float z, float w)
{
    public float X = x, Y = y, Z = z, W = w;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ObsCrop
{
    public int Left, Top, Right, Bottom;
}

internal enum GsDrawMode { Points, Lines, LineStrip, Tris, TriStrip }
internal enum ObsBaseEffect { Default, DefaultRect, Opaque, Solid }

internal enum VideoFormat { None = 0, I420 = 1, NV12 = 2 }
internal enum VideoColorspace { Default = 0, Cs601 = 1, Cs709 = 2, Srgb = 3 }
internal enum VideoRange { Default = 0, Partial = 1, Full = 2 }
internal enum ObsScaleType { Disable = 0, Point = 1, Bicubic = 2, Bilinear = 3, Lanczos = 4, Area = 5 }
internal enum SpeakerLayout { Unknown = 0, Mono = 1, Stereo = 2 }
internal enum GsColorFormat { Unknown = 0, BGRA = 5 }
internal enum GsZStencilFormat { None = 0 }
[StructLayout(LayoutKind.Sequential)]
internal struct ObsTransformInfo
{
    public Vec2 Pos;
    public float Rot;
    public Vec2 Scale;
    public uint Alignment;
    public ObsBoundsType BoundsType;
    public uint BoundsAlignment;
    public Vec2 Bounds;
    public byte CropToBounds; // bool
}

internal enum ObsPropertyType { Invalid, Bool, Int, Float, Text, Path, List, Color, Button, Font, EditableList, FrameRate, Group, ColorAlpha }
internal enum ObsTransitionMode { Auto = 0, Manual = 1 }
internal enum ObsSceneDuplicateType { Refs = 0, Copy = 1 }
internal enum ObsIconType { Unknown, Image, Color, Slideshow, AudioInput, AudioOutput, DesktopCapture, WindowCapture, GameCapture, Camera, Text, Media, Browser, Custom, ProcessAudioOutput }
internal enum ObsFaderType { Cubic = 0, Iec = 1, Log = 2 }
internal enum ObsBoundsType { None = 0, Stretch = 1, ScaleInner = 2, ScaleOuter = 3, ScaleToWidth = 4, ScaleToHeight = 5, MaxOnly = 6 }
