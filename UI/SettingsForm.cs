using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using NeonMon.Models;

namespace NeonMon.UI;

// Pages that share a Group are listed as sub-pages under one navigation heading; a group with one page shows as a plain item.
internal sealed record SettingsPage(string Title, IReadOnlyList<SettingsRow> Rows, string? Group = null);

internal abstract record SettingsRow(string Label, string? Hint = null);

internal sealed record SectionRow(string Label, string? Hint = null) : SettingsRow(Label, Hint);

internal sealed record ToggleRow(string Label, Func<bool> Get, Action<bool> Set, string? Hint = null) : SettingsRow(Label, Hint);

internal sealed record ChoiceRow(string Label, IReadOnlyList<string> Options, Func<int> Get, Action<int> Set, string? Hint = null)
    : SettingsRow(Label, Hint);

internal sealed record ActionRow(string Label, Func<string> Value, string Button, Action Click, string? Hint = null,
    Image? ButtonIcon = null, Image? HintIcon = null) : SettingsRow(Label, Hint);

internal sealed record MonitorTile(Rectangle Bounds, string Name, bool Primary, Screen? Screen = null);

// Draws the monitors at their real relative size and position; Current is the index the strip docks to.
internal sealed record MonitorMapRow(string Label, IReadOnlyList<MonitorTile> Monitors, Func<bool> FollowMouse, Func<int> Current,
    Func<DockEdge> DockEdge, Func<double> DockOffset, Action<bool> SetFollowMouse, Action<int> SetMonitor) : SettingsRow(Label);

internal enum StepState
{
    Pending,
    Current,
    Done
}

// One step of a setup checklist: a status dot, the step, and an optional button.
internal sealed record StepRow(string Label, StepState State, string? Hint = null, string? Button = null, Action? Click = null)
    : SettingsRow(Label, Hint);

// The Launcher list header: the size and how many of its slots are used.
// Extra counts entries the current size does not show, drawn in orange like the hidden tab's plus.
internal sealed record LauncherHeaderRow(string SizeName, string Count, string? Extra = null) : SettingsRow(SizeName);

// An add row (Browse…, Add link…); together with the entries it is also where files and links can be dropped.
internal sealed record LauncherAddRow(string Label, string Button, Action Click, bool TopGap = false) : SettingsRow(Label);

// One launcher entry. Rows drag to reorder; Rename and Remove show on hover. Note marks an entry the current size hides.
// SizeLine marks the first entry the current size does not show: an orange line above it carries that text.
internal sealed record LauncherEntryRow(string Name, string Target, Image? Icon, bool InPeek, bool Missing, string? Note, Action Rename,
    Action Remove, Action<int> MoveTo, string? SizeLine = null, Action? ShowIn = null) : SettingsRow(Name);

// Picks which set the list below shows: Always or one profile, each with its entry count, and + for a new profile.
internal sealed record LauncherSetPill(string Name, Color Color, int Count, bool Selected, Action Select);

internal sealed record LauncherSetsRow(IReadOnlyList<LauncherSetPill> Sets, Action? AddProfile) : SettingsRow("Sets");

// A group in a card: a heading and lines that each have a title, a hint, and a button.
internal sealed record CardRow(string Label, IReadOnlyList<CardLine> Lines) : SettingsRow(Label);

internal sealed record CardLine(string Title, string Hint, string Button, Action Click)
{
    public Image? Icon { get; init; }
    public Image? TitleIcon { get; init; }
    public Image? HintIcon { get; init; }
    public bool Bug { get; init; }
    public bool Bold { get; init; }
    public bool Primary { get; init; }
    public bool Shine { get; init; }
    public float Opacity { get; init; } = 1;

    // Set for a line that holds a switch instead of a button.
    public bool? On { get; init; }
    public int HintLines { get; init; } = 1;
}

internal sealed class SettingsForm : Form
{
    private const int LogicalWidth = 640;
    private const int LogicalHeight = 560;
    private const int NavWidth = 150;
    private const int PagePadding = 18;
    private const int SectionHeight = 28;
    private const int RowHeight = 32;
    private const int HintHeight = 15;
    private const int MapHeight = 88;
    private const int SectionGap = 14;
    private const int NavItemHeight = 30;
    private const int NavItemStep = 34;
    private const int NavSubItemHeight = 26;
    private const int NavSubItemStep = 28;
    private const int NavSubIndent = 14;
    private const int StepIndent = 20;
    private const int AddRowsGap = 12;
    private const int SizeLineHeight = 18;
    private const int CardGap = 24;
    private const int CardHeading = 28;
    private const int CardPadding = 16;

    private static readonly Color Background = Color.FromArgb(7, 16, 21);
    private static readonly Color Foreground = Color.FromArgb(224, 246, 249);
    private static readonly Color Muted = Color.FromArgb(104, 147, 157);
    private static readonly Color Cyan = Color.FromArgb(49, 247, 210);
    private static readonly Color Ice = Color.FromArgb(117, 241, 255);
    private static readonly Color Line = Color.FromArgb(28, 75, 226, 246);
    private static readonly Color ControlBorder = Color.FromArgb(70, 75, 226, 246);

    private readonly Func<IReadOnlyList<SettingsPage>> _pages;
    private readonly List<(Rectangle Area, Action Click)> _hitAreas = [];
    private readonly List<(Rectangle Area, LauncherEntryRow Row)> _entryAreas = [];
    private int _hoveredEntry = -1;
    private int _pressedEntry = -1;
    private int _draggedEntry = -1;
    private int _entryDropIndex = -1;
    private Point _entryPressPoint;
    private bool _suppressClick;
    private bool _externalDrop;
    private readonly List<Rectangle> _dropBlock = [];
    private readonly List<(Rectangle Area, Rectangle Monitor, int Number)> _identifyAreas = [];
    private IdentifyOverlay? _identify;
    private Rectangle _identifiedArea;
    private (string? Group, string? Title) _selected;
    private float _scroll;
    private float _navScroll;
    private bool _revealSelectedNav;
    private RectangleF _track;
    private RectangleF _thumb;
    private bool _draggingThumb;
    private Rectangle _hoveredArea;
    private float _dragStartY;
    private float _dragStartScroll;
    private Font _labelFont = null!;
    private Font _hintFont = null!;
    private Font _sectionFont = null!;
    private Font _valueFont = null!;
    private Font _navSubFont = null!;
    private Font _cardFont = null!;
    private Font _cardBoldFont = null!;
    private Font _cardHintFont = null!;
    private readonly ButtonShine _shine;

    public SettingsForm(Func<IReadOnlyList<SettingsPage>> pages, Icon icon)
    {
        _pages = pages;
        _shine = new ButtonShine(this);
        Text = "NeonMon settings";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Background;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        AllowDrop = true;
        CreateFonts();
        ClientSize = new Size(Px(LogicalWidth), Px(LogicalHeight));
    }

    // page is a page title or group prefix, optionally followed by /sub-page title: General, Quota, Quota/Min-max.
    internal void ShowPage(string page)
    {
        var pages = _pages();
        var parts = page.Split('/', 2);
        Select(pages.FirstOrDefault(candidate => (candidate.Group ?? candidate.Title).StartsWith(parts[0], StringComparison.OrdinalIgnoreCase)
            && (parts.Length == 1 || candidate.Title.Equals(parts[1], StringComparison.OrdinalIgnoreCase))) ?? pages[0]);
        Invalidate();
    }

    internal void SavePreview(string path, string page)
    {
        ShowPage(page);
        using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Background);
            OnPaint(new PaintEventArgs(graphics, ClientRectangle));
        }

        bitmap.Save(path);
    }

    // Set while a row records a key combination; it receives each key press and returns true when it used it.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<Keys, bool>? KeyCapture { get; set; }

    // Raised after the click runs, so turning sounds on or changing the volume is heard at the new setting.
    internal event Action<SoundCue>? SoundRequested;

    // Runs before Alt combinations reach the system menu, so they can be recorded too.
    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (KeyCapture?.Invoke(keyData) == true || HandleNavigationKey(keyData))
        {
            Invalidate();
            return true;
        }

        return base.ProcessCmdKey(ref message, keyData);
    }

    private bool HandleNavigationKey(Keys keyData)
    {
        if (keyData is (Keys.Control | Keys.Tab) or (Keys.Control | Keys.Shift | Keys.Tab))
        {
            var pages = _pages();
            var step = keyData.HasFlag(Keys.Shift) ? -1 : 1;
            Select(pages[(SelectedIndex(pages) + step + pages.Count) % pages.Count]);
            _revealSelectedNav = true;
            return true;
        }

        float? scroll = keyData switch
        {
            Keys.Up => _scroll - Px(RowHeight),
            Keys.Down => _scroll + Px(RowHeight),
            Keys.PageUp => _scroll - ClientSize.Height * 0.8f,
            Keys.PageDown => _scroll + ClientSize.Height * 0.8f,
            Keys.Home => 0,
            Keys.End => float.MaxValue,
            _ => null
        };
        if (scroll is null)
        {
            return false;
        }

        _scroll = scroll.Value;
        return true;
    }

    private void Select(SettingsPage page)
    {
        _selected = (page.Group, page.Title);
        _scroll = 0;
    }

    // Selection is kept by name, so it survives pages appearing or disappearing when a pulse is turned on or off.
    private int SelectedIndex(IReadOnlyList<SettingsPage> pages)
    {
        var list = pages.ToList();
        var index = list.FindIndex(page => page.Group == _selected.Group && page.Title == _selected.Title);
        if (index < 0)
        {
            index = list.FindIndex(page => page.Group is not null && page.Group == _selected.Group);
        }

        return Math.Max(0, index);
    }

    // See WidgetForm.RenderDpi: renders with --scale draw at that scaling instead of the monitor's.
    internal static int? RenderDpi { get; set; }

    public new int DeviceDpi => RenderDpi ?? base.DeviceDpi;

    private float DpiScale => DeviceDpi / 96f;

    private int Px(float logical) => (int)Math.Round(logical * DpiScale);

    private Font CreateFont(string family, float points, FontStyle style) =>
        new(family, points * DeviceDpi / 72f, style, GraphicsUnit.Pixel);

    private void CreateFonts()
    {
        _labelFont?.Dispose();
        _hintFont?.Dispose();
        _sectionFont?.Dispose();
        _valueFont?.Dispose();
        _navSubFont?.Dispose();
        _labelFont = CreateFont("Segoe UI", 9.5f, FontStyle.Regular);
        _hintFont = CreateFont("Segoe UI", 8f, FontStyle.Regular);
        _sectionFont = CreateFont("Segoe UI", 7.5f, FontStyle.Bold);
        _valueFont = CreateFont("Consolas", 8.5f, FontStyle.Regular);
        _navSubFont = CreateFont("Segoe UI", 9f, FontStyle.Regular);
        _cardFont?.Dispose();
        _cardBoldFont?.Dispose();
        _cardHintFont?.Dispose();
        _cardFont = CreateFont("Segoe UI", 10.5f, FontStyle.Regular);
        _cardBoldFont = CreateFont("Segoe UI Semibold", 10.5f, FontStyle.Regular);
        _cardHintFont = CreateFont("Segoe UI", 9f, FontStyle.Regular);
    }

    private float ContentHeight(SettingsPage page) => Px(page.Rows.Select((row, i) => RowLogicalHeight(row, i == 0)).Sum() + 2 * PagePadding);

    private static int RowLogicalHeight(SettingsRow row, bool first) => row switch
    {
        SectionRow => (first ? 0 : SectionGap) + SectionHeight + (row.Hint is null ? 0 : HintHeight),
        CardRow card => (first ? 0 : CardGap) + CardHeading + card.Lines.Sum(CardLineHeight),
        MonitorMapRow => RowHeight + MapHeight + HintHeight + 6,
        LauncherAddRow { TopGap: true } => RowHeight + AddRowsGap,
        LauncherEntryRow { SizeLine: not null } => RowHeight + SizeLineHeight,
        _ => RowHeight + (row.Hint is null ? 0 : HintHeight)
    };

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        var dark = 1;
        DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    protected override void OnDpiChanged(DpiChangedEventArgs args)
    {
        base.OnDpiChanged(args);
        CreateFonts();
        ClientSize = new Size(Px(LogicalWidth), Px(LogicalHeight));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        _hitAreas.Clear();
        _identifyAreas.Clear();
        _entryAreas.Clear();
        _dropBlock.Clear();

        var pages = _pages();
        var selectedIndex = SelectedIndex(pages);
        var page = pages[selectedIndex];
        var contentHeight = ContentHeight(page);
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, contentHeight - ClientSize.Height));

        DrawNavigation(graphics, pages, selectedIndex);
        graphics.SetClip(new RectangleF(Px(NavWidth) + 1, 0, ClientSize.Width, ClientSize.Height));
        var y = Px(PagePadding) - _scroll;
        for (var i = 0; i < page.Rows.Count; i++)
        {
            var row = page.Rows[i];
            var height = Px(RowLogicalHeight(row, i == 0));
            if (y + height > 0 && y < ClientSize.Height)
            {
                DrawRow(graphics, row, y, i == 0);
            }

            y += height;
        }

        DrawDropBlock(graphics);
        DrawEntryDropLine(graphics);
        graphics.ResetClip();
        if (!page.Rows.OfType<CardRow>().Any(card => card.Lines.Any(line => line.Shine)))
        {
            _shine.Stop();
        }

        DrawScrollBar(graphics, contentHeight);
    }

    // The page area scrolls when it is taller than the window; the navigation stays put.
    private void DrawScrollBar(Graphics graphics, float contentHeight)
    {
        var visible = (float)ClientSize.Height;
        if (contentHeight <= visible)
        {
            _track = _thumb = RectangleF.Empty;
            return;
        }

        _track = new RectangleF(ClientSize.Width - Px(9), Px(8), Px(5), visible - Px(16));
        var thumbHeight = Math.Max(Px(28), _track.Height * visible / contentHeight);
        var thumbTop = _track.Y + (_track.Height - thumbHeight) * _scroll / (contentHeight - visible);
        _thumb = new RectangleF(_track.X, thumbTop, _track.Width, thumbHeight);
        using (var trackPath = RoundedRectangle(_track, _track.Width / 2))
        using (var trackBrush = new SolidBrush(Color.FromArgb(16, Cyan)))
        {
            graphics.FillPath(trackBrush, trackPath);
        }

        using var thumbPath = RoundedRectangle(_thumb, _thumb.Width / 2);
        using var thumbBrush = new SolidBrush(Color.FromArgb(_draggingThumb ? 150 : 90, Cyan));
        graphics.FillPath(thumbBrush, thumbPath);
    }

    private void ScrollTo(float scroll)
    {
        _scroll = scroll;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs args)
    {
        base.OnMouseWheel(args);
        if (args.X < Px(NavWidth))
        {
            _navScroll -= args.Delta / 120f * Px(NavItemStep * 2);
            Invalidate();
            return;
        }

        ScrollTo(_scroll - args.Delta / 120f * Px(RowHeight * 2));
    }

    protected override void OnMouseDown(MouseEventArgs args)
    {
        base.OnMouseDown(args);
        _suppressClick = false;
        if (args.Button == MouseButtons.Left && !_track.Contains(args.Location.X, args.Location.Y)
            && !_hitAreas.Any(hit => hit.Area.Contains(args.Location)) && EntryAt(args.Location) is var entry and >= 0)
        {
            _pressedEntry = entry;
            _entryPressPoint = args.Location;
            Capture = true;
            return;
        }

        if (args.Button != MouseButtons.Left || !_track.Contains(args.Location.X, args.Location.Y))
        {
            return;
        }

        if (_thumb.Contains(args.Location.X, args.Location.Y))
        {
            _draggingThumb = true;
            _dragStartY = args.Y;
            _dragStartScroll = _scroll;
            Capture = true;
            Invalidate();
        }
        else
        {
            ScrollTo(_scroll + (args.Y < _thumb.Y ? -1 : 1) * ClientSize.Height * 0.8f);
        }
    }

    protected override void OnMouseUp(MouseEventArgs args)
    {
        base.OnMouseUp(args);
        if (_pressedEntry >= 0)
        {
            var from = _draggedEntry;
            var to = _entryDropIndex;
            _pressedEntry = -1;
            _draggedEntry = -1;
            _entryDropIndex = -1;
            Capture = false;
            if (from >= 0)
            {
                _suppressClick = true;
                if (to >= 0 && to != from && to != from + 1)
                {
                    _entryAreas[from].Row.MoveTo(to > from ? to - 1 : to);
                    SoundRequested?.Invoke(SoundCue.Click);
                }
            }

            Invalidate();
            return;
        }

        if (_draggingThumb)
        {
            _draggingThumb = false;
            Capture = false;
            Invalidate();
        }
    }

    private void DrawNavigation(Graphics graphics, IReadOnlyList<SettingsPage> pages, int selectedIndex)
    {
        using (var line = new Pen(Line))
        {
            graphics.DrawLine(line, Px(NavWidth), 0, Px(NavWidth), ClientSize.Height);
        }

        // The list scrolls with the wheel, without a scroll bar, when there are more pages than fit.
        var top = (float)Px(PagePadding - 6);
        var y = top;
        var selectedTop = 0f;
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var isSubPage = page.Group is not null && pages.Count(other => other.Group == page.Group) > 1;
            if (isSubPage && (i == 0 || pages[i - 1].Group != page.Group))
            {
                y += Px(NavItemStep);
            }

            if (i == selectedIndex)
            {
                selectedTop = y;
            }

            y += Px(isSubPage ? NavSubItemStep : NavItemStep);
        }

        var maxScroll = Math.Max(0, y + top - ClientSize.Height);
        if (_revealSelectedNav)
        {
            _revealSelectedNav = false;
            var itemHeight = Px(pages[selectedIndex].Group is not null && pages.Count(other => other.Group == pages[selectedIndex].Group) > 1
                ? NavSubItemHeight : NavItemHeight);
            _navScroll = Math.Min(Math.Max(_navScroll, selectedTop + itemHeight + top - ClientSize.Height), selectedTop - top);
        }

        _navScroll = Math.Clamp(_navScroll, 0, maxScroll);
        y = top - _navScroll;
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var isSubPage = page.Group is not null && pages.Count(other => other.Group == page.Group) > 1;
            if (isSubPage && (i == 0 || pages[i - 1].Group != page.Group))
            {
                var current = pages[selectedIndex].Group == page.Group;
                DrawNavItem(graphics, page.Group!, page, y, NavItemHeight, 0, _labelFont, current ? Foreground : Muted, selected: false);
                y += Px(NavItemStep);
            }

            var selected = i == selectedIndex;
            DrawNavItem(graphics, isSubPage ? page.Title : page.Group ?? page.Title, page, y, isSubPage ? NavSubItemHeight : NavItemHeight,
                isSubPage ? NavSubIndent : 0, isSubPage ? _navSubFont : _labelFont, selected ? Foreground : Muted, selected);
            y += Px(isSubPage ? NavSubItemStep : NavItemStep);
        }
    }

    private void DrawNavItem(Graphics graphics, string text, SettingsPage target, float y, int height, int indent, Font font, Color color,
        bool selected)
    {
        var item = new RectangleF(Px(8), y, Px(NavWidth - 16), Px(height));
        if (selected)
        {
            using var fill = new SolidBrush(Color.FromArgb(26, Cyan));
            using var path = RoundedRectangle(item, Px(6));
            graphics.FillPath(fill, path);
            using var accent = new SolidBrush(Cyan);
            graphics.FillRectangle(accent, item.X, item.Y + Px(6), Px(2), item.Height - Px(12));
        }

        var textLeft = item.X + Px(12 + indent);
        DrawText(graphics, text, font, color, new RectangleF(textLeft, item.Y, item.Right - textLeft, item.Height), StringAlignment.Center);
        _hitAreas.Add((Rectangle.Round(item), () => Select(target)));
    }

    private void DrawRow(Graphics graphics, SettingsRow row, float y, bool first)
    {
        var left = Px(NavWidth + PagePadding);
        var right = ClientSize.Width - Px(PagePadding);
        if (row is CardRow card)
        {
            DrawCard(graphics, card, left, right, first ? y : y + Px(CardGap));
            return;
        }

        if (row is SectionRow)
        {
            if (!first)
            {
                using var divider = new Pen(Line);
                graphics.DrawLine(divider, left, y + Px(SectionGap - 4), right, y + Px(SectionGap - 4));
                y += Px(SectionGap);
            }

            DrawText(graphics, row.Label.ToUpperInvariant(), _sectionFont, Muted,
                new RectangleF(left, y + Px(8), right - left, Px(SectionHeight - 8)), StringAlignment.Near);
            if (row.Hint is not null)
            {
                DrawText(graphics, row.Hint, _hintFont, Muted, new RectangleF(left, y + Px(SectionHeight) - Px(2), right - left, Px(HintHeight)),
                    StringAlignment.Near);
            }

            return;
        }

        if (row is LauncherSetsRow sets)
        {
            DrawSetPills(graphics, sets, left, right, y);
            return;
        }

        if (row is LauncherHeaderRow header)
        {
            var headerLine = new RectangleF(left, y, right - left, Px(RowHeight));
            using var bold = new Font(_labelFont, FontStyle.Bold);
            DrawText(graphics, header.SizeName, bold, Foreground, headerLine, StringAlignment.Center);
            var countLeft = left + MeasureText(graphics, header.SizeName, bold) + Px(8);
            DrawText(graphics, header.Count, _labelFont, Cyan, headerLine with { X = countLeft, Width = right - countLeft }, StringAlignment.Center);
            if (header.Extra is { } extra)
            {
                var extraLeft = countLeft + MeasureText(graphics, header.Count, _labelFont) + Px(6);
                DrawText(graphics, extra, _labelFont, Color.FromArgb(255, 173, 84), headerLine with { X = extraLeft, Width = right - extraLeft },
                    StringAlignment.Center);
            }

            return;
        }

        if (row is LauncherEntryRow entry)
        {
            if (entry.SizeLine is { } sizeLine)
            {
                DrawSizeLine(graphics, sizeLine, left, right, y);
                y += Px(SizeLineHeight);
            }

            DrawEntryRow(graphics, entry, left, right, y);
            _dropBlock.Add(Rectangle.Round(new RectangleF(left - Px(8), y, right - left + Px(8), Px(RowHeight))));
            return;
        }

        if (row is LauncherAddRow add)
        {
            if (add.TopGap)
            {
                y += Px(AddRowsGap);
            }

            DrawText(graphics, add.Label, _labelFont, Foreground, new RectangleF(left, y, right - left, Px(RowHeight)), StringAlignment.Center);
            DrawButton(graphics, add.Button, null, add.Click, right, y + Px(RowHeight) / 2f);
            _dropBlock.Add(Rectangle.Round(new RectangleF(left - Px(8), y, right - left + Px(8), Px(RowHeight))));
            return;
        }

        if (row is StepRow step)
        {
            DrawStepDot(graphics, step.State, left, y + Px(RowHeight) / 2f);
            left += Px(StepIndent);
        }

        var line = new RectangleF(left, y, right - left, Px(RowHeight));
        DrawText(graphics, row.Label, _labelFont, Foreground, line, StringAlignment.Center);
        if (row.Hint is not null)
        {
            var hintTop = y + Px(RowHeight) - Px(6);
            DrawText(graphics, row.Hint, _hintFont, Muted, new RectangleF(left, hintTop, right - left, Px(HintHeight)), StringAlignment.Near);
            if (row is ActionRow { HintIcon: { } hintIcon })
            {
                var size = Px(13);
                var x = left + MeasureText(graphics, row.Hint, _hintFont) + Px(5);
                DrawIcon(graphics, hintIcon, new RectangleF(x, hintTop + (Px(HintHeight) - size) / 2f - Px(1), size, size));
            }
        }

        var centerY = y + Px(RowHeight) / 2f;
        switch (row)
        {
            case ToggleRow toggle:
                DrawToggle(graphics, toggle, right, centerY);
                break;
            case ChoiceRow choice:
                DrawChoice(graphics, choice, right, centerY);
                break;
            case ActionRow action:
                DrawAction(graphics, action, right, centerY);
                break;
            case MonitorMapRow map:
                DrawMonitorMap(graphics, map, left, right, y, centerY);
                break;
            case StepRow { Button: { } text, Click: { } click }:
                DrawButton(graphics, text, null, click, right, centerY);
                break;
        }
    }

    private void DrawEntryRow(Graphics graphics, LauncherEntryRow row, float left, float right, float y)
    {
        var index = _entryAreas.Count;
        var area = new RectangleF(left - Px(8), y + Px(2), right - left + Px(8), Px(RowHeight) - Px(4));
        _entryAreas.Add((Rectangle.Round(area), row));
        var hovered = index == _hoveredEntry && _draggedEntry < 0;
        if (hovered || index == _draggedEntry)
        {
            using var fill = new SolidBrush(Color.FromArgb(index == _draggedEntry ? 26 : 15, Cyan));
            using var path = RoundedRectangle(area, Px(6));
            graphics.FillPath(fill, path);
            if (index == _draggedEntry)
            {
                using var border = new Pen(Color.FromArgb(150, Cyan));
                graphics.DrawPath(border, path);
            }
        }

        var line = new RectangleF(left, y, right - left, Px(RowHeight));
        var iconSize = Px(20);
        if (row.Icon is not null)
        {
            DrawIcon(graphics, row.Icon, new RectangleF(left, y + (Px(RowHeight) - iconSize) / 2f, iconSize, iconSize));
        }

        var dim = row.Missing || row.Note is not null;
        var nameLeft = left + Px(28);
        DrawText(graphics, row.Name, _labelFont, dim ? Muted : Foreground, line with { X = nameLeft, Width = Px(130) }, StringAlignment.Center);
        var actions = hovered ? Px(row.ShowIn is null ? 118 : 178) : Px(16);
        var target = row.Missing ? $"Missing · {row.Target}" : row.Note is not null ? $"{row.Note} · {row.Target}" : row.Target;
        var targetLeft = nameLeft + Px(140);
        DrawText(graphics, target, _valueFont, row.Missing ? Color.FromArgb(255, 92, 122) : Muted,
            line with { X = targetLeft, Width = Math.Max(0, right - actions - targetLeft) }, StringAlignment.Center);
        if (hovered)
        {
            var removeWidth = MeasureText(graphics, "Remove", _hintFont) + Px(8);
            var renameWidth = MeasureText(graphics, "Rename", _hintFont) + Px(8);
            var remove = new RectangleF(right - Px(16) - removeWidth, y, removeWidth, Px(RowHeight));
            var rename = new RectangleF(remove.X - Px(6) - renameWidth, y, renameWidth, Px(RowHeight));
            DrawText(graphics, "Rename", _hintFont, Ice, rename, StringAlignment.Center, centered: true);
            DrawText(graphics, "Remove", _hintFont, Color.FromArgb(255, 92, 122), remove, StringAlignment.Center, centered: true);
            _hitAreas.Add((Rectangle.Round(rename), row.Rename));
            _hitAreas.Add((Rectangle.Round(remove), row.Remove));
            if (row.ShowIn is { } showIn)
            {
                var showWidth = MeasureText(graphics, "Show in…", _hintFont) + Px(8);
                var show = new RectangleF(rename.X - Px(6) - showWidth, y, showWidth, Px(RowHeight));
                DrawText(graphics, "Show in…", _hintFont, Ice, show, StringAlignment.Center, centered: true);
                _hitAreas.Add((Rectangle.Round(show), showIn));
            }
        }

        if (row.InPeek)
        {
            LitCorner.Draw(graphics, area, Px(6), DpiScale, Cyan, topRight: true, downArm: 20);
        }
    }

    // The same pills as the Launcher: the selected set outlined and tinted in its colour, the others a dot and a muted name.
    private void DrawSetPills(Graphics graphics, LauncherSetsRow row, float left, float right, float y)
    {
        var height = Px(22);
        var top = y + (Px(RowHeight) - height) / 2f;
        var x = left;
        foreach (var set in row.Sets)
        {
            var text = $"{set.Name.ToUpperInvariant()} {set.Count}";
            var textWidth = MeasureText(graphics, text, _hintFont);
            var dot = set.Selected ? 0 : Px(11);
            var width = textWidth + dot + Px(20);
            var bounds = new RectangleF(x, top, width, height);
            using (var path = RoundedRectangle(bounds, height / 2f))
            {
                using var fill = new SolidBrush(Color.FromArgb(set.Selected ? 30 : 0, set.Color));
                using var pen = new Pen(set.Selected ? Color.FromArgb(180, set.Color) : Color.FromArgb(255, 36, 56, 62));
                graphics.FillPath(fill, path);
                graphics.DrawPath(pen, path);
            }

            // The dot and the text are centred together inside the pill, with the same padding on both sides.
            if (!set.Selected)
            {
                using var brush = new SolidBrush(set.Color);
                graphics.FillEllipse(brush, bounds.Left + Px(10), bounds.Top + (height - Px(6)) / 2f, Px(6), Px(6));
            }

            DrawGlyphsCentered(graphics, text, _hintFont, set.Selected ? set.Color : Muted,
                RectangleF.FromLTRB(bounds.Left + Px(10) + dot, top, bounds.Right - Px(10), top + height));
            _hitAreas.Add((Rectangle.Round(bounds), set.Select));
            x += width + Px(6);
        }

        if (row.AddProfile is { } add)
        {
            var bounds = new RectangleF(x, top, Px(26), height);
            using var path = RoundedRectangle(bounds, height / 2f);
            using var pen = new Pen(Color.FromArgb(255, 36, 56, 62));
            graphics.DrawPath(pen, path);
            var center = new PointF(bounds.Left + bounds.Width / 2f, bounds.Top + bounds.Height / 2f);
            using var stroke = new Pen(Muted, Px(1.3f));
            graphics.DrawLine(stroke, center.X - Px(4), center.Y, center.X + Px(4), center.Y);
            graphics.DrawLine(stroke, center.X, center.Y - Px(4), center.X, center.Y + Px(4));
            _hitAreas.Add((Rectangle.Round(bounds), add));
        }
    }

    // While a file or link is dragged over the window, the list and add rows are outlined as one drop zone.
    // At rest the outline is faint, so it hints that files can be dropped here; a drag over it lights it up.
    private void DrawDropBlock(Graphics graphics)
    {
        if (_dropBlock.Count == 0)
        {
            return;
        }

        var block = _dropBlock.Aggregate(Rectangle.Union);
        block.Inflate(Px(4), Px(4));
        using var path = RoundedRectangle(block, Px(8));
        using var pen = new Pen(Color.FromArgb(_externalDrop ? 170 : 40, Cyan), Px(1.5f)) { DashStyle = DashStyle.Dash };
        if (_externalDrop)
        {
            using var fill = new SolidBrush(Color.FromArgb(14, Cyan));
            graphics.FillPath(fill, path);
        }

        graphics.DrawPath(pen, path);
    }

    // A thin orange line with its text sitting on it, above the first entry the current size does not show.
    private void DrawSizeLine(Graphics graphics, string text, float left, float right, float y)
    {
        var orange = Color.FromArgb(255, 173, 84);
        var middle = y + Px(SizeLineHeight) / 2f;
        var width = MeasureText(graphics, text, _hintFont);
        var textLeft = right - width - Px(6);
        using var pen = new Pen(Color.FromArgb(170, orange), Math.Max(1f, Px(1.5f)));
        graphics.DrawLine(pen, left - Px(8), middle, textLeft - Px(8), middle);
        DrawText(graphics, text, _hintFont, orange, new RectangleF(textLeft, y, width + Px(6), Px(SizeLineHeight)), StringAlignment.Center);
    }

    private static int CardLineHeight(CardLine line) => 44 + 16 * line.HintLines;

    private void DrawCard(Graphics graphics, CardRow card, float left, float right, float y)
    {
        DrawText(graphics, card.Label, _cardBoldFont, Foreground, new RectangleF(left, y, right - left, Px(20)), StringAlignment.Near);
        y += Px(CardHeading);
        var box = new RectangleF(left, y, right - left, Px(card.Lines.Sum(CardLineHeight)));
        using (var path = RoundedRectangle(box, Px(8)))
        using (var fill = new SolidBrush(Color.FromArgb(9, 75, 226, 246)))
        using (var border = new Pen(Color.FromArgb(51, 75, 226, 246)))
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(border, path);
        }

        for (var index = 0; index < card.Lines.Count; index++)
        {
            var line = card.Lines[index];
            var height = Px(CardLineHeight(line));
            if (index > 0)
            {
                using var divider = new Pen(Line);
                graphics.DrawLine(divider, left, y, right, y);
            }

            var textLeft = left + Px(CardPadding);
            if (line.Bug || line.Icon is not null)
            {
                var size = Px(line.Bug ? 20 : 24);
                var iconBox = new RectangleF(textLeft + (Px(24) - size) / 2f, y + (height - size) / 2f, size, size);
                if (line.Bug)
                {
                    BugIcon.Draw(graphics, iconBox, Ice, DpiScale);
                }
                else
                {
                    DrawIcon(graphics, line.Icon!, iconBox);
                }

                textLeft += Px(24 + 16);
            }

            var button = DrawCardButton(graphics, line, right - Px(CardPadding), y + height / 2f);
            var textWidth = button.X - Px(CardPadding) - textLeft;
            var titleFont = line.Primary || line.Bold ? _cardBoldFont : _cardFont;
            var hint = WrapHint(graphics, line.Hint, textWidth, line.HintIcon is not null);
            var top = y + (height - Px(20 + 16 * hint.Count)) / 2f;
            DrawText(graphics, line.Title, titleFont, Fade(Foreground, line.Opacity), new RectangleF(textLeft, top, textWidth, Px(20)), StringAlignment.Near);
            if (line.TitleIcon is not null)
            {
                var iconSize = Px(18);
                DrawIcon(graphics, line.TitleIcon, new RectangleF(textLeft + MeasureText(graphics, line.Title, titleFont), top + Px(1), iconSize, iconSize), line.Opacity);
            }

            top += Px(20);
            for (var part = 0; part < hint.Count; part++)
            {
                DrawText(graphics, hint[part], _cardHintFont, Fade(Muted, line.Opacity), new RectangleF(textLeft, top, textWidth + Px(4), Px(16)), StringAlignment.Center);
                if (line.HintIcon is not null && part == hint.Count - 1)
                {
                    DrawIcon(graphics, line.HintIcon, new RectangleF(textLeft + MeasureText(graphics, hint[part], _cardHintFont), top, Px(16), Px(16)), line.Opacity);
                }

                top += Px(16);
            }

            y += height;
        }
    }

    private static Color Fade(Color color, float opacity) => Color.FromArgb((int)(color.A * opacity), color);

    // A picture takes the place of the last full stop, so it moves to the next line together with the last word.
    private List<string> WrapHint(Graphics graphics, string text, float width, bool icon)
    {
        var lines = new List<string>();
        var line = "";
        var words = text.Split(' ');
        for (var index = 0; index < words.Length; index++)
        {
            var next = line.Length == 0 ? words[index] : $"{line} {words[index]}";
            var room = width - (icon && index == words.Length - 1 ? Px(20) : 0);
            if (line.Length > 0 && MeasureText(graphics, next, _cardHintFont) > room)
            {
                lines.Add(line);
                next = words[index];
            }

            line = next;
        }

        lines.Add(line);
        return lines;
    }

    private RectangleF DrawCardButton(Graphics graphics, CardLine line, float right, float centerY)
    {
        if (line.On is { } on)
        {
            DrawToggle(graphics, new ToggleRow(line.Title, () => on, _ => line.Click()), right, centerY);
            return new RectangleF(right - Px(32), centerY - Px(8.5f), Px(32), Px(17));
        }

        var height = Px(28);
        var width = MeasureText(graphics, line.Button, line.Primary ? _cardBoldFont : _cardFont) + Px(24);
        var button = new RectangleF(right - width, centerY - height / 2f, width, height);
        using (var path = RoundedRectangle(button, Px(6)))
        {
            if (line.Primary)
            {
                using var fill = new SolidBrush(Cyan);
                graphics.FillPath(fill, path);
            }
            else
            {
                using var border = new Pen(Color.FromArgb(110, 75, 226, 246));
                graphics.DrawPath(border, path);
            }

            if (line.Shine)
            {
                _shine.Draw(graphics, button, path, DpiScale);
            }
        }

        DrawText(graphics, line.Button, line.Primary ? _cardBoldFont : _cardFont, line.Primary ? Color.FromArgb(4, 33, 28) : Foreground, button,
            StringAlignment.Center, centered: true);
        _hitAreas.Add((Rectangle.Round(button), line.Click));
        return button;
    }

    private void DrawEntryDropLine(Graphics graphics)
    {
        if ((_draggedEntry < 0 && !_externalDrop) || _entryDropIndex < 0 || _entryAreas.Count == 0)
        {
            return;
        }

        var y = _entryDropIndex < _entryAreas.Count ? _entryAreas[_entryDropIndex].Area.Top - Px(1) : _entryAreas[^1].Area.Bottom + Px(1);
        var first = _entryAreas[0].Area;
        using var pen = new Pen(Cyan, Px(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawLine(pen, first.Left + Px(6), y, first.Right - Px(6), y);
    }

    private int EntryAt(Point point) => _entryAreas.FindIndex(entry => entry.Area.Contains(point));

    // Set while the Launcher page is shown: it adds dropped files and links at a list position and says whether any were usable.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<List<string>, int>? LauncherDrop { get; set; }

    private bool AcceptsDrop(DragEventArgs args) => LauncherDrop is not null && _dropBlock.Count > 0
        && NeonMon.Services.LauncherTargets.FromData(args.Data).Count > 0;

    private int DropIndexAt(int y)
    {
        var drop = _entryAreas.FindIndex(entry => y < entry.Area.Top + entry.Area.Height / 2);
        return drop < 0 ? _entryAreas.Count : drop;
    }

    protected override void OnDragEnter(DragEventArgs args)
    {
        base.OnDragEnter(args);
        OnDragOver(args);
    }

    protected override void OnDragOver(DragEventArgs args)
    {
        base.OnDragOver(args);
        var accepted = AcceptsDrop(args);
        args.Effect = accepted ? DragDropEffects.Link : DragDropEffects.None;
        var index = accepted ? DropIndexAt(PointToClient(new Point(args.X, args.Y)).Y) : -1;
        if (accepted != _externalDrop || index != _entryDropIndex)
        {
            _externalDrop = accepted;
            _entryDropIndex = index;
            Invalidate();
        }
    }

    protected override void OnDragLeave(EventArgs args)
    {
        base.OnDragLeave(args);
        _externalDrop = false;
        _entryDropIndex = -1;
        Invalidate();
    }

    protected override void OnDragDrop(DragEventArgs args)
    {
        base.OnDragDrop(args);
        var index = _entryDropIndex;
        _externalDrop = false;
        _entryDropIndex = -1;
        var targets = NeonMon.Services.LauncherTargets.FromData(args.Data);
        if (LauncherDrop is not null && targets.Count > 0)
        {
            LauncherDrop(targets, index < 0 ? int.MaxValue : index);
            SoundRequested?.Invoke(SoundCue.Click);
        }

        Invalidate();
    }

    private void DrawMonitorMap(Graphics graphics, MonitorMapRow map, float left, float right, float y, float centerY)
    {
        var follow = map.FollowMouse();
        DrawChoice(graphics, new ChoiceRow(map.Label, ["Follow mouse", "Pick below"], () => follow ? 0 : 1,
            index => map.SetFollowMouse(index == 0)), right, centerY);

        var area = new RectangleF(left, y + Px(RowHeight), right - left, Px(MapHeight));
        using (var path = RoundedRectangle(area, Px(8)))
        using (var border = new Pen(Line))
        {
            graphics.DrawPath(border, path);
        }

        var monitors = map.Monitors;
        if (monitors.Count == 0)
        {
            return;
        }

        var minX = monitors.Min(monitor => monitor.Bounds.Left);
        var minY = monitors.Min(monitor => monitor.Bounds.Top);
        var spanX = monitors.Max(monitor => monitor.Bounds.Right) - minX;
        var spanY = monitors.Max(monitor => monitor.Bounds.Bottom) - minY;
        var inner = RectangleF.Inflate(area, -Px(12), -Px(10));
        var scale = Math.Min(inner.Width / spanX, inner.Height / spanY);
        var originX = inner.X + (inner.Width - spanX * scale) / 2;
        var originY = inner.Y + (inner.Height - spanY * scale) / 2;
        var current = map.Current();
        for (var i = 0; i < monitors.Count; i++)
        {
            var index = i;
            var bounds = monitors[i].Bounds;
            var tile = RectangleF.Inflate(new RectangleF(originX + (bounds.X - minX) * scale, originY + (bounds.Y - minY) * scale,
                bounds.Width * scale, bounds.Height * scale), -Px(2), -Px(2));
            var selected = !follow && i == current;
            using (var path = RoundedRectangle(tile, Px(3)))
            {
                if (selected)
                {
                    using var fill = new SolidBrush(Color.FromArgb(36, Cyan));
                    graphics.FillPath(fill, path);
                }

                using var border = new Pen(selected ? Cyan : follow ? Line : ControlBorder);
                graphics.DrawPath(border, path);
            }

            if (selected)
            {
                DrawDockMarker(graphics, tile, map.DockEdge(), map.DockOffset());
            }

            DrawText(graphics, $"{i + 1}", _labelFont, selected ? Foreground : Muted, tile, StringAlignment.Center, centered: true);
            if (!follow)
            {
                _hitAreas.Add((Rectangle.Round(tile), () => map.SetMonitor(index)));
                _identifyAreas.Add((Rectangle.Round(tile), bounds, i + 1));
            }
        }

        var hint = follow || current < 0
            ? "Moves to the monitor under the mouse."
            : $"{current + 1} · {monitors[current].Name} · {monitors[current].Bounds.Width}×{monitors[current].Bounds.Height}"
                + (monitors[current].Primary ? " · primary" : "");
        DrawText(graphics, hint, _hintFont, Muted, new RectangleF(left, area.Bottom + Px(4), right - left, Px(HintHeight)), StringAlignment.Near);
    }

    // A short bar on the edge the strip docks to, placed along that edge by the strip's offset.
    private void DrawDockMarker(Graphics graphics, RectangleF tile, DockEdge edge, double offset)
    {
        float thickness = Px(3);
        float inset = Px(3);
        var horizontal = edge is DockEdge.Top or DockEdge.Bottom;
        var edgeLength = horizontal ? tile.Width : tile.Height;
        var length = edgeLength * 0.3f;
        var along = inset + (edgeLength - 2 * inset - length) * (float)Math.Clamp(offset, 0, 1);
        var bar = edge switch
        {
            DockEdge.Top => new RectangleF(tile.X + along, tile.Y + inset, length, thickness),
            DockEdge.Bottom => new RectangleF(tile.X + along, tile.Bottom - inset - thickness, length, thickness),
            DockEdge.Left => new RectangleF(tile.X + inset, tile.Y + along, thickness, length),
            _ => new RectangleF(tile.Right - inset - thickness, tile.Y + along, thickness, length)
        };
        using var path = RoundedRectangle(bar, thickness / 2);
        using var brush = new SolidBrush(Cyan);
        graphics.FillPath(brush, path);
    }

    private void UpdateIdentify(Point location)
    {
        var target = _identifyAreas.FirstOrDefault(candidate => candidate.Area.Contains(location));
        if (target.Area == _identifiedArea)
        {
            return;
        }

        _identifiedArea = target.Area;
        if (target.Area.IsEmpty)
        {
            _identify?.Hide();
            return;
        }

        _identify ??= new IdentifyOverlay();
        _identify.ShowOn(target.Monitor, target.Number);
    }

    private void DrawStepDot(Graphics graphics, StepState state, float left, float centerY)
    {
        var size = Px(10);
        var dot = new RectangleF(left + Px(1), centerY - size / 2f, size, size);
        if (state == StepState.Done)
        {
            using var fill = new SolidBrush(Cyan);
            graphics.FillEllipse(fill, dot);
            return;
        }

        using var pen = new Pen(state == StepState.Current ? Ice : Muted, Px(1.2f));
        graphics.DrawEllipse(pen, dot);
    }

    private void DrawToggle(Graphics graphics, ToggleRow toggle, float right, float centerY)
    {
        var on = toggle.Get();
        var track = new RectangleF(right - Px(32), centerY - Px(8.5f), Px(32), Px(17));
        using (var path = RoundedRectangle(track, track.Height / 2))
        using (var fill = new SolidBrush(on ? Cyan : Color.FromArgb(128, 91, 117, 126)))
        {
            graphics.FillPath(fill, path);
        }

        var knob = Px(13);
        using (var brush = new SolidBrush(on ? Background : Foreground))
        {
            graphics.FillEllipse(brush, on ? track.Right - knob - Px(2) : track.X + Px(2), track.Y + Px(2), knob, knob);
        }

        _hitAreas.Add((Rectangle.Round(track), () => toggle.Set(!on)));
    }

    private void DrawChoice(Graphics graphics, ChoiceRow choice, float right, float centerY)
    {
        var widths = choice.Options.Select(option => MeasureText(graphics, option, _hintFont) + Px(20)).ToArray();
        var height = Px(22);
        var x = right - widths.Sum();
        var outline = new RectangleF(x, centerY - height / 2f, widths.Sum(), height);
        var selected = choice.Get();
        for (var i = 0; i < choice.Options.Count; i++)
        {
            var index = i;
            var segment = new RectangleF(x, outline.Y, widths[i], height);
            if (i == selected)
            {
                using var fill = new SolidBrush(Color.FromArgb(36, Cyan));
                graphics.FillRectangle(fill, segment);
            }

            DrawText(graphics, choice.Options[i], _hintFont, i == selected ? Foreground : Muted, segment, StringAlignment.Center, centered: true);
            _hitAreas.Add((Rectangle.Round(segment), () => choice.Set(index)));
            x += widths[i];
        }

        using var path = RoundedRectangle(outline, Px(6));
        using var border = new Pen(ControlBorder);
        graphics.DrawPath(border, path);
    }

    private void DrawAction(Graphics graphics, ActionRow action, float right, float centerY)
    {
        var button = DrawButton(graphics, action.Button, action.ButtonIcon, action.Click, right, centerY);
        var height = button.Height;
        var valueWidth = Px(210);
        DrawText(graphics, action.Value(), _valueFont, Foreground,
            new RectangleF(button.X - Px(8) - valueWidth, button.Y, valueWidth, height), StringAlignment.Center, alignRight: true);
    }

    private RectangleF DrawButton(Graphics graphics, string text, Image? icon, Action click, float right, float centerY)
    {
        var height = Px(22);
        var iconSize = Px(15);
        var iconSpace = icon is null ? 0 : iconSize + Px(5);
        var buttonWidth = MeasureText(graphics, text, _hintFont) + iconSpace + Px(20);
        var button = new RectangleF(right - buttonWidth, centerY - height / 2f, buttonWidth, height);
        using (var path = RoundedRectangle(button, Px(6)))
        using (var border = new Pen(Color.FromArgb(110, 75, 226, 246)))
        {
            graphics.DrawPath(border, path);
        }

        if (icon is not null)
        {
            DrawIcon(graphics, icon, new RectangleF(button.X + Px(10), centerY - iconSize / 2f, iconSize, iconSize));
        }

        DrawText(graphics, text, _hintFont, Ice, new RectangleF(button.X + iconSpace, button.Y, button.Width - iconSpace, height),
            StringAlignment.Center, centered: true);
        _hitAreas.Add((Rectangle.Round(button), click));
        return button;
    }

    private static void DrawIcon(Graphics graphics, Image icon, RectangleF bounds, float opacity = 1)
    {
        var previous = graphics.InterpolationMode;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (opacity >= 1)
        {
            graphics.DrawImage(icon, bounds);
        }
        else
        {
            using var attributes = new System.Drawing.Imaging.ImageAttributes();
            attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = opacity });
            graphics.DrawImage(icon, Rectangle.Round(bounds), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, attributes);
        }

        graphics.InterpolationMode = previous;
    }

    // Default layout, not typographic: see WidgetForm.DrawText. Its side padding is taken off the measure and given
    // back to the bounds, so widths and positions stay as before.
    private static float MeasureText(Graphics graphics, string text, Font font) =>
        Math.Max(0, graphics.MeasureString(text, font, PointF.Empty, StringFormat.GenericDefault).Width - font.Size / 3f);

    private static void DrawText(Graphics graphics, string text, Font font, Color color, RectangleF bounds, StringAlignment vertical,
        bool centered = false, bool alignRight = false)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            LineAlignment = vertical,
            Alignment = centered ? StringAlignment.Center : alignRight ? StringAlignment.Far : StringAlignment.Near,
            Trimming = alignRight ? StringTrimming.EllipsisPath : StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        var pad = font.Size / 6f;
        graphics.DrawString(text, font, brush, new RectangleF(bounds.X - pad, bounds.Y, bounds.Width + 2 * pad, bounds.Height), format);
    }

    // Line-box centring leaves capitals and digits sitting high, since the box reserves room for descenders; this
    // centres the drawn letters themselves, which is what a pill label needs.
    // The vertical centre comes from where capitals actually land once drawn: at small sizes grid fitting moves them a
    // pixel or two away from where the outlines say, so the outline bounds alone leave the text sitting high.
    private static void DrawGlyphsCentered(Graphics graphics, string text, Font font, Color color, RectangleF box)
    {
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        using var path = new GraphicsPath();
        path.AddString(text, font.FontFamily, (int)font.Style, graphics.DpiY * font.SizeInPoints / 72f, PointF.Empty, format);
        var glyphs = path.GetBounds();
        var (inkTop, inkBottom) = CapitalInk(graphics, font, format);
        var origin = new PointF(box.Left + (box.Width - glyphs.Width) / 2f - glyphs.Left,
            (float)Math.Ceiling(box.Top + box.Height / 2f - (inkTop + inkBottom) / 2f));
        using var brush = new SolidBrush(color);
        graphics.DrawString(text, font, brush, origin, format);
    }

    private static readonly Dictionary<(string Family, float Size, FontStyle Style, TextRenderingHint Hint), (float Top, float Bottom)> CapitalInkCache = [];

    // Rows that capitals and digits cover when drawn at y = 0, found by drawing them once and looking at the pixels.
    private static (float Top, float Bottom) CapitalInk(Graphics graphics, Font font, StringFormat format)
    {
        var key = (font.FontFamily.Name, font.Size, font.Style, graphics.TextRenderingHint);
        if (CapitalInkCache.TryGetValue(key, out var ink))
        {
            return ink;
        }

        const int pad = 8;
        var height = (int)Math.Ceiling(font.GetHeight(graphics)) + 2 * pad;
        using var probe = new Bitmap(200, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var draw = Graphics.FromImage(probe))
        {
            draw.Clear(Color.Black);
            draw.TextRenderingHint = graphics.TextRenderingHint;
            draw.DrawString("AHMW0458", font, Brushes.White, new PointF(2, pad), format);
        }

        int top = -1, bottom = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < probe.Width; x++)
            {
                if (probe.GetPixel(x, y).G > 96)
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                    break;
                }
            }
        }

        ink = top < 0 ? (0f, font.GetHeight(graphics)) : (top - pad, bottom + 1 - pad);
        CapitalInkCache[key] = ink;
        return ink;
    }

    private static GraphicsPath RoundedRectangle(RectangleF rectangle, float radius)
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

    protected override void OnMouseMove(MouseEventArgs args)
    {
        base.OnMouseMove(args);
        if (_draggingThumb)
        {
            var range = _track.Height - _thumb.Height;
            var pages = _pages();
            var contentRange = ContentHeight(pages[SelectedIndex(pages)]) - ClientSize.Height;
            ScrollTo(_dragStartScroll + (args.Y - _dragStartY) * (range > 0 ? contentRange / range : 0));
            return;
        }

        if (_pressedEntry >= 0)
        {
            if (_draggedEntry < 0 && Math.Abs(args.Y - _entryPressPoint.Y) + Math.Abs(args.X - _entryPressPoint.X) > 4)
            {
                _draggedEntry = _pressedEntry;
            }

            if (_draggedEntry >= 0)
            {
                var drop = _entryAreas.FindIndex(entry => args.Y < entry.Area.Top + entry.Area.Height / 2);
                _entryDropIndex = drop < 0 ? _entryAreas.Count : drop;
                Cursor = Cursors.SizeNS;
                Invalidate();
                return;
            }
        }

        var hoveredEntry = EntryAt(args.Location);
        if (hoveredEntry != _hoveredEntry)
        {
            _hoveredEntry = hoveredEntry;
            Invalidate();
        }

        UpdateIdentify(args.Location);
        var hovered = _hitAreas.FirstOrDefault(hit => hit.Area.Contains(args.Location)).Area;
        Cursor = hovered.IsEmpty ? Cursors.Default : Cursors.Hand;
        if (hovered != _hoveredArea)
        {
            _hoveredArea = hovered;
            if (!hovered.IsEmpty)
            {
                SoundRequested?.Invoke(SoundCue.Hover);
            }
        }
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        base.OnMouseLeave(args);
        _hoveredArea = Rectangle.Empty;
        if (_hoveredEntry >= 0 && _draggedEntry < 0)
        {
            _hoveredEntry = -1;
            Invalidate();
        }

        UpdateIdentify(new Point(-1, -1));
    }

    protected override void OnDeactivate(EventArgs args)
    {
        base.OnDeactivate(args);
        UpdateIdentify(new Point(-1, -1));
    }

    protected override void OnMouseClick(MouseEventArgs args)
    {
        base.OnMouseClick(args);
        if (args.Button != MouseButtons.Left || _suppressClick)
        {
            _suppressClick = false;
            return;
        }

        foreach (var hit in _hitAreas)
        {
            if (hit.Area.Contains(args.Location))
            {
                hit.Click();
                SoundRequested?.Invoke(SoundCue.Click);
                Invalidate();
                return;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _labelFont?.Dispose();
            _hintFont?.Dispose();
            _sectionFont?.Dispose();
            _valueFont?.Dispose();
            _navSubFont?.Dispose();
            _cardFont?.Dispose();
            _cardBoldFont?.Dispose();
            _cardHintFont?.Dispose();
            _shine.Dispose();
            _identify?.Dispose();
        }

        base.Dispose(disposing);
    }

    private const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
