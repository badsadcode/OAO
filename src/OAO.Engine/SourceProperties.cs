using System.Text.Json.Nodes;
using OAO.Engine.Interop;

namespace OAO.Engine;

/// <summary>
/// Turns a libobs property list (what a source says it can be configured with) into JSON the web UI renders as a
/// form. This is how OBS builds its properties windows too, so every source type, including third-party plugins,
/// gets a settings form without OAO knowing about it in advance.
///
/// Shape of each entry: { name, label, help?, type, enabled, visible, ...type-specific }. See docs/BRIDGE.md.
/// </summary>
internal static class SourceProperties
{
    public static JsonArray Describe(nint props)
    {
        var list = new JsonArray();
        var p = Obs.obs_properties_first(props);
        while (p != 0)
        {
            list.Add(One(p));
            if (!Obs.obs_property_next(ref p)) break;
        }
        return list;
    }

    private static JsonObject One(nint p)
    {
        var type = Obs.obs_property_get_type(p);
        var o = new JsonObject
        {
            ["name"] = Obs.Str(Obs.obs_property_name(p)),
            ["label"] = Obs.Str(Obs.obs_property_description(p)),
            ["type"] = TypeName(type),
            ["enabled"] = Obs.obs_property_enabled(p),
            ["visible"] = Obs.obs_property_visible(p),
        };
        if (Obs.Str(Obs.obs_property_long_description(p)) is { Length: > 0 } help) o["help"] = help;

        switch (type)
        {
            case ObsPropertyType.Int:
                o["min"] = Obs.obs_property_int_min(p);
                o["max"] = Obs.obs_property_int_max(p);
                o["step"] = Obs.obs_property_int_step(p);
                o["slider"] = Obs.obs_property_int_type(p) == 1;
                o["suffix"] = Obs.Str(Obs.obs_property_int_suffix(p));
                break;
            case ObsPropertyType.Float:
                o["min"] = Obs.obs_property_float_min(p);
                o["max"] = Obs.obs_property_float_max(p);
                o["step"] = Obs.obs_property_float_step(p);
                o["slider"] = Obs.obs_property_float_type(p) == 1;
                o["suffix"] = Obs.Str(Obs.obs_property_float_suffix(p));
                break;
            case ObsPropertyType.Text:
                o["mode"] = Obs.obs_property_text_type(p) switch { 1 => "password", 2 => "multiline", 3 => "info", _ => "line" };
                break;
            case ObsPropertyType.Path:
                o["mode"] = Obs.obs_property_path_type(p) switch { 1 => "save", 2 => "folder", _ => "file" };
                o["filter"] = Obs.Str(Obs.obs_property_path_filter(p));
                break;
            case ObsPropertyType.List:
                var format = Obs.obs_property_list_format(p);
                o["mode"] = Obs.obs_property_list_type(p) switch { 1 => "editable", 3 => "radio", _ => "list" };
                o["format"] = format switch { 1 => "int", 2 => "float", 4 => "bool", _ => "string" };
                var items = new JsonArray();
                var n = Obs.obs_property_list_item_count(p);
                for (nuint i = 0; i < n; i++)
                {
                    JsonNode? value = format switch
                    {
                        1 => Obs.obs_property_list_item_int(p, i),
                        2 => Obs.obs_property_list_item_float(p, i),
                        4 => Obs.obs_property_list_item_int(p, i) != 0,
                        _ => Obs.Str(Obs.obs_property_list_item_string(p, i)),
                    };
                    items.Add(new JsonObject
                    {
                        ["label"] = Obs.Str(Obs.obs_property_list_item_name(p, i)),
                        ["value"] = value,
                        ["disabled"] = Obs.obs_property_list_item_disabled(p, i),
                    });
                }
                o["items"] = items;
                break;
            case ObsPropertyType.Group:
                var content = Obs.obs_property_group_content(p);
                o["props"] = content == 0 ? new JsonArray() : Describe(content);
                break;
        }
        return o;
    }

    private static string TypeName(ObsPropertyType t) => t switch
    {
        ObsPropertyType.Bool => "bool",
        ObsPropertyType.Int => "int",
        ObsPropertyType.Float => "float",
        ObsPropertyType.Text => "text",
        ObsPropertyType.Path => "path",
        ObsPropertyType.List => "list",
        ObsPropertyType.Color => "color",
        ObsPropertyType.ColorAlpha => "color-alpha",
        ObsPropertyType.Button => "button",
        ObsPropertyType.Font => "font",
        ObsPropertyType.Group => "group",
        ObsPropertyType.EditableList => "editable-list",
        ObsPropertyType.FrameRate => "frame-rate",
        _ => "unknown",
    };
}
