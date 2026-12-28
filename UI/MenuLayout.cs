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
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripDropDown, object> _settledDpi = [];
    private readonly Dictionary<(bool Up, Size Size), Bitmap> _arrows = [];

    public void Attach(ToolStripDropDown dropDown)
    {
        // A new context menu measures its icon column for 100%, whatever its scaling, until the scaling changes.
        if (dropDown is ContextMenuStrip && dropDown.DeviceDpi is var dpi and not 96)
        {
            MatchDpi(dropDown, 96);
            MatchDpi(dropDown, dpi);
        }

        SetFonts(dropDown);
        // A menu can get a new window while it opens, and with it the scaling of the monitor it is on.
        dropDown.HandleCreated += (_, _) =>
        {
            Cloak(dropDown, true);
            MatchDpi(dropDown, TestDpi ?? dropDown.DeviceDpi);
            SettleIfChanged(dropDown);
        };
        dropDown.DpiChangedBeforeParent += (_, _) =>
        {
            _settledDpi.Remove(dropDown);
            SetFonts(dropDown);
        };
        dropDown.ItemAdded += (_, _) => _settledDpi.Remove(dropDown);
        dropDown.Opening += (_, _) =>
        {
            SettleIfChanged(dropDown);
            if (dropDown.IsHandleCreated)
            {
                Cloak(dropDown, true);
            }
        };
        dropDown.Opened += (_, _) =>
        {
            dropDown.Update();
            Cloak(dropDown, false);
        };
    }

    // Windows shows a new window's frame before its content is painted. A cloaked window is open but not on screen, so the
    // menu appears once, complete.
    private static void Cloak(ToolStripDropDown dropDown, bool on)
    {
        const int cloak = 13;
        var value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(dropDown.Handle, cloak, ref value, sizeof(int));
    }

    private void SettleIfChanged(ToolStripDropDown dropDown)
    {
        if (dropDown.Items.Count > 0 && !(_settledDpi.TryGetValue(dropDown, out var dpi) && (int)dpi == dropDown.DeviceDpi))
        {
            Settle(dropDown);
        }
    }

    // Gives a filled menu its final rows and size. It runs before the menu shows, because Windows Forms drops size changes
    // made while it lays a menu out, which left menus too short for their rows.
    public void Settle(ToolStripDropDown dropDown)
    {
        dropDown.SuspendLayout();
        SetFonts(dropDown);
        WidenColumn(dropDown);
        dropDown.ResumeLayout(false);
        dropDown.PerformLayout();
        dropDown.SuspendLayout();
        var changed = Arrange(dropDown);
        dropDown.ResumeLayout(false);
        if (changed)
        {
            dropDown.PerformLayout();
        }

        var size = dropDown.GetPreferredSize(Size.Empty);
        if (dropDown.Size != size)
        {
            dropDown.Size = size;
            dropDown.PerformLayout();
        }

        ColorScrollStrips(dropDown);
        _settledDpi.AddOrUpdate(dropDown, dropDown.DeviceDpi);
    }

    // A menu taller than the screen scrolls with two strips that Windows Forms makes light grey in any style.
    private void ColorScrollStrips(ToolStripDropDown dropDown)
    {
        var dark = dropDown.Renderer is DarkMenuRenderer;
        dropDown.BackColor = dark ? DarkMenuRenderer.Background : Color.Empty;
        foreach (var strip in dropDown.Controls.OfType<Label>().Where(strip => dark && strip.Image is not null))
        {
            var key = (strip.Top < dropDown.Height / 2, strip.Image!.Size);
            if (!_arrows.TryGetValue(key, out var arrow))
            {
                _arrows[key] = arrow = DarkMenuRenderer.ScrollArrow(key.Item1, key.Size);
            }

            strip.Image = arrow;
        }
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

    // Tests open menus at another scaling than the monitor's.
    internal static int? TestDpi { get; set; }

    public static void MatchMonitor(ToolStripDropDown menu, Point pointer)
    {
        if (TestDpi is { } test)
        {
            MatchDpi(menu, test);
        }
        else if (GetDpiForMonitor(MonitorFromPoint(pointer, 2), 0, out var dpi, out _) == 0)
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
        foreach (var image in _spacers.Values.Concat(_arrows.Values))
        {
            image.Dispose();
        }

        _spacers.Clear();
        _arrows.Clear();
    }

    // Windows Forms fixes the width of the icon column and widens it only for a wide image, so one item carries an empty
    // one. It adds the space left of the icons and ticks. Where ticks share the column, the item must not be ticked, or its
    // empty image takes the tick's place.
    private void WidenColumn(ToolStripDropDown dropDown)
    {
        var items = dropDown.Items.OfType<ToolStripMenuItem>().ToList();
        var ownTicks = dropDown is ToolStripDropDownMenu { ShowCheckMargin: true };
        var holder = items.Find(item => ownTicks || !item.Checked);
        foreach (var item in items.Where(item => item != holder && item.Image is not null))
        {
            item.Image = null;
        }

        if (holder is null)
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
        var font = MenuFont(false, dropDown.DeviceDpi);
        if (dropDown.Font != font)
        {
            dropDown.Font = font;
        }

        foreach (ToolStripItem item in dropDown.Items)
        {
            // A change of scaling leaves scaled copies of the font on the items.
            var own = TitleTag.Equals(item.Tag) ? MenuFont(true, dropDown.DeviceDpi) : font;
            if (!ReferenceEquals(item.Font, own))
            {
                item.Font = own;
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

    // Windows Forms resets a menu's own padding, so the space at both ends is the margin of the first and last item.
    // Returns whether anything changed.
    private static bool Arrange(ToolStripDropDown dropDown)
    {
        var changed = false;
        int Px(int logical) => (int)Math.Round(logical * dropDown.DeviceDpi / 96f);
        for (var index = 0; index < dropDown.Items.Count; index++)
        {
            var item = dropDown.Items[index];
            var gap = item is ToolStripSeparator ? Px(SectionGap) : 0;
            var margin = new Padding(0, index == 0 ? Px(EdgeGap) : gap, 0, index == dropDown.Items.Count - 1 ? Px(EdgeGap) : gap);
            if (item.Margin != margin)
            {
                item.Margin = margin;
                changed = true;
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
                changed = true;
            }
        }

        return changed;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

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

    // The only image a menu holds is the empty one that widens its icon column.
    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs args)
    {
    }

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
