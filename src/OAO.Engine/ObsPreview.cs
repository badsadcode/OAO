using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OAO.Engine.Interop;

namespace OAO.Engine;

/// <summary>
/// Draws the program output into a native window (HWND), letterboxed to keep the canvas aspect ratio.
/// libobs renders on its own graphics thread; this class only creates, resizes and destroys the display.
/// </summary>
public sealed unsafe class ObsPreview : IDisposable
{
    private nint _display;
    private GCHandle _self;
    private readonly uint _baseW, _baseH;
    private readonly ObsEngine? _editor;

    /// <param name="hwnd">A child window that belongs to OAO and is never drawn by anything else.</param>
    /// <param name="editor">Draws the selection, handles and snap guides on top (M2b). Null = plain output.</param>
    public ObsPreview(nint hwnd, uint width, uint height, VideoSettings video, ObsEngine? editor = null, uint backgroundRgb = 0x15131c)
    {
        _editor = editor;
        _baseW = video.BaseWidth;
        _baseH = video.BaseHeight;
        var init = new GsInitData
        {
            Hwnd = hwnd,
            Cx = Math.Max(1, width),
            Cy = Math.Max(1, height),
            NumBackbuffers = 0,
            Format = GsColorFormat.BGRA,
            ZsFormat = GsZStencilFormat.None,
            Adapter = 0,
        };
        _display = Obs.obs_display_create(ref init, backgroundRgb);
        if (_display == 0) throw new InvalidOperationException("Couldn't create the preview display.");
        _self = GCHandle.Alloc(this);
        Obs.obs_display_add_draw_callback(_display, &Draw, GCHandle.ToIntPtr(_self));
    }

    public void Resize(uint width, uint height)
    {
        if (_display != 0) Obs.obs_display_resize(_display, Math.Max(1, width), Math.Max(1, height));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Draw(nint param, uint cx, uint cy)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is not ObsPreview p) return;
            var (x, y, w, h) = Letterbox(p._baseW, p._baseH, cx, cy);
            Obs.gs_viewport_push();
            Obs.gs_projection_push();
            Obs.gs_ortho(0, p._baseW, 0, p._baseH, -100, 100);
            Obs.gs_set_viewport(x, y, w, h);
            Obs.obs_render_main_texture();
            Obs.gs_projection_pop();
            Obs.gs_viewport_pop();
            p._editor?.DrawEditOverlay(cx, cy);
        }
        catch { }
    }

    /// <summary>Largest rectangle with the canvas's aspect ratio that fits the window, centred.</summary>
    public static (int X, int Y, int W, int H) Letterbox(uint baseW, uint baseH, uint winW, uint winH)
    {
        if (baseW == 0 || baseH == 0 || winW == 0 || winH == 0) return (0, 0, (int)winW, (int)winH);
        var scale = Math.Min((double)winW / baseW, (double)winH / baseH);
        var w = (int)Math.Round(baseW * scale);
        var h = (int)Math.Round(baseH * scale);
        return (((int)winW - w) / 2, ((int)winH - h) / 2, w, h);
    }

    public void Dispose()
    {
        if (_display == 0) return;
        Obs.obs_display_remove_draw_callback(_display, &Draw, GCHandle.ToIntPtr(_self));
        Obs.obs_display_destroy(_display);
        _display = 0;
        _self.Free();
    }
}
