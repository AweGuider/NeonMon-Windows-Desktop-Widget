using System.Drawing.Drawing2D;

namespace NeonMon.UI;

// The bug that marks problem reports: a beetle whose wing line is NeonMon's pulse. Below 18 px the pulse turns muddy,
// so small sizes draw a plain centre line. The drawing fills the box it is given and is centred in it.
internal static class BugIcon
{
    private const float ArtLeft = 2.3f;
    private const float ArtTop = 2.6f;
    private const float ArtSize = 19.4f;

    private static readonly PointF[][] Lines =
    [
        [new(7, 11.5f), new(4, 9.8f)], [new(7, 14.5f), new(3.2f, 14.5f)], [new(7.5f, 17.4f), new(4.7f, 19.7f)],
        [new(17, 11.5f), new(20, 9.8f)], [new(17, 14.5f), new(20.8f, 14.5f)], [new(16.5f, 17.4f), new(19.3f, 19.7f)],
        [new(10, 6.4f), new(8.3f, 3.8f)], [new(14, 6.4f), new(15.7f, 3.8f)]
    ];

    private static readonly PointF[] Pulse =
        [new(7.2f, 15), new(9.3f, 15), new(10.7f, 12), new(13.2f, 17.4f), new(14.6f, 15), new(16.8f, 15)];

    // drawn is how much of the pulse shows, from 0 to 1.
    public static void Draw(Graphics graphics, RectangleF box, Color color, float scale, float drawn = 1)
    {
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TranslateTransform(box.X, box.Y);
        graphics.ScaleTransform(box.Width / ArtSize, box.Height / ArtSize);
        graphics.TranslateTransform(-ArtLeft, -ArtTop);
        using var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        foreach (var line in Lines)
        {
            graphics.DrawLines(pen, line);
        }

        graphics.DrawArc(pen, 9.2f, 6.1f, 5.6f, 5.8f, 180, 180);
        using var body = new GraphicsPath();
        body.AddBezier(7, 13.2f, 7, 10.6f, 8.8f, 9, 12, 9);
        body.AddBezier(12, 9, 15.2f, 9, 17, 10.6f, 17, 13.2f);
        body.AddLine(17, 13.2f, 17, 15.6f);
        body.AddBezier(17, 15.6f, 17, 18.6f, 15, 20.8f, 12, 20.8f);
        body.AddBezier(12, 20.8f, 9, 20.8f, 7, 18.6f, 7, 15.6f);
        body.CloseFigure();
        graphics.DrawPath(pen, body);
        if (box.Width < 18 * scale)
        {
            graphics.DrawLine(pen, 12, 9, 12, 20.8f);
        }
        else
        {
            DrawPulse(graphics, pen, drawn);
        }

        graphics.Restore(state);
    }

    private static void DrawPulse(Graphics graphics, Pen pen, float drawn)
    {
        var total = 0f;
        for (var index = 1; index < Pulse.Length; index++)
        {
            total += Distance(Pulse[index - 1], Pulse[index]);
        }

        var left = total * Math.Clamp(drawn, 0, 1);
        for (var index = 1; index < Pulse.Length && left > 0; index++)
        {
            var (from, to) = (Pulse[index - 1], Pulse[index]);
            var length = Distance(from, to);
            var part = Math.Min(1, left / length);
            graphics.DrawLine(pen, from, new PointF(from.X + (to.X - from.X) * part, from.Y + (to.Y - from.Y) * part));
            left -= length;
        }
    }

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public static Bitmap Render(int size, Color color)
    {
        var bitmap = new Bitmap(size, size);
        using var graphics = Graphics.FromImage(bitmap);
        Draw(graphics, new RectangleF(0, 0, size, size), color, 1);
        return bitmap;
    }
}

// The report item in the tray and pulse menus: the bug, the label and its shortcut. Spaces make room for the bug, so
// the Windows and NeonMon menu styles both place the label the same way.
internal sealed class BugMenuItem : ToolStripMenuItem
{
    private const string Label = "Report a problem…";
    private const int IconSize = 20;
    private const int IconGap = 4;

    public BugMenuItem(string shortcut, EventHandler click)
        : base(Label, null, click)
    {
        ShortcutKeyDisplayString = shortcut;
        AccessibleName = Label;
    }

    private float Scale => (Owner?.DeviceDpi ?? 96) / 96f;

    protected override void OnOwnerChanged(EventArgs args)
    {
        base.OnOwnerChanged(args);
        if (Owner is null)
        {
            return;
        }

        var space = TextRenderer.MeasureText("x x", Font).Width - TextRenderer.MeasureText("xx", Font).Width;
        Text = new string(' ', (int)Math.Round((IconSize + IconGap) * Scale / Math.Max(1, space))) + Label;
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        var size = IconSize * Scale;
        var color = NeonInput.Ice;
        if (Owner?.Renderer is not DarkMenuRenderer)
        {
            color = Color.FromArgb(0, 120, 140);
        }

        BugIcon.Draw(args.Graphics, new RectangleF(TextLeft * Scale, (Height - size) / 2f + 0.5f * Scale, size, size), color, Scale);
    }

    private const float TextLeft = 9;
}
