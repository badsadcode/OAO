using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OAO.Engine;

namespace OAO;

/// <summary>
/// A bare native child window that libobs draws the preview into.
///
/// Why not a WPF control? libobs needs a real HWND with a swap chain, and WPF/WebView2 can't draw on top of a
/// native window ("airspace"). So the web UI tells us where its preview panel is, and we move this window there.
/// Anything the UI wants to show *over* the preview (menus, dialogs) has to hide it first; app.js does that.
///
/// M2b: the window also takes the mouse and keyboard for editing items in the preview, and reports them as events
/// (client pixels). It doesn't know what they mean; MainWindow passes them to the engine.
/// </summary>
internal sealed partial class PreviewHost : IDisposable
{
    public nint Hwnd { get; private set; }

    private const string ClassName = "OAO.Preview";
    private static bool _registered;
    private static readonly Dictionary<nint, PreviewHost> Hosts = [];
    private bool _tracking;

    public event Action<int, int, EditKeys>? MouseDown, MouseMove;
    public event Action<int, int>? DoubleClick;
    public event Action? MouseUp, MouseLeave;
    /// <summary>A key went down while the preview has focus (virtual-key code). Return true if handled.</summary>
    public event Func<int, EditKeys, bool>? KeyDown;
    /// <summary>Something threw inside the window procedure (it must never escape into native code).</summary>
    public event Action<Exception>? Failed;

    /// <summary>The cursor shown over the preview; set after each mouse move.</summary>
    public EditCursor Cursor { get; set; }

    public (uint W, uint H) ClientSize
    {
        get
        {
            GetClientRect(Hwnd, out var r);
            return ((uint)Math.Max(1, r.Right - r.Left), (uint)Math.Max(1, r.Bottom - r.Top));
        }
    }

    public PreviewHost(nint parent)
    {
        Register();
        Hwnd = CreateWindowExW(0, ClassName, "OAO preview", WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
            0, 0, 16, 16, parent, 0, GetModuleHandleW(null), 0);
        if (Hwnd == 0) throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastPInvokeError()}).");
        Hosts[Hwnd] = this;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nint wp, nint lp)
    {
        if (Hosts.TryGetValue(hwnd, out var host))
        {
            try { if (host.Handle(msg, wp, lp) is { } result) return result; }
            catch (Exception ex) { try { host.Failed?.Invoke(ex); } catch { } }
        }
        return DefWindowProcW(hwnd, msg, wp, lp);
    }

    private nint? Handle(uint msg, nint wp, nint lp)
    {
        int X() => (short)(lp & 0xFFFF);
        int Y() => (short)((lp >> 16) & 0xFFFF);
        switch (msg)
        {
            case WM_MOUSEMOVE:
                if (!_tracking)
                {
                    var tme = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = Hwnd };
                    _tracking = TrackMouseEvent(ref tme);
                }
                MouseMove?.Invoke(X(), Y(), Keys());
                return 0;
            case WM_LBUTTONDOWN:
                SetFocus(Hwnd);
                SetCapture(Hwnd);
                MouseDown?.Invoke(X(), Y(), Keys());
                return 0;
            case WM_LBUTTONUP:
                ReleaseCapture(); // → WM_CAPTURECHANGED → MouseUp
                return 0;
            case WM_CAPTURECHANGED:
                MouseUp?.Invoke();
                return 0;
            case WM_LBUTTONDBLCLK:
                DoubleClick?.Invoke(X(), Y());
                return 0;
            case WM_MOUSELEAVE:
                _tracking = false;
                MouseLeave?.Invoke();
                return 0;
            case WM_SETCURSOR when (lp & 0xFFFF) == HTCLIENT:
                SetCursor(LoadCursorW(0, Cursor switch
                {
                    EditCursor.Move => IDC_SIZEALL, EditCursor.SizeWE => IDC_SIZEWE, EditCursor.SizeNS => IDC_SIZENS,
                    EditCursor.SizeNWSE => IDC_SIZENWSE, EditCursor.SizeNESW => IDC_SIZENESW, _ => IDC_ARROW,
                }));
                return 1;
            case WM_KEYDOWN:
                return KeyDown?.Invoke((int)wp, Keys()) == true ? 0 : null;
            case WM_SYSKEYDOWN or WM_SYSKEYUP when (int)wp == VK_MENU:
                return 0; // Alt is our crop modifier; don't let it start the window's menu mode
            default:
                return null;
        }
    }

    private static EditKeys Keys() =>
        (GetKeyState(VK_SHIFT) < 0 ? EditKeys.Shift : 0) |
        (GetKeyState(VK_CONTROL) < 0 ? EditKeys.Ctrl : 0) |
        (GetKeyState(VK_MENU) < 0 ? EditKeys.Alt : 0);

    /// <summary>Moves the window over the preview panel (physical pixels, relative to the parent's client area).</summary>
    public void Place(int x, int y, int w, int h, bool visible)
    {
        if (Hwnd == 0) return;
        var flags = SWP_NOACTIVATE | (visible && w > 0 && h > 0 ? SWP_SHOWWINDOW : SWP_HIDEWINDOW);
        SetWindowPos(Hwnd, HWND_TOP, x, y, Math.Max(1, w), Math.Max(1, h), flags);
    }

    private static unsafe void Register()
    {
        if (_registered) return;
        fixed (char* name = ClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = CS_HREDRAW | CS_VREDRAW | CS_DBLCLKS,
                lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&WndProc,
                hInstance = GetModuleHandleW(null),
                hCursor = LoadCursorW(0, IDC_ARROW),
                hbrBackground = 0, // no background brush: libobs paints every pixel, so no flicker
                lpszClassName = (nint)name,
            };
            if (RegisterClassExW(ref wc) == 0 && Marshal.GetLastPInvokeError() != ERROR_CLASS_ALREADY_EXISTS)
                throw new InvalidOperationException($"RegisterClassEx failed ({Marshal.GetLastPInvokeError()}).");
        }
        _registered = true;
    }

    public void Dispose()
    {
        if (Hwnd != 0)
        {
            Hosts.Remove(Hwnd);
            DestroyWindow(Hwnd);
        }
        Hwnd = 0;
    }

    // ---- Win32
    private const uint WS_CHILD = 0x40000000, WS_CLIPSIBLINGS = 0x04000000, WS_CLIPCHILDREN = 0x02000000;
    private const uint CS_HREDRAW = 0x0002, CS_VREDRAW = 0x0001, CS_DBLCLKS = 0x0008;
    private const uint WM_SETCURSOR = 0x0020, WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105,
        WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203,
        WM_CAPTURECHANGED = 0x0215, WM_MOUSELEAVE = 0x02A3, TME_LEAVE = 0x0002;
    private const int HTCLIENT = 1, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
    private const uint SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040, SWP_HIDEWINDOW = 0x0080;
    private const int ERROR_CLASS_ALREADY_EXISTS = 1410;
    private static readonly nint HWND_TOP = 0, IDC_ARROW = 32512, IDC_SIZENWSE = 32642, IDC_SIZENESW = 32643,
        IDC_SIZEWE = 32644, IDC_SIZENS = 32645, IDC_SIZEALL = 32646;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT
    {
        public uint cbSize, dwFlags;
        public nint hwndTrack;
        public uint dwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName, hIconSm;
    }

    [LibraryImport("user32.dll", SetLastError = true)] private static partial ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] private static partial nint LoadCursorW(nint instance, nint name);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint msg, nint wp, nint lp);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetClientRect(nint hwnd, out RECT rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TrackMouseEvent(ref TRACKMOUSEEVENT tme);
    [LibraryImport("user32.dll")] private static partial nint SetCapture(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ReleaseCapture();
    [LibraryImport("user32.dll")] private static partial nint SetFocus(nint hwnd);
    [LibraryImport("user32.dll")] private static partial nint SetCursor(nint cursor);
    [LibraryImport("user32.dll")] private static partial short GetKeyState(int vk);
}
