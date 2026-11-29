using System.Drawing.Drawing2D;

namespace NeonMon.UI;

// Marks a Peek tile or row: one corner of its border lights up, brightest at the corner and fading out along both arms.
internal static class LitCorner
{
    private const int MaxCached = 64;

    // Each corner is a few hundred faded strokes, too slow to redraw every animation frame, so it is drawn once per
    // shape into a bitmap and copied after that. The key keeps the sub-pixel position, so the copy matches a direct draw.
    private static readonly Dictionary<CornerKey, Bitmap> Cache = [];

    private readonly record struct CornerKey(RectangleF Local, float Radius, float Scale, int Argb, bool TopRight, float DownArm, SmoothingMode Smoothing);

    // The down arm can be shorter than the side arm, so a short row's corner does not run into the next row.
    public static void Draw(Graphics graphics, RectangleF bounds, float radius, float scale, Color color, bool topRight, float downArm = 30)
    {
        var arm = 30 * scale;
        var down = Math.Min(arm, downArm * scale);
        var pad = MathF.Ceiling(3 * scale) + 1;
        var left = MathF.Floor((topRight ? bounds.Right - arm : bounds.Left) - pad);
        var top = MathF.Floor(bounds.Top - pad);
        var key = new CornerKey(new RectangleF(bounds.X - left, bounds.Y - top, bounds.Width, bounds.Height), radius, scale, color.ToArgb(), topRight,
            downArm, graphics.SmoothingMode);
        if (!Cache.TryGetValue(key, out var cached))
        {
            if (Cache.Count >= MaxCached)
            {
                foreach (var old in Cache.Values)
                {
                    old.Dispose();
                }

                Cache.Clear();
            }

            var width = (int)MathF.Ceiling(arm + 2 * pad) + 2;
            var height = (int)MathF.Ceiling(down + 2 * pad) + 2;
            cached = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var target = Graphics.FromImage(cached))
            {
                target.SmoothingMode = graphics.SmoothingMode;
                DrawStrokes(target, key.Local, radius, scale, color, topRight, downArm);
            }

            Cache[key] = cached;
        }

        graphics.DrawImageUnscaled(cached, (int)left, (int)top);
    }

    private static void DrawStrokes(Graphics graphics, RectangleF bounds, float radius, float scale, Color color, bool topRight, float downArm)
    {
        var arm = 30 * scale;
        var down = Math.Min(arm, downArm * scale);
        using var path = new GraphicsPath();
        if (topRight)
        {
            path.AddLine(bounds.Right - arm, bounds.Top, bounds.Right - radius, bounds.Top);
            path.AddArc(bounds.Right - 2 * radius, bounds.Top, 2 * radius, 2 * radius, 270, 90);
            path.AddLine(bounds.Right, bounds.Top + radius, bounds.Right, bounds.Top + down);
        }
        else
        {
            path.AddLine(bounds.Left, bounds.Top + down, bounds.Left, bounds.Top + radius);
            path.AddArc(bounds.Left, bounds.Top, 2 * radius, 2 * radius, 180, 90);
            path.AddLine(bounds.Left + radius, bounds.Top, bounds.Left + arm, bounds.Top);
        }

        path.Flatten(null, 0.25f);
        var points = path.PathPoints;
        var corner = new PointF(topRight ? bounds.Right - 5 * scale : bounds.Left + 5 * scale, bounds.Top + 5 * scale);
        var solid = 7 * scale;
        foreach (var (width, alpha) in new[] { (5f * scale, 60), (2f * scale, 255) })
        {
            for (var i = 1; i < points.Length; i++)
            {
                var steps = Math.Max(1, (int)MathF.Ceiling(Distance(points[i - 1], points[i])));
                for (var step = 0; step < steps; step++)
                {
                    var a = Lerp(points[i - 1], points[i], step / (float)steps);
                    var b = Lerp(points[i - 1], points[i], (step + 1) / (float)steps);
                    var middle = Lerp(a, b, 0.5f);
                    var length = Math.Abs(middle.Y - corner.Y) > Math.Abs(middle.X - corner.X) ? down : arm;
                    var fade = Math.Clamp(1 - (Distance(middle, corner) - solid) / Math.Max(1, length - solid), 0, 1);
                    if (fade <= 0)
                    {
                        continue;
                    }

                    using var pen = new Pen(Color.FromArgb((int)(alpha * fade), color), width);
                    graphics.DrawLine(pen, a, b);
                }
            }
        }
    }

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static PointF Lerp(PointF from, PointF to, float t) => new(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
}
