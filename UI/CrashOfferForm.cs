using System.Globalization;
using System.Runtime.InteropServices;

namespace NeonMon.UI;

internal enum CrashOfferChoice
{
    NotNow,
    Report,
    NeverAgain
}

// Offers to report the last crash. It opens on top without taking the keyboard, once for each crash.
internal sealed class CrashOfferForm : Form
{
    private const int LogicalWidth = 460;
    private const int Edge = 24;
    private const string Heading = "Well, that was not supposed to happen";

    private readonly Image _emoji;
    private readonly string _body;
    private readonly ReportButton _never = new("Don't offer again", false);
    private readonly ReportButton _later = new("Not now", false);
    private readonly ReportButton _report = new("Report", true);
    private readonly List<Font> _fonts = [];
    private Font _headingFont = null!;
    private Font _bodyFont = null!;

    public CrashOfferForm(DateTime crashedAt, Image emoji)
    {
        _emoji = emoji;
        _body = $"NeonMon crashed on {crashedAt.ToString("d MMMM, HH:mm", CultureInfo.InvariantCulture)}. The record is on this PC and nothing has been sent.";
        Text = "NeonMon";
        AccessibleName = Heading;
        AccessibleDescription = _body;
        using (var bitmap = BugIcon.Render(32, NeonInput.Ice))
        {
            var handle = bitmap.GetHicon();
            using var icon = Icon.FromHandle(handle);
            Icon = (Icon)icon.Clone();
            DestroyIcon(handle);
        }

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = NeonInput.Background;
        KeyPreview = true;
        DoubleBuffered = true;
        _never.Click += (_, _) => Choose(CrashOfferChoice.NeverAgain);
        _later.Click += (_, _) => Choose(CrashOfferChoice.NotNow);
        _report.Click += (_, _) => Choose(CrashOfferChoice.Report);
        Controls.AddRange([_never, _later, _report]);
    }

    internal CrashOfferChoice Choice { get; private set; } = CrashOfferChoice.NotNow;

    protected override bool ShowWithoutActivation => true;

    private int Px(float logical) => (int)Math.Round(logical * DeviceDpi / 96f);

    private void Choose(CrashOfferChoice choice)
    {
        Choice = choice;
        Close();
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        var dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        ApplyLayout();
        var area = Screen.FromHandle(Handle).WorkingArea;
        Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs args)
    {
        base.OnDpiChanged(args);
        ApplyLayout();
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.KeyCode == Keys.Escape)
        {
            Close();
        }
    }

    private void ApplyLayout()
    {
        var old = _fonts.ToList();
        _fonts.Clear();
        Font Make(string family, float pixels)
        {
            var font = new Font(family, pixels * DeviceDpi / 96f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fonts.Add(font);
            return font;
        }

        _headingFont = Make("Segoe UI Semibold", 18);
        _bodyFont = Make("Segoe UI", 14);
        ClientSize = new Size(Px(LogicalWidth), Px(170));
        var right = ClientSize.Width - Px(Edge);
        foreach (var button in new[] { _report, _later, _never })
        {
            button.Font = _bodyFont;
            var width = TextRenderer.MeasureText(button.Text, _bodyFont).Width + Px(28);
            button.Bounds = new Rectangle(right - width, ClientSize.Height - Px(Edge + 32), width, Px(32));
            right -= width + Px(8);
        }

        old.ForEach(font => font.Dispose());
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        var left = Px(Edge);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(graphics, Heading, _headingFont, new Point(left, Px(Edge - 4)), NeonInput.Foreground, flags);
        var width = TextRenderer.MeasureText(graphics, Heading, _headingFont, Size.Empty, flags).Width;
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(_emoji, new Rectangle(left + width + Px(6), Px(Edge - 1), Px(20), Px(20)));
        TextRenderer.DrawText(graphics, _body, _bodyFont, new Rectangle(left, Px(Edge + 28), ClientSize.Width - 2 * left, Px(44)), NeonInput.Foreground,
            flags | TextFormatFlags.WordBreak);
    }

    internal void SavePreview(string path)
    {
        Opacity = 0;
        Show();
        Location = new Point(-32000, -32000);
        using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(BackColor);
            OnPaint(new PaintEventArgs(graphics, ClientRectangle));
            foreach (Control control in Controls)
            {
                using var part = new Bitmap(control.Width, control.Height);
                control.DrawToBitmap(part, new Rectangle(Point.Empty, control.Size));
                graphics.DrawImage(part, control.Location);
            }
        }

        bitmap.Save(path);
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fonts.ForEach(font => font.Dispose());
        }

        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
