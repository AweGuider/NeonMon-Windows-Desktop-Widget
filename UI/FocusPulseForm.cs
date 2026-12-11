using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using NeonMon.Models;
using NeonMon.Services;

namespace NeonMon.UI;

// An Eisenhower board of tasks from a board file that another tool writes: Do, Plan, Hand off and Drop, then Favourites
// and a folded Unsorted box. Each card shows a title and a first step. A drag or the card menu moves a card to another
// box; moves are kept in NeonMon's own overrides file, never in the board file.
internal sealed class FocusPulseForm : WidgetForm
{
    private const int WmContextMenu = 0x007B;
    private const int Inset = 12;
    private const int Gap = 8;
    private const int BoxPad = 8;
    private const int BoxHeader = 18;
    private const int ListPad = 6;
    private const int CardHeight = 40;
    private const int CardGap = 6;
    private const int FadeZone = 14;
    private const int FavHeight = BoxPad + BoxHeader + 4 + CardHeight + BoxPad;
    private const int UnsortedHeader = 30;
    private const int UnsortedRows = 3;
    private const int Footer = 30;
    private const int PeekWidth = 300;
    private const int PeekRows = 3;
    private const int PeekRow = 40;
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    internal static readonly Color DropGrey = Color.FromArgb(125, 145, 152);
    internal static readonly Color Violet = Color.FromArgb(180, 140, 255);
    private static readonly FocusBox[] GridBoxes = [FocusBox.Do, FocusBox.Plan, FocusBox.Handoff, FocusBox.Drop];

    private readonly FocusSettings _focus;
    private readonly Dictionary<FocusBox, SmoothScroll> _scrolls = [];
    private readonly Dictionary<FocusBox, float> _scroll = [];
    private readonly Dictionary<FocusBox, Rectangle> _boxes = [];
    private readonly Dictionary<FocusBox, Rectangle> _lists = [];
    private readonly List<(FocusCard Card, Rectangle Bounds)> _hits = [];
    private FocusBoard? _board;
    private FocusOverrides _overrides = new();
    private FocusBoardWatcher? _watcher;
    private ContextMenuStrip? _menu;
    private Rectangle _refreshArea;
    private Rectangle _favBox;
    private Rectangle _unsortedHeader;
    private bool _unsortedOpen;
    private FocusCardOverlay? _overlay;
    private bool _example;
    private bool _exampleOverBoard;
    private string? _flash;
    private readonly System.Windows.Forms.Timer _flashTimer = new() { Interval = 2200 };
    private readonly List<(Rectangle Bounds, string Action, string Label, bool Main)> _buttons = [];
    private string? _hoverButton;
    private FocusCard? _overlayCard;
    private readonly System.Windows.Forms.Timer _overlayTimer = new() { Interval = 400 };
    private bool _refreshing;
    private FocusCard? _drag;
    private Point _dragPoint;
    private Point _dragGrab;
    private FocusBox? _dropTarget;
    private Font _cardFont = null!;
    private Font _stepFont = null!;
    private Font _hintFont = null!;
    private Font _monoFont = null!;
    private Font _boxFont = null!;
    private Font _symbolFont = null!;

    public FocusPulseForm(FocusSettings settings, Action saveSettings) : base(settings, saveSettings)
    {
        _focus = settings;
        foreach (var box in new[] { FocusBox.Do, FocusBox.Plan, FocusBox.Handoff, FocusBox.Drop, FocusBox.Unsorted })
        {
            var which = box;
            _scroll[which] = 0;
            _scrolls[which] = new SmoothScroll(() => _scroll[which], () => MaxScroll(which), position =>
            {
                _scroll[which] = position;
                Invalidate();
            });
        }
    }

    protected override string Title => "FOCUS";

    internal const string GuideUrl = "https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/blob/main/docs/focus.md";

    // Opens Settings on the Focus board page.
    internal event Action? SettingsRequested;

    // A plain outlined label after the title: Beta always for now, Example while the sample board shows.
    private void DrawTitleLabels(Graphics graphics)
    {
        var x = Px(24) + TextRenderer.MeasureText(graphics, Title, HeaderFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(8);
        foreach (var (text, color) in _example ? [("BETA", Foreground), ("EXAMPLE", Ice)] : new[] { ("BETA", Foreground) })
        {
            var width = TextRenderer.MeasureText(graphics, text, _monoFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(8);
            var label = new RectangleF(x, Px(7), width, Px(14));
            using (var pen = new Pen(Color.FromArgb(color == Ice ? 255 : 90, color), Math.Max(1, DpiScale)))
            using (var path = RoundedRectangle(label, Px(3)))
            {
                graphics.DrawPath(pen, path);
            }

            DrawText(graphics, text, _monoFont, color, new RectangleF(x + Px(4), Px(7), width, Px(14)));
            x += (int)width + Px(5);
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Example => _example;

    // The sample board, marked as such, until the user leaves it. Started without a board, it also ends when a real board
    // file appears; started over a real board (from Settings), it stays until left. Moves stay in memory.
    internal void ShowExample()
    {
        if (!_example)
        {
            _exampleOverBoard = _board is not null;
        }

        _example = true;
        _board = FocusBoard.Sample(Clock());
        _overrides = new FocusOverrides();
        ContentSizeChanged();
        Invalidate();
    }

    internal void LeaveExample()
    {
        _example = false;
        _exampleOverBoard = false;
        Reload();
        ContentSizeChanged();
    }

    private void CopyPrompt()
    {
        try
        {
            Clipboard.SetText(FocusSetupPrompt.Text(BoardPath));
            Flash("Prompt copied. Paste it into Claude Code or Codex.");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Flash("The clipboard is busy. Try again.");
        }
    }

    // A short line inside the pulse that confirms an action, then fades out.
    private void Flash(string text)
    {
        _flash = text;
        if (_flashTimer.Tag is null)
        {
            _flashTimer.Tag = true;
            _flashTimer.Tick += (_, _) =>
            {
                _flashTimer.Stop();
                _flash = null;
                Invalidate();
            };
        }

        _flashTimer.Stop();
        _flashTimer.Start();
        Invalidate();
    }

    private void RunButton(string action)
    {
        switch (action)
        {
            case "example":
                ShowExample();
                break;
            case "leave":
                LeaveExample();
                break;
            case "prompt":
                CopyPrompt();
                break;
            case "settings":
                SettingsRequested?.Invoke();
                break;
            case "guide":
                try
                {
                    Process.Start(new ProcessStartInfo(GuideUrl) { UseShellExecute = true });
                }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Flash("The guide could not be opened.");
                }

                break;
        }
    }

    internal override IReadOnlyList<WidgetSize> SizeChoices { get; } = [WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large];

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string BoardPath { get; set; } = FocusBoardStore.BoardPath;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string OverridesPath { get; set; } = FocusBoardStore.OverridesPath;

    // Saves the manual moves; previews replace it so renders never write.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<FocusOverrides, bool> StoreOverrides { get; set; } = overrides => FocusBoardStore.SaveOverrides(overrides, FocusBoardStore.OverridesPath);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<ContextMenuStrip>? StyleMenu { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal FocusBoard? Board
    {
        get => _board;
        set
        {
            _board = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal FocusOverrides Overrides
    {
        get => _overrides;
        set
        {
            _overrides = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool PreviewUnsortedOpen
    {
        set => _unsortedOpen = value;
    }

    protected override bool HoldsOpen => _drag is not null || _menu?.Visible == true;

    private float DpiScale => DeviceDpi / 96f;

    private int Px(float logical) => (int)Math.Round(logical * DpiScale);

    // ---- data ----

    internal void Reload()
    {
        var board = FocusBoardStore.Read(BoardPath);
        if (_example && (board is null || _exampleOverBoard))
        {
            return;
        }

        _example = false;
        _board = board;
        _overrides = FocusBoardStore.ReadOverrides(OverridesPath);
        Invalidate();
    }

    internal FocusBox BoxOf(FocusCard card) => _overrides.Overrides.TryGetValue(card.Id, out var box) ? box : card.Auto;

    private bool IsMoved(FocusCard card) => _overrides.Overrides.TryGetValue(card.Id, out var box) && box != card.Auto;

    internal List<FocusCard> CardsIn(FocusBox box) => _board is null ? [] : [.. _board.Cards.Where(card => BoxOf(card) == box)];

    private List<FocusCard> Favourites => _board is null ? [] : [.. _board.Cards.Where(card => card.Fav)];

    internal void MoveCard(FocusCard card, FocusBox? box)
    {
        if (box is null || box == card.Auto)
        {
            _overrides.Overrides.Remove(card.Id);
        }
        else
        {
            _overrides.Overrides[card.Id] = box.Value;
        }

        if (!_example && !StoreOverrides(_overrides))
        {
            ShowNotice("The Focus move could not be saved. Check that the NeonMon folder in AppData can be written.");
        }

        Invalidate();
    }

    private async void RefreshNow()
    {
        if (_refreshing)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_focus.RefreshCommand))
        {
            Reload();
            return;
        }

        _refreshing = true;
        Invalidate();
        var ok = await FocusBoardStore.RunRefreshAsync(_focus.RefreshCommand, TimeSpan.FromMinutes(1));
        _refreshing = false;
        if (IsDisposed)
        {
            return;
        }

        if (!ok)
        {
            ShowNotice("The Focus refresh command failed or ran longer than a minute. The board shows the last file.");
        }

        Reload();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && Settings.Enabled)
        {
            if (_watcher is null)
            {
                _watcher = new FocusBoardWatcher(BoardPath);
                _watcher.Changed += () =>
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke(Reload);
                    }
                };
                Reload();
            }
        }
        else
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    protected override void OnRevealStateChanged(RevealState state)
    {
        base.OnRevealStateChanged(state);
        if (state != RevealState.Open)
        {
            HideOverlay();
            _overlayCard = null;
        }

        if (state == RevealState.Open && !_example && !string.IsNullOrWhiteSpace(_focus.RefreshCommand)
            && (_board?.GeneratedAt is not { } made || DateTimeOffset.Now - made > StaleAfter))
        {
            RefreshNow();
        }
    }

    // ---- chips ----

    internal enum ChipTone
    {
        Plain,
        Hot,
        Manual
    }

    // What the chip right of a title says: a moved card says so, then the date (red within two days), else the goal.
    internal static (string Text, ChipTone Tone)? Chip(FocusCard card, DateOnly today, bool moved)
    {
        if (moved)
        {
            return ("manual", ChipTone.Manual);
        }

        if (card.Day is { } day)
        {
            if (card.Late)
            {
                return ("late", ChipTone.Plain);
            }

            var days = day.DayNumber - today.DayNumber;
            var text = days switch
            {
                < 0 => "overdue",
                0 => "today",
                < 7 => day.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture),
                _ => day.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)
            };
            return (text, days <= 2 ? ChipTone.Hot : ChipTone.Plain);
        }

        return card.Goal is { Length: > 0 } goal ? (goal, ChipTone.Plain) : null;
    }

    internal static Color BoxColor(FocusBox box) => box switch
    {
        FocusBox.Do => Critical,
        FocusBox.Plan => Warning,
        FocusBox.Handoff => Cyan,
        FocusBox.Drop => DropGrey,
        _ => Muted
    };

    internal static string BoxName(FocusBox box) => box switch
    {
        FocusBox.Do => "Do",
        FocusBox.Plan => "Plan",
        FocusBox.Handoff => "Hand off",
        FocusBox.Drop => "Drop",
        _ => "Unsorted"
    };

    private static string BoxHint(FocusBox box) => box switch
    {
        FocusBox.Do => "urgent & important",
        FocusBox.Plan => "important",
        FocusBox.Handoff => "urgent, to an agent",
        FocusBox.Drop => "neither",
        _ => "no date or goal yet"
    };

    // ---- sizes ----

    private static int OpenWidth(WidgetSize size) => size switch
    {
        WidgetSize.Small => 440,
        WidgetSize.Medium => 510,
        _ => 580
    };

    private static int BoxHeight => BoxPad + BoxHeader + ListHeight(2) + BoxPad;

    private static int ListHeight(int rows) => ListPad + rows * CardHeight + (rows - 1) * CardGap + ListPad;

    private int UnsortedHeight => UnsortedHeader + (_unsortedOpen ? ListHeight(UnsortedRows) + BoxPad : 0);

    protected override Size GetLogicalOpenSize(WidgetSize size) =>
        new(OpenWidth(size), 28 + Inset + 2 * BoxHeight + Gap + Gap + FavHeight + Gap + UnsortedHeight + Inset + Footer);

    protected override Size GetLogicalPeekSize(bool horizontal)
    {
        if (horizontal)
        {
            return new Size(560, 38);
        }

        var rows = Math.Clamp(CardsIn(FocusBox.Do).Count, 1, PeekRows);
        return new Size(PeekWidth, 32 + rows * PeekRow + (rows - 1) * CardGap + 10);
    }

    protected override void CreateFonts()
    {
        base.CreateFonts();
        _cardFont?.Dispose();
        _stepFont?.Dispose();
        _hintFont?.Dispose();
        _monoFont?.Dispose();
        _boxFont?.Dispose();
        _symbolFont?.Dispose();
        _cardFont = CreateFont("Segoe UI", 9f, FontStyle.Regular);
        _stepFont = CreateFont("Segoe UI", 8.5f, FontStyle.Regular);
        _hintFont = CreateFont("Segoe UI", 8.5f, FontStyle.Italic);
        _monoFont = CreateFont("Consolas", 8f, FontStyle.Regular);
        _boxFont = CreateFont("Segoe UI Semibold", 8.25f, FontStyle.Regular);
        _symbolFont = CreateFont("Segoe UI Symbol", 10f, FontStyle.Regular);
    }

    // ---- layout ----

    private void LayOut()
    {
        var left = Px(Inset);
        var width = Width - 2 * left;
        var column = (width - Px(Gap)) / 2;
        var top = Px(28 + Inset);
        var boxHeight = Px(BoxHeight);
        for (var i = 0; i < GridBoxes.Length; i++)
        {
            var box = new Rectangle(left + i % 2 * (column + Px(Gap)), top + i / 2 * (boxHeight + Px(Gap)), column, boxHeight);
            _boxes[GridBoxes[i]] = box;
            _lists[GridBoxes[i]] = Rectangle.FromLTRB(box.Left + Px(BoxPad), box.Top + Px(BoxPad + BoxHeader), box.Right - Px(BoxPad), box.Bottom - Px(BoxPad));
        }

        _favBox = new Rectangle(left, top + 2 * boxHeight + 2 * Px(Gap), width, Px(FavHeight));
        var unsorted = new Rectangle(left, _favBox.Bottom + Px(Gap), width, Px(UnsortedHeight));
        _boxes[FocusBox.Unsorted] = unsorted;
        _unsortedHeader = unsorted with { Height = Px(UnsortedHeader) };
        _lists[FocusBox.Unsorted] = _unsortedOpen
            ? Rectangle.FromLTRB(unsorted.Left + Px(BoxPad), _unsortedHeader.Bottom - Px(4), unsorted.Right - Px(BoxPad), unsorted.Bottom - Px(BoxPad))
            : Rectangle.Empty;
        _refreshArea = new Rectangle(Width - Px(179 + 26), Px(5), Px(22), Px(18));
    }

    // The same whole-pixel steps the cards are drawn with; scaling the logical height drifts by a pixel every few cards.
    private float ContentHeight(FocusBox box)
    {
        var count = Math.Max(1, CardsIn(box).Count);
        return 2 * Px(ListPad) + count * Px(CardHeight + CardGap) - Px(CardGap);
    }

    private float MaxScroll(FocusBox box) => _lists.TryGetValue(box, out var list) ? Math.Max(0, ContentHeight(box) - list.Height) : 0;

    // ---- drawing: hidden and peek ----

    protected override Size GetLogicalHiddenSize(bool horizontal) => horizontal ? new Size(132, TwoLineTabThickness) : new Size(TwoLineTabThickness, 132);

    // Bookends: a glowing violet cap while Favourites has cards, the four boxes as one bar measured by count (Do and Plan
    // filled, Hand off and Drop outlined, a white ring while a Do card is due within two days), and a dashed box while
    // tasks wait unsorted. Without a board, one long dashed outline.
    protected override void DrawHidden(Graphics graphics)
    {
        const float cap = 8, capGap = 6, gap = 3, unsortedSize = 9, unsortedGap = 4, minSegment = 5, inset = 3.5f;
        var core = DrawHiddenTab(graphics, 7f);
        var scale = DeviceDpi / 96f;
        var start = (IsHorizontal ? core.Left : core.Top) + inset * scale;
        var end = (IsHorizontal ? core.Right : core.Bottom) - inset * scale;
        RectangleF Span(float from, float length) =>
            IsHorizontal ? new RectangleF(from, core.Top, length, core.Height) : new RectangleF(core.Left, from, core.Width, length);

        if (_board is null)
        {
            var length = 39 * scale;
            DrawDashed(graphics, Span((start + end - length) / 2f, length), EmptyDash, scale);
            return;
        }

        if (Favourites.Count > 0)
        {
            var favourite = Span(start, cap * scale);
            // A tight glow around a crisp cap: the shape stays sharp and the light sits just outside its edge.
            foreach (var (spread, alpha) in new[] { (3f, 50), (2f, 95), (1f, 160) })
            {
                var glow = favourite;
                glow.Inflate(spread * scale, spread * scale);
                using var glowBrush = new SolidBrush(Color.FromArgb(alpha, Violet));
                using var glowPath = RoundedRectangle(glow, (2 + spread) * scale);
                graphics.FillPath(glowBrush, glowPath);
            }

            using (var brush = new SolidBrush(Violet))
            using (var path = RoundedRectangle(favourite, 2 * scale))
            {
                graphics.FillPath(brush, path);
            }

            var edge = favourite;
            edge.Inflate(-0.5f * scale, -0.5f * scale);
            using (var edgePath = RoundedRectangle(edge, 1.8f * scale))
            using (var edgePen = new Pen(Color.FromArgb(232, 216, 255), 2f * scale))
            {
                graphics.DrawPath(edgePen, edgePath);
            }

            start += (cap + capGap) * scale;
        }

        if (CardsIn(FocusBox.Unsorted).Count > 0)
        {
            DrawDashed(graphics, Span(end - unsortedSize * scale, unsortedSize * scale), DropGrey, scale, filled: true);
            end -= (unsortedSize + unsortedGap) * scale;
        }

        var segments = GridBoxes.Select(box => (Box: box, Count: CardsIn(box).Count)).Where(segment => segment.Count > 0).ToList();
        if (segments.Count == 0)
        {
            return;
        }

        var room = end - start - (segments.Count - 1) * gap * scale;
        var total = segments.Sum(segment => segment.Count);
        var today = DateOnly.FromDateTime(Clock());
        var dueSoon = CardsIn(FocusBox.Do).Any(card => card.Late || Chip(card, today, false) is { Tone: ChipTone.Hot });
        foreach (var (box, count) in segments)
        {
            var bounds = Span(start, Math.Max(minSegment * scale, room * count / total));
            using (var path = RoundedRectangle(bounds, 1.6f * scale))
            {
                if (box is FocusBox.Do or FocusBox.Plan)
                {
                    using var brush = new SolidBrush(BoxColor(box));
                    graphics.FillPath(brush, path);
                }
                else
                {
                    // A faint fill keeps the outlined boxes from reading as holes when they hold most of the board.
                    using var fill = new SolidBrush(Color.FromArgb(56, BoxColor(box)));
                    graphics.FillPath(fill, path);
                    var outline = bounds;
                    outline.Inflate(-0.75f * scale, -0.75f * scale);
                    using var outlinePath = RoundedRectangle(outline, 1.6f * scale);
                    using var pen = new Pen(BoxColor(box), 1.5f * scale);
                    graphics.DrawPath(pen, outlinePath);
                }
            }

            if (box == FocusBox.Do && dueSoon)
            {
                var ring = bounds;
                ring.Inflate(0.5f * scale, 0.5f * scale);
                using var ringPath = RoundedRectangle(ring, 2f * scale);
                using var ringPen = new Pen(Foreground, 2f * scale);
                graphics.DrawPath(ringPen, ringPath);
            }

            start += (IsHorizontal ? bounds.Width : bounds.Height) + gap * scale;
        }
    }

    private static readonly Color EmptyDash = Color.FromArgb(58, 81, 88);

    // Unsorted looks like Drop, dashed: a faint fill and a 1.5 px outline. The empty board keeps a thin outline only.
    private static void DrawDashed(Graphics graphics, RectangleF bounds, Color color, float scale, bool filled = false)
    {
        if (filled)
        {
            using var fillPath = RoundedRectangle(bounds, 1.6f * scale);
            using var fill = new SolidBrush(Color.FromArgb(56, color));
            graphics.FillPath(fill, fillPath);
        }

        var width = filled ? 1.5f : 1f;
        bounds.Inflate(-width / 2 * scale, -width / 2 * scale);
        using var path = RoundedRectangle(bounds, 1.6f * scale);
        using var pen = new Pen(color, width * scale) { DashPattern = filled ? [1.6f, 1.1f] : [2f, 1.6f] };
        graphics.DrawPath(pen, path);
    }

    protected override void DrawPeek(Graphics graphics)
    {
        DrawPeekOutline(graphics);
        var doCards = CardsIn(FocusBox.Do);
        var counts = $"DO {doCards.Count} | PLAN {CardsIn(FocusBox.Plan).Count} | HAND OFF {CardsIn(FocusBox.Handoff).Count}";
        if (IsHorizontal)
        {
            var x = (float)Px(12);
            var textTop = (Height - TextLineHeight(graphics, _cardFont, 0)) / 2f;
            x = DrawLiveTitle(graphics, x, (Height - Px(16)) / 2f);
            var countWidth = TextRenderer.MeasureText(counts, _monoFont).Width;
            var right = Width - Px(12) - countWidth;
            DrawText(graphics, counts, _monoFont, Muted, new RectangleF(right, textTop + Px(1), countWidth + Px(2), Px(18)));
            if (_board is null || doCards.Count == 0)
            {
                DrawText(graphics, _board is null ? "No board file yet" : "Nothing urgent & important", _hintFont, Muted, new RectangleF(x, textTop, right - x - Px(10), Px(18)));
                return;
            }

            var top = doCards[0];
            FillPill(graphics, Critical, new RectangleF(x, (Height - Px(11)) / 2f, Px(3), Px(11)));
            x += Px(9);
            var titleWidth = Math.Min(TextRenderer.MeasureText(top.Title, _cardFont).Width + Px(2), (int)(right - x - Px(10)));
            DrawText(graphics, top.Title, _cardFont, Foreground, new RectangleF(x, textTop, titleWidth, Px(18)));
            x += titleWidth + Px(10);
            if (top.Step is { } step && right - x > Px(40))
            {
                DrawText(graphics, "→ " + step, _stepFont, Color.FromArgb(217, Ice), new RectangleF(x, textTop + Px(1), right - x - Px(10), Px(18)));
            }

            return;
        }

        DrawLiveTitle(graphics, Px(12), Px(8));
        var countWidth2 = TextRenderer.MeasureText(counts, _monoFont).Width;
        DrawText(graphics, counts, _monoFont, Muted, new RectangleF(Width - Px(12) - countWidth2, Px(9), countWidth2 + Px(2), Px(16)));
        var y = Px(32);
        if (_board is null || doCards.Count == 0)
        {
            DrawText(graphics, _board is null ? "No board file yet" : "Nothing urgent & important", _hintFont, Muted, new RectangleF(Px(14), y + Px(10), Width - Px(28), Px(18)));
            return;
        }

        foreach (var card in doCards.Take(PeekRows))
        {
            DrawCard(graphics, card, new Rectangle(Px(10), y, Width - Px(20), Px(PeekRow)), Critical, 1f, 1f, DateOnly.FromDateTime(Clock()));
            y += Px(PeekRow + CardGap);
        }
    }

    private float DrawLiveTitle(Graphics graphics, float x, float top)
    {
        using var live = new SolidBrush(Cyan);
        graphics.FillEllipse(live, x, top + Px(5), Px(6), Px(6));
        x += Px(12);
        var width = TextRenderer.MeasureText(Title, HeaderFont).Width;
        DrawText(graphics, Title, HeaderFont, Muted, new RectangleF(x, top, width + Px(4), Px(16)));
        return x + width + Px(10);
    }

    // ---- drawing: open ----

    protected override void DrawTitle(Graphics graphics)
    {
        base.DrawTitle(graphics);
        DrawTitleLabels(graphics);
        LayOut();
        var hot = _refreshing;
        DrawCenteredText(graphics, "⟳", _symbolFont, hot ? Cyan : Muted, _refreshArea);
    }

    protected override void DrawBody(Graphics graphics)
    {
        LayOut();
        _hits.Clear();
        _buttons.Clear();
        var today = DateOnly.FromDateTime(Clock());
        if (_board is null)
        {
            DrawNoBoard(graphics);
            return;
        }

        for (var i = 0; i < GridBoxes.Length; i++)
        {
            DrawBox(graphics, GridBoxes[i], important: i < 2, today);
        }

        DrawFavourites(graphics, today);
        DrawUnsorted(graphics, today);
        DrawFooter(graphics);
        DrawDragged(graphics, today);
    }

    // First use: what Focus is, then three ways forward and the guide.
    private void DrawNoBoard(Graphics graphics)
    {
        var left = Px(Inset + 12);
        var width = Width - 2 * left;
        var y = (float)Px(28 + Inset + 18);
        DrawText(graphics, "Your next task, always on top", _cardFont, Foreground, new RectangleF(left, y, width, Px(20)));
        y += Px(28);
        foreach (var line in new[]
        {
            "Focus sorts tasks into four boxes: Do, Plan, Hand off and Drop. Every card shows a first step that takes under a minute, so starting is easy.",
            "It reads a board file that a tool of yours writes. NeonMon only reads it and never changes your tasks."
        })
        {
            y += DrawWrapped(graphics, line, _stepFont, Muted, left, y, Math.Min(width, Px(460))) + Px(6);
        }

        y += Px(8);
        var x = left;
        foreach (var (action, label, main) in new[] { ("example", "Try the example", true), ("prompt", "Copy a prompt for your AI agent", false), ("settings", "Set the refresh command", false) })
        {
            var buttonWidth = TextRenderer.MeasureText(graphics, label, _stepFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(22);
            if (x + buttonWidth > left + width)
            {
                x = left;
                y += Px(36);
            }

            AddButton(graphics, new Rectangle(x, (int)y, buttonWidth, Px(28)), action, label, main);
            x += buttonWidth + Px(8);
        }

        y += Px(40);
        var guideWidth = TextRenderer.MeasureText(graphics, "How Focus works", _stepFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(2);
        var guide = new Rectangle(left, (int)y, guideWidth, Px(18));
        _buttons.Add((guide, "guide", "How Focus works", false));
        DrawText(graphics, "How Focus works", _stepFont, Ice, guide);
        if (_flash is { } flash)
        {
            DrawText(graphics, flash, _stepFont, Cyan, new RectangleF(left, y + Px(28), width, Px(18)));
        }
    }

    private float DrawWrapped(Graphics graphics, string text, Font font, Color color, float left, float top, float width)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.Word };
        var size = graphics.MeasureString(text, font, (int)width, format);
        using var brush = new SolidBrush(color);
        graphics.DrawString(text, font, brush, new RectangleF(left, top, width, size.Height + 1), format);
        return size.Height;
    }

    private void AddButton(Graphics graphics, Rectangle bounds, string action, string label, bool main)
    {
        _buttons.Add((bounds, action, label, main));
        var outline = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1, bounds.Height - 1);
        var hovered = _hoverButton == action;
        using (var fill = new SolidBrush(hovered ? Color.FromArgb(255, 20, 44, 50) : Color.FromArgb(255, 15, 29, 35)))
        using (var path = RoundedRectangle(outline, Px(6)))
        using (var pen = new Pen(main || hovered ? Cyan : Color.FromArgb(96, 75, 226, 246), Math.Max(1, DpiScale)))
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(pen, path);
        }

        var textWidth = TextRenderer.MeasureText(graphics, label, _stepFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        DrawText(graphics, label, _stepFont, main ? Cyan : Foreground,
            new RectangleF(bounds.X + (bounds.Width - textWidth) / 2f, bounds.Y + (bounds.Height - _stepFont.Height) / 2f, textWidth + Px(2), _stepFont.Height + 1));
    }

    private void DrawBoxFrame(Graphics graphics, Rectangle bounds, Color color, bool important)
    {
        using var path = RoundedRectangle(bounds, 8 * DpiScale);
        using (var fill = new SolidBrush(Color.FromArgb(important ? 18 : 8, color)))
        {
            graphics.FillPath(fill, path);
        }

        using var border = new Pen(Color.FromArgb(important ? 153 : 110, color));
        graphics.DrawPath(border, path);
    }

    private static Color Blend(Color color, Color with, float amount) => Color.FromArgb(
        (int)(color.R + (with.R - color.R) * amount), (int)(color.G + (with.G - color.G) * amount), (int)(color.B + (with.B - color.B) * amount));

    private void DrawBoxHeader(Graphics graphics, Rectangle bounds, string name, string hint, int count, Color color)
    {
        var y = bounds.Top + Px(BoxPad) - Px(1);
        var nameWidth = TextRenderer.MeasureText(name, _boxFont).Width;
        DrawText(graphics, name, _boxFont, color, new RectangleF(bounds.Left + Px(BoxPad), y, nameWidth + Px(4), Px(16)));
        var countText = count.ToString();
        var countWidth = TextRenderer.MeasureText(countText, _monoFont).Width;
        DrawText(graphics, countText, _monoFont, color, new RectangleF(bounds.Right - Px(BoxPad) - countWidth, y + Px(1), countWidth + Px(2), Px(16)));
        DrawText(graphics, hint, _stepFont, Muted,
            new RectangleF(bounds.Left + Px(BoxPad) + nameWidth + Px(4), y + Px(1), bounds.Width - nameWidth - countWidth - Px(BoxPad * 2 + 10), Px(16)));
    }

    private void DrawBox(Graphics graphics, FocusBox box, bool important, DateOnly today)
    {
        var bounds = _boxes[box];
        var color = BoxColor(box);
        DrawBoxFrame(graphics, bounds, color, important);
        var cards = CardsIn(box);
        DrawBoxHeader(graphics, bounds, BoxName(box).ToUpperInvariant(), BoxHint(box), cards.Count, important ? color : Blend(color, Muted, 0.1f));
        DrawList(graphics, box, cards, color, important ? 1f : 0.8f, box == FocusBox.Drop ? 0.72f : 1f, today);
    }

    private void DrawList(Graphics graphics, FocusBox box, List<FocusCard> cards, Color color, float stripe, float strength, DateOnly today)
    {
        var list = _lists[box];
        _scroll[box] = _scrolls[box].Active ? _scroll[box] : Math.Clamp(_scroll[box], 0, MaxScroll(box));
        var clip = graphics.Clip;
        graphics.SetClip(list, CombineMode.Intersect);
        if (_dropTarget == box && _drag is not null && BoxOf(_drag) != box)
        {
            using var dashed = new Pen(Color.FromArgb(180, color), DpiScale) { DashStyle = DashStyle.Dash };
            using var slot = RoundedRectangle(new Rectangle(list.Left, list.Top + Px(ListPad), list.Width - 1, Px(CardHeight)), 6 * DpiScale);
            graphics.DrawPath(dashed, slot);
        }

        var y = list.Top + Px(ListPad) - (int)Math.Round(_scroll[box]) + (_dropTarget == box && _drag is not null && BoxOf(_drag) != box ? Px(CardHeight + CardGap) : 0);
        if (cards.Count == 0 && _dropTarget != box)
        {
            DrawText(graphics, box == FocusBox.Do ? "Nothing urgent & important" : "Empty", _hintFont, Color.FromArgb(150, Muted),
                new RectangleF(list.Left + Px(4), list.Top + Px(ListPad + 10), list.Width - Px(8), Px(18)));
        }

        foreach (var card in cards)
        {
            var bounds = new Rectangle(list.Left, y, list.Width - Px(2), Px(CardHeight));
            y += Px(CardHeight + CardGap);
            if (bounds.Bottom < list.Top || bounds.Top > list.Bottom || ReferenceEquals(card, _drag))
            {
                continue;
            }

            var fade = EdgeFade(bounds, list);
            DrawCard(graphics, card, bounds, color, stripe * fade, strength * fade, today);
            if (bounds.Top >= list.Top - Px(CardHeight / 2) && bounds.Bottom <= list.Bottom + Px(CardHeight / 2))
            {
                _hits.Add((card, Rectangle.Intersect(bounds, list)));
            }
        }

        graphics.Clip = clip;
    }

    // Cards dim as they pass the top or bottom of a list, so a scrolled card never butts against the box header.
    private float EdgeFade(Rectangle card, Rectangle list)
    {
        var zone = Px(FadeZone);
        var over = Math.Max(0, list.Top + zone - card.Top) + Math.Max(0, card.Bottom - (list.Bottom - zone));
        return Math.Clamp(1f - over / (float)(card.Height + zone), 0.1f, 1f);
    }

    private static Color Faded(Color color, float fade) => fade >= 1 ? color : Color.FromArgb((int)(color.A * Math.Clamp(fade, 0, 1)), color);

    private void DrawCard(Graphics graphics, FocusCard card, Rectangle bounds, Color color, float stripe, float strength, DateOnly today)
    {
        using (var path = RoundedRectangle(bounds, 6 * DpiScale))
        using (var fill = new SolidBrush(Color.FromArgb((int)(71 * strength), 30, 60, 70)))
        using (var border = new Pen(Color.FromArgb((int)(31 * strength), 75, 226, 246)))
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(border, path);
        }

        FillPill(graphics, Faded(color, stripe), new RectangleF(bounds.Left, bounds.Top + Px(6), Px(3), bounds.Height - Px(12)));
        var right = bounds.Right - Px(8);
        if (Chip(card, today, IsMoved(card)) is { } chip)
        {
            var chipWidth = TextRenderer.MeasureText(chip.Text, _monoFont).Width;
            var chipBounds = new RectangleF(right - chipWidth, bounds.Top + Px(6), chipWidth + Px(2), Px(16));
            if (chip.Tone == ChipTone.Manual)
            {
                using var frame = new Pen(Faded(Color.FromArgb(77, Foreground), strength));
                using var framePath = RoundedRectangle(RectangleF.Inflate(chipBounds, Px(4), Px(1)), 3 * DpiScale);
                graphics.DrawPath(frame, framePath);
            }

            var tone = chip.Tone switch { ChipTone.Hot => Critical, ChipTone.Manual => Foreground, _ => Muted };
            DrawText(graphics, chip.Text, _monoFont, Faded(tone, strength), chipBounds);
            right -= chipWidth + Px(chip.Tone == ChipTone.Manual ? 12 : 8);
        }

        var left = bounds.Left + Px(12);
        DrawText(graphics, card.Title, _cardFont, Faded(Foreground, strength), new RectangleF(left, bounds.Top + Px(4), right - left, Px(18)));
        var stepRect = new RectangleF(left, bounds.Top + Px(21), bounds.Right - Px(8) - left, Px(17));
        if (card.Step is { Length: > 0 } step)
        {
            DrawText(graphics, "→ " + step, _stepFont, Faded(Color.FromArgb(217, Ice), strength), stepRect);
        }
        else
        {
            DrawText(graphics, "+ add a first step", _hintFont, Faded(Muted, strength), stepRect);
        }
    }

    private void DrawFavourites(Graphics graphics, DateOnly today)
    {
        DrawBoxFrame(graphics, _favBox, Violet, important: false);
        var favourites = Favourites;
        DrawBoxHeader(graphics, _favBox, "FAVOURITES", "want to anyway, pair one with a Do", favourites.Count, Violet);
        var top = _favBox.Top + Px(BoxPad + BoxHeader + 4);
        var left = _favBox.Left + Px(BoxPad);
        var width = (_favBox.Width - 2 * Px(BoxPad) - 2 * Px(CardGap)) / 3;
        if (favourites.Count == 0)
        {
            DrawText(graphics, "Mark a task [fav:: yes] to keep it here", _hintFont, Color.FromArgb(150, Muted),
                new RectangleF(left + Px(4), top + Px(10), _favBox.Width - Px(24), Px(18)));
            return;
        }

        foreach (var card in favourites.Take(3))
        {
            var bounds = new Rectangle(left, top, width, Px(CardHeight));
            if (!ReferenceEquals(card, _drag))
            {
                DrawCard(graphics, card, bounds, Violet, 1f, 1f, today);
                _hits.Add((card, bounds));
            }

            left += width + Px(CardGap);
        }
    }

    private void DrawUnsorted(Graphics graphics, DateOnly today)
    {
        var bounds = _boxes[FocusBox.Unsorted];
        DrawBoxFrame(graphics, bounds, Muted, important: false);
        var cards = CardsIn(FocusBox.Unsorted);
        var y = bounds.Top + (Px(UnsortedHeader) - Px(16)) / 2f;
        var arrow = _unsortedOpen ? "▾" : "▸";
        DrawText(graphics, $"{arrow} UNSORTED", _boxFont, Muted, new RectangleF(bounds.Left + Px(BoxPad), y, Px(90), Px(16)));
        var count = cards.Count.ToString();
        var countWidth = TextRenderer.MeasureText(count, _monoFont).Width;
        DrawText(graphics, count, _monoFont, Muted, new RectangleF(bounds.Right - Px(BoxPad) - countWidth, y + Px(1), countWidth + Px(2), Px(16)));
        DrawText(graphics, _unsortedOpen ? "no date or goal yet" : "no date or goal yet, click to open", _stepFont, Muted,
            new RectangleF(bounds.Left + Px(BoxPad + 90), y + Px(1), bounds.Width - Px(BoxPad * 2 + 100) - countWidth, Px(16)));
        if (_unsortedOpen)
        {
            DrawList(graphics, FocusBox.Unsorted, cards, Muted, 0.55f, 0.85f, today);
        }
    }

    private void DrawFooter(Graphics graphics)
    {
        var top = Height - Px(Footer);
        using var line = new Pen(Color.FromArgb(38, 75, 226, 246));
        graphics.DrawLine(line, Px(Inset), top, Width - Px(Inset), top);
        var textTop = top + Px(8);
        if (_example)
        {
            DrawText(graphics, _flash ?? "Example board, not your tasks", _monoFont, _flash is null ? Muted : Cyan, new RectangleF(Px(Inset), textTop, Width / 2f, Px(16)));
            var right = Width - Px(Inset);
            foreach (var (action, label) in new[] { ("leave", "Leave example"), ("prompt", "Copy AI prompt") })
            {
                var buttonWidth = TextRenderer.MeasureText(graphics, label, _hintFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(16);
                right -= buttonWidth;
                AddSmallButton(graphics, new Rectangle(right, top + Px(5), buttonWidth, Px(Footer - 10)), action, label);
                right -= Px(6);
            }

            return;
        }

        var made = _board?.GeneratedAt is { } at ? $"Board updated {at.ToLocalTime():HH:mm}" : "Board time unknown";
        if (_refreshing)
        {
            made = "Refreshing…";
        }

        DrawText(graphics, made, _monoFont, Muted, new RectangleF(Px(Inset), textTop, Px(200), Px(16)));
        var sorted = _board?.Cards.Count(card => BoxOf(card) != FocusBox.Unsorted) ?? 0;
        var counts = $"{sorted} sorted | {CardsIn(FocusBox.Unsorted).Count} unsorted";
        var width = TextRenderer.MeasureText(counts, _monoFont).Width;
        DrawText(graphics, counts, _monoFont, Muted, new RectangleF(Width - Px(Inset) - width, textTop, width + Px(2), Px(16)));
    }

    private void AddSmallButton(Graphics graphics, Rectangle bounds, string action, string label)
    {
        _buttons.Add((bounds, action, label, false));
        var hovered = _hoverButton == action;
        using (var path = RoundedRectangle(new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1, bounds.Height - 1), Px(4)))
        using (var fill = new SolidBrush(hovered ? Color.FromArgb(255, 20, 44, 50) : Color.FromArgb(255, 15, 29, 35)))
        using (var pen = new Pen(hovered ? Cyan : Color.FromArgb(110, 75, 226, 246), Math.Max(1, DpiScale)))
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(pen, path);
        }

        var textWidth = TextRenderer.MeasureText(graphics, label, _hintFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        DrawText(graphics, label, _hintFont, hovered ? Cyan : Foreground,
            new RectangleF(bounds.X + (bounds.Width - textWidth) / 2f, bounds.Y + (bounds.Height - _hintFont.Height) / 2f, textWidth + Px(2), _hintFont.Height + 1));
    }

    private void DrawDragged(Graphics graphics, DateOnly today)
    {
        if (_drag is null)
        {
            return;
        }

        var width = _lists[FocusBox.Do].Width - Px(2);
        var bounds = new Rectangle(_dragPoint.X - _dragGrab.X, _dragPoint.Y - _dragGrab.Y, width, Px(CardHeight));
        using (var glow = new Pen(Color.FromArgb(90, _dropTarget is { } target ? BoxColor(target) : Foreground), 4 * DpiScale))
        using (var path = RoundedRectangle(bounds, 6 * DpiScale))
        {
            graphics.DrawPath(glow, path);
        }

        using (var back = new SolidBrush(Color.FromArgb(240, 8, 18, 24)))
        using (var path = RoundedRectangle(bounds, 6 * DpiScale))
        {
            graphics.FillPath(back, path);
        }

        DrawCard(graphics, _drag, bounds, BoxColor(_dropTarget ?? BoxOf(_drag)), 1f, 1f, today);
    }

    // ---- input ----

    private FocusCard? CardAt(Point point)
    {
        for (var i = _hits.Count - 1; i >= 0; i--)
        {
            if (_hits[i].Bounds.Contains(point))
            {
                return _hits[i].Card;
            }
        }

        return null;
    }

    private FocusBox? GridBoxAt(Point point)
    {
        foreach (var box in GridBoxes)
        {
            if (_boxes.TryGetValue(box, out var bounds) && bounds.Contains(point))
            {
                return box;
            }
        }

        return null;
    }

    protected override bool HandleBodyClick(Point point)
    {
        if (_refreshArea.Contains(point))
        {
            RefreshNow();
            return true;
        }

        foreach (var button in _buttons)
        {
            if (button.Bounds.Contains(point))
            {
                RunButton(button.Action);
                return true;
            }
        }

        if (_board is null || point.Y < Px(28))
        {
            return false;
        }

        if (_unsortedHeader.Contains(point))
        {
            _unsortedOpen = !_unsortedOpen;
            _scroll[FocusBox.Unsorted] = 0;
            ContentSizeChanged();
            return true;
        }

        if (CardAt(point) is { } card)
        {
            if (_example)
            {
                Flash("Example card: in your board, a click opens the task.");
                return true;
            }

            OpenLink(card);
            return true;
        }

        return false;
    }

    // Only Obsidian and web links open; a board file must not be able to start programs.
    internal static bool IsOpenableLink(string? link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "obsidian" or "https";

    private void OpenLink(FocusCard card)
    {
        if (!IsOpenableLink(card.Link))
        {
            ShowNotice("This task has no Obsidian link.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(card.Link!) { UseShellExecute = true });
        }
        catch
        {
            ShowNotice("Obsidian could not be opened for this task.");
        }
    }

    protected override string? GetBodyAction(Point point) =>
        _refreshArea.Contains(point) ? "refresh"
        : _buttons.FirstOrDefault(button => button.Bounds.Contains(point)) is { Action: { } action } ? action
        : _board is null ? null
        : _unsortedHeader.Contains(point) ? "unsorted"
        : CardAt(point) is { } card ? $"card {card.Id}"
        : null;

    protected override string? GetBodyTooltip(Point point) =>
        _refreshArea.Contains(point) ? string.IsNullOrWhiteSpace(_focus.RefreshCommand) ? "Reload the board file" : "Refresh the board"
        : null;

    // ---- card overlay ----

    // The full task appears after the pointer rests on a card, and goes when it leaves, scrolls, clicks or drags.
    protected override void OnMouseMove(MouseEventArgs args)
    {
        base.OnMouseMove(args);
        var hover = _buttons.FirstOrDefault(button => button.Bounds.Contains(args.Location)).Action;
        if (hover != _hoverButton)
        {
            _hoverButton = hover;
            Invalidate();
        }

        var card = State == RevealState.Open && _board is not null ? CardAt(args.Location) : null;
        if (ReferenceEquals(card, _overlayCard))
        {
            return;
        }

        HideOverlay();
        _overlayCard = card;
        if (card is not null)
        {
            if (_overlayTimer.Tag is null)
            {
                _overlayTimer.Tag = true;
                _overlayTimer.Tick += (_, _) => ShowOverlay();
            }

            _overlayTimer.Start();
        }
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        base.OnMouseLeave(args);
        if (_hoverButton is not null)
        {
            _hoverButton = null;
            Invalidate();
        }

        HideOverlay();
        _overlayCard = null;
    }

    protected override void OnMouseDown(MouseEventArgs args)
    {
        HideOverlay();
        base.OnMouseDown(args);
    }

    private void ShowOverlay()
    {
        _overlayTimer.Stop();
        if (_overlayCard is not { } card || State != RevealState.Open || !Visible
            || !ReferenceEquals(CardAt(PointToClient(Cursor.Position)), card))
        {
            return;
        }

        var bounds = _hits.Last(hit => ReferenceEquals(hit.Card, card)).Bounds;
        var chip = Chip(card, DateOnly.FromDateTime(Clock()), IsMoved(card)) is { } shown ? (shown.Text, shown.Tone == ChipTone.Hot) : ((string, bool)?)null;
        _overlay ??= new FocusCardOverlay();
        _overlay.ShowFor(card, chip, RectangleToScreen(bounds), Bounds, DeviceDpi);
    }

    private void HideOverlay()
    {
        _overlayTimer.Stop();
        _overlay?.Hide();
    }

    internal void ShowOverlayDemo()
    {
        var card = _board?.Cards.FirstOrDefault(card => card.Subtasks.Count > 0);
        if (card is null || Screen.PrimaryScreen is not { } screen)
        {
            return;
        }

        var chip = Chip(card, DateOnly.FromDateTime(Clock()), false) is { } shown ? (shown.Text, shown.Tone == ChipTone.Hot) : ((string, bool)?)null;
        _overlay ??= new FocusCardOverlay();
        var middle = new Rectangle(screen.WorkingArea.Left + screen.WorkingArea.Width / 2, screen.WorkingArea.Top + screen.WorkingArea.Height / 3, 1, 1);
        _overlay.ShowFor(card, chip, middle, middle, 96);
        _overlay.ShowFor(card, chip, middle, middle, _overlay.DeviceDpi);
    }

    internal Bitmap RenderOverlayPreview(Image? behind)
    {
        var card = _board?.Cards.FirstOrDefault(card => card.Subtasks.Count > 0) ?? _board?.Cards.FirstOrDefault() ?? new FocusCard { Title = "No board" };
        var chip = Chip(card, DateOnly.FromDateTime(Clock()), false) is { } shown ? (shown.Text, shown.Tone == ChipTone.Hot) : ((string, bool)?)null;
        using var overlay = new FocusCardOverlay();
        return overlay.Render(card, chip, DeviceDpi, behind);
    }

    protected override void OnMouseWheel(MouseEventArgs args)
    {
        HideOverlay();
        base.OnMouseWheel(args);
        if (State != RevealState.Open || _board is null)
        {
            return;
        }

        foreach (var (box, list) in _lists)
        {
            if (list.Contains(args.Location) || (_boxes.TryGetValue(box, out var bounds) && bounds.Contains(args.Location) && box != FocusBox.Unsorted))
            {
                _scrolls[box].Stretch = Px(20);
                _scrolls[box].Wheel(-args.Delta / 120f * Px(CardHeight + CardGap));
                return;
            }
        }
    }

    protected override bool BeginBodyDrag(Point start)
    {
        if (_board is null || CardAt(start) is not { } card)
        {
            return false;
        }

        var bounds = _hits.Last(hit => ReferenceEquals(hit.Card, card)).Bounds;
        _drag = card;
        _dragGrab = new Point(Math.Min(start.X - bounds.Left, _lists[FocusBox.Do].Width - Px(8)), start.Y - bounds.Top);
        _dragPoint = start;
        _dropTarget = GridBoxAt(start);
        Invalidate();
        return true;
    }

    protected override void MoveBodyDrag(Point point)
    {
        _dragPoint = point;
        _dropTarget = GridBoxAt(point);
        Invalidate();
    }

    protected override void EndBodyDrag(Point point)
    {
        var card = _drag;
        var target = GridBoxAt(point);
        _drag = null;
        _dropTarget = null;
        if (card is not null && target is { } box && box != BoxOf(card))
        {
            MoveCard(card, box);
        }

        Invalidate();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmContextMenu && State == RevealState.Open && _board is not null)
        {
            var point = PointToClient(Cursor.Position);
            if (CardAt(point) is { } card)
            {
                ShowCardMenu(card, Cursor.Position);
                return;
            }
        }

        base.WndProc(ref message);
    }

    private void ShowCardMenu(FocusCard card, Point screen)
    {
        _menu?.Dispose();
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false };
        StyleMenu?.Invoke(menu);
        menu.Opened += (_, _) => MenuOpened(menu);
        menu.Closed += (_, args) =>
        {
            MenuClosed(args.CloseReason);
            Invalidate();
        };
        _menu = menu;

        if (IsOpenableLink(card.Link))
        {
            menu.Items.Add("Open in Obsidian", null, (_, _) => OpenLink(card));
        }

        if (card.Step is { Length: > 0 } step)
        {
            menu.Items.Add("Copy first step", null, (_, _) =>
            {
                try
                {
                    Clipboard.SetText(step);
                }
                catch
                {
                }
            });
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Move to") { Enabled = false });
        var current = BoxOf(card);
        foreach (var box in GridBoxes.Where(box => box != current))
        {
            var color = BoxColor(box);
            menu.Items.Add(new ToolStripMenuItem("   " + BoxName(box), null, (_, _) => MoveCard(card, box)) { Tag = color, ForeColor = color });
        }

        if (IsMoved(card))
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Back to auto", null, (_, _) => MoveCard(card, null));
        }

        menu.Show(screen);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _watcher?.Dispose();
            _menu?.Dispose();
            _overlayTimer.Dispose();
            _flashTimer.Dispose();
            _overlay?.Dispose();
            foreach (var scroll in _scrolls.Values)
            {
                scroll.Dispose();
            }

            _cardFont?.Dispose();
            _stepFont?.Dispose();
            _hintFont?.Dispose();
            _monoFont?.Dispose();
            _boxFont?.Dispose();
            _symbolFont?.Dispose();
        }

        base.Dispose(disposing);
    }
}
