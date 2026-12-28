using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using NeonMon.Models;

namespace NeonMon.UI;

// Pages that share a Group are tabs on that group's page; a group with one page shows no tabs.
internal sealed record SettingsPage(string Title, IReadOnlyList<SettingsRow> Rows, string? Group = null)
{
    public SettingsIcon Icon { get; init; }

    // A pulse's own on/off switch, shown beside the page name on every tab.
    public ToggleRow? Switch { get; init; }
    public bool Beta { get; init; }
    public string? Intro { get; init; }

    public string Name => Group ?? Title;
}

internal abstract record SettingsRow(string Label, string? Hint = null);

// Starts a card: the rows after it, up to the next section, sit in one panel. Dim fades them and turns off their controls.
internal sealed record SectionRow(string Label, SettingsIcon Icon, string? Hint = null, bool Dim = false) : SettingsRow(Label, Hint);

internal sealed record ToggleRow(string Label, Func<bool> Get, Action<bool> Set, string? Hint = null) : SettingsRow(Label, Hint)
{
    public string? Value { get; init; }
    public bool Beta { get; init; }
}

internal sealed record ChoiceRow(string Label, IReadOnlyList<string> Options, Func<int> Get, Action<int> Set, string? Hint = null)
    : SettingsRow(Label, Hint);

// A pulse's mute button. Pressed, it grows into the lengths to pick from; End says when a running mute ends.
internal sealed record MuteRow(string Label, string? End, IReadOnlyList<string> Lengths, Action<int> Mute, Action Unmute) : SettingsRow(Label);

internal sealed record ActionRow(string Label, Func<string> Value, string Button, Action Click, string? Hint = null) : SettingsRow(Label, Hint)
{
    // The button says Copied for a moment instead of its own text.
    public bool Copied { get; init; }
}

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
internal sealed record CardRow(string Label, SettingsIcon Icon, IReadOnlyList<CardLine> Lines) : SettingsRow(Label);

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

    // The least room kept for the hint, so a text that changes does not move the page.
    public int HintLines { get; init; } = 1;
}

internal sealed class SettingsForm : Form
{
    private const int LogicalWidth = 760;
    private const int LogicalHeight = 600;
    private const int NavWidth = 176;
    private const int NavPadding = 12;
    private const int NavItemHeight = 34;
    private const int NavItemStep = 36;
    private const int NavHeadingSpace = 20;
    private const int NavHeadingHeight = 22;
    private const int PagePadding = 18;
    private const int PageTop = 16;
    private const int TitleHeight = 26;
    private const int TabsHeight = 34;
    private const int SectionIconSize = 20;
    private const int SectionHeight = 27;
    private const int SectionHintHeight = 19;
    private const int SectionGap = 20;
    private const int IntroHeight = 32;
    private const int RowHeight = 34;
    private const int CardRowHeight = 44;
    private const int LabelHeight = 20;
    private const int HintHeight = 16;
    private const int ControlHeight = 28;
    private const int ValueWidth = 210;
    private const int MapHeight = 88;
    private const int StepIndent = 20;
    private const int AddRowsGap = 12;
    private const int SizeLineHeight = 18;
    private const int CardPadding = 16;
    private const int HeartFillMs = 700;
    private const int HeartDrainMs = 280;
    private const int ScrollStretch = 54;
    private const int BarZone = 16;
    private const int BarRestMs = 1000;
    private const int BarFrameMs = 10;
    private const int BarInMs = 180;
    private const int BarOutMs = 260;
    private const int SwitchMs = 240;
    private const int PushMs = 280;
    private const int MuteMs = 340;
    private const int HoverMs = 120;
    private const int PressMs = 60;
    private const int ReleaseMs = 180;
    private const int DragEdge = 48;
    private const int DragSpeed = 12;

    private static readonly Color Background = Color.FromArgb(7, 16, 21);
    private static readonly Color Foreground = Color.FromArgb(224, 246, 249);
    private static readonly Color Muted = Color.FromArgb(104, 147, 157);
    private static readonly Color Soft = Color.FromArgb(143, 179, 187);
    private static readonly Color NavHeading = Color.FromArgb(180, 208, 215);
    private static readonly Color Cyan = Color.FromArgb(49, 247, 210);
    private static readonly Color Ice = Color.FromArgb(117, 241, 255);
    private static readonly Color Line = Color.FromArgb(28, 75, 226, 246);
    private static readonly Color ControlBorder = Color.FromArgb(70, 75, 226, 246);
    private static readonly Color CardFill = Color.FromArgb(9, 75, 226, 246);
    private static readonly Color CardBorder = Color.FromArgb(51, 75, 226, 246);
    private static readonly Color ButtonBorder = Color.FromArgb(110, 75, 226, 246);
    private static readonly Color MutedFill = Color.FromArgb(23, 48, 76);
    private static readonly Color MutedBorder = Color.FromArgb(77, 114, 150);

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
    private float _contentHeight;
    private float _heartLevel;
    private float _heartScale = 1;
    private int _heartRun;
    private RectangleF _track;
    private RectangleF _thumb;
    private bool _draggingThumb;
    private readonly SmoothScroll _glide;
    private readonly System.Windows.Forms.Timer _barTimer = new();
    private float _barShown;
    private long _barUsed;
    private long _barTick;
    private Point? _pointer;
    private readonly Tweens _controls;
    private readonly Tweens _pageMotion;
    private string _section = "";
    private RectangleF _tabLine;
    private Bitmap? _leaving;
    private Point _leavingAt;
    private Size _pushWay;
    private float _pushed;
    private Rectangle _pressedArea;
    private int _bodyTop;

    // How many of the hit areas, counted from the first, belong to the list and the pinned header; the rest scroll below it.
    private int _fixedAreas;
    private Strip? _strip;
    private readonly System.Windows.Forms.Timer _dragScroll = new() { Interval = 10 };
    private int _dragY;
    private Rectangle _hoveredArea;
    private float _dragStartY;
    private float _dragStartScroll;
    private Font _titleFont = null!;
    private Font _headingFont = null!;
    private Font _labelFont = null!;
    private Font _controlFont = null!;
    private Font _navHeadingFont = null!;
    private Font _hintFont = null!;
    private Font _valueFont = null!;
    private Font _betaFont = null!;
    private readonly ButtonShine _shine;

    public SettingsForm(Func<IReadOnlyList<SettingsPage>> pages, Icon icon)
    {
        _pages = pages;
        _shine = new ButtonShine(this);
        _glide = new SmoothScroll(() => _scroll, () => MaxScroll, position => MoveTo(MathF.Round(position))) { FrameMs = 10 };
        _barTimer.Tick += (_, _) => StepBar();
        _controls = new Tweens(this);
        _pageMotion = new Tweens(this);
        _dragScroll.Tick += (_, _) => StepDragScroll();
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
        ClientSize = WindowSize(Screen.FromPoint(Cursor.Position));
    }

    // At high scaling the full height may not fit the screen; the page scrolls, so a lower window still shows everything.
    private Size WindowSize(Screen screen)
    {
        var height = Px(LogicalHeight);
        var room = screen.WorkingArea.Height - Px(48);
        return new Size(Px(LogicalWidth), RenderDpi is null ? Math.Min(height, room) : height);
    }

    // page is a page title or group prefix, optionally followed by /tab title: General, Quota, Quota/Min-max.
    // A tab that does not exist opens the group's first one.
    internal void ShowPage(string page)
    {
        var pages = _pages();
        var parts = page.Split('/', 2);
        var group = pages.Where(candidate => candidate.Name.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase)).ToList();
        Select(group.FirstOrDefault(candidate => parts.Length > 1 && candidate.Title.Equals(parts[1], StringComparison.OrdinalIgnoreCase))
            ?? group.FirstOrDefault() ?? pages[0]);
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
        if (KeyCapture?.Invoke(keyData) == true || CloseMuteLengths(keyData) || HandleNavigationKey(keyData))
        {
            Invalidate();
            return true;
        }

        return base.ProcessCmdKey(ref message, keyData);
    }

    private bool CloseMuteLengths(Keys keyData)
    {
        if (keyData != Keys.Escape || _choosingMute is null)
        {
            return false;
        }

        _choosingMute = null;
        return true;
    }

    private bool HandleNavigationKey(Keys keyData)
    {
        if (keyData is (Keys.Control | Keys.Tab) or (Keys.Control | Keys.Shift | Keys.Tab))
        {
            var pages = _pages();
            var step = keyData.HasFlag(Keys.Shift) ? -1 : 1;
            Select(pages[(SelectedIndex(pages) + step + pages.Count) % pages.Count]);
            return true;
        }

        float? by = keyData switch
        {
            Keys.Up => -Px(RowHeight),
            Keys.Down => Px(RowHeight),
            Keys.PageUp => -BodyArea.Height * 0.8f,
            Keys.PageDown => BodyArea.Height * 0.8f,
            Keys.Home => -_scroll,
            Keys.End => MaxScroll - _scroll,
            _ => null
        };
        if (by is null)
        {
            return false;
        }

        Glide(by.Value);
        return true;
    }

    private void Select(SettingsPage page)
    {
        var wasSupport = _selected.Title == SupportTitle;
        if (_selected != (page.Group, page.Title))
        {
            StartPush(page);
            if (page.Group is null || page.Group != _selected.Group)
            {
                _pageMotion.Forget(TabLeft);
                _pageMotion.Forget(TabWidth);
            }

            _controls.Clear();
            _choosingMute = null;
        }

        DropStrip();
        _selected = (page.Group, page.Title);
        _glide.Stop();
        _scroll = 0;
        WakeBar();
        if (wasSupport != (page.Title == SupportTitle))
        {
            AnimateHeart(page.Title == SupportTitle);
        }
    }

    internal const string SupportTitle = "Support";
    private const string PagePush = "page";
    private const string ListLight = "list";
    private const string TabLeft = "tab left";
    private const string TabWidth = "tab width";

    // Opening Support fills its heart from the inside out, then it beats twice, the second time softer; leaving empties it
    // back to the middle. A new run replaces one still going.
    private void AnimateHeart(bool fill)
    {
        var run = ++_heartRun;
        var from = _heartLevel;
        Motion.Run(this, fill ? HeartFillMs : HeartDrainMs, progress =>
        {
            if (run != _heartRun)
            {
                return;
            }

            const float filled = 0.45f;
            var grown = fill ? Math.Min(1, progress / filled) : progress;
            _heartLevel = from + ((fill ? 1 : 0) - from) * (grown * grown * (3 - 2 * grown));
            var beat = fill ? Math.Clamp((progress - filled) / (1 - filled), 0, 1) * 2 : 0;
            _heartScale = 1 + (beat <= 1 ? 0.16f : 0.08f) * MathF.Abs(MathF.Sin(MathF.PI * beat));
            Invalidate(new Rectangle(0, 0, Px(NavWidth), ClientSize.Height));
        });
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
        DisposeFonts();
        _titleFont = CreateFont("Segoe UI Semibold", 12.75f, FontStyle.Regular);
        _headingFont = CreateFont("Segoe UI Semibold", 10.5f, FontStyle.Regular);
        _labelFont = CreateFont("Segoe UI", 10.5f, FontStyle.Regular);
        _controlFont = CreateFont("Segoe UI", 9.75f, FontStyle.Regular);
        _navHeadingFont = CreateFont("Segoe UI Semibold", 9.75f, FontStyle.Regular);
        _hintFont = CreateFont("Segoe UI", 9f, FontStyle.Regular);
        _valueFont = CreateFont("Consolas", 9f, FontStyle.Regular);
        _betaFont = CreateFont("Segoe UI", 8.25f, FontStyle.Regular);
    }

    private void DisposeFonts()
    {
        foreach (var font in new Font?[] { _titleFont, _headingFont, _labelFont, _controlFont, _navHeadingFont, _hintFont, _valueFont, _betaFont })
        {
            font?.Dispose();
        }
    }

    // One row where it goes on the page: Hint holds its wrapped lines, Divider a line above it inside its card.
    private sealed record PlacedRow(SettingsRow Row, float Top, float Height, IReadOnlyList<string> Hint, bool Divider);

    private sealed record PlacedCard(float Top, float Height, bool Dim);

    private sealed record PageLayout(List<PlacedRow> Rows, List<PlacedCard> Cards, float Height);

    private int ContentLeft => Px(NavWidth + PagePadding);

    private int ContentRight => ClientSize.Width - Px(PagePadding);

    private static bool HasTabs(IReadOnlyList<SettingsPage> pages, SettingsPage page) =>
        page.Group is not null && pages.Count(other => other.Group == page.Group) > 1;

    // The page name, switch and tabs stay put; everything below them scrolls.
    private int PinnedHeight(IReadOnlyList<SettingsPage> pages, SettingsPage page) =>
        Px(PageTop) + Px(TitleHeight) + (HasTabs(pages, page) ? Px(8) + Px(TabsHeight) + Px(1) + 1 : Px(8));

    private float HeadHeight(IReadOnlyList<SettingsPage> pages, SettingsPage page) =>
        Px(PageTop) + Px(TitleHeight) + (HasTabs(pages, page) ? Px(8) + Px(TabsHeight) + Px(16) : Px(14)) + (page.Intro is null ? 0 : Px(IntroHeight));

    private PageLayout Arrange(Graphics graphics, IReadOnlyList<SettingsPage> pages, SettingsPage page)
    {
        var rows = new List<PlacedRow>();
        var cards = new List<PlacedCard>();
        var y = HeadHeight(pages, page);
        float? cardTop = null;
        var dim = false;
        void CloseCard()
        {
            if (cardTop is { } top)
            {
                cards.Add(new PlacedCard(top, y - top, dim));
                cardTop = null;
            }
        }

        foreach (var row in page.Rows)
        {
            IReadOnlyList<string> hint = [];
            var divider = false;
            float height;
            if (row is SectionRow or CardRow)
            {
                CloseCard();
                y += rows.Count > 0 ? Px(SectionGap) : 0;
                dim = row is SectionRow { Dim: true };
                height = Px(SectionHeight) + (row.Hint is null ? 0 : Px(SectionHintHeight))
                    + (row is CardRow card ? card.Lines.Sum(line => CardLineHeight(graphics, line)) : 0);
            }
            else if (row is LauncherSetsRow or LauncherHeaderRow or LauncherEntryRow or LauncherAddRow)
            {
                CloseCard();
                height = Px(RowHeight + (row is LauncherAddRow { TopGap: true } ? AddRowsGap : 0) + (row is LauncherEntryRow { SizeLine: not null } ? SizeLineHeight : 0));
            }
            else
            {
                divider = cardTop is not null;
                cardTop ??= y;
                hint = row.Hint is null ? [] : WrapHint(graphics, row.Hint, HintWidth(graphics, row), icon: false);
                height = Px(hint.Count == 0 ? CardRowHeight : 2 * 9 + LabelHeight + HintHeight * hint.Count)
                    + (row is MonitorMapRow ? Px(4 + MapHeight + 5 + HintHeight + 8) : 0);
            }

            rows.Add(new PlacedRow(row, y, height, hint, divider));
            y += height;
        }

        CloseCard();
        return new PageLayout(rows, cards, y + Px(PagePadding));
    }

    private float HintWidth(Graphics graphics, SettingsRow row) =>
        ContentRight - ContentLeft - 2 * Px(CardPadding) - (row is StepRow ? Px(StepIndent) : 0) - Px(8) - row switch
        {
            ToggleRow toggle => Px(32) + (toggle.Value is null ? 0 : MeasureText(graphics, toggle.Value, _valueFont) + Px(10)),
            ChoiceRow choice => ChoiceWidths(graphics, choice.Options).Sum(),
            ActionRow action => ButtonWidth(graphics, action.Button) + (action.Value() is { Length: > 0 } value
                ? Math.Min(Px(ValueWidth), MeasureText(graphics, value, _valueFont)) + Px(10) : 0),
            StepRow { Button: { } text } => ButtonWidth(graphics, text),
            _ => 0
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
        EndPush();
        DropStrip();
        ClientSize = WindowSize(Screen.FromControl(this));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        // Only the bar moved, and nothing of the page is under it.
        if (!_track.IsEmpty && args.ClipRectangle.X >= ClientSize.Width - Px(BarZone))
        {
            DrawScrollBar(graphics, _contentHeight);
            return;
        }

        var content = ContentArea;
        if (_leaving is not null)
        {
            _strip ??= CreateStrip(graphics);
            _pushed = _pageMotion.Follow(PagePush, 1, PushMs, content, settle: true);
            if (_pushed >= 1)
            {
                EndPush();
            }
        }

        if (_leaving is not null
            || ((_glide.Active || _draggingThumb) && !_controls.Active && _draggedEntry < 0 && !_externalDrop && _pressedArea.IsEmpty))
        {
            _strip ??= CreateStrip(graphics);
            DrawStrip(graphics, _strip, args.ClipRectangle);
        }
        else
        {
            DropStrip();
            var pages = _pages();
            var page = pages[SelectedIndex(pages)];
            var layout = Arrange(graphics, pages, page);
            _contentHeight = layout.Height;
            if (!_glide.Active)
            {
                _scroll = Math.Clamp(_scroll, 0, MaxScroll);
            }

            DrawFixed(graphics, pages, page);
            graphics.SetClip(BodyArea);
            DrawContent(graphics, pages, page, layout, ClientSize.Height);
            graphics.SetClip(content);
        }

        if (!_tabLine.IsEmpty)
        {
            var row = _tabLine with { X = ContentLeft, Width = ContentRight - ContentLeft };
            var left = _pageMotion.Follow(TabLeft, _tabLine.X, PushMs, row, settle: true);
            var width = _pageMotion.Follow(TabWidth, _tabLine.Width, PushMs, row, settle: true);
            using var accent = new SolidBrush(Cyan);
            graphics.FillRectangle(accent, left, row.Y, width, row.Height);
        }

        // The name of the page changes at once, so it comes up softly while the page below it moves in.
        if (_leaving is not null && _pushWay.Height != 0)
        {
            using var veil = new SolidBrush(Color.FromArgb((int)(180 * (1 - _pushed)), Background));
            graphics.FillRectangle(veil, content.X, 0, content.Width, _bodyTop);
        }

        graphics.ResetClip();
        DrawScrollBar(graphics, _contentHeight);
    }

    private Rectangle ContentArea => new(Px(NavWidth) + 1, 0, ClientSize.Width - Px(NavWidth) - 1, ClientSize.Height);

    private Rectangle BodyArea => Rectangle.FromLTRB(ContentArea.Left, _bodyTop, ContentArea.Right, ContentArea.Bottom);

    private void DrawFixed(Graphics graphics, IReadOnlyList<SettingsPage> pages, SettingsPage page)
    {
        _bodyTop = PinnedHeight(pages, page);
        _hitAreas.Clear();
        DrawNavigation(graphics, pages, page);
        DrawHead(graphics, pages, page);
        _fixedAreas = _hitAreas.Count;
    }

    private void DrawContent(Graphics graphics, IReadOnlyList<SettingsPage> pages, SettingsPage page, PageLayout layout, float bottom)
    {
        _identifyAreas.Clear();
        _entryAreas.Clear();
        _dropBlock.Clear();
        if (page.Intro is not null)
        {
            DrawText(graphics, page.Intro, _hintFont, Soft,
                new RectangleF(ContentLeft, HeadHeight(pages, page) - Px(IntroHeight) - _scroll, ContentRight - ContentLeft, Px(18)), StringAlignment.Near);
        }

        foreach (var card in layout.Cards)
        {
            DrawPanel(graphics, new RectangleF(ContentLeft, card.Top - _scroll, ContentRight - ContentLeft, card.Height));
        }

        foreach (var placed in layout.Rows)
        {
            if (placed.Row is SectionRow or CardRow)
            {
                _section = placed.Row.Label;
            }

            // A drag counts entries by their place in the list, so those scrolled out of view are drawn too.
            var y = placed.Top - _scroll;
            if (placed.Row is LauncherEntryRow || (y + placed.Height > 0 && y < bottom))
            {
                var controls = _hitAreas.Count;
                DrawRow(graphics, placed, y);
                if (layout.Cards.Any(card => card.Dim && placed.Top >= card.Top && placed.Top < card.Top + card.Height))
                {
                    _hitAreas.RemoveRange(controls, _hitAreas.Count - controls);
                }
            }
        }

        foreach (var card in layout.Cards.Where(card => card.Dim))
        {
            using var path = RoundedRectangle(new RectangleF(ContentLeft, card.Top - _scroll, ContentRight - ContentLeft, card.Height), Px(8));
            using var veil = new SolidBrush(Color.FromArgb(130, Background));
            graphics.FillPath(veil, path);
        }

        DrawDropBlock(graphics);
        DrawEntryDropLine(graphics);
        if (!page.Rows.OfType<CardRow>().Any(card => card.Lines.Any(line => line.Shine)))
        {
            _shine.Stop();
        }
    }

    // The whole page drawn once, unscrolled, with what can be clicked on it. While the page glides or fades in, each frame
    // only moves this picture: drawing all the text again takes longer than a frame lasts. It is dropped once the page rests.
    private sealed record Strip(Bitmap Picture, IReadOnlyList<SettingsPage> Pages, SettingsPage Page, List<(Rectangle Area, Action Click)> Hits,
        List<(Rectangle Area, LauncherEntryRow Row)> Entries, List<Rectangle> Drops, List<(Rectangle Area, Rectangle Monitor, int Number)> Monitors);

    private Strip CreateStrip(Graphics screen)
    {
        var pages = _pages();
        var page = pages[SelectedIndex(pages)];
        var layout = Arrange(screen, pages, page);
        _contentHeight = layout.Height;
        var content = ContentArea;
        var height = (int)Math.Max(_contentHeight, content.Height);
        var picture = new Bitmap(content.Width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        picture.SetResolution(screen.DpiX, screen.DpiY);
        using var graphics = Graphics.FromImage(picture);
        graphics.Clear(Background);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        graphics.TranslateTransform(-content.X, 0);
        var (scroll, hovered, entry) = (_scroll, _hoveredArea, _hoveredEntry);
        (_scroll, _hoveredArea, _hoveredEntry) = (0, Rectangle.Empty, -1);
        _hitAreas.Clear();
        DrawContent(graphics, pages, page, layout, height);
        (_scroll, _hoveredArea, _hoveredEntry) = (scroll, hovered, entry);
        _fixedAreas = -1;
        return new Strip(picture, pages, page, [.. _hitAreas], [.. _entryAreas], [.. _dropBlock], [.. _identifyAreas]);
    }

    private void DrawStrip(Graphics graphics, Strip strip, Rectangle clip)
    {
        if (_fixedAreas < 0 || clip.X < ContentArea.X || clip.Y < _bodyTop)
        {
            DrawFixed(graphics, strip.Pages, strip.Page);
        }
        else
        {
            _hitAreas.RemoveRange(_fixedAreas, _hitAreas.Count - _fixedAreas);
        }

        var entering = _leaving is null ? Size.Empty : Pushed(1 - _pushed);
        var top = entering.Height - (int)MathF.Round(_scroll);
        Rectangle Moved(Rectangle area) => new(area.X + entering.Width, area.Y + top, area.Width, area.Height);
        _hitAreas.AddRange(strip.Hits.Select(hit => (Moved(hit.Area), hit.Click)));
        _entryAreas.Clear();
        _entryAreas.AddRange(strip.Entries.Select(entry => (Moved(entry.Area), entry.Row)));
        _dropBlock.Clear();
        _dropBlock.AddRange(strip.Drops.Select(Moved));
        _identifyAreas.Clear();
        _identifyAreas.AddRange(strip.Monitors.Select(monitor => (Moved(monitor.Area), monitor.Monitor, monitor.Number)));

        graphics.SetClip(BodyArea);
        DrawBody(graphics, strip);
        graphics.SetClip(ContentArea);
    }

    // How far a page is along the way of the push, in whole pixels: 0 in place, 1 a full page away.
    private Size Pushed(float amount) => new((int)MathF.Round(_pushWay.Width * amount), (int)MathF.Round(_pushWay.Height * amount));

    private void DrawBody(Graphics graphics, Strip strip)
    {
        var entering = Size.Empty;
        if (_leaving is not null)
        {
            entering = Pushed(1 - _pushed);
            DrawPicture(graphics, _leaving, _leavingAt.X + entering.Width - _pushWay.Width, _leavingAt.Y + entering.Height - _pushWay.Height);
        }

        // The picture is blank where the pinned header goes; that part must not cover the page that leaves.
        var state = graphics.Save();
        var body = BodyArea;
        body.Offset(entering.Width, entering.Height);
        graphics.IntersectClip(body);
        DrawPicture(graphics, strip.Picture, ContentArea.X + entering.Width, entering.Height - (int)MathF.Round(_scroll));
        graphics.Restore(state);
    }

    private static void DrawPicture(Graphics graphics, Bitmap picture, int x, int y)
    {
        var state = graphics.Save();
        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.DrawImage(picture, new Rectangle(x, y, picture.Width, picture.Height), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel);
        graphics.Restore(state);
    }

    // The new page pushes the old one out: sideways between tabs, up or down between pages of the list. What leaves is a
    // picture of what is on screen now, so a quick second click carries on from the middle of the first push.
    private void StartPush(SettingsPage page)
    {
        if (!Motion.Enabled || !IsHandleCreated || _bodyTop == 0)
        {
            return;
        }

        var pages = _pages().ToList();
        var from = pages.FindIndex(other => other.Group == _selected.Group && other.Title == _selected.Title);
        var to = pages.FindIndex(other => other.Group == page.Group && other.Title == page.Title);
        var body = BodyArea;
        var picture = new Bitmap(body.Width, body.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var screen = CreateGraphics())
        using (var graphics = Graphics.FromImage(picture))
        {
            _strip ??= CreateStrip(screen);
            graphics.Clear(Background);
            graphics.TranslateTransform(-body.X, -body.Y);
            DrawBody(graphics, _strip);
        }

        _leaving?.Dispose();
        _leaving = picture;
        _leavingAt = body.Location;
        var way = to < from ? -1 : 1;
        _pushWay = page.Group is not null && page.Group == _selected.Group ? new Size(way * body.Width, 0) : new Size(0, way * body.Height);
        _pushed = 0;
        _pageMotion.Set(PagePush, 0);
    }

    private void EndPush()
    {
        _leaving?.Dispose();
        _leaving = null;
        _pushed = 0;
    }

    private void DropStrip()
    {
        _strip?.Picture.Dispose();
        _strip = null;
    }

    // The page area scrolls when it is taller than the window; the navigation stays put. At rest the bar is off the
    // right edge; it slides in from there and back out.
    private void DrawScrollBar(Graphics graphics, float contentHeight)
    {
        var visible = (float)ClientSize.Height - _bodyTop;
        contentHeight -= _bodyTop;
        if (contentHeight <= visible)
        {
            _track = _thumb = RectangleF.Empty;
            return;
        }

        _track = new RectangleF(ClientSize.Width - Px(9), _bodyTop + Px(8), Px(5), visible - Px(16));
        var thumbHeight = Math.Max(Px(28), _track.Height * visible / contentHeight);
        var thumbTop = _track.Y + (_track.Height - thumbHeight) * Math.Clamp(_scroll / (contentHeight - visible), 0, 1);
        _thumb = new RectangleF(_track.X, thumbTop, _track.Width, thumbHeight);
        if (_barShown <= 0)
        {
            return;
        }

        var hidden = Px(BarZone) * (1 - _barShown * _barShown * (3 - 2 * _barShown));
        using (var trackPath = RoundedRectangle(_track with { X = _track.X + hidden }, _track.Width / 2))
        using (var trackBrush = new SolidBrush(Color.FromArgb(16, Cyan)))
        {
            graphics.FillPath(trackBrush, trackPath);
        }

        using var thumbPath = RoundedRectangle(_thumb with { X = _thumb.X + hidden }, _thumb.Width / 2);
        using var thumbBrush = new SolidBrush(Color.FromArgb(_draggingThumb ? 150 : 90, Cyan));
        graphics.FillPath(thumbBrush, thumbPath);
    }

    private bool HasTabLine => !_tabLine.IsEmpty;

    private float MaxScroll => Math.Max(0, _contentHeight - ClientSize.Height);

    // What is under the pointer changes with the page, but is only lit again once the page rests.
    private void MoveTo(float scroll)
    {
        _scroll = scroll;
        WakeBar();
        Invalidate(HasTabLine ? BodyArea : ContentArea);
        if (_pointer is { } pointer && !_glide.Active && !_draggingThumb && _pressedEntry < 0)
        {
            Update();
            UpdateHover(pointer, quiet: true);
        }
    }

    // The wheel, the keys and a click beside the thumb glide like the Notes list; dragging the thumb follows the pointer.
    private void Glide(float pixels)
    {
        _glide.Stretch = Px(ScrollStretch);
        _glide.Wheel(pixels);
    }

    protected override void OnMouseWheel(MouseEventArgs args)
    {
        base.OnMouseWheel(args);
        Glide(-args.Delta / 120f * Px(RowHeight * 2));
    }

    protected override void OnShown(EventArgs args)
    {
        base.OnShown(args);
        WakeBar();
    }

    // The bar stays while the pointer is beside it, and otherwise shows for a moment after a scroll or a page change.
    private bool BarHeld => _draggingThumb || (!_track.IsEmpty && _pointer is { } pointer && pointer.X >= ClientSize.Width - Px(BarZone));

    private void WakeBar()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        _barUsed = Environment.TickCount64;
        if (!_barTimer.Enabled || _barTimer.Interval != BarFrameMs)
        {
            _barTick = _barUsed;
            _barTimer.Interval = BarFrameMs;
            _barTimer.Start();
        }
    }

    // Slides toward shown or hidden, then sleeps until the bar has rested long enough. Nothing runs while it is hidden or held.
    private void StepBar()
    {
        var now = Environment.TickCount64;
        var held = BarHeld;
        var rest = BarRestMs - (now - _barUsed);
        var target = held || rest > 0 ? 1 : 0;
        if (_barTimer.Interval != BarFrameMs)
        {
            _barTick = now;
            _barTimer.Interval = BarFrameMs;
        }

        var step = Motion.Enabled ? (now - _barTick) / (float)(target == 1 ? BarInMs : BarOutMs) : 1;
        _barTick = now;
        _barShown = target == 1 ? Math.Min(1, _barShown + step) : Math.Max(0, _barShown - step);
        Invalidate(new Rectangle(ClientSize.Width - Px(BarZone), 0, Px(BarZone), ClientSize.Height));
        if (_barShown != target)
        {
            return;
        }

        if (target == 0 || held)
        {
            _barTimer.Stop();
        }
        else
        {
            _barTimer.Interval = (int)Math.Max(16, rest);
        }
    }

    protected override void OnMouseDown(MouseEventArgs args)
    {
        base.OnMouseDown(args);
        _suppressClick = false;
        if (args.Button == MouseButtons.Left && HitAt(args.Location).Area is { IsEmpty: false } pressed)
        {
            _pressedArea = pressed;
            _controls.Set(pressed, 0);
            Invalidate();
        }

        if (args.Button == MouseButtons.Left && !_track.Contains(args.Location.X, args.Location.Y)
            && HitAt(args.Location).Click is null && EntryAt(args.Location) is var entry and >= 0)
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
            _glide.Stop();
            _draggingThumb = true;
            _dragStartY = args.Y;
            _dragStartScroll = _scroll;
            Capture = true;
            Invalidate();
        }
        else
        {
            Glide((args.Y < _thumb.Y ? -1 : 1) * BodyArea.Height * 0.8f);
        }
    }

    protected override void OnMouseUp(MouseEventArgs args)
    {
        base.OnMouseUp(args);
        ReleasePress();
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
            WakeBar();
            Invalidate();
        }
    }

    private void ReleasePress()
    {
        if (!_pressedArea.IsEmpty)
        {
            _pressedArea = Rectangle.Empty;
            Invalidate();
        }
    }

    private void DrawNavigation(Graphics graphics, IReadOnlyList<SettingsPage> pages, SettingsPage selected)
    {
        using (var line = new Pen(Line))
        {
            graphics.DrawLine(line, Px(NavWidth), 0, Px(NavWidth), ClientSize.Height);
        }

        var y = (float)Px(NavPadding);
        var inPulses = false;
        foreach (var page in pages.DistinctBy(page => page.Name))
        {
            if (page.Icon == SettingsIcon.Support)
            {
                DrawNavItem(graphics, page, ClientSize.Height - Px(NavPadding + NavItemHeight), page.Name == selected.Name);
                continue;
            }

            if (page.Switch is not null && !inPulses)
            {
                inPulses = true;
                y += Px(NavHeadingSpace);
                DrawText(graphics, "Pulses", _navHeadingFont, NavHeading, new RectangleF(Px(18), y, Px(NavWidth - 28), Px(NavHeadingHeight - 2)), StringAlignment.Center);
                y += Px(NavHeadingHeight);
            }

            DrawNavItem(graphics, page, y, page.Name == selected.Name);
            y += Px(NavItemStep);
        }
    }

    private bool IsHovered(RectangleF area) => _hoveredArea == Rectangle.Round(area);

    private void DrawNavItem(Graphics graphics, SettingsPage page, float y, bool selected)
    {
        var item = new RectangleF(Px(8), y, Px(NavWidth - 16), Px(NavItemHeight));
        var hovered = IsHovered(item);
        if (hovered && !selected)
        {
            using var fill = new SolidBrush(Color.FromArgb(13, Ice));
            using var path = RoundedRectangle(item, Px(6));
            graphics.FillPath(fill, path);
        }

        if (selected)
        {
            var light = item with { Y = _pageMotion.Follow(ListLight, item.Y, PushMs, new RectangleF(0, 0, Px(NavWidth), ClientSize.Height), settle: true) };
            using var fill = new SolidBrush(Color.FromArgb(26, Cyan));
            using var path = RoundedRectangle(light, Px(6));
            graphics.FillPath(fill, path);
            using var accent = new SolidBrush(Cyan);
            graphics.FillRectangle(accent, light.X, light.Y + Px(7), Px(2), light.Height - Px(14));
        }

        var opacity = page.Switch is { } pulse && !pulse.Get() ? 0.5f : 1;
        var color = Fade(selected || hovered ? Foreground : Soft, opacity);
        var middle = TextMiddle(graphics, _controlFont, item);
        var icon = new RectangleF(item.X + Px(10), middle - Px(18) / 2f, Px(18), Px(18));
        var iconColor = Fade(selected ? Cyan : hovered ? Foreground : Soft, opacity);
        if (page.Icon == SettingsIcon.Support)
        {
            SettingsIcons.DrawHeart(graphics, icon, iconColor, Cyan, _heartLevel, _heartScale);
        }
        else
        {
            SettingsIcons.Draw(graphics, page.Icon, icon, iconColor);
        }

        // The list has its own Pulses heading, so the names leave the word out.
        var name = page.Switch is null ? page.Name : page.Name.Replace(" pulse", "");
        var textLeft = icon.Right + Px(10);
        DrawText(graphics, name, _controlFont, color, new RectangleF(textLeft, item.Y, item.Right - textLeft, item.Height), StringAlignment.Center);
        if (page.Beta)
        {
            DrawBeta(graphics, item.Right - Px(10) - BetaWidth(graphics), middle, opacity);
        }

        _hitAreas.Add((Rectangle.Round(item), () => Select(page)));
    }

    private float BetaWidth(Graphics graphics) => MeasureText(graphics, "beta", _betaFont) + Px(10);

    private void DrawBeta(Graphics graphics, float left, float centerY, float opacity = 1)
    {
        var box = new RectangleF(left, centerY - Px(17) / 2f, BetaWidth(graphics), Px(17));
        using var path = RoundedRectangle(box, Px(4));
        using var pen = new Pen(Fade(Color.FromArgb(61, 101, 112), opacity));
        graphics.DrawPath(pen, path);
        DrawText(graphics, "beta", _betaFont, Fade(Soft, opacity), box, StringAlignment.Center, centered: true);
    }

    // The page name, a pulse's switch, and the tabs when it has more than one page.
    private void DrawHead(Graphics graphics, IReadOnlyList<SettingsPage> pages, SettingsPage page)
    {
        _section = "";
        _tabLine = RectangleF.Empty;
        float y = Px(PageTop);
        var title = new RectangleF(ContentLeft, y, ContentRight - ContentLeft, Px(TitleHeight));
        DrawText(graphics, page.Name, _titleFont, Foreground, title, StringAlignment.Center);
        if (page.Beta)
        {
            DrawBeta(graphics, ContentLeft + MeasureText(graphics, page.Name, _titleFont) + Px(8), TextMiddle(graphics, _titleFont, title));
        }

        if (page.Switch is { } toggle)
        {
            DrawToggle(graphics, toggle, ContentRight, y + title.Height / 2f);
        }

        y += title.Height;
        if (HasTabs(pages, page))
        {
            y += Px(8);
            var bottom = y + Px(TabsHeight);
            using (var line = new Pen(Line))
            {
                graphics.DrawLine(line, ContentLeft, bottom, ContentRight, bottom);
            }

            float x = ContentLeft;
            foreach (var tab in pages.Where(other => other.Group == page.Group))
            {
                var area = new RectangleF(x, y, MeasureText(graphics, tab.Title, _controlFont) + Px(22), Px(TabsHeight));
                var current = tab.Title == page.Title;
                DrawText(graphics, tab.Title, _controlFont, current || IsHovered(area) ? Foreground : Soft, area, StringAlignment.Center, centered: true);
                if (current)
                {
                    _tabLine = new RectangleF(area.X, bottom - Px(1), area.Width, Px(2));
                }

                _hitAreas.Add((Rectangle.Round(area), () => Select(tab)));
                x += area.Width + Px(4);
            }
        }
        else if (_scroll > 0)
        {
            using var line = new Pen(Line);
            graphics.DrawLine(line, ContentLeft, _bodyTop - 1, ContentRight, _bodyTop - 1);
        }
    }

    private void DrawPanel(Graphics graphics, RectangleF box)
    {
        using var path = RoundedRectangle(box, Px(8));
        using var fill = new SolidBrush(CardFill);
        using var border = new Pen(CardBorder);
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
    }

    private void DrawHeading(Graphics graphics, SettingsIcon icon, string text, string? hint, float y)
    {
        float left = ContentLeft;
        if (icon != SettingsIcon.None)
        {
            var middle = TextMiddle(graphics, _headingFont, new RectangleF(left, y, 0, Px(LabelHeight)));
            SettingsIcons.Draw(graphics, icon, new RectangleF(left, middle - Px(SectionIconSize) / 2f, Px(SectionIconSize), Px(SectionIconSize)), Ice);
            left += Px(SectionIconSize + 8);
        }

        DrawText(graphics, text, _headingFont, Foreground, new RectangleF(left, y, ContentRight - left, Px(LabelHeight)), StringAlignment.Center);
        if (hint is not null)
        {
            DrawText(graphics, hint, _hintFont, Muted, new RectangleF(left, y + Px(LabelHeight + 2), ContentRight - left, Px(HintHeight)), StringAlignment.Center);
        }
    }

    private void DrawRow(Graphics graphics, PlacedRow placed, float y)
    {
        var row = placed.Row;
        float left = ContentLeft;
        float right = ContentRight;
        switch (row)
        {
            case CardRow card:
                DrawCard(graphics, card, left, right, y);
                return;
            case SectionRow section:
                DrawHeading(graphics, section.Icon, section.Label, section.Hint, y);
                return;
            case LauncherSetsRow sets:
                DrawSetPills(graphics, sets, left, right, y);
                return;
            case LauncherHeaderRow header:
                DrawLauncherHeader(graphics, header, left, right, y);
                return;
            case LauncherEntryRow entry:
                if (entry.SizeLine is { } sizeLine)
                {
                    DrawSizeLine(graphics, sizeLine, left + Px(16), right - Px(4), y);
                    y += Px(SizeLineHeight);
                }

                DrawEntryRow(graphics, entry, left + Px(8), right - Px(8), y);
                _dropBlock.Add(Rectangle.Round(new RectangleF(left + Px(4), y, right - left - Px(8), Px(RowHeight))));
                return;
            case LauncherAddRow add:
                y += add.TopGap ? Px(AddRowsGap) : 0;
                DrawText(graphics, add.Label, _labelFont, Foreground, new RectangleF(left + Px(8), y, right - left, Px(RowHeight)), StringAlignment.Center);
                DrawButton(graphics, add.Button, add.Click, right - Px(8), y + Px(RowHeight) / 2f);
                _dropBlock.Add(Rectangle.Round(new RectangleF(left + Px(4), y, right - left - Px(8), Px(RowHeight))));
                return;
        }

        if (placed.Divider)
        {
            using var divider = new Pen(Line);
            graphics.DrawLine(divider, left, y, right, y);
        }

        left += Px(CardPadding);
        right -= Px(CardPadding);
        var height = row is MonitorMapRow ? Px(CardRowHeight) : placed.Height;
        var centerY = y + height / 2f;
        var top = centerY - Px(LabelHeight + HintHeight * placed.Hint.Count) / 2f;
        if (row is StepRow step)
        {
            DrawStepDot(graphics, step.State, left, top + Px(LabelHeight) / 2f);
            left += Px(StepIndent);
        }

        DrawText(graphics, row.Label, _labelFont, Foreground, new RectangleF(left, top, right - left, Px(LabelHeight)), StringAlignment.Center);
        if (row is ToggleRow { Beta: true })
        {
            DrawBeta(graphics, left + MeasureText(graphics, row.Label, _labelFont) + Px(8), top + Px(LabelHeight) / 2f);
        }

        var hintWidth = HintWidth(graphics, row) + Px(4);
        for (var part = 0; part < placed.Hint.Count; part++)
        {
            DrawText(graphics, placed.Hint[part], _hintFont, Muted,
                new RectangleF(left, top + Px(LabelHeight) + part * Px(HintHeight), hintWidth, Px(HintHeight)), StringAlignment.Center);
        }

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
            case MuteRow mute:
                DrawMute(graphics, mute, right, centerY);
                break;
            case MonitorMapRow map:
                DrawMonitorMap(graphics, map, left, right, y, centerY);
                break;
            case StepRow { Button: { } text, Click: { } click }:
                DrawButton(graphics, text, click, right, centerY);
                break;
        }
    }

    private void DrawLauncherHeader(Graphics graphics, LauncherHeaderRow header, float left, float right, float y)
    {
        var line = new RectangleF(left, y, right - left, Px(RowHeight));
        DrawText(graphics, header.SizeName, _headingFont, Foreground, line, StringAlignment.Center);
        var countLeft = left + MeasureText(graphics, header.SizeName, _headingFont) + Px(8);
        DrawText(graphics, header.Count, _labelFont, Cyan, line with { X = countLeft, Width = right - countLeft }, StringAlignment.Center);
        if (header.Extra is { } extra)
        {
            var extraLeft = countLeft + MeasureText(graphics, header.Count, _labelFont) + Px(6);
            DrawText(graphics, extra, _labelFont, Color.FromArgb(255, 173, 84), line with { X = extraLeft, Width = right - extraLeft }, StringAlignment.Center);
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
        DrawText(graphics, row.Name, _labelFont, dim ? Muted : Foreground, line with { X = nameLeft, Width = Px(150) }, StringAlignment.Center);
        var actions = hovered ? Px(row.ShowIn is null ? 118 : 178) : Px(16);
        var target = row.Missing ? $"Missing: {row.Target}" : row.Note is not null ? $"{row.Note}: {row.Target}" : row.Target;
        var targetLeft = nameLeft + Px(160);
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

    private bool HasIcon(CardLine line) => line.Bug || line.Icon is not null;

    private float CardTextWidth(Graphics graphics, CardLine line) => ContentRight - ContentLeft - 3 * Px(CardPadding)
        - (HasIcon(line) ? Px(24 + 16) : 0) - (line.On is null ? CardButtonWidth(graphics, line) : Px(32));

    private int CardLineHeight(Graphics graphics, CardLine line) =>
        Px(44 + HintHeight * Math.Max(line.HintLines, WrapHint(graphics, line.Hint, CardTextWidth(graphics, line), line.HintIcon is not null).Count));

    private void DrawCard(Graphics graphics, CardRow card, float left, float right, float y)
    {
        DrawHeading(graphics, card.Icon, card.Label, null, y);
        y += Px(SectionHeight);
        DrawPanel(graphics, new RectangleF(left, y, right - left, card.Lines.Sum(line => CardLineHeight(graphics, line))));
        for (var index = 0; index < card.Lines.Count; index++)
        {
            var line = card.Lines[index];
            var height = CardLineHeight(graphics, line);
            if (index > 0)
            {
                using var divider = new Pen(Line);
                graphics.DrawLine(divider, left, y, right, y);
            }

            var textLeft = left + Px(CardPadding);
            if (HasIcon(line))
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

            DrawCardButton(graphics, line, right - Px(CardPadding), y + height / 2f);
            var textWidth = CardTextWidth(graphics, line);
            var titleFont = line.Primary || line.Bold ? _headingFont : _labelFont;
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
                DrawText(graphics, hint[part], _hintFont, Fade(Muted, line.Opacity), new RectangleF(textLeft, top, textWidth + Px(4), Px(16)), StringAlignment.Center);
                if (line.HintIcon is not null && part == hint.Count - 1)
                {
                    DrawIcon(graphics, line.HintIcon, new RectangleF(textLeft + MeasureText(graphics, hint[part], _hintFont), top, Px(16), Px(16)), line.Opacity);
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
            if (line.Length > 0 && MeasureText(graphics, next, _hintFont) > room)
            {
                lines.Add(line);
                next = words[index];
            }

            line = next;
        }

        lines.Add(line);
        return lines;
    }

    private float CardButtonWidth(Graphics graphics, CardLine line) =>
        MeasureText(graphics, line.Button, line.Primary ? _navHeadingFont : _controlFont) + Px(24);

    private void DrawCardButton(Graphics graphics, CardLine line, float right, float centerY)
    {
        if (line.On is { } on)
        {
            DrawToggle(graphics, new ToggleRow(line.Title, () => on, _ => line.Click()), right, centerY);
            return;
        }

        var button = new RectangleF(right - CardButtonWidth(graphics, line), centerY - Px(ControlHeight) / 2f, CardButtonWidth(graphics, line), Px(ControlHeight));
        using (var path = RoundedRectangle(button, Px(6)))
        {
            if (line.Primary)
            {
                using var fill = new SolidBrush(Blend(Cyan, Color.FromArgb(36, 178, 153), Pressed(button)));
                graphics.FillPath(fill, path);
            }
            else
            {
                DrawPress(graphics, button, path);
                using var border = new Pen(IsHovered(button) ? Ice : ButtonBorder);
                graphics.DrawPath(border, path);
            }

            if (line.Shine)
            {
                _shine.Draw(graphics, button, path, DpiScale);
            }
        }

        DrawText(graphics, line.Button, line.Primary ? _navHeadingFont : _controlFont, line.Primary ? Color.FromArgb(4, 33, 28) : Foreground, button,
            StringAlignment.Center, centered: true);
        _hitAreas.Add((Rectangle.Round(button), line.Click));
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

    private int EntryAt(Point point) => point.Y < _bodyTop ? -1 : _entryAreas.FindIndex(entry => entry.Area.Contains(point));

    // What scrolls under the pinned header cannot be clicked through it.
    private (Rectangle Area, Action? Click) HitAt(Point point)
    {
        var index = _hitAreas.FindIndex(hit => hit.Area.Contains(point));
        return index < 0 || (index >= _fixedAreas && point.Y < _bodyTop) ? default : _hitAreas[index];
    }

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

    // Something dragged near the top or bottom edge scrolls the page, faster the closer it gets.
    private void StepDragScroll()
    {
        if (_draggedEntry < 0 && !_externalDrop)
        {
            _dragScroll.Stop();
            return;
        }

        var edge = Px(DragEdge);
        var push = Math.Clamp((_dragY - (ClientSize.Height - edge)) / (float)edge, 0, 1) - Math.Clamp((_bodyTop + edge - _dragY) / (float)edge, 0, 1);
        var scroll = Math.Clamp(MathF.Round(_scroll + push * Px(DragSpeed)), 0, MaxScroll);
        if (scroll == _scroll)
        {
            return;
        }

        _glide.Stop();
        MoveTo(scroll);
        Update();
        _entryDropIndex = DropIndexAt(_dragY);
        Invalidate(ContentArea);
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
        _dragY = PointToClient(new Point(args.X, args.Y)).Y;
        var index = accepted ? DropIndexAt(_dragY) : -1;
        if (accepted)
        {
            _dragScroll.Start();
        }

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

        var area = new RectangleF(left, y + Px(CardRowHeight + 4), right - left, Px(MapHeight));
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
            : $"{current + 1}: {monitors[current].Name}, {monitors[current].Bounds.Width}×{monitors[current].Bounds.Height}"
                + (monitors[current].Primary ? ", primary" : "");
        DrawText(graphics, hint, _hintFont, Muted, new RectangleF(left, area.Bottom + Px(5), right - left, Px(HintHeight)), StringAlignment.Near);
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
        var target = _identifyAreas.FirstOrDefault(candidate => location.Y >= _bodyTop && candidate.Area.Contains(location));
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
        var shown = _controls.Follow((_section, toggle.Label, "switch"), on ? 1 : 0, SwitchMs, track);
        using (var path = RoundedRectangle(track, track.Height / 2))
        using (var fill = new SolidBrush(Blend(Color.FromArgb(128, 91, 117, 126), Cyan, shown)))
        {
            graphics.FillPath(fill, path);
        }

        // The knob stretches while it travels and is round again when it arrives.
        var knob = Px(13);
        var stretch = Px(7) * 4 * shown * (1 - shown);
        var travel = track.Width - knob - 2 * Px(2);
        var left = Math.Clamp(track.X + Px(2) + travel * shown - stretch / 2, track.X + Px(2), track.Right - Px(2) - knob - stretch);
        using (var brush = new SolidBrush(Blend(Foreground, Background, shown)))
        using (var path = RoundedRectangle(new RectangleF(left, track.Y + Px(2), knob + stretch, knob), knob / 2f))
        {
            graphics.FillPath(brush, path);
        }

        _hitAreas.Add((Rectangle.Round(RectangleF.Inflate(track, Px(4), Px(6))), () => toggle.Set(!on)));
        if (toggle.Value is { } value)
        {
            DrawText(graphics, value, _valueFont, Soft, new RectangleF(track.X - Px(10 + ValueWidth), track.Y - Px(4), Px(ValueWidth), track.Height + Px(8)),
                StringAlignment.Center, alignRight: true);
        }
    }

    private static Color Blend(Color from, Color to, float amount)
    {
        int Mix(int a, int b) => (int)MathF.Round(a + (b - a) * amount);
        return Color.FromArgb(Mix(from.A, to.A), Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }

    private float[] ChoiceWidths(Graphics graphics, IReadOnlyList<string> options) =>
        [.. options.Select(option => MeasureText(graphics, option, _hintFont) + Px(20))];

    private void DrawChoice(Graphics graphics, ChoiceRow choice, float right, float centerY)
    {
        var widths = ChoiceWidths(graphics, choice.Options);
        var x = right - widths.Sum();
        var outline = new RectangleF(x, centerY - Px(ControlHeight) / 2f, widths.Sum(), Px(ControlHeight));
        var selected = choice.Get();
        using var path = RoundedRectangle(outline, Px(6));
        if (selected >= 0)
        {
            var left = _controls.Follow((_section, choice.Label, "left"), widths.Take(selected).Sum(), SwitchMs, outline);
            var width = _controls.Follow((_section, choice.Label, "width"), widths[selected], SwitchMs, outline);
            var state = graphics.Save();
            graphics.SetClip(new RectangleF(outline.X + left, outline.Y, width, outline.Height), CombineMode.Intersect);
            using var fill = new SolidBrush(Color.FromArgb(36, Cyan));
            graphics.FillPath(fill, path);
            graphics.Restore(state);
        }

        for (var i = 0; i < choice.Options.Count; i++)
        {
            var index = i;
            var segment = new RectangleF(x, outline.Y, widths[i], outline.Height);
            DrawText(graphics, choice.Options[i], _hintFont, i == selected || IsHovered(segment) ? Foreground : Soft, segment, StringAlignment.Center, centered: true);
            _hitAreas.Add((Rectangle.Round(segment), () => choice.Set(index)));
            x += widths[i];
        }

        using var border = new Pen(ControlBorder);
        graphics.DrawPath(border, path);
    }

    // The one row that shows its lengths, and the last end each row showed, which fades out after an unmute.
    private string? _choosingMute;
    private readonly Dictionary<string, string> _muteEnds = [];

    private void DrawMute(Graphics graphics, MuteRow row, float right, float centerY)
    {
        var muted = row.End is not null;
        var choosing = !muted && _choosingMute == row.Label;
        var lengths = ChoiceWidths(graphics, row.Lengths);
        var idleWidth = ButtonWidth(graphics, "Mute");
        var moonRoom = Px(18);
        var unmuteWidth = ButtonWidth(graphics, "Unmute") + moonRoom;
        var top = centerY - Px(ControlHeight) / 2f;
        var area = new RectangleF(right - lengths.Sum() - Px(ValueWidth), top, lengths.Sum() + Px(ValueWidth), Px(ControlHeight));
        float Glide(string part, float target) => _controls.Follow((_section, row.Label, part), target, MuteMs, area, settle: true);
        var width = Glide("mute width", muted ? unmuteWidth : choosing ? lengths.Sum() : idleWidth);
        var open = Glide("mute lengths", choosing ? 1 : 0);
        var cold = Glide("mute on", muted ? 1 : 0);
        var pill = new RectangleF(right - width, top, width, Px(ControlHeight));
        using var path = RoundedRectangle(pill, Px(6));
        using (var fill = new SolidBrush(Color.FromArgb((int)(255 * cold), MutedFill)))
        {
            graphics.FillPath(fill, path);
        }

        // Light always fills the button's own rounded shape, cut to one part of it, so no corner stays dark.
        void Light(RectangleF part, RectangleF lit, string name, float amount)
        {
            var hover = _controls.Follow((_section, row.Label, name), IsHovered(part) ? 1 : 0, HoverMs, part);
            var strength = (int)((30 * hover + 56 * Pressed(part)) * amount);
            if (strength > 0)
            {
                var whole = graphics.Save();
                graphics.SetClip(lit, CombineMode.Intersect);
                using var light = new SolidBrush(Color.FromArgb(strength, Cyan));
                graphics.FillPath(light, path);
                graphics.Restore(whole);
            }
        }

        var idle = new RectangleF(right - idleWidth, top, idleWidth, pill.Height);
        var unmute = new RectangleF(right - unmuteWidth, top, unmuteWidth, pill.Height);
        var button = muted ? unmute : idle;
        if (!choosing)
        {
            Light(button, RectangleF.Inflate(pill, 1, 1), "light", 1);
        }

        var state = graphics.Save();
        graphics.SetClip(RectangleF.Inflate(pill, 1, 1), CombineMode.Intersect);
        // Text shows only in the second half of its own move, so the old text is gone before the new one arrives.
        static float Late(float amount) => Math.Clamp((amount - 0.5f) * 2, 0, 1);
        var rest = Late(1 - open - cold);
        var on = Late(cold);
        if (rest > 0)
        {
            DrawText(graphics, "Mute", _controlFont, Fade(Foreground, rest), idle, StringAlignment.Center, centered: true);
        }

        if (on > 0)
        {
            var moon = Px(11);
            WidgetForm.DrawMoon(graphics, new RectangleF(unmute.X + Px(12), centerY - moon / 2f, moon, moon), on);
            DrawText(graphics, "Unmute", _controlFont, Fade(Foreground, on), unmute with { X = unmute.X + moonRoom, Width = unmute.Width - moonRoom },
                StringAlignment.Center, centered: true);
        }

        var x = right - lengths.Sum();
        for (var i = 0; i < lengths.Length; i++)
        {
            var index = i;
            var segment = new RectangleF(x, top, lengths[i], pill.Height);
            x += lengths[i];
            // The lengths arrive one after another, starting beside the button.
            const float stagger = 0.35f;
            var shown = Math.Clamp(Late(open) * (1 + stagger * (lengths.Length - 1)) - stagger * (lengths.Length - 1 - i), 0, 1);
            if (shown > 0)
            {
                using var divider = new Pen(Fade(ControlBorder, i == 0 ? 0 : shown));
                graphics.DrawLine(divider, segment.X, segment.Y, segment.X, segment.Bottom);
                Light(segment, segment, row.Lengths[i], shown);
                DrawText(graphics, row.Lengths[i], _hintFont, Fade(IsHovered(segment) ? Foreground : Soft, shown),
                    segment with { X = segment.X + Px(18) * (1 - shown) }, StringAlignment.Center, centered: true);
            }

            if (choosing)
            {
                _hitAreas.Add((Rectangle.Round(segment), () => row.Mute(index)));
            }
        }

        graphics.Restore(state);
        using (var border = new Pen(Blend(!choosing && IsHovered(button) ? Ice : ButtonBorder, MutedBorder, cold)))
        {
            graphics.DrawPath(border, path);
        }

        if (!choosing)
        {
            _hitAreas.Add((Rectangle.Round(button), muted ? row.Unmute : () => _choosingMute = row.Label));
        }

        if (row.End is { } end)
        {
            _muteEnds[row.Label] = end;
        }

        if (on > 0 && _muteEnds.TryGetValue(row.Label, out var text))
        {
            DrawText(graphics, text, _valueFont, Fade(Soft, on),
                new RectangleF(pill.X - Px(10 + ValueWidth), top, Px(ValueWidth), pill.Height), StringAlignment.Center, alignRight: true);
        }
    }

    private void DrawAction(Graphics graphics, ActionRow action, float right, float centerY)
    {
        var button = DrawButton(graphics, action.Button, action.Click, right, centerY, action.Copied);
        DrawText(graphics, action.Value(), _valueFont, Soft,
            new RectangleF(button.X - Px(10 + ValueWidth), button.Y, Px(ValueWidth), button.Height), StringAlignment.Center, alignRight: true);
    }

    // How far a button is pressed, from 0 to 1: quick on the way in, softer when let go.
    private float Pressed(RectangleF button)
    {
        var area = Rectangle.Round(button);
        var down = _pressedArea == area;
        return down || _controls.Knows(area) ? _controls.Follow(area, down ? 1 : 0, down ? PressMs : ReleaseMs, button) : 0;
    }

    private void DrawPress(Graphics graphics, RectangleF button, GraphicsPath path)
    {
        if (Pressed(button) is var pressed and > 0)
        {
            using var fill = new SolidBrush(Color.FromArgb((int)(56 * pressed), Cyan));
            graphics.FillPath(fill, path);
        }
    }

    private float ButtonWidth(Graphics graphics, string text) => MeasureText(graphics, text, _controlFont) + Px(24);

    // copied keeps the button's own width, so nothing on the row moves.
    private RectangleF DrawButton(Graphics graphics, string text, Action click, float right, float centerY, bool copied = false)
    {
        var width = ButtonWidth(graphics, text);
        var button = new RectangleF(right - width, centerY - Px(ControlHeight) / 2f, width, Px(ControlHeight));
        using (var path = RoundedRectangle(button, Px(6)))
        using (var border = new Pen(copied ? Cyan : IsHovered(button) ? Ice : ButtonBorder))
        {
            DrawPress(graphics, button, path);
            graphics.DrawPath(border, path);
        }

        DrawText(graphics, copied ? "Copied" : text, _controlFont, copied ? Cyan : Foreground, button, StringAlignment.Center, centered: true);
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

    // Vertically centred text is centred by its capitals, not by its line box, which also keeps room for descenders and
    // leaves the letters off the middle of the icon or control beside them.
    private static void DrawText(Graphics graphics, string text, Font font, Color color, RectangleF bounds, StringAlignment vertical,
        bool centered = false, bool alignRight = false)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = centered ? StringAlignment.Center : alignRight ? StringAlignment.Far : StringAlignment.Near,
            Trimming = alignRight ? StringTrimming.EllipsisPath : StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        var top = vertical == StringAlignment.Center ? CenteredTop(graphics, font, bounds) : bounds.Y;
        var pad = font.Size / 6f;
        graphics.DrawString(text, font, brush, new RectangleF(bounds.X - pad, top, bounds.Width + 2 * pad, 2 * font.Height), format);
    }

    // Halves always round the same way: rounding them to the nearest even pixel makes text hop against its row while the page scrolls.
    private static float CenteredTop(Graphics graphics, Font font, RectangleF bounds)
    {
        var (inkTop, inkBottom) = CapitalInk(graphics, font, StringFormat.GenericDefault);
        return MathF.Floor(bounds.Y + bounds.Height / 2f - (inkTop + inkBottom) / 2f + 0.5f);
    }

    // Where the middle of the capitals lands when DrawText centres text in these bounds; whole pixels can put it half a pixel off.
    private static float TextMiddle(Graphics graphics, Font font, RectangleF bounds)
    {
        var (inkTop, inkBottom) = CapitalInk(graphics, font, StringFormat.GenericDefault);
        return CenteredTop(graphics, font, bounds) + (inkTop + inkBottom) / 2f;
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

    internal static GraphicsPath RoundedRectangle(RectangleF rectangle, float radius)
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
        _pointer = args.Location;
        if (_draggingThumb)
        {
            var range = _track.Height - _thumb.Height;
            MoveTo(Math.Clamp(_dragStartScroll + (args.Y - _dragStartY) * (range > 0 ? MaxScroll / range : 0), 0, MaxScroll));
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
                _entryDropIndex = DropIndexAt(args.Y);
                _dragY = args.Y;
                _dragScroll.Start();
                Cursor = Cursors.SizeNS;
                Invalidate();
                return;
            }
        }

        if (BarHeld || (_barShown > 0 && !_barTimer.Enabled))
        {
            WakeBar();
        }

        UpdateHover(args.Location, quiet: false);
    }

    private void UpdateHover(Point location, bool quiet)
    {
        var hoveredEntry = EntryAt(location);
        if (hoveredEntry != _hoveredEntry)
        {
            _hoveredEntry = hoveredEntry;
            Invalidate();
        }

        UpdateIdentify(location);
        var hovered = HitAt(location).Area;
        Cursor = hovered.IsEmpty ? Cursors.Default : Cursors.Hand;
        if (hovered != _hoveredArea)
        {
            _hoveredArea = hovered;
            Invalidate();
            if (!hovered.IsEmpty && !quiet)
            {
                SoundRequested?.Invoke(SoundCue.Hover);
            }
        }
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        base.OnMouseLeave(args);
        _pointer = null;
        _hoveredArea = Rectangle.Empty;
        if (_draggedEntry < 0)
        {
            _hoveredEntry = -1;
        }

        Invalidate();
        if (_barShown > 0)
        {
            WakeBar();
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
        ReleasePress();
        if (args.Button != MouseButtons.Left || _suppressClick)
        {
            _suppressClick = false;
            return;
        }

        // Any click ends the choice; a click on another row's Mute starts that one.
        if (_choosingMute is not null)
        {
            _choosingMute = null;
            Invalidate();
        }

        if (HitAt(args.Location).Click is { } click)
        {
            click();
            SoundRequested?.Invoke(SoundCue.Click);
            Invalidate();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeFonts();
            _shine.Dispose();
            _glide.Dispose();
            _barTimer.Dispose();
            _dragScroll.Dispose();
            _controls.Dispose();
            _pageMotion.Dispose();
            EndPush();
            DropStrip();
            _identify?.Dispose();
        }

        base.Dispose(disposing);
    }

    private const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
