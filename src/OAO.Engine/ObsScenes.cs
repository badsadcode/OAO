using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using OAO.Engine.Interop;

namespace OAO.Engine;

/// <summary>Where an item sits on the canvas, in canvas pixels. <see cref="Bounds"/>: none, fit, stretch, cover, other.</summary>
public sealed record ItemTransform(float X, float Y, float Width, float Height, float Rotation, string Bounds, uint SourceWidth, uint SourceHeight);

public sealed record SceneItemInfo(long Id, string Name, string SourceUuid, string Kind, bool Visible, bool Locked, ItemTransform Transform);

public sealed record SceneInfo(string Uuid, string Name, bool Active, IReadOnlyList<SceneItemInfo> Items);

/// <summary>A source type the user can add, e.g. ("browser_source", "Browser", "browser").</summary>
public sealed record SourceType(string Id, string Name, string Kind);

/// <summary>
/// Scenes, their items, source settings forms, transitions and saving: everything the scene builder needs.
///
/// Identity: scenes and sources are addressed by their libobs UUID (stable across renames and restarts),
/// scene items by their per-scene integer id. The UI never sees a raw pointer.
/// Ownership: OAO holds one reference per scene (in <see cref="_scenes"/>). Sources are owned by the scene items
/// that use them; when the last item goes, libobs destroys the source.
/// </summary>
public sealed unsafe partial class ObsEngine
{
    private readonly List<nint> _scenes = []; // scene *sources*, in the order the UI shows them
    private nint _current, _transition;

    public uint TransitionMs { get; set; } = 300;

    // ------------------------------------------------------------------ setup

    /// <summary>Creates the program transition (fade, else cut). Call once after the plugins are loaded.</summary>
    public void InitScenes()
    {
        if (_transition != 0) return;
        _transition = Obs.obs_source_create_private("fade_transition", "OAO fade", 0);
        if (_transition == 0) _transition = Obs.obs_source_create_private("cut_transition", "OAO cut", 0);
        if (_transition != 0) Obs.obs_set_output_source(0, _transition);
        else ObsLog.Write(LogLevel.Warning, "[OAO] no transition available (obs-transitions missing?); scene switches will cut.");
    }

    /// <summary>The first-run scene: "Main" with the main display, fitted to the canvas.</summary>
    public void BuildStarterScene()
    {
        if (_scenes.Count > 0) return;
        var scene = CreateScene("Main");
        AddSource(scene, "monitor_capture", "Display");
    }

    // ------------------------------------------------------------------ scenes

    public IReadOnlyList<SceneInfo> Scenes => _scenes.Select(s => new SceneInfo(Uuid(s), Name(s), s == _current, Items(s))).ToList();

    public string? CurrentSceneUuid => _current == 0 ? null : Uuid(_current);

    public string CreateScene(string name)
    {
        var scene = Obs.obs_scene_create(UniqueName(name));
        var src = Obs.obs_scene_get_source(scene); // the scene's own ref is what we keep
        _scenes.Add(src);
        if (_current == 0) SetProgram(src, animate: false);
        return Uuid(src);
    }

    public string? DuplicateScene(string uuid)
    {
        var src = SceneByUuid(uuid);
        if (src == 0) return null;
        var copy = Obs.obs_scene_duplicate(Obs.obs_scene_from_source(src), UniqueName(Name(src)), ObsSceneDuplicateType.Refs);
        if (copy == 0) return null;
        var copySrc = Obs.obs_scene_get_source(copy);
        _scenes.Insert(_scenes.IndexOf(src) + 1, copySrc);
        return Uuid(copySrc);
    }

    /// <summary>Removes a scene. The last scene can't be removed (there must always be something on air).</summary>
    public string? RemoveScene(string uuid)
    {
        var src = SceneByUuid(uuid);
        if (src == 0) return "Scene not found.";
        if (_scenes.Count == 1) return "That's the only scene; OAO needs at least one.";
        var index = _scenes.IndexOf(src);
        _scenes.RemoveAt(index);
        if (src == _current) SetProgram(_scenes[Math.Min(index, _scenes.Count - 1)], animate: false);
        Obs.obs_source_remove(src);
        Obs.obs_source_release(src);
        return null;
    }

    public void MoveScene(string uuid, int newIndex)
    {
        var src = SceneByUuid(uuid);
        if (src == 0) return;
        _scenes.Remove(src);
        _scenes.Insert(Math.Clamp(newIndex, 0, _scenes.Count), src);
    }

    public bool SwitchScene(string uuid, bool animate = true)
    {
        var src = SceneByUuid(uuid);
        if (src == 0 || src == _current) return false;
        SetProgram(src, animate);
        return true;
    }

    private void SetProgram(nint sceneSource, bool animate)
    {
        if (_current != sceneSource) { _current = sceneSource; ClearEditState(); } // item ids are per scene
        if (_transition == 0) { Obs.obs_set_output_source(0, sceneSource); return; }
        if (animate && TransitionMs > 0) Obs.obs_transition_start(_transition, ObsTransitionMode.Auto, TransitionMs, sceneSource);
        else Obs.obs_transition_set(_transition, sceneSource);
    }

    /// <summary>Renames a scene or a source. Names must be unique across both; returns an error or null.</summary>
    public string? Rename(string uuid, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return "The name can't be empty.";
        var src = Obs.obs_get_source_by_uuid(uuid);
        if (src == 0) return "Not found.";
        try
        {
            if (Name(src) == name) return null;
            if (NameTaken(name)) return $"\"{name}\" is already used by another scene or source.";
            Obs.obs_source_set_name(src, name);
            return null;
        }
        finally { Obs.obs_source_release(src); }
    }

    // ------------------------------------------------------------------ items

    /// <summary>Video source types that can be added, friendliest first.</summary>
    public IReadOnlyList<SourceType> SourceTypes()
    {
        var list = new List<SourceType>();
        for (nuint i = 0; Obs.obs_enum_input_types2(i, out var idPtr, out _); i++)
        {
            var id = Obs.Str(idPtr);
            if (id == null) continue;
            var flags = Obs.obs_get_source_output_flags(id);
            if ((flags & Obs.OBS_SOURCE_VIDEO) == 0 || (flags & (Obs.OBS_SOURCE_DEPRECATED | Obs.OBS_SOURCE_CAP_DISABLED)) != 0) continue;
            list.Add(new SourceType(id, Obs.Str(Obs.obs_source_get_display_name(id)) ?? id, KindOf(id)));
        }
        string[] order = ["display", "window", "game", "camera", "image", "slideshow", "color", "text", "browser", "media"];
        return list.OrderBy(t => Array.IndexOf(order, t.Kind) is var k && k < 0 ? 99 : k).ThenBy(t => t.Name).ToList();
    }

    /// <summary>Creates a new source and puts it on top of the scene. Captures and cameras are fitted to the canvas.</summary>
    public (long ItemId, string SourceUuid)? AddSource(string sceneUuid, string typeId, string name)
    {
        var scene = SceneByUuid(sceneUuid);
        if (scene == 0) return null;
        var src = Obs.obs_source_create(typeId, UniqueName(name), 0, 0);
        if (src == 0) return null;
        try
        {
            var item = Obs.obs_scene_add(Obs.obs_scene_from_source(scene), src);
            if (item == 0) return null;
            if (KindOf(typeId) is "display" or "window" or "game" or "camera" or "media") Quick(item, "fit");
            return (Obs.obs_sceneitem_get_id(item), Uuid(src));
        }
        finally { Obs.obs_source_release(src); } // the scene item holds its own reference
    }

    public bool RemoveItem(string sceneUuid, long itemId) => WithItem(sceneUuid, itemId, Obs.obs_sceneitem_remove);
    public bool SetItemVisible(string sceneUuid, long itemId, bool visible) => WithItem(sceneUuid, itemId, i => Obs.obs_sceneitem_set_visible(i, visible));
    public bool SetItemLocked(string sceneUuid, long itemId, bool locked) => WithItem(sceneUuid, itemId, i => Obs.obs_sceneitem_set_locked(i, locked));

    /// <summary>Moves an item to a position in the list as the UI shows it (0 = top = drawn last).</summary>
    public bool MoveItem(string sceneUuid, long itemId, int indexFromTop)
    {
        var scene = SceneByUuid(sceneUuid);
        if (scene == 0) return false;
        var count = ItemHandles(scene).Count;
        return WithItem(sceneUuid, itemId, i => Obs.obs_sceneitem_set_order_position(i, Math.Clamp(count - 1 - indexFromTop, 0, count - 1)));
    }

    /// <summary>Sets position (top-left), display size and rotation. Size goes into bounds or scale, whichever the item uses.</summary>
    public bool SetTransform(string sceneUuid, long itemId, float x, float y, float width, float height, float rotation) =>
        WithItem(sceneUuid, itemId, item =>
        {
            Obs.obs_sceneitem_get_info2(item, out var t);
            t.Alignment = AlignTopLeft;
            t.Pos = new Vec2(x, y);
            t.Rot = rotation;
            if (t.BoundsType != ObsBoundsType.None) t.Bounds = new Vec2(Math.Max(1, width), Math.Max(1, height));
            else
            {
                var src = Obs.obs_sceneitem_get_source(item);
                Obs.obs_sceneitem_get_crop(item, out var c);
                int vw = (int)Obs.obs_source_get_width(src) - c.Left - c.Right, vh = (int)Obs.obs_source_get_height(src) - c.Top - c.Bottom;
                if (vw > 0 && vh > 0) t.Scale = new Vec2(width / vw, height / vh);
            }
            Obs.obs_sceneitem_set_info2(item, ref t);
        });

    /// <summary>One-click layouts: fit, stretch, center, reset.</summary>
    public bool QuickTransform(string sceneUuid, long itemId, string action) => WithItem(sceneUuid, itemId, i => Quick(i, action));

    private const uint AlignTopLeft = 1 | 4; // OBS_ALIGN_LEFT | OBS_ALIGN_TOP

    private void Quick(nint item, string action)
    {
        Obs.obs_sceneitem_get_info2(item, out var t);
        var canvas = new Vec2(Video.BaseWidth, Video.BaseHeight);
        switch (action)
        {
            case "fit" or "stretch" or "cover":
                t = new ObsTransformInfo
                {
                    Pos = new Vec2(0, 0), Scale = new Vec2(1, 1), Alignment = AlignTopLeft,
                    BoundsType = action switch { "fit" => ObsBoundsType.ScaleInner, "cover" => ObsBoundsType.ScaleOuter, _ => ObsBoundsType.Stretch },
                    BoundsAlignment = 0, Bounds = canvas, CropToBounds = (byte)(action == "cover" ? 1 : 0),
                };
                break;
            case "reset":
                t = new ObsTransformInfo { Pos = new Vec2(0, 0), Scale = new Vec2(1, 1), Alignment = AlignTopLeft, BoundsType = ObsBoundsType.None };
                break;
            case "center":
                var tr = TransformOf(item, t);
                t.Alignment = AlignTopLeft;
                t.Pos = new Vec2((canvas.X - tr.Width) / 2, (canvas.Y - tr.Height) / 2);
                break;
            default: return;
        }
        Obs.obs_sceneitem_set_info2(item, ref t);
    }

    // ------------------------------------------------------------------ source settings (the generic forms)

    /// <summary>The settings form of a source: its properties (as libobs describes them) and current values.</summary>
    public JsonObject? SourceForm(string sourceUuid) => WithSource(sourceUuid, src =>
    {
        var props = Obs.obs_source_properties(src);
        var settings = Obs.obs_source_get_settings(src);
        try
        {
            if (props != 0) Obs.obs_properties_apply_settings(props, settings); // runs "modified" callbacks: correct visibility
            return Form(src, props, settings);
        }
        finally
        {
            if (props != 0) Obs.obs_properties_destroy(props);
            Obs.obs_data_release(settings);
        }
    });

    /// <summary>Applies changed settings (a partial JSON object) and returns the refreshed form.</summary>
    public JsonObject? UpdateSource(string sourceUuid, JsonObject patch, string? changed) => WithSource(sourceUuid, src =>
    {
        var data = Obs.obs_data_create_from_json(patch.ToJsonString());
        if (data != 0) { Obs.obs_source_update(src, data); Obs.obs_data_release(data); }
        return Refreshed(src, changed, null);
    });

    /// <summary>Presses a button property (e.g. a browser source's "Refresh cache of current page").</summary>
    public JsonObject? PressButton(string sourceUuid, string property) => WithSource(sourceUuid, src => Refreshed(src, null, property));

    private JsonObject Refreshed(nint src, string? changed, string? button)
    {
        var props = Obs.obs_source_properties(src);
        var settings = Obs.obs_source_get_settings(src);
        try
        {
            if (props != 0 && changed != null && Obs.obs_properties_get(props, changed) is var p && p != 0) Obs.obs_property_modified(p, settings);
            if (props != 0 && button != null && Obs.obs_properties_get(props, button) is var b && b != 0) Obs.obs_property_button_clicked(b, src);
            return Form(src, props, settings);
        }
        finally
        {
            if (props != 0) Obs.obs_properties_destroy(props);
            Obs.obs_data_release(settings);
        }
    }

    private static JsonObject Form(nint src, nint props, nint settings)
    {
        var id = Obs.Str(Obs.obs_source_get_id(src)) ?? "";
        var json = Obs.Str(Obs.obs_data_get_json_with_defaults(settings)) ?? "{}";
        return new JsonObject
        {
            ["uuid"] = Uuid(src),
            ["name"] = Name(src),
            ["type"] = Obs.Str(Obs.obs_source_get_display_name(id)) ?? id,
            ["kind"] = KindOf(id),
            ["props"] = props == 0 ? new JsonArray() : SourceProperties.Describe(props),
            ["settings"] = JsonNode.Parse(json) ?? new JsonObject(),
        };
    }

    // ------------------------------------------------------------------ save / load

    /// <summary>
    /// Saves every scene and source (libobs's own format, under "sources") plus OAO's bits (scene order, the current
    /// scene, and whatever the host passes as <paramref name="extra"/>) to a JSON file, atomically.
    /// </summary>
    public void SaveCollection(string path, JsonObject? extra = null)
    {
        var arr = Obs.obs_save_sources();
        var data = Obs.obs_data_create();
        string json;
        try
        {
            Obs.obs_data_set_array(data, "sources", arr);
            json = Obs.Str(Obs.obs_data_get_json(data)) ?? "{}";
        }
        finally
        {
            Obs.obs_data_array_release(arr);
            Obs.obs_data_release(data);
        }
        var root = JsonNode.Parse(json)?.AsObject() ?? [];
        root["oao"] = new JsonObject
        {
            ["version"] = 1,
            ["order"] = new JsonArray(_scenes.Select(s => (JsonNode)Uuid(s)).ToArray()),
            ["current"] = CurrentSceneUuid,
            ["transitionMs"] = TransitionMs,
            ["extra"] = extra?.DeepClone(),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true); // one step of "undo" for disasters
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Loads a collection saved by <see cref="SaveCollection"/>. Returns OAO's "extra" object, or null if nothing was loaded.</summary>
    public JsonObject? LoadCollection(string path)
    {
        if (!File.Exists(path) || _scenes.Count > 0) return null;
        JsonObject root;
        try { root = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? []; }
        catch (Exception ex) { ObsLog.Write(LogLevel.Error, $"[OAO] scene file unreadable ({ex.Message}); starting fresh."); return null; }

        var data = Obs.obs_data_create_from_json(new JsonObject { ["sources"] = root["sources"]?.DeepClone() ?? new JsonArray() }.ToJsonString());
        if (data == 0) return null;
        var loaded = new List<nint>();
        var handle = GCHandle.Alloc(loaded);
        try
        {
            var arr = Obs.obs_data_get_array(data, "sources");
            if (arr != 0) { Obs.obs_load_sources(arr, &OnSourceLoaded, GCHandle.ToIntPtr(handle)); Obs.obs_data_array_release(arr); }
        }
        finally
        {
            handle.Free();
            Obs.obs_data_release(data);
        }

        var oao = root["oao"] as JsonObject;
        var order = (oao?["order"] as JsonArray)?.Select(n => (string?)n).ToList() ?? [];
        _scenes.AddRange(loaded.OrderBy(s => order.IndexOf(Uuid(s)) is var i && i < 0 ? int.MaxValue : i));
        if (_scenes.Count == 0) return null;
        if (oao?["transitionMs"] is { } ms) TransitionMs = (uint)ms;
        var current = (string?)oao?["current"];
        SetProgram(_scenes.FirstOrDefault(s => Uuid(s) == current, _scenes[0]), animate: false);
        ObsLog.Write(LogLevel.Info, $"[OAO] loaded {_scenes.Count} scene(s) from {path}");
        return oao?["extra"] as JsonObject ?? [];
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSourceLoaded(nint param, nint source)
    {
        try
        {
            if (Obs.obs_scene_from_source(source) != 0 && GCHandle.FromIntPtr(param).Target is List<nint> list)
                list.Add(Obs.obs_source_get_ref(source)); // keep scenes alive; obs_load_sources drops its own refs
        }
        catch { }
    }

    private void DisposeScenes()
    {
        Obs.obs_set_output_source(0, 0);
        foreach (var s in _scenes) Obs.obs_source_release(s);
        _scenes.Clear();
        _current = 0;
        if (_transition != 0) Obs.obs_source_release(_transition);
        _transition = 0;
    }

    // ------------------------------------------------------------------ helpers

    private static string Uuid(nint source) => Obs.Str(Obs.obs_source_get_uuid(source)) ?? "";
    private static string Name(nint source) => Obs.Str(Obs.obs_source_get_name(source)) ?? "";

    private nint SceneByUuid(string uuid) => _scenes.FirstOrDefault(s => Uuid(s) == uuid);

    private static bool NameTaken(string name)
    {
        var s = Obs.obs_get_source_by_name(name);
        if (s == 0) return false;
        Obs.obs_source_release(s);
        return true;
    }

    /// <summary>"Display" → "Display 2" → "Display 3"… libobs allows duplicates, but the UI (and saving) shouldn't.</summary>
    private static string UniqueName(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Source" : name.Trim();
        if (!NameTaken(name)) return name;
        for (var i = 2; ; i++) if (!NameTaken($"{name} {i}")) return $"{name} {i}";
    }

    private static T? WithSource<T>(string uuid, Func<nint, T> f) where T : class
    {
        var src = Obs.obs_get_source_by_uuid(uuid);
        if (src == 0) return null;
        try { return f(src); }
        finally { Obs.obs_source_release(src); }
    }

    private bool WithItem(string sceneUuid, long itemId, Action<nint> f)
    {
        var scene = SceneByUuid(sceneUuid);
        if (scene == 0) return false;
        var item = Obs.obs_scene_find_sceneitem_by_id(Obs.obs_scene_from_source(scene), itemId);
        if (item == 0) return false;
        f(item);
        return true;
    }
    private bool WithItem(string sceneUuid, long itemId, Func<nint, bool> f) => WithItem(sceneUuid, itemId, i => { f(i); });

    private static List<nint> ItemHandles(nint sceneSource)
    {
        var list = new List<nint>();
        var handle = GCHandle.Alloc(list);
        try { Obs.obs_scene_enum_items(Obs.obs_scene_from_source(sceneSource), &OnItem, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
        return list; // bottom → top
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte OnItem(nint scene, nint item, nint param)
    {
        try { if (GCHandle.FromIntPtr(param).Target is List<nint> list) list.Add(item); }
        catch { }
        return 1; // keep going
    }

    /// <summary>Items as the UI lists them: top of the stack first.</summary>
    private static List<SceneItemInfo> Items(nint sceneSource)
    {
        var result = new List<SceneItemInfo>();
        foreach (var item in Enumerable.Reverse(ItemHandles(sceneSource)))
        {
            var src = Obs.obs_sceneitem_get_source(item);
            Obs.obs_sceneitem_get_info2(item, out var t);
            result.Add(new SceneItemInfo(Obs.obs_sceneitem_get_id(item), Name(src), Uuid(src),
                KindOf(Obs.Str(Obs.obs_source_get_id(src)) ?? ""),
                Obs.obs_sceneitem_visible(item), Obs.obs_sceneitem_locked(item), TransformOf(item, t)));
        }
        return result;
    }

    private static ItemTransform TransformOf(nint item, ObsTransformInfo t)
    {
        var src = Obs.obs_sceneitem_get_source(item);
        uint sw = Obs.obs_source_get_width(src), sh = Obs.obs_source_get_height(src);
        Obs.obs_sceneitem_get_crop(item, out var c);
        var (w, h) = t.BoundsType != ObsBoundsType.None ? (t.Bounds.X, t.Bounds.Y)
            : (Math.Max(0, (int)sw - c.Left - c.Right) * t.Scale.X, Math.Max(0, (int)sh - c.Top - c.Bottom) * t.Scale.Y);
        var bounds = t.BoundsType switch
        {
            ObsBoundsType.None => "none", ObsBoundsType.ScaleInner => "fit", ObsBoundsType.Stretch => "stretch",
            ObsBoundsType.ScaleOuter => "cover", _ => "other",
        };
        // Report the top-left corner whatever the item's alignment is (OBS defaults to top-left too).
        var x = t.Pos.X - ((t.Alignment & 2) != 0 ? w : (t.Alignment & 1) != 0 ? 0 : w / 2);
        var y = t.Pos.Y - ((t.Alignment & 8) != 0 ? h : (t.Alignment & 4) != 0 ? 0 : h / 2);
        return new ItemTransform(MathF.Round(x, 1), MathF.Round(y, 1), MathF.Round(w, 1), MathF.Round(h, 1), MathF.Round(t.Rot, 2), bounds, sw, sh);
    }

    /// <summary>A short, UI-friendly category for a source type id (drives icons and defaults).</summary>
    public static string KindOf(string typeId) => typeId switch
    {
        "monitor_capture" => "display",
        "window_capture" => "window",
        "game_capture" => "game",
        "dshow_input" => "camera",
        "image_source" => "image",
        "slideshow" or "slideshow_v2" => "slideshow",
        "browser_source" => "browser",
        "ffmpeg_source" or "vlc_source" => "media",
        _ when typeId.StartsWith("color_source", StringComparison.Ordinal) => "color",
        _ when typeId.StartsWith("text_", StringComparison.Ordinal) => "text",
        _ => KindFromIcon(typeId),
    };

    private static string KindFromIcon(string typeId)
    {
        try
        {
            return Obs.obs_source_get_icon_type(typeId) switch
            {
                ObsIconType.DesktopCapture => "display", ObsIconType.WindowCapture => "window", ObsIconType.GameCapture => "game",
                ObsIconType.Camera => "camera", ObsIconType.Image => "image", ObsIconType.Slideshow => "slideshow",
                ObsIconType.Color => "color", ObsIconType.Text => "text", ObsIconType.Media => "media", ObsIconType.Browser => "browser",
                _ => "other",
            };
        }
        catch { return "other"; } // no libobs loaded (unit tests)
    }
}
