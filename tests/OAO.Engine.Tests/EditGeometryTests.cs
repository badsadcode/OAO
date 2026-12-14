using OAO.Engine;

namespace OAO.Engine.Tests;

public class EditGeometryTests
{
    private const double Eps = 1e-6;
    private static void Near(double expected, double actual, double eps = Eps) => Assert.InRange(actual, expected - eps, expected + eps);
    private static void Near(P2 expected, P2 actual, double eps = Eps) { Near(expected.X, actual.X, eps); Near(expected.Y, actual.Y, eps); }

    private static readonly Frame Box = new(new P2(100, 100), 400, 200, 0);

    [Fact]
    public void Frame_from_box_transform_reads_size_and_rotation()
    {
        var f = Frame.FromBox(new P2(10, 20), new P2(0, 300), new P2(-150, 0)); // 300×150 turned 90° clockwise
        Near(300, f.W); Near(150, f.H); Near(90, f.Rot);
        Near(new P2(10, 320), f.ToCanvas(300, 0));
    }

    [Fact]
    public void Local_and_canvas_coordinates_round_trip_when_rotated()
    {
        var f = new Frame(new P2(50, 60), 200, 100, 33);
        var p = new P2(123, 456);
        Near(p, f.ToCanvas(f.ToLocal(p).X, f.ToLocal(p).Y));
    }

    [Fact]
    public void Contains_respects_rotation()
    {
        var f = new Frame(new P2(0, 0), 100, 10, 90); // a vertical strip going down from the origin, to the left
        Assert.True(f.Contains(new P2(-5, 50)));
        Assert.False(f.Contains(new P2(50, 5)));
    }

    [Fact]
    public void Hits_the_nearest_handle_within_tolerance()
    {
        Assert.Equal(new Handle(2, 2), EditGeometry.HitHandle(Box, new P2(503, 298), 6));
        Assert.Equal(new Handle(1, 0), EditGeometry.HitHandle(Box, new P2(300, 104), 6));
        Assert.Null(EditGeometry.HitHandle(Box, new P2(300, 200), 6)); // the middle of the body
    }

    [Fact]
    public void Corner_resize_keeps_aspect_and_the_opposite_corner()
    {
        var f = EditGeometry.Resize(Box, new Handle(2, 2), new P2(900, 320), keepAspect: true);
        Near(new P2(100, 100), f.Pos);
        Near(800, f.W); Near(400, f.H); // width grew most, height followed at 2:1
    }

    [Fact]
    public void Free_resize_from_the_top_left_moves_the_corner()
    {
        var f = EditGeometry.Resize(Box, new Handle(0, 0), new P2(150, 50), keepAspect: false);
        Near(new P2(150, 50), f.Pos);
        Near(350, f.W); Near(250, f.H);
    }

    [Fact]
    public void Edge_resize_changes_one_axis_only()
    {
        var f = EditGeometry.Resize(Box, new Handle(1, 2), new P2(999, 400), keepAspect: true);
        Near(new P2(100, 100), f.Pos); Near(400, f.W); Near(300, f.H);
    }

    [Fact]
    public void Resize_never_turns_the_box_inside_out()
    {
        var f = EditGeometry.Resize(Box, new Handle(2, 1), new P2(0, 0), keepAspect: false);
        Near(EditGeometry.MinSize, f.W);
        Near(new P2(100, 100), f.Pos);
    }

    [Fact]
    public void Resize_of_a_rotated_item_keeps_the_anchor_in_place()
    {
        var start = new Frame(new P2(300, 300), 200, 100, 30);
        var anchor = start.ToCanvas(0, 0); // dragging the bottom-right corner: top-left stays
        var f = EditGeometry.Resize(start, new Handle(2, 2), start.ToCanvas(250, 160), keepAspect: false);
        Near(anchor, f.Pos); Near(250, f.W); Near(160, f.H); Near(30, f.Rot);

        var g = EditGeometry.Resize(start, new Handle(0, 0), start.ToCanvas(-50, -20), keepAspect: false);
        Near(start.ToCanvas(200, 100), g.ToCanvas(g.W, g.H)); // bottom-right stays
    }

    [Fact]
    public void Crop_from_the_left_trims_source_pixels_and_moves_the_edge()
    {
        // 1920×1080 source shown at half size (960×540).
        var start = new Frame(new P2(0, 0), 960, 540, 0);
        var (f, c) = EditGeometry.CropDrag(start, new Crop(0, 0, 0, 0), 1920, 1080, new Handle(0, 1), new P2(100, 270));
        Assert.Equal(new Crop(200, 0, 0, 0), c); // 100 canvas px = 200 source px
        Near(new P2(100, 0), f.Pos); Near(860, f.W); Near(540, f.H);
    }

    [Fact]
    public void Crop_can_be_undone_but_not_past_zero_and_keeps_a_pixel()
    {
        var start = new Frame(new P2(100, 0), 860, 540, 0);
        var (_, back) = EditGeometry.CropDrag(start, new Crop(200, 0, 0, 0), 1920, 1080, new Handle(0, 1), new P2(-500, 0));
        Assert.Equal(0, back.Left);
        var (_, all) = EditGeometry.CropDrag(start, new Crop(200, 0, 0, 0), 1920, 1080, new Handle(2, 1), new P2(-9999, 0));
        Assert.Equal(1, 1920 - all.Left - all.Right);
    }

    [Fact]
    public void Snaps_the_nearest_edge_or_centre()
    {
        var (xs, ys) = EditGeometry.Targets(1920, 1080, []);
        // A 400×200 box whose centre is 5 px right of the canvas centre, and top 3 px below the top.
        var (d, gx, gy) = EditGeometry.Snap(new P2(765, 3), new P2(1165, 203), xs, ys, 8);
        Near(-5, d.X); Near(-3, d.Y);
        Assert.Equal(960, gx); Assert.Equal(0, gy);
    }

    [Fact]
    public void Does_not_snap_beyond_tolerance()
    {
        var (xs, ys) = EditGeometry.Targets(1920, 1080, []);
        var (d, gx, gy) = EditGeometry.Snap(new P2(30, 30), new P2(130, 130), xs, ys, 8);
        Assert.Equal(new P2(0, 0), d); Assert.Null(gx); Assert.Null(gy);
    }

    [Fact]
    public void Other_items_are_snap_targets()
    {
        var (xs, _) = EditGeometry.Targets(1920, 1080, [new Frame(new P2(300, 300), 200, 100, 0)]);
        Assert.Contains(300.0, xs); Assert.Contains(400.0, xs); Assert.Contains(500.0, xs);
    }

    [Theory]
    [InlineData(0, 0, 0, EditCursor.SizeNWSE)]
    [InlineData(2, 0, 0, EditCursor.SizeNESW)]
    [InlineData(1, 0, 0, EditCursor.SizeNS)]
    [InlineData(2, 1, 0, EditCursor.SizeWE)]
    [InlineData(2, 1, 90, EditCursor.SizeNS)]
    [InlineData(0, 0, 45, EditCursor.SizeNS)]
    public void Cursor_follows_handle_and_rotation(int hx, int hy, double rot, EditCursor expected) =>
        Assert.Equal(expected, ObsEngine.CursorFor(new Handle(hx, hy), rot));
}
