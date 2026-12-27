using System.Drawing.Drawing2D;
using System.Drawing.Text;
using NeonMon.Models;

namespace NeonMon.UI;

// A short label beside a pulse that says what just changed there. It never takes focus or clicks and closes itself.
internal sealed class TabNotice : Form
{
    private const int ShownMs = 2200;
    private const int WsExTopmost = 0x00000008;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;

    private static readonly Color Background = Color.FromArgb(7, 16, 21);
    private static readonly Color Foreground = Color.FromArgb(224, 246, 249);
    private static readonly Color Border = Color.FromArgb(150, 49, 247, 210);

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = ShownMs };
    private readonly Font _font;
    private readonly float _scale;
    private readonly bool _moon;

    public TabNotice(string text, bool moon, Rectangle pulse, DockEdge edge, Rectangle area, IReadOnlyList<Rectangle> taken, int dpi)
    {
        _scale = dpi / 96f;
        _moon = moon;
        _font = new Font("Segoe UI", 9f * dpi / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
        Text = text;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Background;
        DoubleBuffered = true;
        var measured = TextRenderer.MeasureText(text, _font, Size.Empty, TextFormatFlags.NoPadding);
        Bounds = Place(new Size(measured.Width + Px(22) + (moon ? Px(18) : 0), measured.Height + Px(12)), pulse, edge, area, taken, Px(8));
        using var path = SettingsForm.RoundedRectangle(new RectangleF(0, 0, Width, Height), Px(7));
        Region = new Region(path);
        _timer.Tick += (_, _) => Close();
    }

    // Beside the pulse, toward the middle of the screen and inside its working area. Labels are wider than a tab, so
    // neighbours on one edge step further in instead of covering each other.
    internal static Rectangle Place(Size size, Rectangle pulse, DockEdge edge, Rectangle area, IReadOnlyList<Rectangle> taken, int gap)
    {
        var place = new Rectangle(edge switch
        {
            DockEdge.Left => pulse.Right + gap,
            DockEdge.Right => pulse.Left - gap - size.Width,
            _ => pulse.Left + (pulse.Width - size.Width) / 2
        }, edge switch
        {
            DockEdge.Top => pulse.Bottom + gap,
            DockEdge.Bottom => pulse.Top - gap - size.Height,
            _ => pulse.Top + (pulse.Height - size.Height) / 2
        }, size.Width, size.Height);
        place.X = Math.Clamp(place.X, area.Left, Math.Max(area.Left, area.Right - size.Width));
        place.Y = Math.Clamp(place.Y, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
        var step = (size.Height + gap / 2) * (edge == DockEdge.Bottom ? -1 : 1);
        for (var tries = 0; tries < taken.Count && taken.Any(place.IntersectsWith); tries++)
        {
            place.Offset(0, step);
        }

        return place;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExTopmost | WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate;
            return parameters;
        }
    }

    protected override void OnShown(EventArgs args)
    {
        base.OnShown(args);
        _timer.Start();
    }

    // Already sized for the pulse's monitor.
    protected override void OnDpiChanged(DpiChangedEventArgs args)
    {
        args.Cancel = true;
        base.OnDpiChanged(args);
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using (var path = SettingsForm.RoundedRectangle(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Px(7)))
        using (var border = new Pen(Border, Math.Max(1f, _scale)))
        {
            graphics.DrawPath(border, path);
        }

        var left = Px(11);
        if (_moon)
        {
            var size = 11 * _scale;
            WidgetForm.DrawMoon(graphics, new RectangleF(left, (Height - size) / 2f, size, size));
            left += Px(18);
        }

        TextRenderer.DrawText(graphics, Text, _font, new Rectangle(left, 0, Width - left, Height), Foreground,
            TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
    }

    private int Px(float value) => (int)Math.Round(value * _scale);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _font.Dispose();
        }

        base.Dispose(disposing);
    }
}
