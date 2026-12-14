using System.Runtime.InteropServices;

namespace OAO;

/// <summary>
/// A bare native child window that libobs draws the preview into.
///
/// Why not a WPF control? libobs needs a real HWND with a swap chain, and WPF/WebView2 can't draw on top of a
/// native window ("airspace"). So the web UI tells us where its preview panel is, and we move this window there.
/// Anything the UI wants to show *over* the preview (menus, dialogs) has to hide it first; app.js does that.
/// </summary>
internal sealed partial class PreviewHost : IDisposable
{
    public nint Hwnd { get; private set; }

    private const string ClassName = "OAO.Preview";
    private static bool _registered;

    public PreviewHost(nint parent)
    {
        Register();
        Hwnd = CreateWindowExW(0, ClassName, "OAO preview", WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
            0, 0, 16, 16, parent, 0, GetModuleHandleW(null), 0);
        if (Hwnd == 0) throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastPInvokeError()}).");
    }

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
        var defProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW");
        fixed (char* name = ClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = CS_HREDRAW | CS_VREDRAW,
                lpfnWndProc = defProc,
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
        if (Hwnd != 0) DestroyWindow(Hwnd);
        Hwnd = 0;
    }

    // ---- Win32
    private const uint WS_CHILD = 0x40000000, WS_CLIPSIBLINGS = 0x04000000, WS_CLIPCHILDREN = 0x02000000;
    private const uint CS_HREDRAW = 0x0002, CS_VREDRAW = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040, SWP_HIDEWINDOW = 0x0080;
    private const int ERROR_CLASS_ALREADY_EXISTS = 1410;
    private static readonly nint HWND_TOP = 0, IDC_ARROW = 32512;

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
}
