using OAO.Engine;

namespace OAO.Engine.Tests;

// The engine itself needs Windows + OBS, so these cover the pure logic around it.
public class ObsRuntimeTests
{
    private static string P(params string[] parts) => Path.GetFullPath(Path.Combine(parts));

    [Fact]
    public void Finds_core_module_in_obs33_layout()
    {
        var root = P("obs");
        var files = new HashSet<string> { P("obs", "core", "win-capture", "win-capture.dll") };
        var rt = new ObsRuntime(root, files.Contains, _ => true);

        var loc = rt.Locate("win-capture");

        Assert.NotNull(loc);
        Assert.Equal(P("obs", "core", "win-capture", "win-capture.dll"), loc.BinaryPath);
        Assert.Equal(P("obs", "core", "win-capture", "data"), loc.DataPath);
    }

    [Fact]
    public void Falls_back_to_legacy_obs_plugins_layout()
    {
        var files = new HashSet<string> { P("obs", "obs-plugins", "64bit", "obs-x264.dll") };
        var rt = new ObsRuntime(P("obs"), files.Contains, _ => true);

        var loc = rt.Locate("obs-x264");

        Assert.NotNull(loc);
        Assert.Equal(P("obs", "data", "obs-plugins", "obs-x264"), loc.DataPath);
    }

    [Fact]
    public void Missing_module_is_null()
    {
        var rt = new ObsRuntime(P("obs"), _ => false, _ => true);
        Assert.Null(rt.Locate("obs-browser"));
    }

    [Fact]
    public void Configured_path_wins_then_env_then_app_folder_then_program_files()
    {
        var env = new Dictionary<string, string?> { ["OAO_OBS_PATH"] = "E:/obs-env", ["ProgramFiles"] = "C:/PF", ["ProgramW6432"] = "C:/PF" };
        var roots = ObsRuntime.CandidateRoots("D:/my-obs", "C:/oao", k => env.GetValueOrDefault(k)).ToList();

        Assert.Equal(["D:/my-obs", "E:/obs-env", Path.Combine("C:/oao", "runtime", "obs"), Path.Combine("C:/PF", "obs-studio")], roots);
    }

    [Fact]
    public void Find_picks_first_valid_install()
    {
        var good = P("good");
        var rt = ObsRuntime.Find("bad", "app",
            fileExists: f => f == Path.Combine(good, "bin", "64bit", "obs.dll"),
            dirExists: d => d == Path.Combine(good, "data", "libobs"),
            env: k => k == "OAO_OBS_PATH" ? good : null);

        Assert.NotNull(rt);
        Assert.Equal(good, rt.Root);
    }
}

public class PreviewAndOutputTests
{
    [Theory]
    [InlineData(1920u, 1080u, 1920u, 1080u, 0, 0, 1920, 1080)]   // exact fit
    [InlineData(1920u, 1080u, 1000u, 1000u, 0, 219, 1000, 562)]  // letterbox top/bottom
    [InlineData(1920u, 1080u, 2000u, 500u, 555, 0, 889, 500)]    // pillarbox left/right
    public void Letterbox_keeps_aspect_and_centres(uint bw, uint bh, uint ww, uint wh, int x, int y, int w, int h)
    {
        Assert.Equal((x, y, w, h), ObsPreview.Letterbox(bw, bh, ww, wh));
    }

    [Fact]
    public void Stop_codes_are_human_readable()
    {
        Assert.Contains("stream key", ObsEngine.DescribeStopCode(-3));
        Assert.Contains("disk is full", ObsEngine.DescribeStopCode(-7));
        Assert.EndsWith("(timeout)", ObsEngine.DescribeStopCode(-2, "timeout"));
    }
}
