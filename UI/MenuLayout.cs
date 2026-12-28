using System.Runtime.InteropServices;

namespace NeonMon.UI;

// Fonts, row height and spacing for every right-click menu and submenu, in both menu styles. The fonts match Settings.
internal sealed class MenuLayout : IDisposable
{
    // Items tagged with this are the menu's title, drawn like a Settings heading although they cannot be clicked.
    public const string TitleTag = "title";

    private const int RowHeight = 28;
    private const int SectionGap = 4;
    private const int EdgeGap = 5;

    private const int IconSize = 18;
    private const int IconGap = 8;
    private const int TickToIcon = 24;
    private const int LeftSpace = 7;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripItem, object> Icons = [];

    private readonly Dictionary<(bool Title, int Dpi), Font> _fonts = [];
    private readonly Dictionary<int, Bitmap> _spacers = [];

    public void Attach(ToolStripDropDown dropDown)
    {
        // A new context menu measures its icon column for 100%, whatever its scaling, until the scaling changes.
        if (dropDown is ContextMenuStrip && dropDown.DeviceDpi is var dpi and not 96)
        {
            MatchDpi(dropDown, 96);
            MatchDpi(dropDown, dpi);
        }

        SetFonts(dropDown);
        dropDown.HandleCreated += (_, _) => SetFonts(dropDown);
        dropDown.DpiChangedBeforeParent += (_, _) => SetFonts(dropDown);
        dropDown.Layout += (_, _) => Arrange(dropDown);
        dropDown.ItemAdded += (_, _) => WidenColumn(dropDown);
    }

    public ToolStripMenuItem Title(ToolStrip menu, string text) =>
        new(text) { Enabled = false, Tag = TitleTag, Font = MenuFont(true, menu.DeviceDpi) };

    // The icons are the ones Settings uses for the same things, drawn in the menu's icon column.
    public static ToolStripMenuItem WithIcon(ToolStripMenuItem item, SettingsIcon icon)
    {
        Icons.AddOrUpdate(item, icon);
        return item;
    }

    // A colour choice has a dot of its colour in the icon's place.
    public static ToolStripMenuItem WithDot(ToolStripMenuItem item, Color color)
    {
        Icons.AddOrUpdate(item, color);
        return item;
    }

    public static object? IconOf(ToolStripItem item) => Icons.TryGetValue(item, out var icon) ? icon : null;

    // The icon's place left of the text, at the scaling the menu has right now.
    public static RectangleF IconBox(ToolStripItem item)
    {
        var scale = (item.Owner?.DeviceDpi ?? 96) / 96f;
        var size = IconSize * scale;
        return new RectangleF((item.Owner?.Padding.Left ?? 0) - IconGap * scale - size, (item.Height - size) / 2f, size, size);
    }

    // Ticks share the icons' line, or have their own column left of it.
    public static float TickMiddle(ToolStripItem item)
    {
        var icon = IconBox(item);
        var ownColumn = item.Owner is ToolStripDropDownMenu { ShowCheckMargin: true, ShowImageMargin: true };
        return icon.X + icon.Width / 2 - (ownColumn ? TickToIcon * item.Owner!.DeviceDpi / 96f : 0);
    }

    public static void MatchMonitor(ToolStripDropDown menu, Point pointer)
    {
        if (GetDpiForMonitor(MonitorFromPoint(pointer, 2), 0, out var dpi, out _) == 0)
        {
            MatchDpi(menu, dpi);
        }
    }

    // A menu keeps the scaling it was created with, because Windows Forms rescales only forms and what is in them. The
    // message is the one a form's controls get, and it reaches the submenus a menu has at that moment.
    public static void MatchDpi(ToolStripDropDown menu, int dpi)
    {
        const int dpiChangedBeforeParent = 0x02E2;
        if (dpi != menu.DeviceDpi)
        {
            _ = SendMessage(menu.Handle, dpiChangedBeforeParent, dpi | dpi << 16, 0);
        }
    }

    public void Dispose()
    {
        foreach (var font in _fonts.Values)
        {
            font.Dispose();
        }

        _fonts.Clear();
        foreach (var spacer in _spacers.Values)
        {
            spacer.Dispose();
        }

        _spacers.Clear();
    }

    // Windows Forms fixes the width of the icon column and widens it only for a wide image, so one item carries an empty
    // one. It adds the space left of the icons and ticks.
    private void WidenColumn(ToolStripDropDown dropDown)
    {
        var items = dropDown.Items.OfType<ToolStripMenuItem>().ToList();
        if ((items.Find(item => item.Image is { } image && _spacers.ContainsValue((Bitmap)image)) ?? items.Find(item => item.Image is null)) is not { } holder)
        {
            return;
        }

        var dpi = dropDown.DeviceDpi;
        if (!_spacers.TryGetValue(dpi, out var spacer))
        {
            _spacers[dpi] = spacer = new Bitmap((int)Math.Round((16 + LeftSpace) * dpi / 96f), 1);
        }

        if (holder.Image != spacer)
        {
            holder.ImageScaling = ToolStripItemImageScaling.None;
            holder.Image = spacer;
        }
    }

    private void SetFonts(ToolStripDropDown dropDown)
    {
        WidenColumn(dropDown);
        dropDown.Font = MenuFont(false, dropDown.DeviceDpi);
        foreach (ToolStripItem item in dropDown.Items)
        {
            item.Font = TitleTag.Equals(item.Tag) ? MenuFont(true, dropDown.DeviceDpi) : null;
            if (item is ToolStripDropDownItem { HasDropDownItems: true } parent)
            {
                SetFonts(parent.DropDown);
            }
        }
    }

    private Font MenuFont(bool title, int dpi)
    {
        if (!_fonts.TryGetValue((title, dpi), out var font))
        {
            font = new Font(title ? "Segoe UI Semibold" : "Segoe UI", (title ? 10.5f : 9.75f) * dpi / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fonts[(title, dpi)] = font;
        }

        return font;
    }

    // Runs on every layout, since rows come and go and a tick makes Windows Forms' own rows taller. Windows Forms resets
    // a menu's own padding, so the space at both ends is the margin of the first and last item.
    private static void Arrange(ToolStripDropDown dropDown)
    {
        int Px(int logical) => (int)Math.Round(logical * dropDown.DeviceDpi / 96f);
        for (var index = 0; index < dropDown.Items.Count; index++)
        {
            var item = dropDown.Items[index];
            var gap = item is ToolStripSeparator ? Px(SectionGap) : 0;
            var margin = new Padding(0, index == 0 ? Px(EdgeGap) : gap, 0, index == dropDown.Items.Count - 1 ? Px(EdgeGap) : gap);
            if (item.Margin != margin)
            {
                item.Margin = margin;
            }

            if (item is not ToolStripMenuItem)
            {
                continue;
            }

            var extra = Math.Max(0, Px(RowHeight) - (item.GetPreferredSize(Size.Empty).Height - item.Padding.Vertical));
            var padding = new Padding(0, extra / 2, 0, extra - extra / 2);
            if (item.Padding != padding)
            {
                item.Padding = padding;
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out int dpiX, out int dpiY);
}

// The Windows menu style, with text centred in rows of any height and a menu title that does not look disabled.
internal class MenuRenderer : ToolStripProfessionalRenderer
{
    public MenuRenderer()
    {
    }

    protected MenuRenderer(ProfessionalColorTable colors)
        : base(colors)
    {
    }

    protected virtual Color Disabled => SystemColors.GrayText;

    protected virtual Color IconColor(ToolStripItem item) => Color.FromArgb(0, 120, 140);

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs args)
    {
        if (args.ToolStrip is ToolStripDropDown)
        {
            args.TextRectangle = new Rectangle(args.TextRectangle.X, 0, args.TextRectangle.Width, args.Item.Height);
        }

        if (args.Text == args.Item.Text && MenuLayout.IconOf(args.Item) is { } mark)
        {
            DrawMark(args.Graphics, args.Item, mark);
        }

        if (args.Item.Enabled)
        {
            base.OnRenderItemText(args);
            return;
        }

        // Windows Forms draws every disabled item in the system grey, whatever colour the renderer asks for.
        var color = MenuLayout.TitleTag.Equals(args.Item.Tag) ? args.TextColor : Disabled;
        TextRenderer.DrawText(args.Graphics, args.Text, args.TextFont, args.TextRectangle, color, args.TextFormat);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs args) =>
        base.OnRenderItemCheck(new ToolStripItemImageRenderEventArgs(args.Graphics, args.Item, args.Image!, TickBox(args, args.Image?.Width ?? args.ImageRectangle.Width)));

    private void DrawMark(Graphics graphics, ToolStripItem item, object mark)
    {
        var box = MenuLayout.IconBox(item);
        var opacity = item.Enabled || MenuLayout.TitleTag.Equals(item.Tag) ? 255 : 110;
        if (mark is Color dot)
        {
            var state = graphics.Save();
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Color.FromArgb(opacity, dot));
            graphics.FillEllipse(brush, RectangleF.Inflate(box, -box.Width * 0.28f, -box.Height * 0.28f));
            graphics.Restore(state);
        }
        else if (mark is SettingsIcon icon)
        {
            // Codex's own mark is white, which does not show on the light Windows menu.
            var shown = icon == SettingsIcon.Codex && this is not DarkMenuRenderer ? SettingsIcon.Terminal : icon;
            SettingsIcons.Draw(graphics, shown, box, Color.FromArgb(opacity, IconColor(item)));
        }
    }

    // Windows Forms places the tick for its own row height, which is off centre and flattened beside a second column.
    protected static Rectangle TickBox(ToolStripItemImageRenderEventArgs args, int size)
    {
        var middle = MenuLayout.TickMiddle(args.Item);
        return new Rectangle((int)Math.Round(middle - size / 2f), (args.Item.Height - size) / 2, size, size);
    }
}
