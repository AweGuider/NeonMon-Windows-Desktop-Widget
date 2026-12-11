using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using NeonMon.Models;

namespace NeonMon.UI;

// The full task beside a Focus card: title, date, first step, the note it lives in and its subtasks. A frosted glass
// card: on Windows 11 the system blurs what lies behind it; elsewhere it falls back to the same tint without blur.
// It never takes focus or clicks.
internal sealed class FocusCardOverlay : Form
{
    private const int LogicalWidth = 300;
    private const int PadX = 14;
    private const int PadTop = 12;
    private const int PadBottom = 10;
    private const int Indent = 14;

    private static readonly Color BodyText = Color.FromArgb(214, 230, 234);
    private static readonly Color TitleText = Color.FromArgb(224, 246, 249);
    private static readonly Color Ice = Color.FromArgb(117, 241, 255);
    private static readonly Color Muted = Color.FromArgb(150, 182, 190);
    private static readonly Color DoneText = Color.FromArgb(132, 158, 165);
    private static readonly Color Hint = Color.FromArgb(122, 152, 160);
    private static readonly Color Hot = Color.FromArgb(255, 92, 122);

    private FocusCard? _card;
    private (string Text, bool Hot)? _chip;
    private int _dpi = 96;
    private bool _glass;

    public FocusCardOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.Black;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int toolWindow = 0x00000080;
            const int topmost = 0x00000008;
            const int noActivate = 0x08000000;
            var parameters = base.CreateParams;
            parameters.ExStyle |= toolWindow | topmost | noActivate;
            return parameters;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Glass => _glass;

    // Places the overlay beside the pulse on the side with more room, level with the card, inside the monitor.
    internal void ShowFor(FocusCard card, (string Text, bool Hot)? chip, Rectangle cardOnScreen, Rectangle pulseOnScreen, int dpi)
    {
        _card = card;
        _chip = chip;
        _dpi = dpi;
        var size = new Size(Px(LogicalWidth), Measure());
        var area = Screen.FromRectangle(pulseOnScreen).WorkingArea;
        var gap = Px(8);
        var left = pulseOnScreen.Left - area.Left >= area.Right - pulseOnScreen.Right
            ? pulseOnScreen.Left - gap - size.Width
            : pulseOnScreen.Right + gap;
        var top = Math.Clamp(cardOnScreen.Top, area.Top + gap, Math.Max(area.Top + gap, area.Bottom - gap - size.Height));
        Bounds = new Rectangle(Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - size.Width)), top, size.Width, size.Height);
        if (!Visible)
        {
            Show();
        }

        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        int on = 1, round = 2, acrylic = 3, border = ColorRef(Color.FromArgb(56, 76, 82));
        _ = DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 34, ref border, sizeof(int));
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        _glass = Environment.OSVersion.Version.Build >= 22621
            && DwmExtendFrameIntoClientArea(Handle, ref margins) == 0
            && DwmSetWindowAttribute(Handle, 38, ref acrylic, sizeof(int)) == 0;
    }

    protected override void WndProc(ref Message message)
    {
        const int hitTest = 0x0084;
        const int transparent = -1;
        if (message.Msg == hitTest)
        {
            message.Result = transparent;
            return;
        }

        base.WndProc(ref message);
    }

    protected override void OnPaintBackground(PaintEventArgs args)
    {
    }

    // Drawn into a premultiplied bitmap and copied with its alpha, so the system blur shows through the tint.
    protected override void OnPaint(PaintEventArgs args)
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        using var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            Draw(graphics, _glass ? 172 : 242);
        }

        var target = args.Graphics.GetHdc();
        var source = CreateCompatibleDC(target);
        var handle = bitmap.GetHbitmap(Color.FromArgb(0));
        var previous = SelectObject(source, handle);
        BitBlt(target, 0, 0, Width, Height, source, 0, 0, 0x00CC0020);
        SelectObject(source, previous);
        DeleteObject(handle);
        DeleteDC(source);
        args.Graphics.ReleaseHdc(target);
    }

    // Also used for renders: the card on a dark tint with no blur behind it.
    internal Bitmap Render(FocusCard card, (string Text, bool Hot)? chip, int dpi, Image? behind)
    {
        _card = card;
        _chip = chip;
        _dpi = dpi;
        var bitmap = new Bitmap(Px(LogicalWidth), Measure(), PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        if (behind is not null)
        {
            graphics.DrawImage(behind, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
        }

        Draw(graphics, behind is null ? 242 : 172);
        return bitmap;
    }

    private int Px(float logical) => (int)Math.Round(logical * _dpi / 96f);

    private Font MakeFont(float points, FontStyle style = FontStyle.Regular) => new("Segoe UI", points * _dpi / 72f, style, GraphicsUnit.Pixel);

    private IEnumerable<(string Text, Font Font, Color Color, int Indent, bool Box, bool Done, int Space)> Lines()
    {
        if (_card is null)
        {
            yield break;
        }

        if (_card.Step is { Length: > 0 } step)
        {
            yield return ("→ " + step, MakeFont(9.4f), Ice, 0, false, false, Px(6));
        }

        if (_card.Note is { Length: > 0 } note)
        {
            yield return ("in " + note, MakeFont(8.6f), Muted, 0, false, false, Px(2));
        }

        if (_card.Subtasks.Count == 0)
        {
            yield break;
        }

        var (shown, more, earlier) = FocusSubtaskView.Pick(_card.Subtasks);
        var first = Px(17);
        if (earlier > 0)
        {
            yield return ($"{earlier} earlier done", MakeFont(8.6f), Muted, 0, false, false, first);
            first = Px(3);
        }

        foreach (var index in shown)
        {
            var subtask = _card.Subtasks[index];
            yield return (subtask.Text, MakeFont(9.4f, subtask.IsDone ? FontStyle.Strikeout : FontStyle.Regular), subtask.IsDone ? DoneText : BodyText,
                Math.Clamp(subtask.Depth, 0, 3) * Px(Indent), true, subtask.IsDone, first);
            first = Px(2);
        }

        if (more > 0)
        {
            yield return ($"+{more} more open", MakeFont(8.6f, FontStyle.Italic), Muted, 0, false, false, Px(3));
        }
    }

    private int Measure()
    {
        using var bitmap = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(bitmap);
        return Arrange(graphics, null);
    }

    private void Draw(Graphics graphics, int tint)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (var brush = new SolidBrush(Color.FromArgb(tint, 9, 20, 26)))
        {
            graphics.FillRectangle(brush, graphics.VisibleClipBounds);
        }

        Arrange(graphics, graphics);
    }

    // Measures, and draws when given a target. Returns the height.
    private int Arrange(Graphics measure, Graphics? draw)
    {
        if (_card is null)
        {
            return Px(40);
        }

        var width = Px(LogicalWidth) - 2 * Px(PadX);
        var format = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.Word };
        var y = (float)Px(PadTop);
        using (var titleFont = MakeFont(10.2f, FontStyle.Bold))
        using (var chipFont = new Font("Consolas", 7.9f * _dpi / 72f, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            var chipWidth = _chip is { } chip ? measure.MeasureString(chip.Text, chipFont, PointF.Empty, format).Width + Px(10) : 0;
            var titleSize = measure.MeasureString(_card.Title, titleFont, (int)(width - chipWidth), format);
            if (draw is not null)
            {
                using var titleBrush = new SolidBrush(TitleText);
                draw.DrawString(_card.Title, titleFont, titleBrush, new RectangleF(Px(PadX), y, width - chipWidth, titleSize.Height + 1), format);
                if (_chip is { } shownChip)
                {
                    using var chipBrush = new SolidBrush(shownChip.Hot ? Hot : Muted);
                    draw.DrawString(shownChip.Text, chipFont, chipBrush, Px(PadX) + width - chipWidth + Px(10), y + Px(2), format);
                }
            }

            y += titleSize.Height;
        }

        foreach (var (text, font, color, indent, box, done, space) in Lines())
        {
            using (font)
            {
                y += space;
                var left = Px(PadX) + indent + (box ? Px(16) : 0);
                var size = measure.MeasureString(text, font, width - (left - Px(PadX)), format);
                if (draw is not null)
                {
                    if (box)
                    {
                        var square = new RectangleF(Px(PadX) + indent, y + (font.Height - Px(9)) / 2f + 1, Px(9), Px(9));
                        using var path = Rounded(square, Px(2));
                        if (done)
                        {
                            using var fill = new SolidBrush(Color.FromArgb(61, 89, 96));
                            draw.FillPath(fill, path);
                        }
                        else
                        {
                            using var pen = new Pen(Color.FromArgb(93, 125, 134), Math.Max(1, _dpi / 96f));
                            draw.DrawPath(pen, path);
                        }
                    }

                    using var brush = new SolidBrush(color);
                    draw.DrawString(text, font, brush, new RectangleF(left, y, size.Width + 1, size.Height + 1), format);
                }

                y += size.Height;
            }
        }

        using (var hintFont = MakeFont(7.9f))
        {
            y += Px(8);
            if (draw is not null)
            {
                using var brush = new SolidBrush(Hint);
                draw.DrawString("Click to open in Obsidian", hintFont, brush, Px(PadX), y, format);
            }

            y += hintFont.Height;
        }

        return (int)Math.Ceiling(y) + Px(PadBottom);
    }

    private static GraphicsPath Rounded(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint item);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, int operation);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);
}
