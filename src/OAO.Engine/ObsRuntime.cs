using System.Runtime.InteropServices;

namespace OAO.Engine;

/// <summary>Where a libobs module's DLL and data folder live.</summary>
public sealed record ModuleLocation(string Name, string BinaryPath, string DataPath);

/// <summary>
/// Finds an OBS Studio install and works out its folder layout, so OAO can borrow its libobs and plugins.
///
/// OBS 33 moved its bundled plugins ("core modules") to <c>core/&lt;name&gt;/&lt;name&gt;.dll</c>; older versions keep
/// them in <c>obs-plugins/64bit/</c>. We understand both, so OAO keeps working whichever OBS Tom has installed.
///
/// libobs finds its own data (shaders) relative to the <b>current directory</b> (<c>../../data/libobs</c>), so
/// <see cref="Activate"/> sets the working directory to <c>bin/64bit</c>. Yes, really. It's in their FIXMEs too.
/// </summary>
public sealed partial class ObsRuntime
{
    /// <summary>The modules OAO needs. Anything else in the OBS folder is left alone (notably OBS's Qt UI modules).</summary>
    public static readonly string[] WantedModules =
    [
        "win-capture",     // display / window / game capture
        "win-wasapi",      // desktop audio + microphone
        "win-dshow",       // webcams, capture cards
        "image-source",    // images, slideshows, colour sources
        "obs-text",        // GDI+ text
        "text-freetype2",  // FreeType text
        "obs-transitions", // fades, stingers
        "obs-filters",     // colour correction, chroma key, noise suppression…
        "obs-ffmpeg",      // AAC, media source, recording muxer
        "obs-x264",        // CPU H.264
        "obs-nvenc",       // NVIDIA hardware encoding
        "obs-qsv11",       // Intel Quick Sync
        "obs-outputs",     // RTMP(S) output
        "rtmp-services",   // YouTube & co. service definitions
        "obs-browser",     // browser sources (HTML overlays)
    ];

    public string Root { get; }
    public string BinDir => Path.Combine(Root, "bin", "64bit");
    public string ObsDll => Path.Combine(BinDir, "obs.dll");
    public string LibobsDataDir => Path.Combine(Root, "data", "libobs");

    private readonly Func<string, bool> _fileExists;
    private readonly Func<string, bool> _dirExists;

    public ObsRuntime(string root, Func<string, bool>? fileExists = null, Func<string, bool>? dirExists = null)
    {
        Root = Path.GetFullPath(root);
        _fileExists = fileExists ?? File.Exists;
        _dirExists = dirExists ?? Directory.Exists;
    }

    /// <summary>True when this looks like a usable OBS install (obs.dll and libobs data present).</summary>
    public bool IsValid => _fileExists(ObsDll) && _dirExists(LibobsDataDir);

    /// <summary>Folders we look in, in order: an explicit path, $OAO_OBS_PATH, a copy next to OAO, the normal install.</summary>
    public static IEnumerable<string> CandidateRoots(string? configured, string appDir, Func<string, string?>? env = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        if (!string.IsNullOrWhiteSpace(configured)) yield return configured;
        if (env("OAO_OBS_PATH") is { Length: > 0 } fromEnv) yield return fromEnv;
        yield return Path.Combine(appDir, "runtime", "obs");
        foreach (var pf in new[] { env("ProgramFiles"), env("ProgramW6432") }.Where(p => !string.IsNullOrEmpty(p)).Distinct())
            yield return Path.Combine(pf!, "obs-studio");
    }

    public static ObsRuntime? Find(string? configured, string appDir, Func<string, bool>? fileExists = null, Func<string, bool>? dirExists = null, Func<string, string?>? env = null) =>
        CandidateRoots(configured, appDir, env).Select(r => new ObsRuntime(r, fileExists, dirExists)).FirstOrDefault(r => r.IsValid);

    /// <summary>Finds a module in the OBS 33+ layout first, then the older one. Null when it isn't installed.</summary>
    public ModuleLocation? Locate(string name)
    {
        var core = Path.Combine(Root, "core", name);
        var coreDll = Path.Combine(core, name + ".dll");
        if (_fileExists(coreDll)) return new ModuleLocation(name, coreDll, Path.Combine(core, "data"));

        var legacyDll = Path.Combine(Root, "obs-plugins", "64bit", name + ".dll");
        if (_fileExists(legacyDll)) return new ModuleLocation(name, legacyDll, Path.Combine(Root, "data", "obs-plugins", name));

        return null;
    }

    private static bool _activated;

    /// <summary>
    /// Points this process at the OBS install: DLL search path, working directory and the "obs" P/Invoke name.
    /// Call once, before touching anything in <see cref="ObsEngine"/>.
    /// </summary>
    public void Activate()
    {
        if (_activated) return;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("OAO's engine runs on Windows only.");
        if (!IsValid) throw new DirectoryNotFoundException($"No usable OBS install at {Root}");

        // libobs loads plugins with LOAD_LIBRARY_SEARCH_DEFAULT_DIRS, which honours AddDllDirectory (not SetDllDirectory).
        NativeDirs.SetDefaultDllDirectories(NativeDirs.LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
        NativeDirs.AddDllDirectory(BinDir);
        Environment.CurrentDirectory = BinDir;

        var obsDll = ObsDll;
        NativeLibrary.SetDllImportResolver(typeof(ObsRuntime).Assembly, (name, _, _) =>
            name == "obs" ? NativeLibrary.Load(obsDll) : IntPtr.Zero);
        _activated = true;
    }

    private static partial class NativeDirs
    {
        internal const uint LOAD_LIBRARY_SEARCH_DEFAULT_DIRS = 0x00001000;

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetDefaultDllDirectories(uint flags);

        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint AddDllDirectory(string path);
    }
}
