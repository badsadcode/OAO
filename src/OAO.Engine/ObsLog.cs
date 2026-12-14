using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using OAO.Engine.Interop;

namespace OAO.Engine;

public enum LogLevel { Error = 100, Warning = 200, Info = 300, Debug = 400 }

/// <summary>
/// Receives libobs's log (the same lines OBS writes to its log files) and forwards them as plain strings.
/// libobs hands us a printf format plus a va_list, so we let the C runtime do the formatting.
/// </summary>
public static unsafe partial class ObsLog
{
    /// <summary>Raised on libobs's threads. Handlers must be quick and must not call back into libobs.</summary>
    public static event Action<LogLevel, string>? Message;

    internal static void Install() => Obs.base_set_log_handler(&OnLog, 0);

    internal static void Write(LogLevel level, string text) => Message?.Invoke(level, text);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLog(int level, byte* format, nint args, nint param)
    {
        try { Message?.Invoke((LogLevel)level, Format(format, args)); }
        catch { /* never let an exception cross into native code */ }
    }

    private static string Format(byte* format, nint args)
    {
        // On Windows x64 a va_list is just a pointer, so it can be passed twice (measure, then print).
        var len = Crt.__stdio_common_vsprintf(Crt.StandardSnprintfBehavior, null, 0, format, 0, args);
        if (len <= 0) return Marshal.PtrToStringUTF8((nint)format) ?? "";
        var buf = new byte[len + 1];
        fixed (byte* b = buf) Crt.__stdio_common_vsprintf(Crt.StandardSnprintfBehavior, b, (nuint)buf.Length, format, 0, args);
        return Encoding.UTF8.GetString(buf, 0, len);
    }

    private static partial class Crt
    {
        internal const ulong StandardSnprintfBehavior = 2; // _CRT_INTERNAL_PRINTF_STANDARD_SNPRINTF_BEHAVIOR

        // What vsnprintf compiles down to in the Universal CRT (vsnprintf itself is an inline function in the headers).
        [LibraryImport("ucrtbase.dll")]
        internal static partial int __stdio_common_vsprintf(ulong options, byte* buffer, nuint count, byte* format, nint locale, nint args);
    }
}
