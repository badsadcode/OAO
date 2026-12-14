using System.Diagnostics;
using OAO.Engine;

namespace OAO;

/// <summary>
/// Turns raw engine counters into the numbers in the status bar: bitrate, dropped frames, CPU, FPS and a
/// one-word stream health. Called once a second.
/// </summary>
public sealed class StatsTracker
{
    private readonly Process _process = Process.GetCurrentProcess();
    private TimeSpan _lastCpu;
    private DateTime _lastTime = DateTime.UtcNow;
    private ulong _lastBytes;

    public object Next(EngineStats s, bool streaming)
    {
        var now = DateTime.UtcNow;
        var seconds = Math.Max(0.001, (now - _lastTime).TotalSeconds);
        _process.Refresh();
        var cpu = _process.TotalProcessorTime;
        var cpuPercent = (cpu - _lastCpu).TotalSeconds / seconds / Environment.ProcessorCount * 100;

        var kbps = streaming && s.StreamBytes >= _lastBytes ? (s.StreamBytes - _lastBytes) * 8 / 1000.0 / seconds : 0;
        _lastCpu = cpu;
        _lastTime = now;
        _lastBytes = streaming ? s.StreamBytes : 0;

        return new
        {
            fps = Math.Round(s.Fps, 1),
            frameTimeMs = Math.Round(s.FrameTimeMs, 2),
            renderLagged = s.RenderLagged,
            cpu = Math.Round(cpuPercent, 1),
            kbps = Math.Round(kbps),
            dropped = s.StreamDropped,
            totalFrames = s.StreamTotal,
            health = Health(streaming, s),
        };
    }

    /// <summary>offline / excellent / good / poor, from dropped-frame ratio and network congestion.</summary>
    public static string Health(bool streaming, EngineStats s)
    {
        if (!streaming) return "offline";
        var droppedPct = s.StreamTotal > 0 ? 100.0 * s.StreamDropped / s.StreamTotal : 0;
        if (droppedPct < 0.5 && s.Congestion < 0.1) return "excellent";
        if (droppedPct < 2 && s.Congestion < 0.4) return "good";
        return "poor";
    }
}
