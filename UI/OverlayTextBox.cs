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
// logical px between the border and the text. Fill keeps the box the size of its bounds instead.
internal sealed record OverlayTextOptions(
    bool Multiline = false,
    bool SaveOnDeactivate = false,
    HorizontalAlignment Alignment = HorizontalAlignment.Left,
    int MaxLength = 80,
    int MaxHeight = 0,
    string? Placeholder = null,
    int PadX = 6,
    int PadY = 3,
    bool SelectAll = true,
    bool Outline = true,
    bool Fill = false);

// The pulses are layered windows and cannot host a text box, so typing happens in this small borderless window laid
// over the pulse. It takes focus only while open and gives it back to the window that had it when it closes.
// Enter finishes; Shift+Enter adds a line in a multi-line box. A multi-line box edits Markdown with live headings.
internal sealed class OverlayTextBox : Form
{
    private static readonly Color Field = Color.FromArgb(6, 17, 26);
    private static readonly Color Ink = Color.FromArgb(224, 246, 249);
    private static readonly Color Cyan = Color.FromArgb(49, 247, 210);

    private readonly TextBoxBase _box;
    private readonly OverlayTextOptions _options;
    private Rectangle _anchor;
    private bool _readOnly;
    private readonly string _original;
    private nint _previousForeground;
    private bool _done;
    private bool _overflow;
    private int _paintedScrollTop = -1;
    private readonly SmoothScroll? _smooth;
    private int _shift;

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
        DoubleBuffered = true;
        _box = options.Multiline
            ? new MarkdownTextBox(text)
            {
                BackColor = Field,
                ForeColor = Ink,
                Font = font,
                MaxLength = options.MaxLength
            }
            : new TextBox
            {
                Text = text,
                BorderStyle = BorderStyle.None,
                BackColor = Field,
                ForeColor = Ink,
                Font = font,
                TextAlign = options.Alignment,
                MaxLength = options.MaxLength,
                AcceptsReturn = false
            };
        if (_box is MarkdownTextBox markdown)
        {
            // Past either end the text box itself slides inside this window, showing the empty field, then springs back.
            _smooth = new SmoothScroll(() => markdown.ScrollTop - _shift, () => markdown.MaxScrollTop, position =>
            {
                var top = Math.Clamp(position, 0, markdown.MaxScrollTop);
                markdown.ScrollTo((int)Math.Round(top));
                var shift = (int)Math.Round(top - position);
                if (shift != _shift)
                {
                    _shift = shift;
                    LayoutBox();
                }

                InvalidateScrollBar();
            });
            markdown.ContentsResized += (_, _) => FitHeight();
            markdown.VScroll += (_, _) => InvalidateScrollBar();
        }

        _box.KeyDown += HandleKey;
        // The Windows scrollbar is never shown; text past MaxHeight scrolls with the wheel and a thin bar shows where.
        _box.KeyUp += (_, _) => InvalidateScrollBar();
        _box.MouseUp += (_, _) => InvalidateScrollBar();
        _box.MouseWheel += (_, args) =>
        {
            if (_box is not MarkdownTextBox markdown)
            {
                return;
            }

            // Two lines a notch, gliding, with up to three lines of give at the text's real top and end.
            _smooth!.Stretch = 3 * _box.Font.Height;
            _smooth.Wheel(-args.Delta / 120f * 2 * _box.Font.Height);
            if (args is HandledMouseEventArgs handled)
            {
                handled.Handled = true;
            }

            InvalidateScrollBar();
        };
        _box.TextChanged += (_, _) =>
        {
            Changed?.Invoke(Value);
            if (_options.Multiline)
            {
                FitHeight();
            }
        };
        Controls.Add(_box);
        Deactivate += (_, _) => Finish(OverlayTextEnd.Deactivated);
        Shown += (_, _) =>
        {
            // Only now: a read-only box refuses the formatting it gets while its text loads.
            _box.ReadOnly = _readOnly;
            _box.Focus();
            if (_readOnly && _box is MarkdownTextBox reader)
            {
                _box.Select(0, 0);
                reader.ScrollToTop();
            }
            else if (_options.SelectAll)
            {
                _box.SelectAll();
            }
            else
            {
                _box.Select(_box.TextLength, 0);
                if (_box is MarkdownTextBox markdown)
                {
                    PlaceView(markdown);
                }
                else
                {
                    _box.ScrollToCaret();
                }
            }
        };
    }

    // The window keeps its own child area out of its paint, so repainting the scroll bar never flashes the text.
    protected override CreateParams CreateParams
    {
        get
        {
            const int clipChildren = 0x02000000;
            var parameters = base.CreateParams;
            parameters.Style |= clipChildren;
            return parameters;
        }
    }

    // After opening: measure the whole text, then show it from the top when it fits, or its end when it does not. Done
    // here, once the window shows, because placing the caret at the end makes the box scroll on its own.
    private void PlaceView(MarkdownTextBox markdown)
    {
        markdown.RequestResize();
        FitHeight();
        if (_overflow)
        {
            markdown.ScrollToEnd();
        }
        else
        {
            markdown.ScrollToTop();
        }

        InvalidateScrollBar(force: true);
    }

    // Repaints only the thin scroll bar, and only when the text has moved.
    private void InvalidateScrollBar(bool force = false)
    {
        if (_box is not MarkdownTextBox { IsHandleCreated: true } markdown || (!force && markdown.ScrollTop == _paintedScrollTop))
        {
            return;
        }

        Invalidate(new Rectangle(Width - PadX, 0, PadX, Height));
    }

    // Every edit, for callers that autosave; debounce it on the caller's side.
    internal event Action<string>? Changed;

    // Raised once with the final text and how the box was left. Cancel and an unsaved Deactivated pass the original text.
    internal event Action<string, OverlayTextEnd>? Finished;

    internal event Action<int>? HeightChanged;

    // Lets the owner act on a key the box does not use, such as Alt+digit; return true when handled.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<Keys, bool>? ShortcutKey { get; set; }

    // Styles a multi-line box's right-click menu like the pulse menus.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<ContextMenuStrip>? StyleMenu
    {
        set
        {
            if (_box is MarkdownTextBox markdown)
            {
                markdown.StyleMenu = value;
            }
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Color TagTint
    {
        set
        {
            if (_box is MarkdownTextBox markdown)
            {
                markdown.TagTint = value;
            }
        }
    }

    // Asked first when the box would end; true keeps it open.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<OverlayTextEnd, bool>? Intercept { get; set; }

    // E in a read-only box.
    internal event Action? EditRequested;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool ReadOnly
    {
        get => _readOnly;
        set
        {
            _readOnly = value;
            if (!Visible)
            {
                return;
            }

            _box.ReadOnly = value;
            (_box as MarkdownTextBox)?.ShowCaret(!value);
        }
    }

    // Starts typing where the reader last clicked, or at the end of the text if nowhere yet.
    internal void BeginEdit()
    {
        ReadOnly = false;
        Activate();
        _box.Focus();
        if (_box.SelectionStart == 0 && _box.SelectionLength == 0)
        {
            _box.Select(_box.TextLength, 0);
            _box.ScrollToCaret();
        }
    }

    internal void SetMarkdown(string markdown) => (_box as MarkdownTextBox)?.SetMarkdown(markdown);

    internal void Place(Rectangle screenBounds)
    {
        if (_anchor == screenBounds)
        {
            return;
        }

        _anchor = screenBounds;
        Bounds = screenBounds;
        if (IsHandleCreated)
        {
            (_box as MarkdownTextBox)?.RequestResize();
            FitHeight();
        }
    }

    internal string Value =>_box is MarkdownTextBox markdown ? markdown.Markdown : _box.Text;

    // Remembers the window that had focus before this one, so closing gives focus back to it.
    internal void ShowOver(IWin32Window? owner = null)
    {
        _previousForeground = GetForegroundWindow();
        Show(owner);
        Activate();
    }

    private float DpiScale => DeviceDpi / 96f;

    private int PadX => (int)Math.Round(_options.PadX * DpiScale);

    private int PadY => (int)Math.Round(_options.PadY * DpiScale);

    protected override void OnLoad(EventArgs args)
    {
        base.OnLoad(args);
        if (_options.Placeholder is { } placeholder && IsHandleCreated && _box is TextBox)
        {
            const int setCueBanner = 0x1501;
            SendMessage(_box.Handle, setCueBanner, 1, placeholder);
        }

        // Multi-line boxes start at the anchor and FitHeight grows them, so the owner hears the height it settles on.
        var height = _options.Multiline ? _anchor.Height : Math.Max(_anchor.Height, _box.PreferredHeight + 2 * PadY);
        Bounds = new Rectangle(_anchor.X, _options.Multiline ? _anchor.Y : _anchor.Y + (_anchor.Height - height) / 2, _anchor.Width, height);
        LayoutBox();
        if (_options.Multiline)
        {
            // A long note opens at MaxHeight and scrolls, the same as when it grows past it while typing.
            (_box as MarkdownTextBox)?.RequestResize();
            FitHeight();
        }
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
            var margin = (_box as MarkdownTextBox)?.TagMargin ?? 0;
            _box.SetBounds(PadX - margin, PadY + _shift, Math.Max(1, Width - 2 * PadX + margin), Math.Max(1, Height - 2 * PadY));
        }
        else
        {
            _box.SetBounds(PadX, (Height - _box.Height) / 2, Math.Max(1, Width - 2 * PadX), _box.Height);
        }
    }

    private int MeasuredHeight() => (_box as MarkdownTextBox)?.ContentHeight + 2 * PadY ?? 0;

    // Grows downward with the text up to MaxHeight, then scrolls.
    private void FitHeight()
    {
        if (_options.Fill)
        {
            _overflow = MeasuredHeight() > _anchor.Height;
            InvalidateScrollBar(force: true);
            if (!_overflow)
            {
                (_box as MarkdownTextBox)?.ScrollToTop();
            }

            return;
        }

        var limit = _options.MaxHeight > 0 ? (int)Math.Round(_options.MaxHeight * DpiScale) : int.MaxValue;
        var wanted = Math.Max(_anchor.Height, MeasuredHeight());
        var height = Math.Min(wanted, limit);
        _overflow = wanted > limit;
        InvalidateScrollBar(force: true);
        if (height != Height)
        {
            Height = height;
            HeightChanged?.Invoke(height);
        }

        // The box can scroll while it is still short, such as when it opens with the caret at the end; once all the text
        // fits, it shows from the top, so nothing is hidden above an empty space.
        if (!_overflow)
        {
            (_box as MarkdownTextBox)?.ScrollToTop();
        }
    }

    private void HandleKey(object? sender, KeyEventArgs args)
    {
        if (args.Alt && ShortcutKey?.Invoke(args.KeyData) == true)
        {
            args.Handled = true;
            args.SuppressKeyPress = true;
            return;
        }

        if (_readOnly && args.KeyCode == Keys.E && args.Modifiers == Keys.None)
        {
            args.SuppressKeyPress = true;
            EditRequested?.Invoke();
            return;
        }

        if (_readOnly && args.KeyCode == Keys.Enter)
        {
            args.SuppressKeyPress = true;
            return;
        }

        if (args.KeyCode == Keys.Enter && _options.Multiline && args.Shift)
        {
            args.SuppressKeyPress = true;
            (_box as MarkdownTextBox)?.NewLine();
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
        if (_done || Intercept?.Invoke(end) == true)
        {
            return;
        }

        _done = true;
        var keep = end is OverlayTextEnd.Commit or OverlayTextEnd.Escape || (end == OverlayTextEnd.Deactivated && _options.SaveOnDeactivate);
        Finished?.Invoke(keep ? Value : _original, end);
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _smooth?.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (_options.Outline)
        {
            using var path = Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4 * DpiScale);
            using var pen = new Pen(Cyan, Math.Max(1f, DpiScale));
            args.Graphics.DrawPath(pen, path);
        }

        DrawScrollIndicator(args.Graphics);
    }

    private void DrawScrollIndicator(Graphics graphics)
    {
        if (!_overflow || _box is not MarkdownTextBox { IsHandleCreated: true } markdown)
        {
            return;
        }

        _paintedScrollTop = markdown.ScrollTop;
        var content = markdown.ContentHeight;
        var visible = Math.Max(1, markdown.ClientSize.Height);
        if (content <= visible)
        {
            return;
        }

        var track = new RectangleF(Width - PadX / 2f - 1.5f * DpiScale, PadY, 3 * DpiScale, Height - 2 * PadY);
        var thumbHeight = Math.Max(16 * DpiScale, track.Height * visible / content);
        var thumbTop = track.Top + (track.Height - thumbHeight) * Math.Clamp(markdown.ScrollTop / (float)(content - visible), 0, 1);
        using var path = Rounded(new RectangleF(track.X, thumbTop, track.Width, thumbHeight), track.Width / 2);
        using var brush = new SolidBrush(Color.FromArgb(180, Cyan));
        graphics.FillPath(brush, path);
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
