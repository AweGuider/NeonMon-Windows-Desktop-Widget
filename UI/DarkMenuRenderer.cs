namespace NeonMon.UI;

internal sealed class DarkMenuRenderer : MenuRenderer
{
    public static readonly Color Background = Color.FromArgb(7, 16, 21);
    private static readonly Color Foreground = Color.FromArgb(224, 246, 249);
    private static readonly Color Muted = Color.FromArgb(104, 147, 157);
    private static readonly Color IconRest = Color.FromArgb(143, 179, 187);
    private static readonly Color Cyan = Color.FromArgb(49, 247, 210);
    private static readonly Color Critical = Color.FromArgb(255, 92, 122);
    private static readonly Color Hover = Color.FromArgb(22, 52, 56);
    private static readonly Color Border = Color.FromArgb(32, 78, 88);
    private static readonly Color Separator = Color.FromArgb(22, 44, 50);

    // Items tagged with this draw in red, for actions that remove something.
    public const string DangerTag = "danger";

    public DarkMenuRenderer()
        : base(new DarkColors())
    {
        RoundedEdges = false;
    }

    protected override Color Disabled => Muted;

    protected override Color IconColor(ToolStripItem item) =>
        MenuLayout.TitleTag.Equals(item.Tag) ? NeonInput.Ice : item.Selected ? Foreground : IconRest;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs args)
    {
        var shortcut = args.Item is ToolStripMenuItem { ShortcutKeyDisplayString: { } keys } && args.Text == keys;
        args.TextColor = shortcut ? Muted
            : DangerTag.Equals(args.Item.Tag) ? Critical
            : args.Item.Tag is Color color ? color
            : Foreground;
        if (shortcut)
        {
            // WinForms leaves room for a submenu arrow after shortcut text; end it where the item's padding ends instead.
            var right = args.Item.Width - (int)Math.Round(14 * (args.ToolStrip?.DeviceDpi ?? 96) / 96f);
            var text = args.TextRectangle;
            args.TextRectangle = new Rectangle(right - text.Width, text.Y, text.Width, text.Height);
        }
        base.OnRenderItemText(args);
    }

    // Matches the Peek outline: a soft cyan glow under a crisp cyan line, rounded like the Windows 11 menu corners.
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs args)
    {
        if (args.ToolStrip is not ToolStripDropDown)
        {
            base.OnRenderToolStripBorder(args);
            return;
        }

        var graphics = args.Graphics;
        var scale = args.ToolStrip.DeviceDpi / 96f;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var bounds = new RectangleF(0.5f, 0.5f, args.AffectedBounds.Width - 1.5f, args.AffectedBounds.Height - 1.5f);
        using var path = Rounded(bounds, 8 * scale);
        using var glow = new Pen(Color.FromArgb(60, Cyan), 3.5f * scale);
        using var line = new Pen(Color.FromArgb(200, Cyan), Math.Max(1f, scale));
        graphics.DrawPath(glow, path);
        graphics.DrawPath(line, path);
    }

    private static System.Drawing.Drawing2D.GraphicsPath Rounded(RectangleF rectangle, float radius)
    {
        var diameter = Math.Min(radius * 2, Math.Min(rectangle.Width, rectangle.Height));
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Bitmap ScrollArrow(bool up, Size size)
    {
        var bitmap = new Bitmap(size.Width, size.Height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(Foreground, size.Height / 10f);
        var (tip, tail) = up ? (0.38f, 0.62f) : (0.62f, 0.38f);
        graphics.DrawLines(pen, new PointF[]
        {
            new(size.Width * 0.26f, size.Height * tail), new(size.Width * 0.5f, size.Height * tip), new(size.Width * 0.74f, size.Height * tail)
        });
        return bitmap;
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs args)
    {
        args.ArrowColor = args.Item?.Enabled == false ? Muted : Foreground;
        base.OnRenderArrow(args);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs args)
    {
        var size = args.ImageRectangle.Width;
        var box = new RectangleF(MenuLayout.TickMiddle(args.Item) - size / 2f, (args.Item.Height - size) / 2f, size, size);
        using var pen = new Pen(Cyan, Math.Max(1.5f, box.Height / 9f));
        var state = args.Graphics.Save();
        args.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        args.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        args.Graphics.DrawLines(pen, new[]
        {
            new PointF(box.Left + box.Width * 0.22f, box.Top + box.Height * 0.52f),
            new PointF(box.Left + box.Width * 0.42f, box.Top + box.Height * 0.72f),
            new PointF(box.Left + box.Width * 0.78f, box.Top + box.Height * 0.3f)
        });
        args.Graphics.Restore(state);
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Background;
        public override Color ImageMarginGradientBegin => Background;
        public override Color ImageMarginGradientMiddle => Background;
        public override Color ImageMarginGradientEnd => Background;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color CheckBackground => Background;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Hover;
        public override Color SeparatorDark => Separator;
        public override Color SeparatorLight => Separator;
    }
}
