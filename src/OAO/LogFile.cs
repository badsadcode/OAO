using OAO.Engine;

namespace OAO;

/// <summary>
/// One log file per run in %APPDATA%\OAO\logs (the last 10 are kept). When something breaks, this is the file to
/// send Sage. libobs's own lines go in here too, so it reads like an OBS log with OAO's notes mixed in.
/// </summary>
public sealed class LogFile : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly Lock _lock = new();
    public string Path { get; }

    public LogFile()
    {
        var dir = System.IO.Path.Combine(AppSettings.Dir, "logs");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "oao-*.txt").OrderByDescending(f => f).Skip(9))
            try { File.Delete(old); } catch { }
        Path = System.IO.Path.Combine(dir, $"oao-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt");
        _writer = new StreamWriter(Path, append: false) { AutoFlush = true };
    }

    public void Write(LogLevel level, string text)
    {
        var tag = level switch { LogLevel.Error => "error", LogLevel.Warning => "warn ", LogLevel.Debug => "debug", _ => "info " };
        lock (_lock) _writer.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {tag} {text}");
    }

    public void Dispose() { lock (_lock) _writer.Dispose(); }
}
