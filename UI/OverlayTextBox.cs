using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace NeonMon.UI;

internal enum OverlayTextEnd
{
    // Enter.
    Commit,
    // Esc in a single-line box: throw the edit away.
    Cancel,
    // Esc in a multi-line box: keep the text, and the caller may also close its pulse.
    Escape,
    // Focus moved elsewhere: kept when SaveOnDeactivate is set, thrown away otherwise.
    Deactivated
}

// MaxHeight lets a multi-line box grow with its text up to that many logical px, then scroll. PadX and PadY are the
// logical px between the border and the text.
internal sealed record OverlayTextOptions(
    bool Multiline = false,
    bool SaveOnDeactivate = false,
    HorizontalAlignment Alignment = HorizontalAlignment.Left,
    int MaxLength = 80,
    int MaxHeight = 0,
    string? Placeholder = null,
    int PadX = 6,
    int PadY = 3);

// The pulses are layered windows and cannot host a text box, so typing happens in this small borderless window laid
// over the pulse. It takes focus only while open and gives it back to the window that had it when it closes.
// Enter finishes; Shift+Enter adds a line in a multi-line box.
internal sealed class OverlayTextBox : Form
{
    private static readonly Color Field = Color.FromArgb(6, 17, 26);
    private static readonly Color Ink = Color.FromArgb(224, 246, 249);
    private static readonly Color Cyan = Color.FromArgb(49, 247, 210);

    private readonly TextBox _box;
    private readonly OverlayTextOptions _options;
    private readonly Rectangle _anchor;
    private readonly string _original;
    private nint _previousForeground;
    private bool _done;

    public OverlayTextBox(string text, Rectangle screenBounds, Font font, OverlayTextOptions options)
    {
        _options = options;
        _anchor = screenBounds;
        _original = text;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Field;
        MinimumSize = Size.Empty;
        _box = new TextBox
        {
            Text = text,
            BorderStyle = BorderStyle.None,
            BackColor = Field,
            ForeColor = Ink,
            Font = font,
            TextAlign = options.Alignment,
            MaxLength = options.MaxLength,
            Multiline = options.Multiline,
            WordWrap = options.Multiline,
            AcceptsReturn = false
        };
        _box.KeyDown += HandleKey;
        _box.TextChanged += (_, _) =>
        {
            Changed?.Invoke(_box.Text);
            if (_options.Multiline)
            {
                FitHeight();
            }
        };
        Controls.Add(_box);
        Deactivate += (_, _) => Finish(OverlayTextEnd.Deactivated);
        Shown += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    // Every edit, for callers that autosave; debounce it on the caller's side.
    internal event Action<string>? Changed;

    // Raised once with the final text and how the box was left. Cancel and an unsaved Deactivated pass the original text.
    internal event Action<string, OverlayTextEnd>? Finished;

    internal event Action<int>? HeightChanged;

    internal string Value => _box.Text;

    // Remembers the window that had focus before this one, so closing gives focus back to it.
    internal void ShowOver()
    {
        _previousForeground = GetForegroundWindow();
        Show();
        Activate();
    }

    private float DpiScale => DeviceDpi / 96f;

    private int PadX => (int)Math.Round(_options.PadX * DpiScale);

    private int PadY => (int)Math.Round(_options.PadY * DpiScale);

    protected override void OnLoad(EventArgs args)
    {
        base.OnLoad(args);
        if (_options.Placeholder is { } placeholder && IsHandleCreated)
        {
            const int setCueBanner = 0x1501;
            SendMessage(_box.Handle, setCueBanner, 1, placeholder);
        }

        var height = _options.Multiline
            ? Math.Max(_anchor.Height, MeasuredHeight())
            : Math.Max(_anchor.Height, _box.PreferredHeight + 2 * PadY);
        Bounds = new Rectangle(_anchor.X, _options.Multiline ? _anchor.Y : _anchor.Y + (_anchor.Height - height) / 2, _anchor.Width, height);
        LayoutBox();
    }

    protected override void OnResize(EventArgs args)
    {
        base.OnResize(args);
        LayoutBox();
        using var path = Rounded(new RectangleF(0, 0, Width, Height), 4 * DpiScale);
        Region?.Dispose();
        Region = new Region(path);
        Invalidate();
    }

    private void LayoutBox()
    {
        if (_options.Multiline)
        {
            _box.SetBounds(PadX, PadY, Math.Max(1, Width - 2 * PadX), Math.Max(1, Height - 2 * PadY));
        }
        else
        {
            _box.SetBounds(PadX, (Height - _box.Height) / 2, Math.Max(1, Width - 2 * PadX), _box.Height);
        }
    }

    private int MeasuredHeight()
    {
        var width = Math.Max(1, _anchor.Width - 2 * PadX);
        var text = _box.Text.Length == 0 ? " " : _box.Text + (_box.Text.EndsWith('\n') ? " " : "");
        var size = TextRenderer.MeasureText(text, _box.Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        return size.Height + 2 * PadY;
    }

    // Grows downward with the text up to MaxHeight, then scrolls.
    private void FitHeight()
    {
        var limit = _options.MaxHeight > 0 ? (int)Math.Round(_options.MaxHeight * DpiScale) : int.MaxValue;
        var wanted = Math.Max(_anchor.Height, MeasuredHeight());
        var height = Math.Min(wanted, limit);
        _box.ScrollBars = wanted > limit ? ScrollBars.Vertical : ScrollBars.None;
        if (height != Height)
        {
            Height = height;
            HeightChanged?.Invoke(height);
        }
    }

    private void HandleKey(object? sender, KeyEventArgs args)
    {
        if (args.KeyCode == Keys.Enter && _options.Multiline && args.Shift)
        {
            args.SuppressKeyPress = true;
            var start = _box.SelectionStart;
            _box.SelectedText = Environment.NewLine;
            _box.SelectionStart = start + Environment.NewLine.Length;
            return;
        }

        if (args.KeyCode == Keys.Enter)
        {
            args.SuppressKeyPress = true;
            Finish(OverlayTextEnd.Commit);
        }
        else if (args.KeyCode == Keys.Escape)
        {
            args.SuppressKeyPress = true;
            Finish(_options.Multiline ? OverlayTextEnd.Escape : OverlayTextEnd.Cancel);
        }
    }

    private void Finish(OverlayTextEnd end)
    {
        if (_done)
        {
            return;
        }

        _done = true;
        var keep = end is OverlayTextEnd.Commit or OverlayTextEnd.Escape || (end == OverlayTextEnd.Deactivated && _options.SaveOnDeactivate);
        Finished?.Invoke(keep ? _box.Text : _original, end);
        var previous = _previousForeground;
        BeginInvoke(() =>
        {
            var wasActive = ActiveForm == this;
            Close();
            if (wasActive && previous != nint.Zero)
            {
                SetForegroundWindow(previous);
            }
        });
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4 * DpiScale);
        using var pen = new Pen(Cyan, Math.Max(1f, DpiScale));
        args.Graphics.DrawPath(pen, path);
    }

    private static GraphicsPath Rounded(RectangleF rectangle, float radius)
    {
        var diameter = Math.Min(radius * 2, Math.Min(rectangle.Width, rectangle.Height));
        var path = new GraphicsPath();
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, int message, nint wParam, string lParam);
}
