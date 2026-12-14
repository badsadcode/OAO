using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OAO.Engine.Interop;

namespace OAO.Engine;

/// <summary>Which mouse cursor the preview should show.</summary>
public enum EditCursor { Arrow, Move, SizeWE, SizeNS, SizeNWSE, SizeNESW }

[Flags]
public enum EditKeys { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

/// <summary>
/// M2b: editing items directly in the preview. Select, move, resize (corners keep the aspect ratio; Shift = free),
/// Alt+drag crops, snapping to the canvas and other items (Ctrl = no snapping), arrow keys nudge, Esc cancels a drag.
///
/// Mouse handling runs on the UI thread. Drawing the selection runs on libobs's graphics thread, so it only reads
/// an immutable snapshot (<see cref="_overlay"/>) and looks the items up itself, under the scene's lock.
/// Only the program scene is edited (it's the one the preview shows). Locked and hidden items can't be picked
/// in the preview — that's what lock is for (click through a full-screen background).
/// </summary>
public sealed unsafe partial class ObsEngine
{
    private sealed record Overlay(string? SceneUuid, long? Selected, long? Hover, double? GuideX, double? GuideY);

    private sealed record EditItem(long Id, nint Item, Frame Frame, bool Bounds, bool Flipped, uint SourceW, uint SourceH);

    private sealed record Drag(EditItem Target, Handle Handle, bool Crop, P2 StartMouse, ObsTransformInfo StartInfo,
        ObsCrop StartCrop, List<double> Xs, List<double> Ys)
    {
        public bool Changed { get; set; }
    }

    private volatile Overlay _overlay = new(null, null, null, null, null);
    private long? _selId, _hoverId;
    private Drag? _drag;

    /// <summary>Selection changed in the preview (the UI should follow). Null = nothing selected.</summary>
    public event Action<long?>? SelectionChanged;

    /// <summary>An item was moved/resized/cropped in the preview. True when the edit is finished (mouse up, nudge).</summary>
    public event Action<bool>? ItemEdited;

    /// <summary>Display scale (DPI) of the preview, so handles and tolerances stay the same size on screen.</summary>
    public double EditUiScale { get; set; } = 1;

    public long? SelectedItem => _selId;
    public bool IsDragging => _drag != null;

    /// <summary>The UI selected something in the Sources list.</summary>
    public void EditSelect(string? sceneUuid, long? id)
    {
        _selId = sceneUuid != null && sceneUuid == CurrentSceneUuid ? id : null;
        UpdateOverlay();
    }

    private void ClearEditState()
    {
        _drag = null;
        _selId = _hoverId = null;
        UpdateOverlay();
    }

    // ------------------------------------------------------------------ mouse (window pixels of the preview)

    public void EditMouseDown(double wx, double wy, uint winW, uint winH, EditKeys keys)
    {
        if (_current == 0) return;
        var (c, scale) = ToCanvas(wx, wy, winW, winH);
        var tol = 6 * EditUiScale / scale;
        var items = EditableItems();
        var sel = items.FirstOrDefault(i => i.Id == _selId);

        if (sel != null && !sel.Flipped && EditGeometry.HitHandle(sel.Frame, c, tol) is { } h)
        {
            StartDrag(sel, h, keys.HasFlag(EditKeys.Alt) && !sel.Bounds, c, items);
            return;
        }
        // Clicking inside the selected item keeps it, even when something else is on top. Otherwise: topmost wins.
        var pick = sel != null && sel.Frame.Contains(c) ? sel : items.FirstOrDefault(i => i.Frame.Contains(c));
        Select(pick?.Id);
        if (pick != null) StartDrag(pick, Handle.Body, false, c, items);
    }

    public EditCursor EditMouseMove(double wx, double wy, uint winW, uint winH, EditKeys keys)
    {
        if (_current == 0) return EditCursor.Arrow;
        var (c, scale) = ToCanvas(wx, wy, winW, winH);
        if (_drag is { } d)
        {
            DragTo(d, c, keys, 8 * EditUiScale / scale);
            return d.Handle == Handle.Body ? EditCursor.Move : CursorFor(d.Handle, d.Target.Frame.Rot);
        }

        var items = EditableItems();
        var sel = items.FirstOrDefault(i => i.Id == _selId);
        if (sel != null && !sel.Flipped && EditGeometry.HitHandle(sel.Frame, c, 6 * EditUiScale / scale) is { } h)
        {
            SetHover(null);
            return CursorFor(h, sel.Frame.Rot);
        }
        var over = sel != null && sel.Frame.Contains(c) ? sel : items.FirstOrDefault(i => i.Frame.Contains(c));
        SetHover(over?.Id == _selId ? null : over?.Id);
        return over != null ? EditCursor.Move : EditCursor.Arrow;
    }

    public void EditMouseUp()
    {
        if (_drag is not { } d) return;
        _drag = null;
        UpdateOverlay();
        if (d.Changed) ItemEdited?.Invoke(true);
    }

    public void EditMouseLeave() => SetHover(null);

    /// <summary>Esc during a drag puts the item back where it was.</summary>
    public bool EditCancel()
    {
        if (_drag is not { } d) return false;
        var info = d.StartInfo;
        var crop = d.StartCrop;
        Obs.obs_sceneitem_set_info2(d.Target.Item, ref info);
        Obs.obs_sceneitem_set_crop(d.Target.Item, ref crop);
        _drag = null;
        UpdateOverlay();
        if (d.Changed) ItemEdited?.Invoke(true);
        return true;
    }

    /// <summary>Arrow keys: move the selected item by whole canvas pixels.</summary>
    public void EditNudge(int dx, int dy)
    {
        if (_drag != null || _selId is not { } id) return;
        var item = Obs.obs_scene_find_sceneitem_by_id(Obs.obs_scene_from_source(_current), id);
        if (item == 0 || Obs.obs_sceneitem_locked(item)) return;
        Obs.obs_sceneitem_get_info2(item, out var t);
        t.Pos = new Vec2(MathF.Round(t.Pos.X) + dx, MathF.Round(t.Pos.Y) + dy);
        Obs.obs_sceneitem_set_info2(item, ref t);
        ItemEdited?.Invoke(true);
    }

    // ------------------------------------------------------------------ dragging

    private void StartDrag(EditItem target, Handle h, bool crop, P2 mouse, List<EditItem> items)
    {
        if (Obs.obs_sceneitem_locked(target.Item)) return;
        Obs.obs_sceneitem_get_info2(target.Item, out var info);
        Obs.obs_sceneitem_get_crop(target.Item, out var c);
        var (xs, ys) = EditGeometry.Targets(Video.BaseWidth, Video.BaseHeight, items.Where(i => i.Id != target.Id).Select(i => i.Frame));
        _drag = new Drag(target, h, crop, mouse, info, c, xs, ys);
    }

    private void DragTo(Drag d, P2 mouse, EditKeys keys, double snapTol)
    {
        var snap = !keys.HasFlag(EditKeys.Ctrl);
        var start = d.Target.Frame;
        double? gx = null, gy = null;

        if (d.Handle == Handle.Body)
        {
            var delta = mouse - d.StartMouse;
            if (keys.HasFlag(EditKeys.Shift)) delta = Math.Abs(delta.X) >= Math.Abs(delta.Y) ? delta with { Y = 0 } : delta with { X = 0 };
            if (snap)
            {
                var (min, max) = start.Aabb;
                var (fix, sx, sy) = EditGeometry.Snap(min + delta, max + delta, d.Xs, d.Ys, snapTol);
                if (keys.HasFlag(EditKeys.Shift))
                {
                    if (delta.X == 0) (fix, sx) = (fix with { X = 0 }, null);
                    else (fix, sy) = (fix with { Y = 0 }, null);
                }
                delta += fix;
                (gx, gy) = (sx, sy);
            }
            var t = d.StartInfo;
            t.Pos = new Vec2((float)(t.Pos.X + delta.X), (float)(t.Pos.Y + delta.Y));
            Obs.obs_sceneitem_set_info2(d.Target.Item, ref t);
        }
        else if (d.Crop)
        {
            var (frame, crop) = EditGeometry.CropDrag(start, ToCrop(d.StartCrop), d.Target.SourceW, d.Target.SourceH, d.Handle, mouse);
            Apply(d, frame, crop);
        }
        else
        {
            // Snap the dragged edge(s) while the item isn't rotated (snapping a rotated box's edge isn't meaningful).
            if (snap && Math.Abs(Math.IEEERemainder(start.Rot, 360)) < 0.01)
            {
                if (d.Handle.X != 1)
                {
                    var (vx, g) = EditGeometry.SnapValue(mouse.X, d.Xs, snapTol);
                    (mouse, gx) = (mouse with { X = vx }, g);
                }
                if (d.Handle.Y != 1)
                {
                    var (vy, g) = EditGeometry.SnapValue(mouse.Y, d.Ys, snapTol);
                    (mouse, gy) = (mouse with { Y = vy }, g);
                }
            }
            var frame = EditGeometry.Resize(start, d.Handle, mouse, keepAspect: !keys.HasFlag(EditKeys.Shift));
            Apply(d, frame, null);
        }

        d.Changed = true;
        _overlay = _overlay with { GuideX = gx, GuideY = gy, Hover = null };
        ItemEdited?.Invoke(false);
    }

    /// <summary>Writes a frame back as top-left aligned position + size (in bounds or scale, whichever the item uses).</summary>
    private static void Apply(Drag d, Frame f, Crop? crop)
    {
        var t = d.StartInfo;
        t.Alignment = AlignTopLeft;
        t.Pos = new Vec2((float)f.Pos.X, (float)f.Pos.Y);
        t.Rot = (float)f.Rot;
        var c = crop ?? ToCrop(d.StartCrop);
        if (t.BoundsType != ObsBoundsType.None) t.Bounds = new Vec2((float)f.W, (float)f.H);
        else
        {
            int visW = (int)d.Target.SourceW - c.Left - c.Right, visH = (int)d.Target.SourceH - c.Top - c.Bottom;
            if (visW > 0 && visH > 0) t.Scale = new Vec2((float)(f.W / visW), (float)(f.H / visH));
        }
        if (crop is { } cr)
        {
            var oc = new ObsCrop { Left = cr.Left, Top = cr.Top, Right = cr.Right, Bottom = cr.Bottom };
            Obs.obs_sceneitem_set_crop(d.Target.Item, ref oc);
        }
        Obs.obs_sceneitem_set_info2(d.Target.Item, ref t);
    }

    private static Crop ToCrop(ObsCrop c) => new(c.Left, c.Top, c.Right, c.Bottom);

    internal static EditCursor CursorFor(Handle h, double rot)
    {
        // Direction from the centre to the handle, turned with the item, folded onto 0–180°.
        var angle = Math.Atan2(h.Y - 1, h.X - 1) * 180 / Math.PI + rot;
        var a = ((angle % 180) + 180) % 180;
        return ((int)Math.Round(a / 45) % 4) switch { 0 => EditCursor.SizeWE, 1 => EditCursor.SizeNWSE, 2 => EditCursor.SizeNS, _ => EditCursor.SizeNESW };
    }

    // ------------------------------------------------------------------ helpers

    private void Select(long? id)
    {
        if (_selId == id) return;
        _selId = id;
        _hoverId = null;
        UpdateOverlay();
        SelectionChanged?.Invoke(id);
    }

    private void SetHover(long? id)
    {
        if (_hoverId == id) return;
        _hoverId = id;
        UpdateOverlay();
    }

    private void UpdateOverlay() => _overlay = new Overlay(CurrentSceneUuid, _selId, _drag == null ? _hoverId : null, null, null);

    private (P2 Canvas, double Scale) ToCanvas(double wx, double wy, uint winW, uint winH)
    {
        var (x, y, w, _) = ObsPreview.Letterbox(Video.BaseWidth, Video.BaseHeight, winW, winH);
        var scale = Math.Max(1e-6, (double)w / Video.BaseWidth);
        return (new P2((wx - x) / scale, (wy - y) / scale), scale);
    }

    /// <summary>Visible, unlocked items of the program scene that have a size, top of the stack first.</summary>
    private List<EditItem> EditableItems()
    {
        var list = new List<EditItem>();
        if (_current == 0) return list;
        foreach (var item in Enumerable.Reverse(ItemHandles(_current)))
        {
            if (!Obs.obs_sceneitem_visible(item) || Obs.obs_sceneitem_locked(item)) continue;
            var frame = BoxFrame(item);
            if (frame.IsEmpty) continue;
            Obs.obs_sceneitem_get_info2(item, out var t);
            var src = Obs.obs_sceneitem_get_source(item);
            list.Add(new EditItem(Obs.obs_sceneitem_get_id(item), item, frame, t.BoundsType != ObsBoundsType.None,
                t.BoundsType == ObsBoundsType.None && (t.Scale.X < 0 || t.Scale.Y < 0),
                Obs.obs_source_get_width(src), Obs.obs_source_get_height(src)));
        }
        return list;
    }

    /// <summary>Where libobs draws an item: its box transform (row vectors: x, y axes, then t = origin).</summary>
    private static Frame BoxFrame(nint item)
    {
        var raw = stackalloc byte[64 + 16];
        var m = (float*)(((nuint)raw + 15) & ~(nuint)15); // libobs writes this with aligned SSE stores
        Obs.obs_sceneitem_get_box_transform(item, m);
        return Frame.FromBox(new P2(m[12], m[13]), new P2(m[0], m[1]), new P2(m[4], m[5]));
    }

    // ------------------------------------------------------------------ drawing (graphics thread)

    private sealed class OverlayLookup
    {
        public long? SelId, HoverId;
        public Frame? Sel, Hover;
        public bool SelLocked;
    }

    /// <summary>Called by <see cref="ObsPreview"/> after the program is drawn. Window pixel space.</summary>
    internal void DrawEditOverlay(uint cx, uint cy)
    {
        var o = _overlay;
        if (o.SceneUuid == null || (o.Selected == null && o.Hover == null && o.GuideX == null && o.GuideY == null)) return;

        var look = new OverlayLookup { SelId = o.Selected, HoverId = o.Hover };
        var src = Obs.obs_get_source_by_uuid(o.SceneUuid);
        if (src == 0) return;
        var handle = GCHandle.Alloc(look);
        try { Obs.obs_scene_enum_items(Obs.obs_scene_from_source(src), &OnOverlayItem, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); Obs.obs_source_release(src); }

        var (lx, ly, lw, lh) = ObsPreview.Letterbox(Video.BaseWidth, Video.BaseHeight, cx, cy);
        var s = (double)lw / Video.BaseWidth;
        P2 W(P2 c) => new(lx + c.X * s, ly + c.Y * s);

        var solid = Obs.obs_get_base_effect(ObsBaseEffect.Solid);
        var color = Obs.gs_effect_get_param_by_name(solid, "color");
        Obs.gs_viewport_push();
        Obs.gs_projection_push();
        Obs.gs_set_viewport(0, 0, (int)cx, (int)cy);
        Obs.gs_ortho(0, cx, 0, cy, -100, 100);

        void With(Vec4 rgba, Action draw)
        {
            Obs.gs_effect_set_vec4(color, &rgba);
            while (Obs.gs_effect_loop(solid, "Solid")) draw();
        }
        void Outline(Frame f)
        {
            Obs.gs_render_start(true);
            foreach (var p in f.Corners.Append(f.Corners[0]).Select(W)) Obs.gs_vertex2f((float)p.X + .5f, (float)p.Y + .5f);
            Obs.gs_render_stop(GsDrawMode.LineStrip);
        }
        void Square(P2 c, double half)
        {
            Obs.gs_render_start(true);
            Obs.gs_vertex2f((float)(c.X - half), (float)(c.Y - half));
            Obs.gs_vertex2f((float)(c.X + half), (float)(c.Y - half));
            Obs.gs_vertex2f((float)(c.X - half), (float)(c.Y + half));
            Obs.gs_vertex2f((float)(c.X + half), (float)(c.Y + half));
            Obs.gs_render_stop(GsDrawMode.TriStrip);
        }
        void Line(P2 a, P2 b)
        {
            Obs.gs_render_start(true);
            Obs.gs_vertex2f((float)a.X + .5f, (float)a.Y + .5f);
            Obs.gs_vertex2f((float)b.X + .5f, (float)b.Y + .5f);
            Obs.gs_render_stop(GsDrawMode.Lines);
        }

        if (look.Hover is { } hover) With(new Vec4(.75f, .8f, .78f, 1), () => Outline(hover));
        if (look.Sel is { } sel)
        {
            var half = Math.Round(4 * EditUiScale);
            // Locked: outline only, in a quieter colour, and no handles (it can't be moved).
            With(look.SelLocked ? new Vec4(.55f, .6f, .58f, 1) : new Vec4(.36f, .82f, .62f, 1), () =>
            {
                Outline(sel);
                if (!look.SelLocked) foreach (var h in Handle.All()) Square(W(sel.HandlePoint(h)), half);
            });
            if (!look.SelLocked)
                With(new Vec4(.08f, .1f, .09f, 1), () => { foreach (var h in Handle.All()) Square(W(sel.HandlePoint(h)), half - 1.5); });
        }
        if (o.GuideX != null || o.GuideY != null)
            With(new Vec4(.95f, .38f, .62f, 1), () =>
            {
                if (o.GuideX is { } gx) Line(W(new P2(gx, 0)), W(new P2(gx, Video.BaseHeight)));
                if (o.GuideY is { } gy) Line(W(new P2(0, gy)), W(new P2(Video.BaseWidth, gy)));
            });

        Obs.gs_projection_pop();
        Obs.gs_viewport_pop();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte OnOverlayItem(nint scene, nint item, nint param)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is not OverlayLookup look) return 0;
            var id = Obs.obs_sceneitem_get_id(item);
            if ((id == look.SelId || id == look.HoverId) && Obs.obs_sceneitem_visible(item))
            {
                var f = BoxFrame(item);
                if (!f.IsEmpty)
                {
                    if (id == look.SelId) (look.Sel, look.SelLocked) = (f, Obs.obs_sceneitem_locked(item));
                    else look.Hover = f;
                }
            }
        }
        catch { }
        return 1;
    }
}
