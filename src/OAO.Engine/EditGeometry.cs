namespace OAO.Engine;

/// <summary>A point or vector in canvas pixels.</summary>
public readonly record struct P2(double X, double Y)
{
    public static P2 operator +(P2 a, P2 b) => new(a.X + b.X, a.Y + b.Y);
    public static P2 operator -(P2 a, P2 b) => new(a.X - b.X, a.Y - b.Y);
    public static P2 operator *(P2 a, double k) => new(a.X * k, a.Y * k);
    public double Length => Math.Sqrt(X * X + Y * Y);
}

/// <summary>Pixels cropped off each side of a source (source pixels, like obs_sceneitem_crop).</summary>
public readonly record struct Crop(int Left, int Top, int Right, int Bottom);

/// <summary>
/// One of the 9 grab points of an item box: X and Y are 0 (left/top), 1 (middle) or 2 (right/bottom).
/// (1, 1) is the body, which moves the item instead of resizing it.
/// </summary>
public readonly record struct Handle(int X, int Y)
{
    public static readonly Handle Body = new(1, 1);
    public bool IsCorner => X != 1 && Y != 1;
    public static IEnumerable<Handle> All()
    {
        for (var y = 0; y < 3; y++)
            for (var x = 0; x < 3; x++)
                if (x != 1 || y != 1) yield return new Handle(x, y);
    }
}

/// <summary>
/// What an item looks like on the canvas: its top-left corner, displayed size and rotation (degrees, clockwise,
/// around the top-left corner, like an OBS item with top-left alignment).
/// </summary>
public readonly record struct Frame(P2 Pos, double W, double H, double Rot)
{
    private double Rad => Rot * Math.PI / 180;

    /// <summary>A point given in the item's own (unrotated) coordinates, on the canvas.</summary>
    public P2 ToCanvas(double lx, double ly)
    {
        double c = Math.Cos(Rad), s = Math.Sin(Rad);
        return new P2(Pos.X + lx * c - ly * s, Pos.Y + lx * s + ly * c);
    }

    /// <summary>A canvas point in the item's own (unrotated) coordinates.</summary>
    public P2 ToLocal(P2 p)
    {
        double c = Math.Cos(Rad), s = Math.Sin(Rad), dx = p.X - Pos.X, dy = p.Y - Pos.Y;
        return new P2(dx * c + dy * s, -dx * s + dy * c);
    }

    public P2 HandlePoint(Handle h) => ToCanvas(W * h.X / 2, H * h.Y / 2);

    public bool Contains(P2 p)
    {
        var l = ToLocal(p);
        return l.X >= 0 && l.Y >= 0 && l.X <= W && l.Y <= H;
    }

    /// <summary>Corners clockwise from the top-left.</summary>
    public P2[] Corners => [ToCanvas(0, 0), ToCanvas(W, 0), ToCanvas(W, H), ToCanvas(0, H)];

    /// <summary>Axis-aligned bounding box (min, max) — what snapping uses.</summary>
    public (P2 Min, P2 Max) Aabb
    {
        get
        {
            var c = Corners;
            return (new P2(c.Min(p => p.X), c.Min(p => p.Y)), new P2(c.Max(p => p.X), c.Max(p => p.Y)));
        }
    }

    public bool IsEmpty => W < 0.5 || H < 0.5;

    /// <summary>From libobs's box transform: origin and the images of the unit X and Y axes.</summary>
    public static Frame FromBox(P2 origin, P2 axisX, P2 axisY) =>
        new(origin, axisX.Length, axisY.Length, Math.Atan2(axisX.Y, axisX.X) * 180 / Math.PI);
}

/// <summary>The maths of editing items in the preview. Pure functions, so they can be tested without libobs.</summary>
public static class EditGeometry
{
    public const double MinSize = 2;

    /// <summary>The resize handle under a canvas point, if any. <paramref name="tolerance"/> is in canvas pixels.</summary>
    public static Handle? HitHandle(Frame f, P2 p, double tolerance)
    {
        Handle? best = null;
        var bestD = double.MaxValue;
        foreach (var h in Handle.All())
        {
            var hp = f.HandlePoint(h);
            var d = Math.Max(Math.Abs(hp.X - p.X), Math.Abs(hp.Y - p.Y));
            if (d <= tolerance && d < bestD) (best, bestD) = (h, d);
        }
        return best;
    }

    /// <summary>
    /// Drags handle <paramref name="h"/> of <paramref name="start"/> to <paramref name="mouse"/>; the opposite side stays put.
    /// Corners keep the aspect ratio when <paramref name="keepAspect"/> is set. The box never flips inside out.
    /// </summary>
    public static Frame Resize(Frame start, Handle h, P2 mouse, bool keepAspect)
    {
        var m = start.ToLocal(mouse);
        double x0 = 0, y0 = 0, x1 = start.W, y1 = start.H;
        if (h.X == 0) x0 = Math.Min(m.X, x1 - MinSize);
        if (h.X == 2) x1 = Math.Max(m.X, MinSize);
        if (h.Y == 0) y0 = Math.Min(m.Y, y1 - MinSize);
        if (h.Y == 2) y1 = Math.Max(m.Y, MinSize);

        if (keepAspect && h.IsCorner && start.W > 0 && start.H > 0)
        {
            double w = x1 - x0, hh = y1 - y0, ratio = start.W / start.H;
            if (w / start.W > hh / start.H) hh = w / ratio; else w = hh * ratio;
            if (h.X == 0) x0 = x1 - w; else x1 = x0 + w;
            if (h.Y == 0) y0 = y1 - hh; else y1 = y0 + hh;
        }
        return new Frame(start.ToCanvas(x0, y0), x1 - x0, y1 - y0, start.Rot);
    }

    /// <summary>
    /// Alt+drag: moves edges by cropping the source instead of scaling it. <paramref name="sourceW"/>/<paramref name="sourceH"/>
    /// are the uncropped source size. Crop never goes negative and at least one source pixel stays visible.
    /// </summary>
    public static (Frame Frame, Crop Crop) CropDrag(Frame start, Crop crop, uint sourceW, uint sourceH, Handle h, P2 mouse)
    {
        int visW = (int)sourceW - crop.Left - crop.Right, visH = (int)sourceH - crop.Top - crop.Bottom;
        if (visW <= 0 || visH <= 0 || start.IsEmpty) return (start, crop);
        double sx = start.W / visW, sy = start.H / visH; // canvas px per source px
        var m = start.ToLocal(mouse);
        int l = crop.Left, t = crop.Top, r = crop.Right, b = crop.Bottom;
        if (h.X == 0) l = Math.Clamp(crop.Left + (int)Math.Round(m.X / sx), 0, (int)sourceW - r - 1);
        if (h.X == 2) r = Math.Clamp(crop.Right + (int)Math.Round((start.W - m.X) / sx), 0, (int)sourceW - l - 1);
        if (h.Y == 0) t = Math.Clamp(crop.Top + (int)Math.Round(m.Y / sy), 0, (int)sourceH - b - 1);
        if (h.Y == 2) b = Math.Clamp(crop.Bottom + (int)Math.Round((start.H - m.Y) / sy), 0, (int)sourceH - t - 1);

        // Left/top crop moves the visible box's corner; right/bottom only shrinks it.
        double x0 = (l - crop.Left) * sx, y0 = (t - crop.Top) * sy;
        var w = ((int)sourceW - l - r) * sx;
        var hh = ((int)sourceH - t - b) * sy;
        return (new Frame(start.ToCanvas(x0, y0), w, hh, start.Rot), new Crop(l, t, r, b));
    }

    /// <summary>
    /// Snaps a box (min/max) to the nearest of the target lines within <paramref name="tolerance"/>: its left, centre or
    /// right to an X target, and its top, middle or bottom to a Y target. Returns the correction and the lines it snapped to.
    /// </summary>
    public static (P2 Delta, double? GuideX, double? GuideY) Snap(P2 min, P2 max, IReadOnlyList<double> xs, IReadOnlyList<double> ys, double tolerance)
    {
        var (dx, gx) = Nearest([min.X, (min.X + max.X) / 2, max.X], xs, tolerance);
        var (dy, gy) = Nearest([min.Y, (min.Y + max.Y) / 2, max.Y], ys, tolerance);
        return (new P2(dx, dy), gx, gy);
    }

    /// <summary>Snaps a single coordinate (a dragged edge) to the nearest target.</summary>
    public static (double Value, double? Guide) SnapValue(double v, IReadOnlyList<double> targets, double tolerance)
    {
        var (d, g) = Nearest([v], targets, tolerance);
        return (v + d, g);
    }

    private static (double Delta, double? Guide) Nearest(double[] edges, IReadOnlyList<double> targets, double tolerance)
    {
        double best = tolerance + 1e-9, delta = 0;
        double? guide = null;
        foreach (var e in edges)
            foreach (var t in targets)
            {
                var d = Math.Abs(t - e);
                if (d < best) (best, delta, guide) = (d, t - e, t);
            }
        return (delta, guide);
    }

    /// <summary>Snap lines a box can stick to: the canvas edges and centre, plus other items' edges and centres.</summary>
    public static (List<double> Xs, List<double> Ys) Targets(double canvasW, double canvasH, IEnumerable<Frame> others)
    {
        List<double> xs = [0, canvasW / 2, canvasW], ys = [0, canvasH / 2, canvasH];
        foreach (var f in others)
        {
            var (min, max) = f.Aabb;
            xs.AddRange([min.X, (min.X + max.X) / 2, max.X]);
            ys.AddRange([min.Y, (min.Y + max.Y) / 2, max.Y]);
        }
        return (xs, ys);
    }
}
