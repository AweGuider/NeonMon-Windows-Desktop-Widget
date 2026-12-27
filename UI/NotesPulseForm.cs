using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using NeonMon.Models;
using NeonMon.Services;

namespace NeonMon.UI;

// Quick notes on the screen edge. The strip never takes focus on its own: a click in the open panel lends it the
// keyboard (N, Ctrl+F, Esc), typing happens in an OverlayTextBox laid over the note, and focus goes back to the
// previous window when the strip closes.
internal sealed class NotesPulseForm : WidgetForm
{
    private static readonly Size SmallOpen = new(320, 400);
    private static readonly Size LargeOpen = new(380, 540);
    private static readonly Size MinimumOpen = new(320, 300);
    private const int LargeLayoutWidth = 350;
    private const int Inset = 12;
    private const int SearchHeight = 26;
    private const int ChipRowHeight = 18;
    private const int Dot = 10;
    private const int DotGap = 8;
    private const int CardGap = 6;

    // Each text size step makes note text an eighth larger and every line of it 2 px taller.
    // Read from the base settings, since the base constructor creates the fonts before _notes is set.
    private NoteTextSize TextSize => ((NotesSettings)Settings).TextSize;
    private float TextScale => 1f + (int)TextSize / 8f;
    private int TextGrowth => 2 * (int)TextSize;
    private int CardHeight => 30 + TextGrowth;

    // A note with a second line shows it muted under the first, in a taller card.
    private int SecondLineHeight => 16 + TextGrowth;
    // The row of tag chips under a list card's text.
    private int TagRowHeight => 21 + TextGrowth;
    private int TagChipHeight => 16 + TextGrowth;
    private int NoteLineBox => 18 + TextGrowth;
    private const int FooterHeight = 40;
    private const int DetailRow = 42;
    private const int EditorMeta = 28;
    private const int ToastHeight = 30;
    private const int Grip = 16;
    private const int PeekWidth = 230;
    private const int PeekHeader = 30;
    private int PeekRow => 22 + TextGrowth;
    private const int PeekRowGap = 4;
    private const int PeekRows = 3;
    private static readonly Size PeekLine = new(400, 32);
    private const int SaveDelay = 500;
    private const int LimitWarning = 200;
    private const int ToastSeconds = 6;
    private const int DroppedSeconds = 20;
    private const int ImportSeconds = 20;
    private const int WmContextMenu = 0x007B;

    private static readonly Color Violet = Color.FromArgb(180, 140, 255);
    private static readonly Color Field = Color.FromArgb(6, 17, 26);
    private static readonly Color Line = Color.FromArgb(38, 75, 226, 246);

    private readonly NotesSettings _notes;
    private readonly System.Windows.Forms.Timer _saveTimer;
    private readonly System.Windows.Forms.Timer _toastTimer;
    private readonly System.Windows.Forms.Timer _hotkeyTimer;
    private readonly SmoothScroll _listScroll;
    private NotesData _data = new();
    private Func<NotesData, bool> _store = _ => true;
    // The last import's notes with their text as it came in, for taking them out again.
    private List<(Note Note, string Text)> _imported = [];
    private bool _dialogOpen;
    private bool _archiveView;
    private string _search = string.Empty;
    // Colors the list is filtered to; empty shows every note. Each chip click adds or removes its color.
    private HashSet<NoteColor> _colorFilter = [];
    private int _editorLength;
    // A note already longer than the limit keeps its length, so opening it never cuts it.
    private int _editorLimit = NoteMarkdown.MaxLength;
    private int _scroll;
    private Point? _pointer;
    private string? _hotAction;

    private Rectangle _notesTab;
    private Rectangle _archiveTab;
    private Rectangle _searchBounds;
    private Rectangle _sortBounds;
    private Rectangle _newBounds;
    private Rectangle _listBounds;
    private Rectangle _gripBounds;
    private Rectangle _toastUndo;
    private Rectangle _toastBounds;
    private static readonly int ColorCount = Enum.GetValues<NoteColor>().Length;
    private readonly Rectangle[] _chipBounds = new Rectangle[ColorCount];
    private readonly List<(Rectangle Bounds, NoteColor Color)> _editorDots = [];
    private readonly List<(Note Note, Rectangle Bounds)> _cards = [];
    private (Note Note, Rectangle Copy, Rectangle Pin, Rectangle More, Rectangle Restore, Rectangle Grip)? _hoverActions;

    private OverlayTextBox? _editor;
    // The note filling the panel, being read or, when it is also _editing, written.
    private Note? _detail;
    // Opened straight into typing, so finishing it returns to the list instead of to reading.
    private bool _directEdit;
    private readonly List<(Rectangle Bounds, string Name)> _detailHits = [];
    private Note? _editing;
    private bool _untouched;
    private string? _pendingText;
    private bool _saved = true;
    private OverlayTextBox? _searchBox;
    private ContextMenuStrip? _menu;

    private Note? _dragNote;
    private int _dragPointerY;
    private int _dragGrab;
    private bool _resizing;
    private Size _resizeStart;
    private Point _resizeCursor;

    private (string Text, Action? Undo, long Until)? _toast;
    // The note the current toast dropped text from; opening it again ends the offer, so Undo never replaces newer text.
    private Note? _droppedFrom;

    // Notes picked with Ctrl+click, Shift+click or Ctrl+A. While any are picked, the footer is the bulk bar and a plain
    // click on a card picks it too.
    private readonly HashSet<Note> _selected = [];
    private Note? _selectAnchor;
    private Note? _pickHover;
    private readonly List<(Rectangle Bounds, string Name)> _bulkHits = [];
    private nint _previousForeground;

    private Font _cardFont = null!;
    private Font _noteFont = null!;
    private Font _editorFont = null!;
    private Font _monoFont = null!;
    private Font _symbolFont = null!;
    private Font _actionFont = null!;
    private Font _hintFont = null!;
    private Font _noteTitleFont = null!;
    private Font _tagFont = null!;
    private readonly Font?[] _editorHeadingFonts = new Font?[3];

    public NotesPulseForm(NotesSettings settings, Action saveSettings) : base(settings, saveSettings)
    {
        _notes = settings;
        _saveTimer = new System.Windows.Forms.Timer { Interval = SaveDelay };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            ApplyPendingText();
        };
        _toastTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _toastTimer.Tick += (_, _) =>
        {
            if (_toast is { } toast && Environment.TickCount64 >= toast.Until)
            {
                _toast = null;
                _toastTimer.Stop();
                PlaceDetail();
            }

            Invalidate();
        };
        _hotkeyTimer = new System.Windows.Forms.Timer { Interval = 200 };
        _hotkeyTimer.Tick += (_, _) =>
        {
            _hotkeyTimer.Stop();
            if (State == RevealState.Open)
            {
                NewNote();
            }
        };
        _listScroll = new SmoothScroll(() => _scroll, () => Math.Max(0, ContentHeight - _listBounds.Height), position =>
        {
            _scroll = (int)Math.Round(position);
            UpdateHover();
            Invalidate();
        });
    }

    // Saves the notes; returns false when the file could not be written.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<NotesData, bool> Store
    {
        get => _store;
        set => _store = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<NotesData, bool> Backup { get; set; } = _ => true;

    // The export entry for the menu of a selected note.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<ToolStripItem>? ExportMenuItem { get; set; }

    // Raised when an import can no longer be undone, or can be again.
    internal event Action? ImportChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal NotesData Data
    {
        get => _data;
        set
        {
            _data = value;
            Invalidate();
        }
    }

    // Styles a menu the way the pulse menus are styled (Windows or NeonMon dark).
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<ContextMenuStrip>? StyleMenu { get; set; }

    // Renders only: draws this note text as if it were being typed, since the real editor is a separate window.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? PreviewEditText { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? PreviewReadText { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool PreviewResize { get; set; }

    // Renders only: picks the first four notes, one-line and multi-line, colored and not, to show the bulk bar.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool PreviewSelect
    {
        get => _selected.Count > 0;
        set
        {
            _selected.Clear();
            if (value)
            {
                _selected.UnionWith(VisibleNotes().Take(4));
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool PreviewArchive
    {
        get => _archiveView;
        set => _archiveView = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    // Shown in the empty state, so it names the hotkey the user actually has.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? HotkeyText { get; set; }

    protected override string Title => "NOTES";

    protected override int HeaderHeight => 36;

    // How far to move text in another font so its baseline lines up with card text drawn at the same top.
    private float BaselineShift(Graphics graphics, Font font)
    {
        static float Ascent(Font value) =>
            value.Size * value.FontFamily.GetCellAscent(value.Style) / value.FontFamily.GetEmHeight(value.Style);
        return Ascent(_cardFont) - Ascent(font);
    }

    // How far to lower a pin or an age, which keep their size, so they stay on the baseline of larger note text.
    private float TextDrop => (_noteFont.Size - _cardFont.Size) * _noteFont.FontFamily.GetCellAscent(_noteFont.Style) / _noteFont.FontFamily.GetEmHeight(_noteFont.Style);

    internal override IReadOnlyList<WidgetSize> SizeChoices { get; } = [WidgetSize.Small, WidgetSize.Large, WidgetSize.Custom];

    internal override string SizeLabel(WidgetSize size) => size switch
    {
        WidgetSize.Custom => "◰",
        _ => size.ToString()[0].ToString()
    };

    protected override bool HoldsOpen => _dialogOpen || _editing is not null || (_editor is not null && ActiveForm == _editor) || _searchBox is not null || _resizing || _dragNote is not null
        || _menu?.Visible == true;

    private float DpiScale => DeviceDpi / 96f;

    private int Px(float logical) => (int)Math.Round(logical * DpiScale);

    private IEnumerable<Note> ActiveNotes => _data.Notes.Where(note => !note.Archived);

    // ---- sizes ----

    protected override Size GetLogicalOpenSize(WidgetSize size) => size switch
    {
        WidgetSize.Large => LargeOpen,
        WidgetSize.Custom => CustomLogicalSize(),
        _ => SmallOpen
    };

    private Size CustomLogicalSize()
    {
        var area = DockScreen.WorkingArea;
        var width = (int)Math.Round(_notes.CustomWidth * area.Width / DpiScale);
        var height = (int)Math.Round(_notes.CustomHeight * area.Height / DpiScale);
        var maxWidth = (int)(area.Width / DpiScale) - 2;
        var maxHeight = (int)(area.Height / DpiScale) - 2;
        return new Size(Math.Clamp(width, MinimumOpen.Width, Math.Max(MinimumOpen.Width, maxWidth)),
            Math.Clamp(height, MinimumOpen.Height, Math.Max(MinimumOpen.Height, maxHeight)));
    }

    // Custom switches between the S and L layouts by width; height only changes how many notes fit.
    private bool LargeLayout => GetLogicalOpenSize(Settings.Size).Width >= LargeLayoutWidth;

    protected override Size GetLogicalPeekSize(bool horizontal)
    {
        if (horizontal)
        {
            return PeekLine;
        }

        var rows = Math.Clamp(ActiveNotes.Count(), 1, PeekRows);
        return new Size(PeekWidth, PeekHeader + rows * PeekRow + (rows - 1) * PeekRowGap + 10);
    }

    protected override void CreateFonts()
    {
        // The text box draws with these fonts.
        CloseDetail();
        base.CreateFonts();
        // Note text can change size without the panel changing width.
        _wrapCache.Clear();
        _cardFont?.Dispose();
        _noteFont?.Dispose();
        _editorFont?.Dispose();
        _monoFont?.Dispose();
        _symbolFont?.Dispose();
        _hintFont?.Dispose();
        _cardFont = CreateFont("Segoe UI", 9f, FontStyle.Regular);
        _noteFont = CreateFont("Segoe UI", 9f * TextScale, FontStyle.Regular);
        _editorFont = CreateFont("Segoe UI", 9.375f * TextScale, FontStyle.Regular);
        _monoFont = CreateFont("Consolas", 8f, FontStyle.Regular);
        _symbolFont = CreateFont("Segoe UI Symbol", 8.5f, FontStyle.Regular);
        _actionFont?.Dispose();
        _actionFont = CreateFont("Segoe UI Symbol", 11f, FontStyle.Regular);
        _hintFont = CreateFont("Segoe UI", 8f, FontStyle.Regular);
        _tagFont?.Dispose();
        _tagFont = CreateFont("Segoe UI", 8f * TextScale, FontStyle.Regular);
        _noteTitleFont?.Dispose();
        _noteTitleFont = CreateFont("Segoe UI Semibold", 9f * TextScale, FontStyle.Regular);
        for (var level = 1; level <= _editorHeadingFonts.Length; level++)
        {
            _editorHeadingFonts[level - 1]?.Dispose();
            _editorHeadingFonts[level - 1] = CreateFont("Segoe UI Semibold", 9.375f * TextScale * NoteMarkdown.Scale(level), FontStyle.Regular);
        }
    }

    internal void SetTextSize(NoteTextSize size)
    {
        _notes.TextSize = size;
        CreateFonts();
        if (State != RevealState.Hidden)
        {
            SetRevealState(State, true);
        }

        Invalidate();
    }

    // ---- sorting and filtering ----

    private List<Note> VisibleNotes()
    {
        var notes = _data.Notes.Where(note => note.Archived == _archiveView);
        if (_search.Length > 0)
        {
            // "#tag" alone finds notes with exactly that tag, not every note whose text merely contains it.
            var tag = NoteMarkdown.Tags(_search) is [var only] && _search.TrimStart('#').Equals(only, StringComparison.OrdinalIgnoreCase) ? only : null;
            notes = tag is null
                ? notes.Where(note => note.Text.Contains(_search, StringComparison.CurrentCultureIgnoreCase))
                : notes.Where(note => note.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
        }

        if (_archiveView)
        {
            return [.. notes.OrderByDescending(note => note.ArchivedAt ?? note.Edited)];
        }

        if (_colorFilter.Count > 0)
        {
            var colors = _colorFilter;
            notes = notes.Where(note => colors.Contains(note.Color) || _selected.Contains(note));
        }

        var manual = notes.Select((note, index) => (note, index)).ToList();
        IEnumerable<(Note note, int index)> sorted = _notes.Sort switch
        {
            NoteSort.LastEdited => manual.OrderByDescending(item => item.note.Edited),
            NoteSort.Created => manual.OrderByDescending(item => item.note.Created),
            NoteSort.Alphabetical => manual.OrderBy(item => item.note.Headline, StringComparer.CurrentCultureIgnoreCase),
            NoteSort.Color => manual.OrderBy(item => item.note.Color == NoteColor.None ? int.MaxValue : (int)item.note.Color),
            _ => manual
        };
        return [.. sorted.OrderByDescending(item => item.note.Pinned).Select(item => item.note)];
    }

    private static string SortName(NoteSort sort) => sort switch
    {
        NoteSort.LastEdited => "Last edited",
        NoteSort.Created => "Created",
        NoteSort.Alphabetical => "A → Z",
        NoteSort.Color => "Color",
        _ => "Manual"
    };

    internal static Color TagColor(NoteColor color) => color switch
    {
        NoteColor.Cyan => Cyan,
        NoteColor.Ice => Ice,
        NoteColor.Blue => Color.FromArgb(79, 141, 255),
        NoteColor.Violet => Violet,
        NoteColor.Pink => Color.FromArgb(255, 122, 217),
        NoteColor.Red => Critical,
        NoteColor.Amber => Warning,
        NoteColor.Yellow => Color.FromArgb(255, 224, 102),
        NoteColor.White => Color.FromArgb(230, 238, 240),
        _ => Color.Empty
    };

    private string Age(DateTime time)
    {
        var span = Clock() - time;
        return span.TotalMinutes < 1 ? "now"
            : span.TotalHours < 1 ? $"{(int)span.TotalMinutes}m"
            : span.TotalDays < 1 ? $"{(int)span.TotalHours}h"
            : span.TotalDays < 14 ? $"{(int)span.TotalDays}d"
            : span.TotalDays < 60 ? $"{(int)(span.TotalDays / 7)}w"
            : span.TotalDays < 365 ? $"{(int)(span.TotalDays / 30)}mo"
            : $"{(int)(span.TotalDays / 365)}y";
    }

    // ---- layout ----

    private void LayoutBody()
    {
        var top = Px(HeaderHeight);
        var inset = Px(Inset);
        _searchBounds = new Rectangle(inset, top + inset, Width - 2 * inset, Px(SearchHeight));
        var listTop = _searchBounds.Bottom + Px(12);
        if (!_archiveView)
        {
            var chipsTop = _searchBounds.Bottom + Px(8);
            var dot = Px(Dot);
            for (var i = 0; i < _chipBounds.Length; i++)
            {
                var x = inset + Px(2) + i * Px(Dot + DotGap);
                _chipBounds[i] = new Rectangle(x - Px(3), chipsTop + (Px(ChipRowHeight) - dot) / 2 - Px(3), dot + Px(6), dot + Px(6));
            }

            var sortWidth = TextRenderer.MeasureText($"{SortName(_notes.Sort)} ▾", _monoFont).Width + Px(8);
            _sortBounds = new Rectangle(Width - inset - sortWidth, chipsTop, sortWidth, Px(ChipRowHeight));
            listTop = chipsTop + Px(ChipRowHeight) + Px(12);
        }
        else
        {
            Array.Clear(_chipBounds);
            _sortBounds = Rectangle.Empty;
        }

        // Picked notes the list no longer shows, after a filter or a new color, are no longer picked.
        var visible = VisibleNotes();
        _selected.IntersectWith(visible);
        var footerTop = _archiveView && _selected.Count == 0 ? Height : Height - Px(FooterHeight);
        _newBounds = _archiveView || _selected.Count > 0 ? Rectangle.Empty : new Rectangle(inset, footerTop + Px(8), Px(120), Px(24));
        _listBounds = Rectangle.FromLTRB(inset, listTop, Width - inset, footerTop - Px(_archiveView ? Inset : 12));
        _gripBounds = GripBounds();

        _cards.Clear();
        var y = _listBounds.Top - _scroll;
        foreach (var note in visible)
        {
            var height = Px(CardHeight + (Math.Min(PreviewLines, WrappedLines(note).Count) - 1) * SecondLineHeight
                + (note.Tags.Count > 0 ? TagRowHeight : 0));
            _cards.Add((note, new Rectangle(_listBounds.Left, y, _listBounds.Width, height)));
            y += height + Px(CardGap);
        }
    }

    private bool PreviewsDetail => PreviewEditText is not null || PreviewReadText is not null;

    private Note? DetailNote => _detail ?? (PreviewsDetail ? VisibleNotes().Skip(1).FirstOrDefault() : null);

    private bool DetailEditing => _editing is not null || PreviewEditText is not null;

    private int ContentHeight => _cards.Count == 0 ? 0 : _cards[^1].Bounds.Bottom + _scroll - _listBounds.Top;

    private void ClampScroll()
    {
        LayoutBody();
        // While the list glides it may sit past an end for a moment; it settles back by itself.
        if (_listScroll.Active)
        {
            return;
        }

        var max = Math.Max(0, ContentHeight - _listBounds.Height);
        var clamped = Math.Clamp(_scroll, 0, max);
        if (clamped != _scroll)
        {
            _scroll = clamped;
            LayoutBody();
        }
    }

    // The free corner is the one away from the dock edge, on the side the panel grows toward.
    private Rectangle GripBounds()
    {
        var size = Px(Grip);
        return Settings.DockEdge switch
        {
            DockEdge.Right => new Rectangle(0, Height - size, size, size),
            DockEdge.Bottom => new Rectangle(Width - size, 0, size, size),
            _ => new Rectangle(Width - size, Height - size, size, size)
        };
    }

    // The message keeps the pointer to itself, so nothing under it lights up or takes its clicks.
    private bool ToastCovers(Point point) => _toast is not null && _toastBounds.Contains(point);

    private Note? CardAt(Point point)
    {
        if (_detail is not null || !_listBounds.Contains(point) || ToastCovers(point))
        {
            return null;
        }

        foreach (var (note, bounds) in _cards)
        {
            if (bounds.Contains(point))
            {
                return note;
            }
        }

        return null;
    }

    private Rectangle CardBounds(Note note) => _cards.FirstOrDefault(card => ReferenceEquals(card.Note, note)).Bounds;

    // ---- drawing: header, peek ----

    protected override void DrawTitle(Graphics graphics)
    {
        var height = Px(18);
        var top = (Px(HeaderHeight) - height) / 2;
        var notesWidth = TextRenderer.MeasureText("NOTES", HeaderFont).Width + Px(10);
        var archiveWidth = TextRenderer.MeasureText("ARCHIVE", HeaderFont).Width + Px(10);
        _notesTab = new Rectangle(Px(10), top, notesWidth, height);
        _archiveTab = new Rectangle(_notesTab.Right + Px(4), top, archiveWidth, height);
        DrawTab(graphics, "NOTES", _notesTab, !_archiveView);
        DrawTab(graphics, "ARCHIVE", _archiveTab, _archiveView);
    }

    private void DrawTab(Graphics graphics, string text, Rectangle bounds, bool selected)
    {
        if (selected)
        {
            using var path = RoundedRectangle(bounds, 5 * DpiScale);
            using var fill = new SolidBrush(Color.FromArgb(31, Cyan));
            using var border = new Pen(Color.FromArgb(102, Cyan));
            graphics.FillPath(fill, path);
            graphics.DrawPath(border, path);
        }

        DrawCenteredText(graphics, text, HeaderFont, selected ? Cyan : Muted, bounds);
    }

    // ---- drawing: hidden tab ----

    protected override Size GetLogicalHiddenSize(bool horizontal) => horizontal ? new Size(132, TwoLineTabThickness) : new Size(TwoLineTabThickness, 132);

    // Each note is a solid block in its color, one to three rows long by its length, so the tab reads as a page of
    // paragraphs. Rows grow to fill the tab up to 4.5 px; with too many notes they shrink to 3 px, then the last notes
    // are left out. No notes: three faint blocks.
    protected override void DrawHidden(Graphics graphics)
    {
        const float maxRow = 4.5f, minRow = 3f, gap = 4.5f;
        var core = DrawHiddenTab(graphics, 8.6f);
        var notes = VisibleNotesForPeek();
        var empty = notes.Count == 0;
        List<(int Rows, Color Color)> blocks = empty
            ? [(1, Color.FromArgb(70, Cyan)), (2, Color.FromArgb(70, Cyan)), (1, Color.FromArgb(70, Cyan))]
            : [.. notes.Select(note => (note.Text.Trim().Length switch { < 30 => 1, < 90 => 2, _ => 3 },
                note.Color == NoteColor.None ? Cyan : TagColor(note.Color)))];
        var space = (IsHorizontal ? core.Width : core.Height) / DpiScale - 2;
        var shown = blocks.Count;
        float RowFor(int count) => Math.Min(maxRow, (space - (count - 1) * gap) / blocks.Take(count).Sum(block => block.Rows));
        while (shown > 1 && RowFor(shown) < minRow)
        {
            shown--;
        }

        var row = RowFor(shown) * DpiScale;
        var length = blocks.Take(shown).Sum(block => block.Rows) * row + (shown - 1) * gap * DpiScale;
        var along = (IsHorizontal ? core.Left + core.Width / 2f : core.Top + core.Height / 2f) - length / 2f;
        foreach (var (rows, color) in blocks.Take(shown))
        {
            var size = rows * row;
            var block = IsHorizontal
                ? new RectangleF(along, core.Top, size, core.Height)
                : new RectangleF(core.Left, along, core.Width, size);
            using var brush = new SolidBrush(color);
            using var path = RoundedRectangle(block, Math.Min(1.5f * DpiScale, Math.Min(block.Width, block.Height) / 2f));
            graphics.FillPath(brush, path);
            along += size + gap * DpiScale;
        }
    }

    protected override void DrawPeek(Graphics graphics)
    {
        DrawPeekOutline(graphics);
        var notes = VisibleNotesForPeek();
        if (IsHorizontal)
        {
            DrawPeekLine(graphics, notes);
            return;
        }

        var inset = Px(10);
        var tab = new Rectangle(inset, Px(7), TextRenderer.MeasureText("NOTES", HeaderFont).Width + Px(10), Px(18));
        DrawTab(graphics, "NOTES", tab, true);
        var count = notes.Count.ToString();
        var countWidth = TextRenderer.MeasureText(count, _monoFont).Width;
        DrawText(graphics, count, _monoFont, Cyan, new RectangleF(Width - inset - countWidth - Px(2), Px(9), countWidth + Px(4), Px(16)));

        if (notes.Count == 0)
        {
            DrawText(graphics, "No notes yet. Click to add one.", _hintFont, Muted,
                new RectangleF(inset + Px(2), Px(PeekHeader) + Px(3), Width - 2 * inset, Px(PeekRow)));
            return;
        }

        var y = Px(PeekHeader);
        foreach (var note in notes.Take(PeekRows))
        {
            DrawCardBox(graphics, new Rectangle(inset, y, Width - 2 * inset, Px(PeekRow)), note, false);
            DrawCardLine(graphics, note, new Rectangle(inset, y, Width - 2 * inset, Px(PeekRow)), null);
            y += Px(PeekRow + PeekRowGap);
        }
    }

    private List<Note> VisibleNotesForPeek()
    {
        var archive = _archiveView;
        var search = _search;
        var filter = _colorFilter;
        _archiveView = false;
        _search = string.Empty;
        _colorFilter = [];
        try
        {
            return VisibleNotes();
        }
        finally
        {
            _archiveView = archive;
            _search = search;
            _colorFilter = filter;
        }
    }

    // One line: the title, then notes until the line is full (the last one cut short), then how many did not fit.
    private void DrawPeekLine(Graphics graphics, List<Note> notes)
    {
        var inset = Px(10);
        var tab = new Rectangle(inset, (Height - Px(18)) / 2, TextRenderer.MeasureText("NOTES", HeaderFont).Width + Px(10), Px(18));
        DrawTab(graphics, "NOTES", tab, true);
        var textTop = (Height - TextLineHeight(graphics, _noteFont, 0)) / 2f;
        if (notes.Count == 0)
        {
            DrawText(graphics, "No notes yet. Click to add one.", _hintFont, Muted, new RectangleF(tab.Right + Px(10), textTop + Px(1), Width - tab.Right - 2 * inset, Px(18)));
            return;
        }

        var right = Width - inset;
        var x = (float)tab.Right + Px(10);
        var shown = 0;
        var gap = Px(10);
        foreach (var note in notes)
        {
            var remaining = notes.Count - shown - 1;
            var moreWidth = remaining > 0 ? TextRenderer.MeasureText($"+{remaining}", _monoFont).Width + gap : 0;
            var prefix = (note.Color != NoteColor.None ? Px(9) : 0) + (note.Pinned ? Px(13) : 0);
            var titleFont = note.Title is null ? _noteFont : _noteTitleFont;
            var textWidth = TextRenderer.MeasureText(note.Headline, titleFont).Width;
            var available = right - moreWidth - x;
            if (available < prefix + Px(40))
            {
                break;
            }

            if (shown > 0)
            {
                DrawText(graphics, "·", _noteFont, Color.FromArgb(60, 92, 100), new RectangleF(x - gap / 2f - Px(3), textTop, Px(8), Px(NoteLineBox)));
            }

            var itemX = x;
            if (note.Color != NoteColor.None)
            {
                FillPill(graphics, TagColor(note.Color), new RectangleF(itemX, (Height - Px(11)) / 2f, Px(3), Px(11)));
                itemX += Px(9);
            }

            if (note.Pinned)
            {
                DrawText(graphics, "⚑", _symbolFont, Cyan, new RectangleF(itemX, textTop + TextDrop, Px(13), Px(18)));
                itemX += Px(13);
            }

            var width = Math.Min(textWidth + Px(2), right - moreWidth - itemX);
            DrawText(graphics, note.Headline, titleFont, Foreground, new RectangleF(itemX, textTop, width, Px(NoteLineBox)));
            x = itemX + width + gap;
            shown++;
            if (textWidth + Px(2) > width)
            {
                break;
            }
        }

        var more = notes.Count - shown;
        if (more > 0)
        {
            var label = $"+{more}";
            var width = TextRenderer.MeasureText(label, _monoFont).Width;
            DrawText(graphics, label, _monoFont, Cyan, new RectangleF(right - width, textTop + TextDrop + Px(1), width + Px(2), Px(18)));
        }
    }

    // ---- drawing: open body ----

    protected override void DrawBody(Graphics graphics)
    {
        ClampScroll();
        if (DetailNote is { } detail)
        {
            DrawDetail(graphics, detail);
            DrawToast(graphics);
            DrawGrip(graphics);
            return;
        }

        DrawSearch(graphics);
        if (!_archiveView)
        {
            DrawChips(graphics);
        }

        var clip = graphics.Clip;
        graphics.SetClip(Rectangle.FromLTRB(_listBounds.Left - Px(4), _listBounds.Top, _listBounds.Right + Px(4), _listBounds.Bottom), CombineMode.Intersect);
        DrawCards(graphics);
        graphics.Clip = clip;
        DrawEmptyState(graphics);
        DrawScrollHint(graphics);

        if (!_archiveView || _selected.Count > 0)
        {
            DrawFooter(graphics);
        }

        DrawToast(graphics);
        DrawGrip(graphics);
    }

    private void DrawSearch(Graphics graphics)
    {
        using var path = RoundedRectangle(_searchBounds, 6 * DpiScale);
        using var border = new Pen(Color.FromArgb(_search.Length > 0 ? 140 : 56, 75, 226, 246));
        graphics.DrawPath(border, path);
        var textTop = _searchBounds.Top + (_searchBounds.Height - TextLineHeight(graphics, _cardFont, 0)) / 2f;
        DrawText(graphics, "⌕", _symbolFont, Muted, new RectangleF(_searchBounds.Left + Px(9), textTop, Px(14), Px(18)));
        var label = _search.Length > 0 ? _search : _archiveView ? "Search archive" : "Search notes";
        DrawText(graphics, label, _cardFont, _search.Length > 0 ? Foreground : Muted,
            new RectangleF(_searchBounds.Left + Px(26), textTop, _searchBounds.Width - Px(80), Px(18)));
        var hint = _search.Length > 0 ? "✕" : "Ctrl+F";
        var hintWidth = TextRenderer.MeasureText(hint, _monoFont).Width;
        DrawText(graphics, hint, _search.Length > 0 ? _symbolFont : _monoFont, Muted,
            new RectangleF(_searchBounds.Right - Px(9) - hintWidth, textTop + Px(1), hintWidth + Px(2), Px(18)));
    }

    private Rectangle SearchClearBounds => Rectangle.FromLTRB(_searchBounds.Right - Px(26), _searchBounds.Top, _searchBounds.Right, _searchBounds.Bottom);

    // The filter sits out while the colors below it recolor notes, so the two cannot be mixed up.
    private bool FilterLocked => _selected.Count > 0;

    private void DrawChips(Graphics graphics)
    {
        var dot = Px(Dot);
        var locked = FilterLocked;
        for (var i = 0; i < _chipBounds.Length; i++)
        {
            var color = (NoteColor)i;
            var bounds = new RectangleF(_chipBounds[i].Left + Px(3), _chipBounds[i].Top + Px(3), dot, dot);
            var selected = _colorFilter.Contains(color);
            if (color == NoteColor.None)
            {
                using var dashed = new Pen(locked && !selected ? Color.FromArgb(56, Muted) : Muted, Math.Max(1f, DpiScale)) { DashStyle = DashStyle.Dot };
                graphics.DrawEllipse(dashed, bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1, bounds.Height - 1);
            }
            else
            {
                using var fill = new SolidBrush(Color.FromArgb(selected ? 217 : locked ? 56 : _colorFilter.Count == 0 ? 217 : 110, TagColor(color)));
                graphics.FillEllipse(fill, bounds);
            }

            if (selected)
            {
                using var ring = new Pen(Foreground, 1.5f * DpiScale);
                var ringBounds = RectangleF.Inflate(bounds, 2.5f * DpiScale, 2.5f * DpiScale);
                graphics.DrawEllipse(ring, ringBounds);
            }
        }

        using var path = RoundedRectangle(_sortBounds, 5 * DpiScale);
        using var border = new Pen(Color.FromArgb(46, 75, 226, 246));
        graphics.DrawPath(border, path);
        DrawCenteredText(graphics, $"{SortName(_notes.Sort)} ▾", _monoFont, Muted, _sortBounds);
    }

    private void DrawCards(Graphics graphics)
    {
        foreach (var (note, bounds) in _cards)
        {
            if (bounds.Bottom < _listBounds.Top || bounds.Top > _listBounds.Bottom || ReferenceEquals(note, _dragNote))
            {
                continue;
            }

            var bump = DragShift(note);
            var card = bounds with { Y = bounds.Y + bump };
            var hovered = (_hoverActions?.Note == note || ReferenceEquals(_pickHover, note)) && _dragNote is null;
            DrawCardBox(graphics, card, note, hovered, 1f);
            DrawCardLine(graphics, note, card, hovered ? _hoverActions : null, 1f);
        }

        if (_dragNote is not null)
        {
            var bounds = CardBounds(_dragNote);
            var card = bounds with { Y = Math.Clamp(_dragPointerY - _dragGrab, _listBounds.Top - Px(4), _listBounds.Bottom - bounds.Height + Px(4)) };
            using var glow = new Pen(Color.FromArgb(70, Cyan), 4 * DpiScale);
            using var path = RoundedRectangle(card, 6 * DpiScale);
            graphics.DrawPath(glow, path);
            DrawCardBox(graphics, card, _dragNote, true);
            DrawCardLine(graphics, _dragNote, card, null);
        }
    }

    private void DrawCardBox(Graphics graphics, Rectangle card, Note note, bool hovered, float fade = 1f)
    {
        var selected = _selected.Contains(note);
        using var path = RoundedRectangle(card, 6 * DpiScale);
        using var fill = new SolidBrush(selected ? Color.FromArgb(28, Cyan) : hovered ? Color.FromArgb(18, Cyan) : Color.FromArgb((int)(71 * fade), 30, 60, 70));
        using var border = new Pen(selected ? Color.FromArgb(190, Cyan) : hovered ? Color.FromArgb(102, Cyan) : Color.FromArgb((int)(31 * fade), 75, 226, 246));
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
        // A picked card shows its check instead of its color stripe.
        if (note.Color != NoteColor.None && !selected)
        {
            var stripe = new RectangleF(card.Left, card.Top + Px(6), Px(3), Math.Max(Px(3), card.Height - Px(12)));
            FillPill(graphics, Faded(TagColor(note.Color), fade), stripe);
        }
    }

    private static Color Faded(Color color, float fade) => fade >= 1 ? color : Color.FromArgb((int)(color.A * fade), color);

    private void DrawCardLine(Graphics graphics, Note note, Rectangle card,
        (Note Note, Rectangle Copy, Rectangle Pin, Rectangle More, Rectangle Restore, Rectangle Grip)? actions, float fade = 1f)
    {
        // Peek rows stay one line; a list card laid out taller shows its wrapped lines, from the scrolled-to one.
        var lines = card.Height >= Px(CardHeight + SecondLineHeight) ? WrappedLines(note) : null;
        var lineHeight = TextLineHeight(graphics, _noteFont, 0);
        var textTop = lines is null ? card.Top + (card.Height - lineHeight) / 2f : card.Top + (Px(CardHeight) - lineHeight) / 2f;
        var x = card.Left + Px(13);
        if (actions is { } grip && !_archiveView && grip.Grip != Rectangle.Empty)
        {
            // In the card's left padding, centered on the whole card, so the text never moves when it shows.
            var handleTop = card.Top + (card.Height - TextLineHeight(graphics, _symbolFont, 0)) / 2f;
            DrawText(graphics, "⋮⋮", _symbolFont, Color.FromArgb(60, 92, 100), new RectangleF(card.Left + Px(3), handleTop, Px(11), Px(18)));
        }

        // A picked card's check sits on its left edge, centered, so the text never moves.
        if (_selected.Contains(note))
        {
            var check = new RectangleF(card.Left - Px(4), card.Top + (card.Height - Px(12)) / 2f, Px(12), Px(12));
            DrawCheck(graphics, check);
        }

        if (note.Pinned && !_archiveView)
        {
            DrawText(graphics, "⚑", _symbolFont, Faded(Cyan, fade), new RectangleF(x, textTop + TextDrop, Px(13), Px(18)));
            x += Px(14);
        }

        var right = card.Right - Px(10);
        if (actions is { } hover)
        {
            if (_archiveView)
            {
                using var path = RoundedRectangle(hover.Restore, 5 * DpiScale);
                using var fill = new SolidBrush(Color.FromArgb(20, Warning));
                using var border = new Pen(Color.FromArgb(140, Warning));
                graphics.FillPath(fill, path);
                graphics.DrawPath(border, path);
                DrawCenteredText(graphics, "↺ Restore", _hintFont, Warning, hover.Restore);
                right = hover.Restore.Left - Px(8);
            }
            else
            {
                DrawAction(graphics, "⧉", Foreground, hover.Copy);
                DrawAction(graphics, "⚑", note.Pinned ? Cyan : Foreground, hover.Pin);
                DrawAction(graphics, "⋯", Foreground, hover.More);
                right = hover.Copy.Left - Px(6);
            }
        }
        else if (LargeLayout || _archiveView)
        {
            var age = Age(_archiveView ? note.ArchivedAt ?? note.Edited : note.Edited);
            var ageWidth = TextRenderer.MeasureText(age, _monoFont).Width;
            DrawText(graphics, age, _monoFont, Faded(Muted, fade), new RectangleF(right - ageWidth, textTop + TextDrop + Px(1), ageWidth + Px(2), Px(18)));
            right -= ageWidth + Px(8);
        }

        if (lines is null)
        {
            var headline = note.Headline;
            var text = headline.Length > 0 ? headline : "(empty)";
            DrawText(graphics, text, note.Title is null ? _noteFont : _noteTitleFont, Faded(headline.Length > 0 ? Foreground : Muted, fade),
                new RectangleF(x, textTop, Math.Max(0, right - x), Px(NoteLineBox)));
            return;
        }

        // A note with a title keeps it on the top line; the lines under it scroll.
        var sticky = lines[0].Sticky ? 1 : 0;
        var offset = PreviewOffset(note, lines.Count);
        var shown = Math.Min(PreviewLines, lines.Count);
        for (var i = 0; i < shown; i++)
        {
            var line = i < sticky ? i : offset + i;
            var lineRight = i == 0 ? right : card.Right - Px(10);
            var bright = lines[line].Bold || (line == 0 && sticky == 0);
            DrawText(graphics, lines[line].Text, lines[line].Bold ? _noteTitleFont : _noteFont, Faded(bright ? Foreground : Muted, fade),
                new RectangleF(x, textTop + i * Px(SecondLineHeight), Math.Max(0, lineRight - x), Px(NoteLineBox)));
        }

        var chipRow = note.Tags.Count > 0 ? Px(TagRowHeight) : 0;
        if (chipRow > 0)
        {
            DrawTagChips(graphics, note, x - (note.Pinned && !_archiveView ? Px(14) : 0), card.Right - Px(10), card.Bottom - Px(6) - Px(TagChipHeight), fade);
        }

        // More lines than fit: a thin bar on the card's right edge shows where the preview is; the wheel scrolls it.
        if (lines.Count > PreviewLines)
        {
            var trackTop = card.Top + Px(6) + sticky * Px(SecondLineHeight);
            var track = new RectangleF(card.Right - Px(5), trackTop, Px(2), card.Bottom - Px(6) - chipRow - trackTop);
            var thumbHeight = Math.Max(Px(8), track.Height * (PreviewLines - sticky) / (lines.Count - sticky));
            var thumbTop = track.Top + (track.Height - thumbHeight) * offset / (lines.Count - PreviewLines);
            FillPill(graphics, Faded(Color.FromArgb(170, Cyan), fade), new RectangleF(track.X, thumbTop, track.Width, thumbHeight));
        }
    }

    private static Color TagTint(Note note) => note.Color == NoteColor.None ? Ice : TagColor(note.Color);

    // Glass chips tinted by the note's color (ice when it has none). Only whole chips are drawn; what doesn't fit is
    // counted at the end, so a chip is never cut.
    private void DrawTagChips(Graphics graphics, Note note, int left, int right, int top, float fade)
    {
        var tint = TagTint(note);
        var tags = note.Tags;
        var height = Px(TagChipHeight);
        var x = left;
        for (var i = 0; i < tags.Count; i++)
        {
            var label = tags[i];
            var width = (int)Math.Ceiling(DrawnWidth(graphics, label, _tagFont)) + Px(14);
            var rest = tags.Count - i - 1;
            var moreWidth = rest > 0 ? (int)Math.Ceiling(DrawnWidth(graphics, $"+{rest}", _tagFont)) + Px(6) : 0;
            if (x + width + moreWidth > right && i > 0 || x + width > right)
            {
                var more = $"+{tags.Count - i}";
                DrawText(graphics, more, _tagFont, Faded(Muted, fade), new RectangleF(x, top, right - x + Px(2), height));
                return;
            }

            var chip = new RectangleF(x + 0.5f, top + 0.5f, width - 1, height - 1);
            using var path = RoundedRectangle(chip, height / 2f);
            using var fill = new System.Drawing.Drawing2D.LinearGradientBrush(chip,
                Faded(Color.FromArgb(30, 255, 255, 255), fade), Faded(Color.FromArgb(40, tint), fade), 90f);
            using var border = new Pen(Faded(Color.FromArgb(150, tint), fade));
            using var shine = new Pen(Faded(Color.FromArgb(46, 255, 255, 255), fade));
            graphics.FillPath(fill, path);
            graphics.DrawLine(shine, chip.Left + height / 2f, chip.Top + 1, chip.Right - height / 2f, chip.Top + 1);
            graphics.DrawPath(border, path);
            DrawCenteredText(graphics, label, _tagFont, Faded(Foreground, fade), Rectangle.Round(chip));
            x += width + Px(5);
        }
    }

    // ---- previews ----

    private const int PreviewLines = 3;
    private readonly record struct PreviewLine(string Text, bool Bold, bool Sticky = false);
    private readonly Dictionary<(string Text, int Width), List<PreviewLine>> _wrapCache = [];
    private readonly Dictionary<Guid, int> _previewOffsets = [];

    // The width a card's text wraps to: the card less its padding, the check, the pin and, where shown, the age.
    private int PreviewWidth(Note note) =>
        _listBounds.Width - Px(23) - (note.Pinned && !_archiveView ? Px(14) : 0)
        - (LargeLayout || _archiveView ? Px(38) : 0);

    // The note's text as card lines: its title first when it has one, then each paragraph wrapped at word boundaries,
    // a word too long for a line split. Headings are bold; the title stays one line.
    private List<PreviewLine> WrappedLines(Note note)
    {
        var width = Math.Max(Px(40), PreviewWidth(note));
        // Only blank lines go: without its space, an escaped mark such as "\# " would show its backslash.
        var text = note.Text.Trim('\r', '\n');
        if (_wrapCache.TryGetValue((text, width), out var cached))
        {
            return cached;
        }

        if (_wrapCache.Count > 400)
        {
            _wrapCache.Clear();
        }

        using var bitmap = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var lines = new List<PreviewLine>();
        var paragraphs = NoteMarkdown.Parse(text);
        var title = paragraphs.FindIndex(paragraph => paragraph.Level > 0 && paragraph.Text.Trim().Length > 0);
        if (title >= 0)
        {
            lines.Add(new(paragraphs[title].Text.Trim(), true, true));
        }

        for (var i = 0; i < paragraphs.Count; i++)
        {
            if (i == title)
            {
                continue;
            }

            if (NoteMarkdown.IsTagLine(paragraphs[i].Text))
            {
                continue;
            }

            var bold = paragraphs[i].Level > 0;
            var font = bold ? _noteTitleFont : _noteFont;
            var rest = paragraphs[i].Text.Trim();
            while (rest.Length > 0 && lines.Count < 400)
            {
                var fit = FitLength(graphics, rest, width, font);
                var cut = fit;
                if (fit < rest.Length && rest.LastIndexOf(' ', fit) is var space and > 0)
                {
                    cut = space;
                }

                lines.Add(new(rest[..cut].TrimEnd(), bold));
                rest = rest[cut..].TrimStart();
            }
        }

        if (lines.Count == 0)
        {
            lines.Add(new("(empty)", false));
        }

        _wrapCache[(text, width)] = lines;
        return lines;
    }

    // Measured the way DrawText draws. TextRenderer measures some text narrower, and its last letters would be cut.
    private static float DrawnWidth(Graphics graphics, string text, Font font)
    {
        using var format = new StringFormat { FormatFlags = StringFormatFlags.NoWrap };
        return graphics.MeasureString(text, font, PointF.Empty, format).Width - font.Size / 3f;
    }

    private static int FitLength(Graphics graphics, string text, int width, Font font)
    {
        // Letters average well over a fifth of the font size, so longer text never fits and is not measured.
        var most = Math.Min(text.Length, (int)(width / (font.Size / 5f)) + 1);
        float Measure(int length) => DrawnWidth(graphics, text[..length], font);
        if (most == text.Length && Measure(text.Length) <= width)
        {
            return text.Length;
        }

        int low = 1, high = Math.Min(most, text.Length - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (Measure(middle) <= width)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return Math.Max(1, low);
    }

    // Every wrapped line and chip label is drawn whole at each text size and scaling, and no word is lost.
    internal bool SelfTestTextSizes()
    {
        using var bitmap = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        bool Whole(string text, Font font, float width)
        {
            using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            graphics.MeasureString(text, font, new SizeF(width + font.Size / 3f, font.Size * 2), format, out var fitted, out _);
            return fitted == text.Length;
        }

        static string Words(IEnumerable<string> lines) => string.Concat(lines.SelectMany(line => line.Where(letter => !char.IsWhiteSpace(letter))));
        var scaling = RenderDpi;
        try
        {
            foreach (var dpi in new[] { 96, 120, 144 })
            {
                RenderDpi = dpi;
                foreach (var textSize in Enum.GetValues<NoteTextSize>())
                {
                    SetTextSize(textSize);
                    foreach (var size in new[] { WidgetSize.Small, WidgetSize.Large })
                    {
                        Settings.Size = size;
                        var logical = GetLogicalOpenSize(size);
                        Size = new Size(Px(logical.Width), Px(logical.Height));
                        LayoutBody();
                        foreach (var note in VisibleNotes())
                        {
                            var width = Math.Max(Px(40), PreviewWidth(note));
                            var lines = WrappedLines(note);
                            var body = NoteMarkdown.Parse(note.Text.Trim('\r', '\n')).Where(line => !NoteMarkdown.IsTagLine(line.Text)).Select(line => line.Text);
                            if (lines.Any(line => !line.Sticky && !Whole(line.Text, line.Bold ? _noteTitleFont : _noteFont, width))
                                || (note.Title is null && Words(lines.Select(line => line.Text)) != Words(body))
                                || note.Tags.Any(tag => !Whole(tag, _tagFont, (int)Math.Ceiling(DrawnWidth(graphics, tag, _tagFont)))))
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            return true;
        }
        finally
        {
            RenderDpi = scaling;
        }
    }

    private int PreviewOffset(Note note, int lineCount) =>
        Math.Clamp(_previewOffsets.GetValueOrDefault(note.Id), 0, Math.Max(0, lineCount - PreviewLines));

    // Scrolls the preview of a long note under the pointer (Ctrl+wheel); false when there is nothing to scroll.
    private bool ScrollPreview(Point point, int lines)
    {
        if (CardAt(point) is not { } note || CardBounds(note).Height < Px(CardHeight + SecondLineHeight))
        {
            return false;
        }

        var count = WrappedLines(note).Count;
        var offset = PreviewOffset(note, count);
        var next = Math.Clamp(offset + lines, 0, Math.Max(0, count - PreviewLines));
        if (next == offset)
        {
            return false;
        }

        _previewOffsets[note.Id] = next;
        Invalidate();
        return true;
    }

    // A small target with a faint fill, so the icon reads as a button and is easy to hit.
    private void DrawAction(Graphics graphics, string glyph, Color color, Rectangle bounds, Color? tint = null)
    {
        var hot = _pointer is { } point && bounds.Contains(point);
        using var path = RoundedRectangle(bounds, 5 * DpiScale);
        using var fill = new SolidBrush(Color.FromArgb(hot ? 46 : 20, tint ?? Cyan));
        graphics.FillPath(fill, path);
        DrawCenteredText(graphics, glyph, _actionFont, hot ? tint ?? Cyan : Color.FromArgb(210, color), bounds);
    }

    // ---- one note filling the panel ----

    private Rectangle DetailCard()
    {
        var top = Px(HeaderHeight) + Px(DetailRow) + Px(8);
        var bottom = Height - Px(FooterHeight) - Px(8) - (_toast is null ? 0 : Px(ToastHeight) + Px(8));
        return Rectangle.FromLTRB(Px(Inset), top, Width - Px(Inset), Math.Max(top + Px(40), bottom));
    }

    // The same place for reading and typing, so the text does not move when one becomes the other.
    private Rectangle DetailText()
    {
        var card = DetailCard();
        return RectangleToScreen(new Rectangle(card.Left + Px(5), card.Top + Px(5), card.Width - Px(10),
            card.Height - Px(10) - (_editing is null ? 0 : Px(EditorMeta) - Px(5))));
    }

    private void PlaceDetail()
    {
        if (_editor is { } editor && _detail is not null && State == RevealState.Open)
        {
            editor.Place(DetailText());
        }
    }

    private void DrawDetail(Graphics graphics, Note note)
    {
        DrawDetailRow(graphics, note);
        var card = DetailCard();
        using (var path = RoundedRectangle(card, 7 * DpiScale))
        using (var fill = new SolidBrush(Field))
        {
            graphics.FillPath(fill, path);
            if (DetailEditing)
            {
                using var border = new Pen(Cyan, Math.Max(1f, DpiScale));
                graphics.DrawPath(border, path);
            }
        }

        if (note.Color != NoteColor.None)
        {
            FillPill(graphics, TagColor(note.Color), new RectangleF(card.Left, card.Top + Px(8), Px(3), card.Height - Px(16)));
        }

        if ((PreviewEditText ?? PreviewReadText) is { } preview)
        {
            using var brush = new SolidBrush(Foreground);
            var textBounds = new RectangleF(card.Left + Px(16), card.Top + Px(12), card.Width - Px(30), card.Height - Px(EditorMeta) - Px(12));
            var y = textBounds.Top;
            foreach (var (level, line) in NoteMarkdown.Parse(preview))
            {
                var font = level > 0 ? _editorHeadingFonts[level - 1]! : _editorFont;
                graphics.DrawString(line, font, brush, new RectangleF(textBounds.Left, y, textBounds.Width, Math.Max(0, textBounds.Bottom - y)));
                y += graphics.MeasureString(line.Length > 0 ? line : " ", font, (int)textBounds.Width).Height;
            }
        }

        var top = Height - Px(FooterHeight);
        using var rule = new Pen(Line);
        graphics.DrawLine(rule, Px(Inset), top, Width - Px(Inset), top);
        _editorDots.Clear();
        if (DetailEditing)
        {
            DrawEditorMeta(graphics, note, card);
            DrawKeyHints(graphics, top + (Px(FooterHeight) - TextLineHeight(graphics, _cardFont, 0)) / 2f);
            return;
        }

        var centerY = top + Px(FooterHeight) / 2f;
        var age = Age(note.Archived ? note.ArchivedAt ?? note.Edited : note.Edited);
        DrawMono(graphics, $"{(note.Archived ? "archived" : "edited")} {(age == "now" ? "just now" : age + " ago")}", Muted, Px(Inset), centerY);
        var length = NoteMarkdown.Length(PreviewReadText ?? note.Text).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        DrawMono(graphics, length, Muted, Width - Px(Inset) - MonoWidth(length), centerY);
    }

    // Under the header, whose tabs and buttons belong to the pulse: Back, then what can be done to this note.
    private void DrawDetailRow(Graphics graphics, Note note)
    {
        _detailHits.Clear();
        var size = Px(26);
        var top = Px(HeaderHeight) + (Px(DetailRow) - size) / 2;
        var back = new Rectangle(Px(Inset) - Px(4), top, TextRenderer.MeasureText("‹ Back", _cardFont).Width + Px(8), size);
        DrawText(graphics, "‹ Back", _cardFont, Hot(back) ? Ice : Cyan,
            new RectangleF(Px(Inset), top + (size - TextLineHeight(graphics, _cardFont, 0)) / 2f, back.Width, Px(18)));
        _detailHits.Add((back, "back"));

        var right = Width - Px(Inset);
        Rectangle Take(int width)
        {
            var bounds = new Rectangle(right - width, top, width, size);
            right = bounds.Left - Px(8);
            return bounds;
        }

        var more = Take(size);
        DrawAction(graphics, "⋯", Foreground, more);
        _detailHits.Add((more, "detailmore"));
        var (label, name, color) = note.Archived ? ("↺ Restore", "detailrestore", Warning)
            : DetailEditing ? ("Done", "detaildone", Cyan) : ("Edit", "detailedit", Cyan);
        var main = Take(TextRenderer.MeasureText(label, _hintFont).Width + Px(16));
        using (var path = RoundedRectangle(main, 5 * DpiScale))
        using (var fill = new SolidBrush(Color.FromArgb(Hot(main) ? 46 : 20, color)))
        using (var border = new Pen(Color.FromArgb(102, color)))
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(border, path);
        }

        DrawCenteredText(graphics, label, _hintFont, color, main);
        _detailHits.Add((main, name));
        if (!note.Archived)
        {
            var pin = Take(size);
            DrawAction(graphics, "⚑", note.Pinned ? Cyan : Foreground, pin);
            _detailHits.Add((pin, "detailpin"));
        }

        var copy = Take(size);
        DrawAction(graphics, "⧉", Foreground, copy);
        _detailHits.Add((copy, "detailcopy"));
        using var rule = new Pen(Color.FromArgb(24, 75, 226, 246));
        graphics.DrawLine(rule, Px(Inset), Px(HeaderHeight) + Px(DetailRow), Width - Px(Inset), Px(HeaderHeight) + Px(DetailRow));
    }

    private bool Hot(Rectangle bounds) => _pointer is { } point && bounds.Contains(point);

    private void DrawEditorMeta(Graphics graphics, Note note, Rectangle card)
    {
        var metaTop = card.Bottom - Px(EditorMeta) + Px(2);
        DrawEditorDots(graphics, note, card.Left + Px(16), metaTop + Px(8));

        // A new note says nothing about saving until something is typed, since nothing is written yet.
        var untouched = ReferenceEquals(note, _editing) && _untouched;
        var status = untouched ? "new note" : _saved ? "saved" : "saving";
        var ink = untouched || !_saved ? Muted : Cyan;
        var centerY = metaTop + Px(8);
        var statusWidth = MonoWidth(status);
        DrawMono(graphics, status, ink, card.Right - Px(14) - statusWidth, centerY);
        if (!untouched)
        {
            // Drawn, not typed: the circles come from another font, which would lift the whole line.
            var size = 5 * DpiScale;
            var circle = new RectangleF(card.Right - Px(14) - statusWidth - Px(4) - size, centerY - size / 2, size, size);
            using var brush = new SolidBrush(ink);
            using var ring = new Pen(ink, Math.Max(1f, DpiScale));
            if (_saved)
            {
                graphics.FillEllipse(brush, circle);
            }
            else
            {
                graphics.DrawEllipse(ring, RectangleF.Inflate(circle, -0.5f * DpiScale, -0.5f * DpiScale));
            }
        }

        // The count keeps its place whichever status shows.
        var slot = Math.Max(MonoWidth("saving") + Px(9), MonoWidth("new note"));
        var length = PreviewEditText is { } shown ? NoteMarkdown.Length(shown) : _editorLength;
        var left = _editorLimit - length;
        var count = CountText(length, left, compact: !LargeLayout);
        DrawMono(graphics, count, left <= 0 ? Critical : left <= LimitWarning ? Warning : Muted,
            card.Right - Px(14) - slot - Px(6) - MonoWidth(count), centerY);
    }

    // Past the limit it is how many characters are over. Size S has no room for four digits, so it shows thousands,
    // rounded down so 4K only shows at the limit.
    internal static string CountText(int length, int left, bool compact)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (left < 0)
        {
            return "−" + (compact && left <= -1000 ? (-left / 100 / 10f).ToString("0.#", culture) + "K" : (-left).ToString("N0", culture));
        }

        return !compact || length < 1000 ? length.ToString("N0", culture)
            : left == 0 && length % 1000 == 0 ? $"{length / 1000}K"
            : (length / 100 / 10f).ToString("0.0", culture) + "K";
    }

    private int MonoWidth(string text) =>
        TextRenderer.MeasureText(text, _monoFont, Size.Empty, TextFormatFlags.NoPadding).Width;

    // Centers the capitals and digits on centerY, not the line, whose empty space above and below is uneven.
    private void DrawMono(Graphics graphics, string text, Color color, float left, float centerY)
    {
        const float capHeight = 0.638f;
        var family = _monoFont.FontFamily;
        var ascent = _monoFont.Size * family.GetCellAscent(_monoFont.Style) / family.GetEmHeight(_monoFont.Style);
        var top = centerY - ascent + _monoFont.Size * capHeight / 2;
        DrawText(graphics, text, _monoFont, color, new RectangleF(left, MathF.Round(top), MonoWidth(text) + Px(4), Px(18)));
    }

    // The note's color while it is being written: click a dot or press Alt+0…9; clicking the current color clears it.
    private void DrawEditorDots(Graphics graphics, Note note, int left, int centerY)
    {
        _editorDots.Clear();
        var dot = Px(Dot);
        var step = Px(Dot + DotGap);
        for (var i = 0; i < ColorCount; i++)
        {
            var color = (NoteColor)i;
            var bounds = new RectangleF(left + i * step, centerY - dot / 2f, dot, dot);
            if (color == NoteColor.None)
            {
                using var dashed = new Pen(Muted, Math.Max(1f, DpiScale)) { DashStyle = DashStyle.Dot };
                graphics.DrawEllipse(dashed, bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1, bounds.Height - 1);
            }
            else
            {
                using var fill = new SolidBrush(Color.FromArgb(note.Color == NoteColor.None || note.Color == color ? 230 : 120, TagColor(color)));
                graphics.FillEllipse(fill, bounds);
            }

            if (note.Color == color || _hotAction == $"dot{i}")
            {
                using var ring = new Pen(note.Color == color ? Foreground : Muted, 1.5f * DpiScale);
                graphics.DrawEllipse(ring, RectangleF.Inflate(bounds, 2.5f * DpiScale, 2.5f * DpiScale));
            }

            _editorDots.Add((Rectangle.Round(RectangleF.Inflate(bounds, 3 * DpiScale, 4 * DpiScale)), color));
        }
    }

    private void SetEditingColor(NoteColor color)
    {
        if (_editing is { } note)
        {
            SetColor(note, note.Color == color && color != NoteColor.None ? NoteColor.None : color);
        }
    }

    private int DragShift(Note note)
    {
        if (_dragNote is null)
        {
            return 0;
        }

        var from = _cards.FindIndex(card => ReferenceEquals(card.Note, _dragNote));
        var to = DropIndex();
        var index = _cards.FindIndex(card => ReferenceEquals(card.Note, note));
        var step = _cards[from].Bounds.Height + Px(CardGap);
        return from < to && index > from && index <= to ? -step
            : from > to && index >= to && index < from ? step
            : 0;
    }

    private void DrawEmptyState(Graphics graphics)
    {
        if (_cards.Count > 0)
        {
            return;
        }

        var text = _search.Length > 0 || _colorFilter.Count > 0 ? "No notes match."
            : _archiveView ? "Archived notes show up here."
            : $"No notes yet.\nClick ＋ New note{(HotkeyText is { } hotkey ? $" or press {hotkey}" : "")}.";
        using var brush = new SolidBrush(Muted);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
        graphics.DrawString(text, _hintFont, brush, new RectangleF(_listBounds.Left, _listBounds.Top + Px(18), _listBounds.Width, Px(60)), format);
    }

    // A faint fade at the list's bottom edge says more notes are below. Not while a note is open: a long one reaches the
    // list's bottom, and the fade would cover its color dots.
    private void DrawScrollHint(Graphics graphics)
    {
        if (ContentHeight - _scroll <= _listBounds.Height + 1)
        {
            return;
        }

        var height = Px(14);
        var band = new Rectangle(_listBounds.Left - Px(4), _listBounds.Bottom - height, _listBounds.Width + Px(8), height);
        using var brush = new LinearGradientBrush(band, Color.FromArgb(0, 5, 11, 15), Color.FromArgb(230, 5, 11, 15), LinearGradientMode.Vertical);
        graphics.FillRectangle(brush, band);
    }

    private void DrawFooter(Graphics graphics)
    {
        var top = Height - Px(FooterHeight);
        using var line = new Pen(Line);
        graphics.DrawLine(line, Px(Inset), top, Width - Px(Inset), top);
        var textTop = top + (Px(FooterHeight) - TextLineHeight(graphics, _cardFont, 0)) / 2f;
        if (_selected.Count > 0)
        {
            DrawBulkBar(graphics, top);
            return;
        }

        var label = "＋ New note";
        var labelWidth = TextRenderer.MeasureText(label, _cardFont).Width;
        DrawText(graphics, label, _cardFont, Cyan, new RectangleF(Px(Inset), textTop, labelWidth + Px(2), Px(18)));
        DrawText(graphics, "(N)", _cardFont, Muted, new RectangleF(Px(Inset) + labelWidth + Px(2), textTop, Px(30), Px(18)));
        _newBounds = new Rectangle(Px(Inset) - Px(4), top + Px(6), labelWidth + Px(40), Px(FooterHeight) - Px(12));

        if (LargeLayout)
        {
            var count = ActiveNotes.Count();
            var text = count == 1 ? "1 note" : $"{count} notes";
            var width = TextRenderer.MeasureText(text, _monoFont).Width;
            DrawText(graphics, text, _monoFont, Muted, new RectangleF(Width - Px(Inset) - width, textTop + BaselineShift(graphics, _monoFont), width + Px(2), Px(18)));
        }
    }

    // The footer while notes are picked: their count (click to stop picking), a color for all of them, then pin, archive
    // and delete; in the archive, restore and delete. The same bar in every size.
    private void DrawBulkBar(Graphics graphics, int top)
    {
        _bulkHits.Clear();
        var centerY = top + Px(FooterHeight) / 2f;
        var count = _selected.Count.ToString();
        var countWidth = TextRenderer.MeasureText(count, HeaderFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        var pill = new RectangleF(Px(Inset), centerY - Px(9), countWidth + Px(25), Px(18));
        var ink = Color.FromArgb(5, 33, 28);
        using (var path = RoundedRectangle(pill, pill.Height / 2))
        using (var fill = new SolidBrush(_hotAction == "bulkclear" ? Ice : Cyan))
        {
            graphics.FillPath(fill, path);
        }

        DrawText(graphics, count, HeaderFont, ink, new RectangleF(pill.Left + Px(8), centerY - TextLineHeight(graphics, HeaderFont, 0) / 2f, countWidth + Px(4), Px(16)));
        // The cross is drawn, not typed: a glyph this small comes out thin and blurred on the cyan.
        var cross = new RectangleF(pill.Right - Px(13), centerY - Px(3), Px(6), Px(6));
        using (var pen = new Pen(ink, 1.6f * DpiScale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            graphics.DrawLine(pen, cross.Left, cross.Top, cross.Right, cross.Bottom);
            graphics.DrawLine(pen, cross.Left, cross.Bottom, cross.Right, cross.Top);
        }

        _bulkHits.Add((Rectangle.Round(pill), "bulkclear"));

        if (!_archiveView)
        {
            var left = pill.Right + Px(10);
            // The filter row's dot size, packed closer so size S keeps room for the buttons.
            var dot = Px(Dot);
            var step = Px(Dot + 6);
            for (var i = 0; i < ColorCount; i++)
            {
                var color = (NoteColor)i;
                var bounds = new RectangleF(left + i * step, centerY - dot / 2f, dot, dot);
                if (color == NoteColor.None)
                {
                    using var dashed = new Pen(Muted, Math.Max(1f, DpiScale)) { DashStyle = DashStyle.Dot };
                    graphics.DrawEllipse(dashed, bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1, bounds.Height - 1);
                }
                else
                {
                    using var fill = new SolidBrush(Color.FromArgb(230, TagColor(color)));
                    graphics.FillEllipse(fill, bounds);
                }

                if (_hotAction == $"bulkdot{i}")
                {
                    using var ring = new Pen(Foreground, 1.5f * DpiScale);
                    graphics.DrawEllipse(ring, RectangleF.Inflate(bounds, 2.5f * DpiScale, 2.5f * DpiScale));
                }

                _bulkHits.Add((Rectangle.Round(RectangleF.Inflate(bounds, 3 * DpiScale, 4 * DpiScale)), $"bulkdot{i}"));
            }
        }

        var size = Px(26);
        var right = Width - Px(Inset);
        string[] actions = _archiveView ? ["bulkdelete", "bulkrestore"] : ["bulkdelete", "bulkarchive", "bulkpin"];
        foreach (var name in actions)
        {
            var bounds = new Rectangle(right - size, (int)Math.Round(centerY - size / 2f), size, size);
            switch (name)
            {
                case "bulkdelete":
                    DrawAction(graphics, "🗑", Critical, bounds, Critical);
                    break;
                case "bulkarchive":
                    DrawAction(graphics, "⤓", Warning, bounds, Warning);
                    break;
                case "bulkrestore":
                    DrawAction(graphics, "↺", Warning, bounds, Warning);
                    break;
                default:
                    DrawAction(graphics, "⚑", _selected.All(note => note.Pinned) ? Cyan : Foreground, bounds);
                    break;
            }

            _bulkHits.Add((bounds, name));
            right = bounds.Left - Px(8);
        }
    }


    // A cyan dot with a drawn tick: the mark on a picked card.
    private static void DrawCheck(Graphics graphics, RectangleF bounds)
    {
        using (var fill = new SolidBrush(Cyan))
        {
            graphics.FillEllipse(fill, bounds);
        }

        var scale = bounds.Width;
        using var pen = new Pen(Color.FromArgb(5, 33, 28), Math.Max(1.2f, scale / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.DrawLines(pen,
        [
            new PointF(bounds.Left + scale * 0.28f, bounds.Top + scale * 0.53f),
            new PointF(bounds.Left + scale * 0.44f, bounds.Top + scale * 0.68f),
            new PointF(bounds.Left + scale * 0.73f, bounds.Top + scale * 0.36f)
        ]);
    }

    // Each hint is one key cap and a word. The longest set that fits the footer is used, so a narrow strip never cuts
    // the last hint off at its edge.
    private void DrawKeyHints(Graphics graphics, float textTop)
    {
        (string Key, string Label)[][] sets =
        [
            [("Enter", "done"), ("Shift+Enter", "new line"), ("Esc", "close")],
            [("Enter", "done"), ("Shift+Enter", "line"), ("Esc", "close")],
            [("Enter", "done"), ("Esc", "close")]
        ];
        float KeyWidth(string key) => TextRenderer.MeasureText(key, _monoFont).Width + Px(6);
        float LabelWidth(string label) => TextRenderer.MeasureText(label, _hintFont).Width;
        float SetWidth((string Key, string Label)[] set) =>
            set.Sum(hint => KeyWidth(hint.Key) + Px(4) + LabelWidth(hint.Label)) + (set.Length - 1) * Px(12);

        var available = Width - 2 * Px(Inset);
        var hints = sets.FirstOrDefault(set => SetWidth(set) <= available) ?? sets[^1];
        var x = (float)Px(Inset);
        foreach (var (key, label) in hints)
        {
            var keyWidth = KeyWidth(key);
            var box = new RectangleF(x, textTop - Px(1), keyWidth, Px(17));
            using (var path = RoundedRectangle(box, 3 * DpiScale))
            using (var fill = new SolidBrush(Color.FromArgb(9, 20, 26)))
            using (var border = new Pen(Color.FromArgb(42, 65, 72)))
            {
                graphics.FillPath(fill, path);
                graphics.DrawPath(border, path);
            }

            DrawCenteredText(graphics, key, _monoFont, Ice, Rectangle.Round(box));
            x += keyWidth + Px(4);
            var labelWidth = LabelWidth(label);
            DrawText(graphics, label, _hintFont, Muted, new RectangleF(x, textTop + Px(1), labelWidth + Px(2), Px(18)));
            x += labelWidth + Px(12);
        }
    }

    private void DrawToast(Graphics graphics)
    {
        _toastUndo = Rectangle.Empty;
        _toastBounds = Rectangle.Empty;
        if (_toast is not { } toast)
        {
            return;
        }

        var bottom = _archiveView && _selected.Count == 0 && DetailNote is null ? Height - Px(Inset) : Height - Px(FooterHeight) - Px(8);
        var bounds = new Rectangle(Px(Inset), bottom - Px(ToastHeight), Width - 2 * Px(Inset), Px(ToastHeight));
        _toastBounds = bounds;
        using var path = RoundedRectangle(bounds, 6 * DpiScale);
        using var fill = new SolidBrush(Color.FromArgb(250, 26, 22, 18));
        using var tint = new SolidBrush(Color.FromArgb(26, Warning));
        using var border = new Pen(Color.FromArgb(128, Warning));
        graphics.FillPath(fill, path);
        graphics.FillPath(tint, path);
        graphics.DrawPath(border, path);
        var textTop = bounds.Top + (bounds.Height - TextLineHeight(graphics, _hintFont, 0)) / 2f;
        var right = bounds.Right - Px(10);
        if (toast.Undo is not null)
        {
            var seconds = $"{Math.Max(1, (int)Math.Ceiling((toast.Until - Environment.TickCount64) / 1000d))}s";
            var secondsWidth = TextRenderer.MeasureText(seconds, _monoFont).Width;
            DrawText(graphics, seconds, _monoFont, Muted, new RectangleF(right - secondsWidth, textTop + Px(1), secondsWidth + Px(2), Px(18)));
            right -= secondsWidth + Px(8);
            var undoWidth = TextRenderer.MeasureText("Undo", HeaderFont).Width;
            _toastUndo = new Rectangle(right - undoWidth - Px(6), bounds.Top + Px(3), undoWidth + Px(12), bounds.Height - Px(6));
            DrawText(graphics, "Undo", HeaderFont, Warning, new RectangleF(right - undoWidth, textTop, undoWidth + Px(2), Px(18)));
            right -= undoWidth + Px(12);
        }

        DrawText(graphics, toast.Text, _hintFont, Foreground, new RectangleF(bounds.Left + Px(10), textTop, Math.Max(0, right - bounds.Left - Px(10)), Px(18)));
    }

    private void DrawGrip(Graphics graphics)
    {
        var bounds = _gripBounds;
        using var pen = new Pen(Color.FromArgb(_resizing || PreviewResize ? 230 : 140, Cyan), Math.Max(1f, 1.2f * DpiScale));
        var inset = Px(4);
        // Two short diagonals pointing into the free corner.
        var (cornerX, cornerY, dirX, dirY) = Settings.DockEdge switch
        {
            DockEdge.Right => (bounds.Left + inset, bounds.Bottom - inset, 1, -1),
            DockEdge.Bottom => (bounds.Right - inset, bounds.Top + inset, -1, 1),
            _ => (bounds.Right - inset, bounds.Bottom - inset, -1, -1)
        };
        for (var i = 1; i <= 2; i++)
        {
            var length = Px(4) * i;
            graphics.DrawLine(pen, cornerX + dirX * length, cornerY, cornerX, cornerY + dirY * length);
        }

        if (_resizing || PreviewResize)
        {
            DrawResizeLabel(graphics);
        }
    }

    private void DrawResizeLabel(Graphics graphics)
    {
        var area = DockScreen.WorkingArea;
        var text = $"{Math.Round(100d * Width / area.Width)}% × {Math.Round(100d * Height / area.Height)}% · {(LargeLayout ? "L" : "S")} layout";
        var size = TextRenderer.MeasureText(text, _monoFont);
        var width = size.Width + Px(14);
        var height = Px(20);
        // Next to the grip but clear of the header and footer, since the label cannot be drawn outside the panel.
        var x = Settings.DockEdge == DockEdge.Right ? Px(Inset) : Width - Px(Inset) - width;
        var y = Settings.DockEdge == DockEdge.Bottom ? Px(HeaderHeight) + Px(4)
            : (_archiveView ? Height - Px(Inset) : Height - Px(FooterHeight)) - Px(6) - height;
        var bounds = new Rectangle(x, y, width, height);
        using var path = RoundedRectangle(bounds, 4 * DpiScale);
        using var fill = new SolidBrush(Cyan);
        graphics.FillPath(fill, path);
        DrawCenteredText(graphics, text, _monoFont, Color.FromArgb(7, 16, 21), bounds);
    }

    // ---- pointer ----

    protected override void OnMouseMove(MouseEventArgs args)
    {
        base.OnMouseMove(args);
        _pointer = args.Location;
        UpdateHover();
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        base.OnMouseLeave(args);
        _pointer = null;
        UpdateHover();
    }

    private void UpdateHover()
    {
        var previous = _hoverActions;
        _hoverActions = null;
        if (State == RevealState.Open && _pointer is { } point && _dragNote is null && _selected.Count == 0 && CardAt(point) is { } note)
        {
            var card = CardBounds(note);
            var size = Px(24);
            // Level with the first line, also on a two-line card.
            var top = card.Top + (Px(CardHeight) - size) / 2;
            var more = new Rectangle(card.Right - Px(12) - size, top, size, size);
            var pin = more with { X = more.X - size - Px(6) };
            var copy = pin with { X = pin.X - size - Px(6) };
            var restoreWidth = TextRenderer.MeasureText("↺ Restore", _hintFont).Width + Px(14);
            var restore = new Rectangle(card.Right - Px(8) - restoreWidth, top, restoreWidth, size);
            var grip = new Rectangle(card.Left + Px(6), card.Top, Px(16), card.Height);
            _hoverActions = (note, copy, pin, more, restore, grip);
        }

        // While picking, the card under the pointer still lights up, without its buttons, so a click's target shows.
        var previousPick = _pickHover;
        _pickHover = _selected.Count > 0 && State == RevealState.Open && _pointer is { } over && _dragNote is null ? CardAt(over) : null;
        var hot = (_hoverActions is not null || _selected.Count > 0 || _detail is not null) && _pointer is { } at ? HitName(at) : null;
        if (previous?.Note != _hoverActions?.Note || hot != _hotAction || !ReferenceEquals(previousPick, _pickHover))
        {
            _hotAction = hot;
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs args)
    {
        base.OnMouseWheel(args);
        if (State != RevealState.Open || _editor is not null)
        {
            return;
        }

        // Ctrl+wheel over a long note scrolls its preview and stops at its ends; the plain wheel always scrolls the list.
        if ((ModifierKeys & Keys.Control) != 0)
        {
            ScrollPreview(args.Location, -Math.Sign(args.Delta));
            return;
        }

        // A card and a third a notch (the editor's two lines, in cards), gliding, with three lines of give at the ends.
        _listScroll.Stretch = Px(54);
        _listScroll.Wheel(-args.Delta / 120f * Px(CardHeight + CardGap) * 4 / 3);
    }

    protected override string? GetBodyAction(Point point) => HitName(point);

    protected override string? GetBodyTooltip(Point point) => HitName(point) switch
    {
        "notes" => "Your notes",
        "archive" => "Archived notes",
        "search" => "Search (Ctrl+F)",
        "clear" => "Clear the search",
        "sort" => "Sort notes",
        "new" => "New note (N)",
        "grip" => "Drag to resize",
        "copy" => "Copy",
        "pin" => _hoverActions?.Note.Pinned == true ? "Unpin" : "Pin to the top",
        "more" => "More",
        "restore" => "Restore to notes",
        "undo" => "Undo",
        "back" => "Back to the list",
        "detailcopy" => "Copy the whole note",
        "detailpin" => DetailNote?.Pinned == true ? "Unpin" : "Pin to the top",
        "detailedit" => "Edit (E)",
        "detaildone" => "Done (Enter)",
        "detailrestore" => "Restore to notes",
        "detailmore" => "More",
        "bulkclear" => "Clear selection (Esc)",
        "bulkpin" => _selected.All(note => note.Pinned) ? "Unpin" : "Pin to the top",
        "bulkarchive" => "Archive",
        "bulkrestore" => "Restore to notes",
        "bulkdelete" => _archiveView ? "Delete permanently" : "Delete",
        { } name when name.StartsWith("bulkdot", StringComparison.Ordinal) && (NoteColor)int.Parse(name[7..]) is var color =>
            color == NoteColor.None ? "No color" : color.ToString(),
        { } name when name.StartsWith("color", StringComparison.Ordinal) => ColorTooltip(name),
        { } name when name.StartsWith("dot", StringComparison.Ordinal) && (NoteColor)int.Parse(name[3..]) is var color =>
            color == NoteColor.None || _editing?.Color == color ? "No color (Alt+0)" : $"{color} (Alt+{(int)color})",
        _ => null
    };

    private string ColorTooltip(string name)
    {
        if (FilterLocked)
        {
            return "Filter is locked while notes are selected";
        }

        var color = (NoteColor)int.Parse(name[5..]);
        var notes = color == NoteColor.None ? "notes without a color" : $"{color.ToString().ToLowerInvariant()} notes";
        return _colorFilter.Contains(color) ? _colorFilter.Count == 1 ? "Show all notes" : $"Stop showing {notes}"
            : _colorFilter.Count == 0 ? $"Show only {notes}" : $"Also show {notes}";
    }

    private string? HitName(Point point)
    {
        if (ToastCovers(point))
        {
            return _toastUndo.Contains(point) ? "undo" : null;
        }

        if (_detail is not null)
        {
            var dot = _editorDots.FindIndex(hit => hit.Bounds.Contains(point));
            if (dot >= 0) return $"dot{(int)_editorDots[dot].Color}";
            var hit = _detailHits.FindIndex(item => item.Bounds.Contains(point));
            return hit >= 0 ? _detailHits[hit].Name
                : _notesTab.Contains(point) ? "notes"
                : _archiveTab.Contains(point) ? "archive" : null;
        }

        if (_selected.Count > 0)
        {
            var bulk = _bulkHits.FindIndex(hit => hit.Bounds.Contains(point));
            if (bulk >= 0) return _bulkHits[bulk].Name;
        }

        if (_notesTab.Contains(point)) return "notes";
        if (_archiveTab.Contains(point)) return "archive";
        if (_gripBounds.Contains(point)) return "grip";
        if (_search.Length > 0 && SearchClearBounds.Contains(point)) return "clear";
        if (_searchBounds.Contains(point)) return "search";
        if (_sortBounds.Contains(point)) return "sort";
        if (!_archiveView && _newBounds.Contains(point)) return "new";
        if (!_archiveView)
        {
            for (var i = 0; i < _chipBounds.Length; i++)
            {
                if (_chipBounds[i].Contains(point)) return $"color{i}";
            }
        }

        if (_hoverActions is { } hover)
        {
            if (_archiveView && hover.Restore.Contains(point)) return "restore";
            if (!_archiveView && hover.Copy.Contains(point)) return "copy";
            if (!_archiveView && hover.Pin.Contains(point)) return "pin";
            if (!_archiveView && hover.More.Contains(point)) return "more";
        }

        return null;
    }

    protected override bool HandleBodyClick(Point point)
    {
        // Picking a color keeps the text box open: the strip never activates on a click, so it must not take focus here.
        if (HitName(point) is { } dotName && dotName.StartsWith("dot", StringComparison.Ordinal))
        {
            SetEditingColor((NoteColor)int.Parse(dotName[3..]));
            return true;
        }

        if (_detail is { } open)
        {
            return HandleDetailClick(open, point);
        }

        if (point.Y > Px(HeaderHeight) || _notesTab.Contains(point) || _archiveTab.Contains(point))
        {
            Engage();
        }

        switch (HitName(point))
        {
            case "notes":
                ShowView(archive: false);
                return true;
            case "archive":
                ShowView(archive: true);
                return true;
            case "undo":
                Undo();
                return true;
            case "grip":
                return true;
            case "clear":
                _search = string.Empty;
                _scroll = 0;
                Invalidate();
                return true;
            case "search":
                StartSearch();
                return true;
            case "sort":
                ShowSortMenu();
                return true;
            case "new":
                NewNote();
                return true;
            case "copy":
                Copy(_hoverActions!.Value.Note);
                return true;
            case "pin":
                TogglePin(_hoverActions!.Value.Note);
                return true;
            case "more":
                ShowNoteMenu(_hoverActions!.Value.Note, PointToScreen(new Point(_hoverActions.Value.More.Left, _hoverActions.Value.More.Bottom)));
                return true;
            case "restore":
                Restore(_hoverActions!.Value.Note);
                return true;
            case "bulkclear":
                ClearSelection();
                return true;
            case "bulkpin":
                BulkPin();
                return true;
            case "bulkarchive":
                BulkArchive(archive: true);
                return true;
            case "bulkrestore":
                BulkArchive(archive: false);
                return true;
            case "bulkdelete":
                BulkDelete();
                return true;
            case { } name when name.StartsWith("bulkdot", StringComparison.Ordinal):
                BulkColor((NoteColor)int.Parse(name[7..]));
                return true;
            case { } name when name.StartsWith("color", StringComparison.Ordinal):
                if (FilterLocked)
                {
                    return true;
                }

                var color = (NoteColor)int.Parse(name[5..]);
                if (!_colorFilter.Remove(color))
                {
                    _colorFilter.Add(color);
                }

                _scroll = 0;
                Invalidate();
                return true;
        }

        if (ToastCovers(point))
        {
            return true;
        }

        if (CardAt(point) is { } picked && (_selected.Count > 0 || (ModifierKeys & (Keys.Control | Keys.Shift)) != 0))
        {
            Pick(picked, (ModifierKeys & Keys.Shift) != 0);
            return true;
        }

        if (CardAt(point) is { } note)
        {
            OpenDetail(note, edit: false);
            return true;
        }

        if (_selected.Count > 0 && _listBounds.Contains(point))
        {
            ClearSelection();
            return true;
        }

        return point.Y > Px(HeaderHeight);
    }

    private bool HandleDetailClick(Note note, Point point)
    {
        switch (HitName(point))
        {
            case "back":
                CloseDetail();
                Engage();
                return true;
            case "notes":
            case "archive":
                CloseDetail();
                ShowView(_archiveTab.Contains(point));
                Engage();
                return true;
            case "undo":
                Undo();
                return true;
            case "detailcopy":
                ApplyPendingText();
                Copy(note);
                return true;
            case "detailpin":
                TogglePin(note);
                return true;
            case "detailedit":
                BeginEdit();
                return true;
            case "detaildone":
                if (!EndEdit(OverlayTextEnd.Commit))
                {
                    CloseDetail();
                    Engage();
                }

                return true;
            case "detailrestore":
                Restore(note);
                return true;
            case "detailmore":
                var more = _detailHits.First(hit => hit.Name == "detailmore").Bounds;
                ShowNoteMenu(note, PointToScreen(new Point(more.Left, more.Bottom)));
                return true;
        }

        // The header's own buttons stay the pulse's.
        return point.Y > Px(HeaderHeight);
    }

    protected override void WndProc(ref Message message)
    {
        // While a note is open, a press on the strip must not take focus from its text box: that would close the note
        // before the click is handled, so a color dot could not be picked and the click could land on another note.
        const int mouseActivate = 0x0021;
        const int noActivate = 3;
        if (message.Msg == mouseActivate && _editor is not null)
        {
            message.Result = noActivate;
            return;
        }

        if (message.Msg == WmContextMenu && State == RevealState.Open)
        {
            var point = PointToClient(Cursor.Position);
            if (CardAt(point) is { } note)
            {
                ShowNoteMenu(note, Cursor.Position);
                return;
            }
        }

        base.WndProc(ref message);
    }

    // ---- dragging: reorder and resize ----

    protected override bool BeginBodyDrag(Point start)
    {
        if (_editor is not null || _searchBox is not null)
        {
            return false;
        }

        if (_gripBounds.Contains(start))
        {
            _resizing = true;
            _resizeStart = Size;
            _resizeCursor = Cursor.Position;
            return true;
        }

        if (_archiveView || CardAt(start) is not { } note)
        {
            return false;
        }

        if (_notes.Sort != NoteSort.Manual)
        {
            AdoptVisibleOrder();
            _notes.Sort = NoteSort.Manual;
            SaveStripSettings();
            LayoutBody();
        }

        _dragNote = note;
        _dragGrab = start.Y - CardBounds(note).Top;
        _dragPointerY = start.Y;
        _hoverActions = null;
        Invalidate();
        return true;
    }

    // Dragging while another sort is shown makes what you see the manual order, so nothing jumps.
    private void AdoptVisibleOrder()
    {
        var visible = VisibleNotes();
        var slots = _data.Notes.Select((note, index) => (note, index)).Where(item => visible.Contains(item.note)).Select(item => item.index).ToList();
        for (var i = 0; i < slots.Count; i++)
        {
            _data.Notes[slots[i]] = visible[i];
        }
    }

    protected override void MoveBodyDrag(Point point)
    {
        if (_resizing)
        {
            ResizeTo(Cursor.Position);
            return;
        }

        _dragPointerY = point.Y;
        var step = Px(CardHeight);
        if (point.Y < _listBounds.Top + step / 2)
        {
            _scroll = Math.Max(0, _scroll - step / 3);
        }
        else if (point.Y > _listBounds.Bottom - step / 2)
        {
            _scroll += step / 3;
        }

        ClampScroll();
        Invalidate();
    }

    protected override void EndBodyDrag(Point point)
    {
        if (_resizing)
        {
            _resizing = false;
            SaveStripSettings();
            Invalidate();
            return;
        }

        if (_dragNote is not { } note)
        {
            return;
        }

        var to = DropIndex();
        _dragNote = null;
        var visible = _cards.Select(card => card.Note).ToList();
        var from = visible.IndexOf(note);
        if (from >= 0 && to != from)
        {
            visible.RemoveAt(from);
            visible.Insert(to, note);
            var next = to + 1 < visible.Count ? visible[to + 1] : null;
            _data.Notes.Remove(note);
            var index = next is null ? LastIndexAfter(visible, to) : _data.Notes.IndexOf(next);
            _data.Notes.Insert(index, note);
            Save();
        }

        Invalidate();
    }

    private int LastIndexAfter(List<Note> visible, int to) =>
        to > 0 ? _data.Notes.IndexOf(visible[to - 1]) + 1 : 0;

    // Pinned notes stay above the others, so a note only moves within its own group.
    private int DropIndex()
    {
        if (_dragNote is null || _cards.Count == 0)
        {
            return 0;
        }

        // Cards differ in height, so the slot is the number of other cards whose middle is above the dragged card's middle.
        var dragged = _cards.Find(card => ReferenceEquals(card.Note, _dragNote)).Bounds;
        var center = _dragPointerY - _dragGrab + dragged.Height / 2;
        var index = Math.Clamp(_cards.Count(card => !ReferenceEquals(card.Note, _dragNote) && card.Bounds.Top + card.Bounds.Height / 2 < center),
            0, _cards.Count - 1);
        var pinned = _cards.Count(card => card.Note.Pinned);
        return _dragNote.Pinned ? Math.Min(index, Math.Max(0, pinned - 1)) : Math.Max(index, pinned);
    }

    private void ResizeTo(Point cursor)
    {
        var area = DockScreen.WorkingArea;
        var dx = cursor.X - _resizeCursor.X;
        var dy = cursor.Y - _resizeCursor.Y;
        // A docked side keeps its place; the other axis is centred by DockOffset, so the grip moves by (1 - offset).
        var along = Math.Max(0.1, 1 - Settings.DockOffset);
        (double width, double height) = Settings.DockEdge switch
        {
            DockEdge.Right => ((double)_resizeStart.Width - dx, _resizeStart.Height + dy / along),
            DockEdge.Left => ((double)_resizeStart.Width + dx, _resizeStart.Height + dy / along),
            DockEdge.Top => (_resizeStart.Width + dx / along, (double)_resizeStart.Height + dy),
            _ => (_resizeStart.Width + dx / along, (double)_resizeStart.Height - dy)
        };
        var minWidth = Px(MinimumOpen.Width);
        var minHeight = Px(MinimumOpen.Height);
        width = Math.Clamp(width, minWidth, Math.Max(minWidth, area.Width - 2));
        height = Math.Clamp(height, minHeight, Math.Max(minHeight, area.Height - 2));
        _notes.CustomWidth = width / area.Width;
        _notes.CustomHeight = height / area.Height;
        Settings.Size = WidgetSize.Custom;
        ContentSizeChanged();
    }

    // ---- keyboard ----

    // Opening by click takes the keyboard at once, so N and Esc work without a second click; a hover never does.
    protected override void OnOpenedByClick() => Engage();

    // The strip lends itself the keyboard after a click in the open panel, and gives it back when it closes.
    private void Engage()
    {
        var foreground = GetForegroundWindow();
        if (foreground == Handle)
        {
            return;
        }

        _previousForeground = foreground;
        SetForegroundWindow(Handle);
    }

    private void ReturnFocus()
    {
        var previous = _previousForeground;
        _previousForeground = nint.Zero;
        if (previous != nint.Zero && GetForegroundWindow() == Handle)
        {
            SetForegroundWindow(previous);
        }
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (State != RevealState.Open)
        {
            return;
        }

        if (_detail is not null)
        {
            if (args.KeyCode == Keys.Escape)
            {
                args.SuppressKeyPress = true;
                CloseDetail();
            }
            else if (args.KeyCode == Keys.E && args.Modifiers == Keys.None)
            {
                args.SuppressKeyPress = true;
                BeginEdit();
            }

            return;
        }

        if (args.KeyCode == Keys.N && args.Modifiers == Keys.None && _selected.Count == 0)
        {
            args.SuppressKeyPress = true;
            NewNote();
        }
        else if (args.KeyCode == Keys.F && args.Modifiers == Keys.Control)
        {
            args.SuppressKeyPress = true;
            StartSearch();
        }
        else if (args.KeyCode == Keys.A && args.Modifiers == Keys.Control)
        {
            args.SuppressKeyPress = true;
            _selected.UnionWith(VisibleNotes());
            _hoverActions = null;
            Invalidate();
        }
        else if (args.KeyCode == Keys.Escape)
        {
            args.SuppressKeyPress = true;
            if (_selected.Count > 0)
            {
                ClearSelection();
            }
            else
            {
                SetRevealState(RevealState.Hidden);
            }
        }
    }

    protected override void OnVisibleChanged(EventArgs args)
    {
        base.OnVisibleChanged(args);
        if (!Visible)
        {
            CloseDetail();
        }
    }

    protected override void OnResize(EventArgs args)
    {
        base.OnResize(args);
        PlaceDetail();
    }

    protected override void OnMove(EventArgs args)
    {
        base.OnMove(args);
        PlaceDetail();
    }

    protected override void OnRevealStateChanged(RevealState state)
    {
        base.OnRevealStateChanged(state);
        if (state == RevealState.Open)
        {
            return;
        }

        _hotkeyTimer.Stop();
        _listScroll.Stop();
        CloseDetail();
        CloseSearch();
        ClearSelection();
        _dragNote = null;
        _resizing = false;
        if (state == RevealState.Hidden)
        {
            ReturnFocus();
        }
    }

    // ---- notes ----

    // Opens the strip from any app and starts a new note once the panel has slid out.
    internal void NewNoteFromHotkey()
    {
        if (!Visible)
        {
            return;
        }

        if (State == RevealState.Open)
        {
            NewNote();
            return;
        }

        SetRevealState(RevealState.Open);
        _hotkeyTimer.Start();
    }

    private void NewNote()
    {
        _archiveView = false;
        _search = string.Empty;
        // Filtered to exactly one color, the new note starts in it; the filter is cleared so the note stays in view.
        var color = _colorFilter.Count == 1 ? _colorFilter.First() : NoteColor.None;
        _colorFilter = [];
        var now = Clock();
        var note = new Note { Created = now, Edited = now, Color = color };
        var index = _data.Notes.FindIndex(existing => !existing.Archived && !existing.Pinned);
        _data.Notes.Insert(index < 0 ? _data.Notes.Count : index, note);
        OpenDetail(note, edit: true, isNew: true);
    }

    private void OpenDetail(Note note, bool edit, bool isNew = false, string? restored = null)
    {
        CloseDetail();
        CloseSearch();
        ClearSelection();
        _detail = note;
        _directEdit = edit;
        if (edit)
        {
            SetEditing(note, restored ?? note.Text, isNew);
        }

        // The text box has no outline of its own: it sits evenly inside the card.
        var editor = new OverlayTextBox(restored ?? note.Text, DetailText(), _editorFont,
            new OverlayTextOptions(Multiline: true, SaveOnDeactivate: true, MaxLength: 100000, PadX: 11, PadY: 7, SelectAll: false, Outline: false, Fill: true))
        {
            ReadOnly = !edit,
            StyleMenu = StyleMenu,
            TagTint = TagTint(note)
        };
        editor.Changed += text =>
        {
            if (_editing is null)
            {
                return;
            }

            _pendingText = text;
            _editorLength = NoteMarkdown.Length(text);
            _untouched = false;
            _saved = false;
            _saveTimer.Stop();
            _saveTimer.Start();
            Invalidate();
        };
        editor.EditRequested += BeginEdit;
        editor.Intercept = end => !ReferenceEquals(_editor, editor) || EndEdit(end);
        editor.ShortcutKey = keys =>
        {
            var digit = (keys & Keys.KeyCode) is >= Keys.D0 and <= Keys.D9 ? (keys & Keys.KeyCode) - Keys.D0
                : (keys & Keys.KeyCode) is >= Keys.NumPad0 and <= Keys.NumPad9 ? (keys & Keys.KeyCode) - Keys.NumPad0 : -1;
            if (_editing is null || (keys & Keys.Modifiers) != Keys.Alt || digit < 0 || digit >= ColorCount)
            {
                return false;
            }

            SetEditingColor((NoteColor)digit);
            return true;
        };
        editor.Finished += (text, end) =>
        {
            if (ReferenceEquals(_editor, editor))
            {
                _editor = null;
                _detail = null;
                SaveEdit(text);
                Invalidate();
                if (end == OverlayTextEnd.Escape)
                {
                    // Esc leaves only the note. Once the text box has handed focus back, the strip takes the keyboard,
                    // so N starts another note and a second Esc hides the strip.
                    BeginInvoke(() => BeginInvoke(Engage));
                }
            }
        };
        _editor = editor;
        _hoverActions = null;
        Invalidate();
        editor.ShowOver(this);
    }

    private void SetEditing(Note note, string text, bool isNew)
    {
        if (ReferenceEquals(_droppedFrom, note))
        {
            _droppedFrom = null;
            _toast = null;
            _toastTimer.Stop();
        }

        _editing = note;
        _editorLimit = Math.Max(NoteMarkdown.MaxLength, NoteMarkdown.Length(note.Text));
        _editorLength = NoteMarkdown.Length(text);
        _saved = !isNew;
        _untouched = isNew;
        _pendingText = null;
    }

    private void BeginEdit()
    {
        if (_detail is not { Archived: false } note || _editor is not { } editor || _editing is not null)
        {
            return;
        }

        _directEdit = false;
        SetEditing(note, note.Text, isNew: false);
        PlaceDetail();
        editor.BeginEdit();
        Invalidate();
    }

    // True when the note stays open: for reading, or because it was only being read and lost the keyboard.
    private bool EndEdit(OverlayTextEnd end)
    {
        if (_editor is not { } editor || _editing is null)
        {
            return end != OverlayTextEnd.Escape;
        }

        var text = editor.Value;
        if (_directEdit || text.Trim().Length == 0)
        {
            return false;
        }

        var saved = SaveEdit(text);
        editor.ReadOnly = true;
        if (saved != text)
        {
            editor.SetMarkdown(saved);
        }

        PlaceDetail();
        Invalidate();
        return true;
    }

    private void ApplyPendingText()
    {
        if (_editing is not { } note || _pendingText is not { } text)
        {
            return;
        }

        _pendingText = null;
        text = NoteMarkdown.Limit(text, _editorLimit);
        if (text != note.Text && text.Trim().Length > 0)
        {
            note.Text = text;
            note.Edited = Clock();
        }

        _saved = Save();
        Invalidate();
    }

    // Ends typing and saves what fits the limit; returns that text. An emptied note is removed.
    private string SaveEdit(string full)
    {
        if (_editing is not { } note)
        {
            return full;
        }

        _saveTimer.Stop();
        var text = NoteMarkdown.Limit(full, _editorLimit);
        _pendingText = null;
        _editing = null;
        _saved = true;
        if (text.Trim().Length == 0)
        {
            _data.Notes.Remove(note);
        }
        else if (text != note.Text)
        {
            note.Text = text;
            note.Edited = Clock();
        }

        Save();
        if (NoteMarkdown.Length(full) - NoteMarkdown.Length(text) is var dropped and > 0 && text.Trim().Length > 0)
        {
            ShowToast($"Dropped {dropped:N0} extra {(dropped == 1 ? "character" : "characters")}", () => Reopen(note, full), DroppedSeconds);
            _droppedFrom = note;
        }

        return text;
    }

    // Opens a note with the text that was over the limit, to be shortened by hand.
    private void Reopen(Note note, string text)
    {
        if (note.Archived || !_data.Notes.Contains(note))
        {
            return;
        }

        _archiveView = false;
        if (!VisibleNotes().Contains(note))
        {
            _search = string.Empty;
            _colorFilter = [];
        }

        OpenDetail(note, edit: true, restored: text);
    }

    // Saves and closes the note without waiting for its text box, such as when the strip hides.
    private void CloseDetail()
    {
        if (_editor is not { } editor)
        {
            return;
        }

        var text = editor.Value;
        _editor = null;
        _detail = null;
        SaveEdit(text);
        editor.Close();
        Invalidate();
    }

    private void StartSearch()
    {
        if (_searchBox is not null)
        {
            return;
        }

        CloseDetail();
        ClearSelection();
        LayoutBody();
        var box = new OverlayTextBox(_search, RectangleToScreen(Rectangle.Inflate(_searchBounds, -Px(1), -Px(1))), _cardFont,
            new OverlayTextOptions(SaveOnDeactivate: true, MaxLength: 100, Placeholder: _archiveView ? "Search archive" : "Search notes", PadX: 25));
        box.Changed += text =>
        {
            _search = text.Trim();
            _scroll = 0;
            Invalidate();
        };
        box.Finished += (text, _) =>
        {
            if (!ReferenceEquals(_searchBox, box))
            {
                return;
            }

            _searchBox = null;
            _search = text.Trim();
            _scroll = 0;
            Invalidate();
        };
        _searchBox = box;
        box.ShowOver();
    }

    private void CloseSearch()
    {
        if (_searchBox is not { } box)
        {
            return;
        }

        _search = box.Value.Trim();
        _searchBox = null;
        box.Close();
    }

    private void ShowView(bool archive)
    {
        if (_archiveView == archive)
        {
            return;
        }

        CloseDetail();
        CloseSearch();
        ClearSelection();
        _archiveView = archive;
        _search = string.Empty;
        _scroll = 0;
        _hoverActions = null;
        Invalidate();
    }

    private void TogglePin(Note note)
    {
        note.Pinned = !note.Pinned;
        Save();
        UpdateHover();
        Invalidate();
    }

    private void SetColor(Note note, NoteColor color)
    {
        note.Color = color;
        if (_editor is { } editor && ReferenceEquals(_detail, note))
        {
            editor.TagTint = TagTint(note);
        }

        Save();
        Invalidate();
    }

    private void MoveToTop(Note note)
    {
        _data.Notes.Remove(note);
        var index = note.Pinned ? 0 : _data.Notes.FindIndex(existing => !existing.Archived && !existing.Pinned);
        _data.Notes.Insert(index < 0 ? _data.Notes.Count : index, note);
        if (_notes.Sort != NoteSort.Manual)
        {
            _notes.Sort = NoteSort.Manual;
            SaveStripSettings();
        }

        Save();
        Invalidate();
    }

    private void Copy(Note note)
    {
        try
        {
            Clipboard.SetText(NoteMarkdown.WithoutItemEscapes(note.Text));
            ShowToast("Copied", null, 2);
        }
        catch
        {
            ShowToast("Could not copy. Another app is using the clipboard.", null, 3);
        }
    }

    private void Archive(Note note)
    {
        CloseDetailOf(note);
        var before = note.Copy();
        note.Archived = true;
        note.ArchivedAt = Clock();
        Save();
        ShowToast($"Archived \"{Shorten(note.Headline)}\"", () => note.RestoreFrom(before));
    }

    private void Restore(Note note)
    {
        CloseDetailOf(note);
        var before = note.Copy();
        note.Archived = false;
        note.ArchivedAt = null;
        Save();
        ShowToast($"Restored \"{Shorten(note.Headline)}\"", () => note.RestoreFrom(before));
    }

    private void CloseDetailOf(Note note)
    {
        if (ReferenceEquals(_detail, note))
        {
            CloseDetail();
        }
    }

    private void Delete(Note note)
    {
        CloseDetailOf(note);
        var index = _data.Notes.IndexOf(note);
        if (index < 0)
        {
            return;
        }

        _data.Notes.RemoveAt(index);
        Save();
        ShowToast($"Deleted \"{Shorten(note.Headline)}\"", () => _data.Notes.Insert(Math.Min(index, _data.Notes.Count), note));
    }

    // ---- picking several notes ----

    private void Pick(Note note, bool range)
    {
        var visible = VisibleNotes();
        if (range && _selectAnchor is { } anchor && visible.IndexOf(anchor) is var from and >= 0)
        {
            var to = visible.IndexOf(note);
            _selected.UnionWith(visible.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1));
        }
        else
        {
            if (!_selected.Remove(note))
            {
                _selected.Add(note);
            }

            _selectAnchor = note;
        }

        _hoverActions = null;
        Invalidate();
    }

    private void ClearSelection()
    {
        if (_selected.Count == 0 && _selectAnchor is null)
        {
            return;
        }

        _selected.Clear();
        _selectAnchor = null;
        UpdateHover();
        Invalidate();
    }

    private List<Note> SelectedInOrder() => [.. VisibleNotes().Where(_selected.Contains)];

    private static string NoteCount(int count) => count == 1 ? "1 note" : $"{count} notes";

    // Changes every picked note in one step, with one Undo that puts them all back.
    private void ChangeSelected(Action<Note> change, string done, bool keepSelection)
    {
        var notes = SelectedInOrder();
        var before = notes.Select(note => (Note: note, Copy: note.Copy())).ToList();
        foreach (var note in notes)
        {
            change(note);
        }

        if (!keepSelection)
        {
            ClearSelection();
        }

        Save();
        ShowToast($"{done} {NoteCount(notes.Count)}", () =>
        {
            foreach (var (note, copy) in before)
            {
                note.RestoreFrom(copy);
            }
        });
    }

    private void BulkColor(NoteColor color) =>
        ChangeSelected(note => note.Color = color, color == NoteColor.None ? "Cleared the color of" : "Colored", keepSelection: true);

    private void BulkPin()
    {
        var pin = !_selected.All(note => note.Pinned);
        ChangeSelected(note => note.Pinned = pin, pin ? "Pinned" : "Unpinned", keepSelection: true);
    }

    private void BulkArchive(bool archive)
    {
        var now = Clock();
        ChangeSelected(note =>
        {
            note.Archived = archive;
            note.ArchivedAt = archive ? now : null;
        }, archive ? "Archived" : "Restored", keepSelection: false);
    }

    private void BulkDelete()
    {
        var removed = SelectedInOrder().Select(note => (Index: _data.Notes.IndexOf(note), Note: note)).Where(item => item.Index >= 0)
            .OrderBy(item => item.Index).ToList();
        foreach (var (_, note) in removed)
        {
            _data.Notes.Remove(note);
        }

        ClearSelection();
        Save();
        ShowToast($"Deleted {NoteCount(removed.Count)}", () =>
        {
            foreach (var (index, note) in removed)
            {
                _data.Notes.Insert(Math.Min(index, _data.Notes.Count), note);
            }
        });
    }

    // ---- export and import ----

    internal int SelectedCount => _selected.Count;

    // Every note, archived ones too, except a new one still without text.
    internal List<Note> AllNotes()
    {
        ApplyPendingText();
        return [.. _data.Notes.Where(note => note.Text.Trim().Length > 0)];
    }

    internal List<Note> NotesToExport() => _selected.Count == 0 ? AllNotes() : [.. AllNotes().Where(_selected.Contains)];

    // Runs a menu command that opens a file dialog: the strip stays open meanwhile, then shows the result.
    internal void RunWithDialog(Action command)
    {
        _dialogOpen = true;
        try
        {
            command();
        }
        finally
        {
            _dialogOpen = false;
            ScheduleCollapse();
        }
    }

    internal void ShowResult(string text) => ShowToast(text, null);

    // Adds the notes that are not here yet, after a backup, and says what happened. Existing notes never change.
    internal (bool Ok, string Text) Import(IReadOnlyList<Note> incoming)
    {
        CloseDetail();
        var fitting = incoming.Where(note => note.Text.Length <= NotesTransfer.MaxImportLength).ToList();
        var added = NotesTransfer.Missing(_data.Notes, fitting);
        var text = ImportText(added.Count, fitting.Count - added.Count, incoming.Count - fitting.Count);
        if (added.Count == 0)
        {
            ShowToast(text, null);
            return (incoming.Count > 0, text);
        }

        if (_data.Notes.Count > 0 && !Backup(_data))
        {
            const string failed = "Nothing imported: no backup could be saved";
            ShowToast(failed, null);
            return (false, failed);
        }

        ClearSelection();
        _archiveView = false;
        _search = string.Empty;
        _colorFilter = [];
        _scroll = 0;
        var index = _data.Notes.FindIndex(existing => !existing.Archived && !existing.Pinned);
        _data.Notes.InsertRange(index < 0 ? _data.Notes.Count : index, added);
        _imported = [.. added.Select(note => (note, note.Text))];
        if (!Save())
        {
            RemoveImported();
            const string failed = "Nothing imported: notes could not be saved";
            ShowToast(failed, null);
            return (false, failed);
        }

        ShowToast(text, () => RemoveImported(), ImportSeconds);
        ImportChanged?.Invoke();
        return (true, text);
    }

    internal static string ImportText(int added, int same, int tooLong)
    {
        var skipped = string.Join(", ", new[] { same > 0 ? $"{same} already here" : "", tooLong > 0 ? $"{tooLong} too long" : "" }.Where(part => part.Length > 0));
        return added > 0 ? $"Imported {NoteCount(added)}{(skipped.Length > 0 ? $", {skipped}" : "")}"
            : skipped.Length == 0 ? "No notes found there"
            : tooLong > 0 ? $"Nothing imported: {skipped}"
            : same == 1 ? "That note is already here"
            : $"All {same} notes are already here";
    }

    internal bool CanUndoImport => _imported.Count > 0;

    internal string UndoImport()
    {
        CloseDetail();
        ClearSelection();
        var text = RemoveImported();
        Save();
        ShowToast(text, null);
        return text;
    }

    // Notes whose text was edited after the import stay.
    private string RemoveImported()
    {
        var removed = _imported.Where(item => item.Note.Text == item.Text).Select(item => item.Note).ToHashSet();
        var kept = _imported.Count(item => item.Note.Text != item.Text && _data.Notes.Contains(item.Note));
        var count = _data.Notes.RemoveAll(removed.Contains);
        _selected.ExceptWith(removed);
        _imported = [];
        ImportChanged?.Invoke();
        return $"Took out {NoteCount(count)}{(kept > 0 ? $", kept {kept} you edited" : "")}";
    }

    private static string Shorten(string text) => text.Length <= 28 ? text : text[..27] + "…";

    private void ShowToast(string text, Action? undo, int seconds = ToastSeconds)
    {
        _droppedFrom = null;
        _toast = (text, undo, Environment.TickCount64 + seconds * 1000L);
        _toastTimer.Start();
        _hoverActions = null;
        PlaceDetail();
        Invalidate();
    }

    private void Undo()
    {
        if (_toast is { Undo: { } undo })
        {
            undo();
            Save();
        }

        _toast = null;
        _toastTimer.Stop();
        PlaceDetail();
        Invalidate();
    }

    private bool Save()
    {
        var saved = _store(_data);
        if (!saved)
        {
            ShowNotice("Notes could not be saved. Check that the NeonMon folder in AppData can be written.");
        }

        return saved;
    }

    // ---- menus ----

    private ContextMenuStrip NewMenu()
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
        return menu;
    }

    private void ShowNoteMenu(Note note, Point screen)
    {
        var menu = NewMenu();
        if (note.Archived)
        {
            menu.Items.Add("Restore", null, (_, _) => Restore(note));
            menu.Items.Add("Copy text", null, (_, _) => Copy(note));
            menu.Items.Add(new ToolStripSeparator());
            AddExportItem(menu, note);
            menu.Items.Add(new ToolStripMenuItem("Delete permanently", null, (_, _) => Delete(note)) { Tag = Critical, ForeColor = Critical });
        }
        else
        {
            menu.Items.Add("Copy text", null, (_, _) => Copy(note));
            menu.Items.Add(note.Pinned ? "Unpin" : "Pin to top", null, (_, _) => TogglePin(note));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ColorRowItem(note.Color, DpiScale, color =>
            {
                menu.Close();
                SetColor(note, color);
            }));
            menu.Items.Add(new ToolStripSeparator());
            AddExportItem(menu, note);
            menu.Items.Add("Move to top", null, (_, _) => MoveToTop(note));
            menu.Items.Add("Archive", null, (_, _) => Archive(note));
            menu.Items.Add(new ToolStripMenuItem("Delete", null, (_, _) => Delete(note)) { Tag = Critical, ForeColor = Critical });
        }

        menu.Show(screen);
    }

    private void AddExportItem(ContextMenuStrip menu, Note note)
    {
        if (_selected.Contains(note) && ExportMenuItem?.Invoke() is { } item)
        {
            menu.Items.Add(item);
            menu.Items.Add(new ToolStripSeparator());
        }
    }

    private void ShowSortMenu()
    {
        var menu = NewMenu();
        menu.ShowCheckMargin = true;
        foreach (var sort in Enum.GetValues<NoteSort>())
        {
            var item = new ToolStripMenuItem(sort == NoteSort.Manual ? "Manual (drag)" : SortName(sort)) { Checked = _notes.Sort == sort };
            item.Click += (_, _) =>
            {
                _notes.Sort = sort;
                _scroll = 0;
                SaveStripSettings();
                Invalidate();
            };
            menu.Items.Add(item);
        }

        menu.Show(PointToScreen(new Point(_sortBounds.Left, _sortBounds.Bottom + Px(2))));
    }

    // The tag colors and "no color" as one row of dots in the note menu.
    private sealed class ColorRowItem : ToolStripItem
    {
        private readonly NoteColor _current;
        private readonly float _scale;
        private readonly Action<NoteColor> _pick;
        private int _hover = -1;

        public ColorRowItem(NoteColor current, float scale, Action<NoteColor> pick)
        {
            _current = current;
            _scale = scale;
            _pick = pick;
            AutoSize = false;
            Size = new Size((int)((24 + ColorCount * 20) * scale), (int)(24 * scale));
        }

        private int Step => (int)(20 * _scale);

        private int IndexAt(Point point)
        {
            var index = (point.X - (int)(12 * _scale) + Step / 4) / Step;
            return index >= 0 && index < ColorCount ? index : -1;
        }

        protected override void OnMouseMove(MouseEventArgs args)
        {
            base.OnMouseMove(args);
            var index = IndexAt(args.Location);
            if (index != _hover)
            {
                _hover = index;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs args)
        {
            base.OnMouseLeave(args);
            _hover = -1;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs args)
        {
            base.OnMouseUp(args);
            if (IndexAt(args.Location) is var index and >= 0)
            {
                _pick((NoteColor)index);
            }
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            var graphics = args.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var dot = 11 * _scale;
            for (var i = 0; i < ColorCount; i++)
            {
                var bounds = new RectangleF(12 * _scale + i * Step, (Height - dot) / 2f, dot, dot);
                if (i == 0)
                {
                    using var dashed = new Pen(Muted, Math.Max(1f, _scale)) { DashStyle = DashStyle.Dot };
                    graphics.DrawEllipse(dashed, bounds);
                }
                else
                {
                    using var fill = new SolidBrush(TagColor((NoteColor)i));
                    graphics.FillEllipse(fill, bounds);
                }

                if ((NoteColor)i == _current || i == _hover)
                {
                    using var ring = new Pen((NoteColor)i == _current ? Foreground : Muted, 1.5f * _scale);
                    graphics.DrawEllipse(ring, RectangleF.Inflate(bounds, 2.5f * _scale, 2.5f * _scale));
                }
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CloseDetail();
            CloseSearch();
            _saveTimer.Dispose();
            _toastTimer.Dispose();
            _hotkeyTimer.Dispose();
            _listScroll.Dispose();
            _menu?.Dispose();
            _cardFont?.Dispose();
            _noteFont?.Dispose();
            _tagFont?.Dispose();
            _editorFont?.Dispose();
            _monoFont?.Dispose();
            _symbolFont?.Dispose();
            _actionFont?.Dispose();
            _hintFont?.Dispose();
            _noteTitleFont?.Dispose();
            foreach (var font in _editorHeadingFonts)
            {
                font?.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
