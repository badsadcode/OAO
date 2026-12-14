using OAO.Engine;

namespace OAO.Engine.Tests;

public class PathFilterTests
{
    [Fact]
    public void Converts_obs_filters_to_win32()
    {
        Assert.Equal("Images (*.png *.jpg)|*.png;*.jpg|All Files (*.*)|*.*",
            PathFilter.ToWin32("Images (*.png *.jpg);;All Files (*.*)"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_filter_means_all_files(string? filter) =>
        Assert.Equal("All files (*.*)|*.*", PathFilter.ToWin32(filter));

    [Fact]
    public void Entry_without_patterns_falls_back_to_everything() =>
        Assert.Equal("Whatever|*.*", PathFilter.ToWin32("Whatever"));
}

public class SourceKindTests
{
    [Theory]
    [InlineData("monitor_capture", "display")]
    [InlineData("window_capture", "window")]
    [InlineData("game_capture", "game")]
    [InlineData("dshow_input", "camera")]
    [InlineData("image_source", "image")]
    [InlineData("browser_source", "browser")]
    [InlineData("ffmpeg_source", "media")]
    [InlineData("color_source_v3", "color")]
    [InlineData("text_gdiplus_v3", "text")]
    [InlineData("text_ft2_source_v2", "text")]
    public void Known_types_map_to_kinds(string id, string kind) => Assert.Equal(kind, ObsEngine.KindOf(id));
}
