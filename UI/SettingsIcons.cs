using System.Drawing.Drawing2D;
using System.Globalization;
using NeonMon.Models;

namespace NeonMon.UI;

internal enum SettingsIcon
{
    None,
    General,
    Hotkeys,
    Audio,
    System,
    Quota,
    Launcher,
    Notes,
    Focus,
    Support,
    Power,
    Window,
    Code,
    Peek,
    NewNote,
    Switch,
    Bell,
    Mute,
    Monitor,
    Look,
    HiddenTab,
    Values,
    Goal,
    Extras,
    Install,
    Transfer,
    SetUp,
    File,
    Refresh,
    Terminal,
    Help,
    Project,
    Claude,
    Codex,
    Antigravity
}

// Line icons for the Settings list and section headings, drawn on a 20 by 20 grid.
internal static class SettingsIcons
{
    private const float Grid = 20;

    // p line, z closed line, c circle (centre, radius), d dot, r rounded box (x, y, width, height, radius),
    // a arc (centre, radius, start, sweep), b closed curve.
    private static readonly Dictionary<SettingsIcon, string> Shapes = new()
    {
        [SettingsIcon.General] = "p 3 6 5 6;c 7 6 2;p 9 6 17 6;p 3 14 11 14;c 13 14 2;p 15 14 17 14",
        [SettingsIcon.Hotkeys] = "r 2 5 16 10.5 2;d 5.6 8.6;d 8.5 8.6;d 11.5 8.6;d 14.4 8.6;p 6.5 12.2 13.5 12.2",
        [SettingsIcon.Audio] = "z 3 8 6 8 10 4.5 10 15.5 6 12 3 12;a 10.5 10 3 -45 90;a 10.5 10 6 -45 90",
        [SettingsIcon.System] = "r 5 5 10 10 2;r 8.2 8.2 3.6 3.6 0.8;p 8 5 8 2.5;p 12 5 12 2.5;p 8 15 8 17.5;p 12 15 12 17.5;"
            + "p 5 8 2.5 8;p 5 12 2.5 12;p 15 8 17.5 8;p 15 12 17.5 12",
        [SettingsIcon.Quota] = "a 10 11.5 7 180 180;p 3 11.5 3 13.5;p 17 11.5 17 13.5;p 10 11.8 13.4 8;d 10 11.8",
        [SettingsIcon.Launcher] = "r 3 3 6 6 1.5;r 11 3 6 6 1.5;r 3 11 6 6 1.5;r 11 11 6 6 1.5",
        [SettingsIcon.Notes] = "z 4 3 16 3 16 12 11.5 17 4 17;p 11.5 17 11.5 12 16 12;p 7 7 13 7;p 7 10 10.5 10",
        [SettingsIcon.Focus] = "c 10 10 7;c 10 10 3.2;d 10 10",
        [SettingsIcon.Support] = "b 10 16.5 4 12.5 2.8 9.8 2.8 7.4 2.8 5 4.6 3.6 6.4 3.6 8 3.6 9.3 4.5 10 6 "
            + "10.7 4.5 12 3.6 13.6 3.6 15.4 3.6 17.2 5 17.2 7.4 17.2 9.8 16 12.5 10 16.5",
        [SettingsIcon.Power] = "a 10 11 6 -50 280;p 10 3 10 10",
        [SettingsIcon.Window] = "r 3 4 14 12 2;p 3 8 17 8",
        [SettingsIcon.Code] = "p 7 6 3 10 7 14;p 13 6 17 10 13 14",
        [SettingsIcon.Peek] = "b 2.5 10 5 6 7.5 4.8 10 4.8 12.5 4.8 15 6 17.5 10 15 14 12.5 15.2 10 15.2 7.5 15.2 5 14 2.5 10;c 10 10 2.4",
        [SettingsIcon.NewNote] = "r 3.5 3.5 13 13 2;p 10 7 10 13;p 7 10 13 10",
        [SettingsIcon.Switch] = "p 4 7 16 7;p 13 4 16 7 13 10;p 16 13 4 13;p 7 10 4 13 7 16",
        [SettingsIcon.Bell] = "p 4 14 16 14 14.5 12 14.5 8.5;a 10 8.5 4.5 180 180;p 5.5 8.5 5.5 12 4 14;p 8.5 16.8 11.5 16.8",
        [SettingsIcon.Mute] = "b 16.5 11.8 15.4 14.8 12.9 16.8 9.8 16.8 5.9 16.8 3 13.8 3 10 3 6.7 5.2 4 8.2 3.2 7.6 4.3 7.3 5.4 7.3 6.6 7.3 10.2 10 12.7 13.5 12.7 14.6 12.7 15.6 12.4 16.5 11.8",
        [SettingsIcon.Monitor] = "r 3 4 14 9.5 1.5;p 10 13.5 10 16.5;p 7 16.5 13 16.5",
        [SettingsIcon.Look] = "c 10 10 7;p 10 3 10 17;p 10 7 15.8 7;p 10 10 17 10;p 10 13 15.8 13",
        [SettingsIcon.HiddenTab] = "r 3 3 14 14 2;p 13 6.5 13 13.5;p 10.8 8 10.8 12",
        [SettingsIcon.Values] = "p 8 3.5 6.5 16.5;p 13.5 3.5 12 16.5;p 4 7.5 16.5 7.5;p 3.5 12.5 16 12.5",
        [SettingsIcon.Goal] = "p 5 17 5 3.5;z 5 4 15.5 4 13 7.5 15.5 11 5 11",
        [SettingsIcon.Extras] = "z 10 3 12.1 7.4 17 8 13.4 11.3 14.3 16.2 10 13.8 5.7 16.2 6.6 11.3 3 8 7.9 7.4",
        [SettingsIcon.Install] = "p 10 3.5 10 12.5;p 6.5 9 10 12.5 13.5 9;p 4 16.5 16 16.5",
        [SettingsIcon.Transfer] = "p 7 16 7 4;p 4 7 7 4 10 7;p 13 4 13 16;p 10 13 13 16 16 13",
        [SettingsIcon.SetUp] = "p 4 16 12 8;p 14 3 14 7;p 12 5 16 5;p 16 10 16 13;p 14.5 11.5 17.5 11.5",
        [SettingsIcon.File] = "z 5 3 11.5 3 15 6.5 15 17 5 17;p 11.5 3 11.5 6.5 15 6.5",
        [SettingsIcon.Refresh] = "a 8.8 10 5.8 52 308;p 14.6 10 14.6 11.6;p 11.6 8.9 14.6 11.9 17.6 8.9",
        [SettingsIcon.Terminal] = "r 2.5 4 15 12 2;p 6 8 8 10 6 12;p 10 12 13.5 12",
        [SettingsIcon.Help] = "c 10 10 7;a 10 8.3 2.2 190 200;p 10 10.6 10 11.4;d 10 13.8",
        [SettingsIcon.Project] = "z 3.5 3.5 10 3.5 16.5 10 10 16.5 3.5 10;d 7 7"
    };

    private static readonly Dictionary<SettingsIcon, float> Middles = [];

    // The middle of the box is where the middle of the drawn shape goes, not the middle of its grid.
    public static void Draw(Graphics graphics, SettingsIcon icon, RectangleF box, Color color)
    {
        QuotaProvider? provider = icon switch
        {
            SettingsIcon.Claude => QuotaProvider.Claude,
            SettingsIcon.Codex => QuotaProvider.Codex,
            SettingsIcon.Antigravity => QuotaProvider.Gemini,
            _ => null
        };
        if (provider is { } known)
        {
            var previous = graphics.PixelOffsetMode;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            QuotaPulseForm.DrawGlyph(graphics, known, RectangleF.Inflate(box, -box.Width * 0.08f, -box.Height * 0.08f), color.A);
            graphics.PixelOffsetMode = previous;
            return;
        }

        if (!Shapes.TryGetValue(icon, out var shapes))
        {
            return;
        }

        var state = Enter(graphics, box, Middle(icon));
        using var pen = CreatePen(color);
        using var path = OutlineOf(shapes);
        graphics.DrawPath(pen, path);
        using var brush = new SolidBrush(color);
        foreach (var dot in shapes.Split(';').Where(shape => shape[0] == 'd').Select(Numbers))
        {
            graphics.FillEllipse(brush, dot[0] - 1, dot[1] - 1, 2, 2);
        }

        graphics.Restore(state);
    }

    // The heart in the list: a filled heart grows from its middle to the outline as level goes from 0 to 1, scale is its beat.
    public static void DrawHeart(Graphics graphics, RectangleF box, Color line, Color fill, float level, float scale)
    {
        var grow = box.Width * (scale - 1) / 2;
        var middle = Middle(SettingsIcon.Support);
        var state = Enter(graphics, RectangleF.Inflate(box, grow, grow), middle);
        using var path = OutlineOf(Shapes[SettingsIcon.Support]);
        if (level > 0)
        {
            using var inner = (GraphicsPath)path.Clone();
            using var shrink = new Matrix(level, 0, 0, level, Grid / 2 * (1 - level), middle * (1 - level));
            inner.Transform(shrink);
            using var brush = new SolidBrush(fill);
            graphics.FillPath(brush, inner);
        }

        using var pen = CreatePen(line);
        graphics.DrawPath(pen, path);
        graphics.Restore(state);
    }

    private static float Middle(SettingsIcon icon)
    {
        if (!Middles.TryGetValue(icon, out var middle))
        {
            using var path = OutlineOf(Shapes[icon]);
            path.Flatten();
            var bounds = path.GetBounds();
            Middles[icon] = middle = bounds.Y + bounds.Height / 2;
        }

        return middle;
    }

    private static GraphicsState Enter(Graphics graphics, RectangleF box, float middle)
    {
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TranslateTransform(box.X, box.Y);
        graphics.ScaleTransform(box.Width / Grid, box.Height / Grid);
        graphics.TranslateTransform(0, Grid / 2 - middle);
        return state;
    }

    private static Pen CreatePen(Color color) => new(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    private static GraphicsPath OutlineOf(string shapes)
    {
        var path = new GraphicsPath();
        foreach (var shape in shapes.Split(';'))
        {
            var n = Numbers(shape);
            path.StartFigure();
            switch (shape[0])
            {
                case 'p':
                    path.AddLines(Points(n));
                    break;
                case 'z':
                    path.AddPolygon(Points(n));
                    break;
                case 'c':
                    path.AddEllipse(n[0] - n[2], n[1] - n[2], 2 * n[2], 2 * n[2]);
                    break;
                case 'a':
                    path.AddArc(n[0] - n[2], n[1] - n[2], 2 * n[2], 2 * n[2], n[3], n[4]);
                    break;
                case 'r':
                    using (var box = SettingsForm.RoundedRectangle(new RectangleF(n[0], n[1], n[2], n[3]), n[4]))
                    {
                        path.AddPath(box, connect: false);
                    }

                    break;
                case 'b':
                    path.AddBeziers(Points(n));
                    path.CloseFigure();
                    break;
            }
        }

        return path;
    }

    private static float[] Numbers(string shape) => [.. shape[2..].Split(' ').Select(number => float.Parse(number, CultureInfo.InvariantCulture))];

    private static PointF[] Points(float[] numbers) => [.. numbers.Chunk(2).Select(pair => new PointF(pair[0], pair[1]))];
}
