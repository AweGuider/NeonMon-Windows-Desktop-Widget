using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace NeonMon.UI;

// Short motions on the UI thread. A timer exists only while something moves, and nothing moves when Windows
// animations are off.
internal static class Motion
{
    [ThreadStatic] private static bool _off;

    public static bool Enabled => !_off && SmoothScroll.AnimationsEnabled();

    public static IDisposable Off()
    {
        _off = true;
        return new Restore();
    }

    public static float Glide(float progress) => 1 - MathF.Pow(1 - progress, 4);

    public static float Spring(float progress)
    {
        const float overshoot = 1.9f;
        var back = progress - 1;
        return 1 + (overshoot + 1) * back * back * back + overshoot * back * back;
    }

    public static void Run(Control owner, int milliseconds, Action<float> step, Action? done = null)
    {
        if (!Enabled || !owner.IsHandleCreated)
        {
            step(1);
            done?.Invoke();
            return;
        }

        var started = Environment.TickCount64;
        var timer = new System.Windows.Forms.Timer { Interval = 15 };
        step(0);
        void Stop() => timer.Dispose();
        timer.Tick += (_, _) =>
        {
            if (owner.IsDisposed)
            {
                Stop();
                return;
            }

            var progress = Math.Min(1f, (Environment.TickCount64 - started) / (float)milliseconds);
            step(progress);
            if (progress >= 1)
            {
                Stop();
                done?.Invoke();
            }
        };
        timer.Start();
    }

    private sealed class Restore : IDisposable
    {
        public void Dispose() => _off = false;
    }
}

internal abstract class ReportControl : Control
{
    protected ReportControl(string text)
    {
        Text = text;
        DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.StandardDoubleClick, false);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleName = text;
    }

    protected bool Hover { get; private set; }

    protected float Grow { get; private set; } = 1;

    protected float Scaling => DeviceDpi / 96f;

    protected void Pop(float from, int milliseconds, Func<float, float> ease) => Motion.Run(this, milliseconds, progress =>
    {
        Grow = from + (1 - from) * ease(progress);
        Invalidate();
    });

    protected override void OnMouseEnter(EventArgs args)
    {
        base.OnMouseEnter(args);
        Hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        base.OnMouseLeave(args);
        Hover = false;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs args)
    {
        base.OnGotFocus(args);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs args)
    {
        base.OnLostFocus(args);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.KeyCode is Keys.Enter or Keys.Space && !args.Control)
        {
            args.Handled = true;
            OnClick(EventArgs.Empty);
        }
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new ReportAccessibleObject(this);

    protected virtual bool? IsChecked => null;

    protected Graphics Prepare(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (Grow != 1)
        {
            graphics.TranslateTransform(Width / 2f, Height / 2f);
            graphics.ScaleTransform(Math.Min(1, Grow), Math.Min(1, Grow));
            graphics.TranslateTransform(-Width / 2f, -Height / 2f);
        }

        return graphics;
    }

    protected GraphicsPath Outline(float radius = 6) =>
        NeonInput.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), radius * Scaling);

    protected void DrawFocus(Graphics graphics)
    {
        if (!Focused || !ShowFocusCues)
        {
            return;
        }

        using var path = Outline();
        using var pen = new Pen(NeonInput.Ice, 2 * Scaling);
        graphics.DrawPath(pen, path);
    }

    private sealed class ReportAccessibleObject(ReportControl owner) : ControlAccessibleObject(owner)
    {
        public override AccessibleStates State => base.State | (owner.IsChecked == true ? AccessibleStates.Checked : AccessibleStates.None);

        public override string DefaultAction => "Press";

        public override void DoDefaultAction() => owner.OnClick(EventArgs.Empty);
    }
}

// One button a page is filled; the rest are outlines.
internal sealed class ReportButton(string text, bool primary) : ReportControl(text)
{
    protected override void OnMouseDown(MouseEventArgs args)
    {
        base.OnMouseDown(args);
        Pop(0.96f, 140, Motion.Glide);
    }

    protected override void OnEnabledChanged(EventArgs args)
    {
        base.OnEnabledChanged(args);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = Prepare(args);
        using var path = Outline();
        var color = primary ? NeonInput.Cyan : NeonInput.Muted;
        if (primary)
        {
            using var fill = new SolidBrush(Color.FromArgb(Enabled ? Hover ? 225 : 255 : 80, color));
            graphics.FillPath(fill, path);
        }
        else
        {
            if (Hover)
            {
                using var fill = new SolidBrush(Color.FromArgb(30, color));
                graphics.FillPath(fill, path);
            }

            using var pen = new Pen(Color.FromArgb(Enabled ? 150 : 70, color), Math.Max(1, Scaling));
            graphics.DrawPath(pen, path);
        }

        var ink = primary ? Color.FromArgb(4, 33, 28) : Enabled ? NeonInput.Foreground : NeonInput.Muted;
        TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        DrawFocus(graphics);
    }
}

internal sealed class ReportLink(string text) : ReportControl(text)
{
    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = Prepare(args);
        TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, Hover ? NeonInput.Foreground : NeonInput.Ice,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        DrawFocus(graphics);
    }
}

internal sealed class ReportChip : ReportControl
{
    private const int IconSize = 15;
    private const int IconGap = 4;

    private readonly SettingsIcon _icon;
    private bool _checked;

    public ReportChip(string text, bool selected, SettingsIcon icon = SettingsIcon.None)
        : base(text)
    {
        _icon = icon;
        _checked = selected;
        AccessibleRole = AccessibleRole.RadioButton;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _checked;
        set
        {
            if (_checked == value)
            {
                return;
            }

            _checked = value;
            if (value)
            {
                Pop(0.9f, 220, Motion.Spring);
            }

            Invalidate();
        }
    }

    protected override bool? IsChecked => _checked;

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = Prepare(args);
        using var path = Outline();
        if (_checked || Hover)
        {
            using var fill = new SolidBrush(Color.FromArgb(_checked ? 32 : 18, NeonInput.Cyan));
            graphics.FillPath(fill, path);
        }

        using var pen = new Pen(_checked ? NeonInput.Cyan : Color.FromArgb(128, NeonInput.Muted), Math.Max(1, Scaling));
        graphics.DrawPath(pen, path);
        var text = ClientRectangle;
        if (_icon != SettingsIcon.None)
        {
            var size = IconSize * Scaling;
            var room = size + IconGap * Scaling;
            var width = TextRenderer.MeasureText(graphics, Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            SettingsIcons.Draw(graphics, _icon, new RectangleF((Width - width - room) / 2f, (Height - size) / 2f, size, size),
                _checked ? NeonInput.Cyan : NeonInput.Ice);
            text.X += (int)Math.Round(room / 2);
        }

        TextRenderer.DrawText(graphics, Text, Font, text, NeonInput.Foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        DrawFocus(graphics);
    }
}

internal sealed class ReportCheck : ReportControl
{
    private bool _checked;
    private float _tick = 1;

    public ReportCheck(string text, bool selected)
        : base(text)
    {
        _checked = selected;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    public bool Selected => _checked;

    protected override bool? IsChecked => _checked;

    protected override void OnClick(EventArgs args)
    {
        _checked = !_checked;
        Motion.Run(this, 160, progress =>
        {
            _tick = 0.5f + 0.5f * Motion.Spring(progress);
            Invalidate();
        });
        base.OnClick(args);
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = Prepare(args);
        var side = 16 * Scaling * Math.Min(1, _tick);
        var full = 16 * Scaling;
        var box = new RectangleF((full - side) / 2 + 0.5f, (Height - side) / 2, side, side);
        using (var path = NeonInput.Rounded(box, 4 * Scaling))
        {
            if (_checked)
            {
                using var fill = new SolidBrush(NeonInput.Cyan);
                graphics.FillPath(fill, path);
                using var tick = new Pen(NeonInput.Background, 1.8f * Scaling) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                graphics.DrawLines(tick,
                [
                    new PointF(box.X + side * 0.24f, box.Y + side * 0.52f),
                    new PointF(box.X + side * 0.43f, box.Y + side * 0.71f),
                    new PointF(box.X + side * 0.77f, box.Y + side * 0.3f)
                ]);
            }
            else
            {
                using var pen = new Pen(NeonInput.Muted, Math.Max(1, Scaling));
                graphics.DrawPath(pen, path);
            }
        }

        var left = (int)(26 * Scaling);
        TextRenderer.DrawText(graphics, Text, Font, new Rectangle(left, 0, Width - left, Height), NeonInput.Foreground,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        DrawFocus(graphics);
    }
}

// Where a report can go, with what that means in one line.
internal sealed class ReportDestination : ReportControl
{
    private readonly string? _warning;
    private readonly string _meaning;
    private readonly bool _main;

    public ReportDestination(string text, string? warning, string meaning, bool main)
        : base(text)
    {
        _warning = warning;
        _meaning = meaning;
        _main = main;
        AccessibleDescription = $"{warning} {meaning}".Trim();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Font HelpFont { get; set; } = DefaultFont;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Font BoldFont { get; set; } = DefaultFont;

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = Prepare(args);
        using var path = Outline(8);
        if (_main || Hover)
        {
            using var fill = new SolidBrush(Color.FromArgb(Hover ? 32 : 20, _main ? NeonInput.Cyan : NeonInput.Muted));
            graphics.FillPath(fill, path);
        }

        using var pen = new Pen(_main ? NeonInput.Cyan : Color.FromArgb(128, NeonInput.Muted), Math.Max(1, Scaling));
        graphics.DrawPath(pen, path);
        var left = (int)(16 * Scaling);
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(graphics, Text, BoldFont, new Point(left, (int)(11 * Scaling)), NeonInput.Foreground, flags);
        var top = (int)(32 * Scaling);
        if (_warning is not null)
        {
            TextRenderer.DrawText(graphics, _warning, HelpFont, new Point(left, top), NeonInput.Warning, flags);
            left += TextRenderer.MeasureText(graphics, _warning + " ", HelpFont, Size.Empty, flags).Width;
        }

        TextRenderer.DrawText(graphics, _meaning, HelpFont, new Point(left, top), NeonInput.Muted, flags);
        TextRenderer.DrawText(graphics, "›", BoldFont, new Rectangle(0, 0, Width - (int)(16 * Scaling), Height), NeonInput.Foreground,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        DrawFocus(graphics);
    }
}

internal sealed class ReportRemove : ReportControl
{
    public ReportRemove(string name)
        : base("")
    {
        AccessibleName = name;
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = Prepare(args);
        var color = Hover ? Color.FromArgb(255, 92, 122) : NeonInput.Muted;
        if (Hover)
        {
            using var path = Outline();
            using var fill = new SolidBrush(Color.FromArgb(26, color));
            graphics.FillPath(fill, path);
        }

        var arm = 4 * Scaling;
        using var pen = new Pen(color, 1.6f * Scaling) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var (x, y) = ((Width - 1) / 2f, (Height - 1) / 2f);
        graphics.DrawLine(pen, x - arm, y - arm, x + arm, y + arm);
        graphics.DrawLine(pen, x + arm, y - arm, x - arm, y + arm);
        DrawFocus(graphics);
    }
}

// The dashed area where pictures can be dropped. It lights up while files are dragged over the window.
internal sealed class ReportDropZone : Control
{
    private float _light;
    private bool _lit;

    public ReportDropZone()
    {
        DoubleBuffered = true;
        TabStop = false;
        BackColor = NeonInput.Background;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int TextLeft { get; set; }

    public void Light(bool on)
    {
        if (_lit == on)
        {
            return;
        }

        _lit = on;
        var from = _light;
        Motion.Run(this, 160, progress =>
        {
            if (_lit == on)
            {
                _light = from + ((on ? 1 : 0) - from) * Motion.Glide(progress);
                Invalidate();
            }
        });
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var scale = DeviceDpi / 96f;
        using (var path = NeonInput.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), 8 * scale))
        using (var fill = new SolidBrush(Color.FromArgb((int)(24 * _light), NeonInput.Cyan)))
        using (var pen = new Pen(Color.FromArgb((int)(90 + 165 * _light), NeonInput.Cyan), 1.5f * scale) { DashPattern = [4, 3] })
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(pen, path);
        }

        TextRenderer.DrawText(graphics, _lit ? "Drop to add" : "or paste with Ctrl+V, or drop it here", Font,
            new Rectangle(TextLeft, 0, Width - TextLeft, Height), _lit ? NeonInput.Foreground : NeonInput.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

internal sealed class ReportThumbnail : Control
{
    private readonly Image? _image;

    public ReportThumbnail(Image? image)
    {
        _image = image;
        DoubleBuffered = true;
        TabStop = false;
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var path = NeonInput.Rounded(new RectangleF(0, 0, Width - 1, Height - 1), 4 * DeviceDpi / 96f);
        using (var fill = new SolidBrush(NeonInput.Field))
        {
            graphics.FillPath(fill, path);
        }

        if (_image is not null)
        {
            graphics.SetClip(path);
            graphics.DrawImage(_image, ClientRectangle);
            graphics.ResetClip();
        }
        else
        {
            TextRenderer.DrawText(graphics, "txt", Font, ClientRectangle, NeonInput.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

// The finished steps after GitHub opens, the bug after a report is saved, and the numbered steps.
internal sealed class ReportMark : Control
{
    private readonly string? _number;
    private float _drawn = 1;

    public ReportMark(string? number)
    {
        _number = number;
        DoubleBuffered = true;
        TabStop = false;
    }

    public void DrawPulse() => Motion.Run(this, 600, progress =>
    {
        _drawn = Motion.Glide(progress);
        Invalidate();
    });

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var scale = DeviceDpi / 96f;
        if (_number is null)
        {
            BugIcon.Draw(graphics, new RectangleF(0, 0, Width, Height), NeonInput.Ice, scale, _drawn);
            return;
        }

        var circle = new RectangleF(1, 1, Width - 3, Height - 3);
        if (_number == "✓")
        {
            using var fill = new SolidBrush(NeonInput.Cyan);
            graphics.FillEllipse(fill, circle);
        }
        else
        {
            using var pen = new Pen(NeonInput.Muted, Math.Max(1, scale));
            graphics.DrawEllipse(pen, circle);
        }

        TextRenderer.DrawText(graphics, _number, Font, ClientRectangle, _number == "✓" ? NeonInput.Background : NeonInput.Foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

// Covers the page while the old and the new one slide past each other, then removes itself.
internal sealed class ReportSlide : Control
{
    private readonly Bitmap _old;
    private Bitmap? _new;
    private readonly int _direction;
    private float _progress;

    public ReportSlide(Bitmap old, int direction)
    {
        _old = old;
        _direction = direction;
        DoubleBuffered = true;
    }

    public void Play(Bitmap next, Action done)
    {
        _new = next;
        Motion.Run(this, 300, progress =>
        {
            _progress = progress;
            Invalidate();
        }, done);
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        if (_new is null)
        {
            graphics.DrawImage(_old, Point.Empty);
            return;
        }

        var distance = 56 * DeviceDpi / 96f * _direction;
        Fade(graphics, _old, -distance * Motion.Glide(Math.Min(1, _progress * 1.8f)), 1 - Math.Min(1, _progress * 1.8f));
        Fade(graphics, _new, distance * (1 - Motion.Glide(_progress)), Motion.Glide(_progress));
        var width = Width * 0.45f;
        var x = -width + (Width + width) * Motion.Glide(_progress);
        using var line = new LinearGradientBrush(new RectangleF(x - 1, 0, width + 2, 2), Color.Transparent, Color.Transparent, 0f)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [Color.Transparent, NeonInput.Ice, Color.Transparent],
                Positions = [0, 0.5f, 1]
            }
        };
        graphics.FillRectangle(line, x, 0, width, Math.Max(1, DeviceDpi / 96f));
    }

    private static void Fade(Graphics graphics, Bitmap bitmap, float x, float alpha)
    {
        using var attributes = new System.Drawing.Imaging.ImageAttributes();
        attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = alpha });
        graphics.DrawImage(bitmap, new Rectangle((int)x, 0, bitmap.Width, bitmap.Height), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, attributes);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _old.Dispose();
            _new?.Dispose();
        }

        base.Dispose(disposing);
    }
}
