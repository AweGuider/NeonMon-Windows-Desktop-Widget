using System.Runtime.InteropServices;
using NeonMon.Models;

namespace NeonMon.UI;

// The note editor. Text goes in and out as Markdown, but the box itself never shows heading marks: a heading is a
// paragraph in a heading font. Typing #, ## or ### at a line start previews that heading with faint marks, and Space
// turns the line into the heading and drops the marks. Formats are read and set through the box's Text Object Model
// (late-bound COM), so checking a paragraph never moves the caret or the selection.
internal sealed class MarkdownTextBox : RichTextBox
{
    private const string HeadingFamily = "Segoe UI Semibold";
    private const int TomUndefined = -9999999;
    private static readonly int MarkColor = ColorTranslator.ToWin32(Color.FromArgb(63, 100, 112));
    private static readonly int MarkerColor = ColorTranslator.ToWin32(Color.FromArgb(49, 247, 210));

    private readonly List<int> _levels = [];
    private readonly Dictionary<string, float> _markerWidths = [];
    private readonly List<bool> _lists = [];
    // Lines starting in this range become list items if they read as one. Others stay as they are: a line is an item
    // only once Space is typed after its marker, or it was opened, pasted or continued as one.
    private (int From, int To)? _makeLists;
    private readonly HashSet<int> _keepPlain = [];
    private bool _caretStale;
    private (long Time, Point Point) _doubleClick = (long.MinValue / 2, default);
    private string _markdown;
    private dynamic? _document;
    private string _bodyFamily = "Segoe UI";
    private float _bodySize;
    private int _inkColor;
    private int _updating;
    private bool _typedMark;
    private int _previewStart = -1;
    // The paragraph the last Space made a heading, and its marks, so Ctrl+Z right after can give them back as text. With
    // no marks, Space made it a list item, and Ctrl+Z makes it plain text.
    private (int Start, string Marks)? _converted;

    public MarkdownTextBox(string markdown)
    {
        _markdown = markdown;
        BorderStyle = BorderStyle.None;
        ScrollBars = RichTextBoxScrollBars.None;
        DetectUrls = false;
        WordWrap = true;
        Multiline = true;
        ContextMenuStrip = NewMenu();
    }

    // Styles the right-click menu like the pulse menus (Windows or NeonMon dark).
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<ContextMenuStrip>? StyleMenu
    {
        set
        {
            if (ContextMenuStrip is { } menu)
            {
                value?.Invoke(menu);
            }
        }
    }

    // The rich-text box has no right-click menu of its own. These items do what their keys do, Markdown included.
    private ContextMenuStrip NewMenu()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false };
        ToolStripMenuItem Item(string text, string keys, Action action) =>
            new(text, null, (_, _) => action()) { ShortcutKeyDisplayString = keys };
        var undo = Item("Undo", "Ctrl+Z", UndoEdit);
        var cut = Item("Cut", "Ctrl+X", () => CopySelection(cut: true));
        var copy = Item("Copy", "Ctrl+C", () => CopySelection(cut: false));
        var paste = Item("Paste", "Ctrl+V", PastePlain);
        var selectAll = Item("Select all", "Ctrl+A", SelectAll);
        menu.Items.AddRange([undo, new ToolStripSeparator(), cut, copy, paste, new ToolStripSeparator(), selectAll]);
        menu.Opening += (_, _) =>
        {
            undo.Enabled = !ReadOnly && (CanUndo || _converted is not null);
            copy.Enabled = SelectionLength > 0;
            cut.Enabled = !ReadOnly && copy.Enabled;
            selectAll.Enabled = TextLength > 0;
            try
            {
                paste.Enabled = !ReadOnly && Clipboard.ContainsText();
            }
            catch (ExternalException)
            {
                paste.Enabled = false;
            }
        };
        return menu;
    }

    // Replaces the text, such as with the part of it that was saved.
    internal void SetMarkdown(string markdown)
    {
        var readOnly = ReadOnly;
        ReadOnly = false;
        Load(markdown);
        RefreshCaret();
        ReadOnly = readOnly;
    }

    internal void ShowCaret(bool show)
    {
        if (Focused)
        {
            _ = show ? ShowCaret(Handle) : HideCaret(Handle);
        }
    }

    protected override void OnGotFocus(EventArgs args)
    {
        base.OnGotFocus(args);
        if (ReadOnly)
        {
            ShowCaret(false);
        }
    }

    // While reading, a third click selects the whole note; the box itself would take only the paragraph.
    protected override void WndProc(ref Message message)
    {
        const int leftDown = 0x0201;
        const int leftDoubleClick = 0x0203;
        if (ReadOnly && message.Msg == leftDoubleClick)
        {
            _doubleClick = (Environment.TickCount64, Cursor.Position);
        }
        else if (ReadOnly && message.Msg == leftDown)
        {
            var distance = SystemInformation.DoubleClickSize;
            var position = Cursor.Position;
            if (Environment.TickCount64 - _doubleClick.Time <= SystemInformation.DoubleClickTime
                && Math.Abs(position.X - _doubleClick.Point.X) <= distance.Width && Math.Abs(position.Y - _doubleClick.Point.Y) <= distance.Height)
            {
                SelectAll();
                return;
            }
        }

        const int paint = 0x000F;
        if (message.Msg == paint && GetUpdateRect(Handle, out var update, false))
        {
            base.WndProc(ref message);
            PaintTags(Rectangle.FromLTRB(update.Left, update.Top, update.Right, update.Bottom));
            return;
        }

        base.WndProc(ref message);
    }

    private Color _tagTint = Color.FromArgb(117, 241, 255);

    // The color of the note being edited, so its tags look like the chips on its card.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Color TagTint
    {
        get => _tagTint;
        set
        {
            _tagTint = value;
            Invalidate();
        }
    }

    // Tags get a chip outline drawn over the text after the box paints, so the document's own formatting, which the
    // styling code reads back as state, never changes. Drawing stays inside the repainted area, so a tint never stacks.
    private void PaintTags(Rectangle area)
    {
        var text = Text;
        var lineHeight = Font.Height;
        using var graphics = Graphics.FromHwnd(Handle);
        graphics.SetClip(area);
        // The box never clears its left margin, where a chip's left edge sits, so outlines drawn there would pile up.
        using (var background = new SolidBrush(BackColor))
        {
            graphics.FillRectangle(background, 0, 0, TagMargin, ClientSize.Height);
        }

        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Color.FromArgb(34, _tagTint));
        using var border = new Pen(Color.FromArgb(150, _tagTint));
        foreach (var (start, length) in NoteMarkdown.TagRanges(text))
        {
            var from = GetPositionFromCharIndex(start);
            if (from.Y > ClientSize.Height || from.Y + lineHeight < 0)
            {
                continue;
            }

            var last = start + length - 1;
            var lastAt = GetPositionFromCharIndex(last);
            var to = lastAt.X + TextRenderer.MeasureText(text[last].ToString(), Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            // A tag that wraps across lines keeps plain text rather than a broken outline.
            if (lastAt.Y != from.Y || to <= from.X)
            {
                continue;
            }

            var chip = new RectangleF(from.X - TagPad + 0.5f, from.Y + 0.5f, to - from.X + 2 * TagPad - 1, lineHeight);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            var radius = chip.Height;
            path.AddArc(chip.Left, chip.Top, radius, radius, 90, 180);
            path.AddArc(chip.Right - radius, chip.Top, radius, radius, 270, 180);
            path.CloseFigure();
            graphics.FillPath(fill, path);
            graphics.DrawPath(border, path);
        }
    }

    // A chip's room on each side of its text, in pixels.
    private float TagPad => 5f * DeviceDpi / 96;

    // Room left of the text, so a chip on a line's first word is not cut by the box edge. The overlay moves the box left
    // by the same amount, so text stays where it was.
    internal int TagMargin => (int)Math.Ceiling(TagPad) + 1;

    private bool _tagsSpaced;

    // Letter spacing makes room for each chip. Spacing always follows a character, so the room before '#' goes on the
    // character before it, and the room after a tag on the space after it; the caret at a tag's end then sits right
    // after its last letter, inside the outline. With no space after (a comma, the end), the last letter carries it.
    // Only characters whose spacing is wrong are changed, and the caret is then redrawn where the text now is.
    // Normalize reads only font, size and color, so spacing never looks like a format change to it.
    private void SpaceTags(string text)
    {
        // 5 logical px in points, whatever the DPI.
        const float spacing = 3.75f;
        var wanted = new SortedDictionary<int, float>();
        void Add(int at) => wanted[at] = wanted.GetValueOrDefault(at) + spacing;
        foreach (var (start, length) in NoteMarkdown.TagRanges(text))
        {
            if (start > 0 && text[start - 1] != '\n')
            {
                Add(start - 1);
            }

            var end = start + length;
            Add(end < text.Length && text[end] is ' ' or '\t' ? end : end - 1);
        }

        if (_document is null || (wanted.Count == 0 && !_tagsSpaced))
        {
            return;
        }

        var changed = false;
        var readOnly = ReadOnly;
        ReadOnly = false;
        // Frozen, the text reflows once for all spacing changes instead of once per character.
        _document.Freeze();
        try
        {
            WithoutUndo(() =>
            {
                var from = 0;
                foreach (var (at, value) in wanted.Append(KeyValuePair.Create(text.Length + 1, 0f)))
                {
                    if (at > from && (float)_document.Range(from, at).Font.Spacing != 0f)
                    {
                        _document.Range(from, at).Font.Spacing = 0f;
                        changed = true;
                    }

                    if (at <= text.Length && Math.Abs((float)_document.Range(at, at + 1).Font.Spacing - value) > 0.01f)
                    {
                        _document.Range(at, at + 1).Font.Spacing = value;
                        changed = true;
                    }

                    from = at + 1;
                }
            });
        }
        finally
        {
            _document.Unfreeze();
            ReadOnly = readOnly;
        }

        _tagsSpaced = wanted.Count > 0;
        _caretStale |= changed && SelectionLength == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetUpdateRect(nint window, out NativeRect rect, bool erase);

    internal void UndoEdit()
    {
        var converted = _converted;
        _converted = null;
        if (converted is not { } made || !UndoConversion(made))
        {
            Undo();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ContextMenuStrip?.Dispose();
        }

        base.Dispose(disposing);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string Markdown => IsHandleCreated ? BuildMarkdown() : _markdown;

    // Pixels of text below the top of the first line, for the box's height and scroll bar.
    internal int ContentHeight { get; private set; }

    internal int ScrollTop
    {
        get
        {
            if (!IsHandleCreated)
            {
                return 0;
            }

            var point = new NativePoint();
            SendMessage(Handle, EmGetScrollPos, 0, ref point);
            return point.Y;
        }
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        const int emGetOleInterface = 0x043C;
        SendMessage(Handle, emGetOleInterface, 0, out var pointer);
        if (pointer != 0)
        {
            _document = Marshal.GetObjectForIUnknown(pointer);
            Marshal.Release(pointer);
        }

        const int emSetMargins = 0x00D3;
        const int leftMargin = 0x0001;
        SendMessage(Handle, emSetMargins, leftMargin, TagMargin);
        _bodyFamily = Font.Name;
        _inkColor = ColorTranslator.ToWin32(ForeColor);
        Load(_markdown);
    }

    // Set while the box saves its text on closing, when its caret no longer matters.
    private bool _closing;

    protected override void OnHandleDestroyed(EventArgs args)
    {
        if (IsHandleCreated)
        {
            _closing = true;
            _markdown = BuildMarkdown();
            _closing = false;
        }

        if (_document is not null)
        {
            Marshal.ReleaseComObject((object)_document);
            _document = null;
        }

        base.OnHandleDestroyed(args);
    }

    protected override void OnContentsResized(ContentsResizedEventArgs args)
    {
        ContentHeight = args.NewRectangle.Height;
        base.OnContentsResized(args);
    }

    internal int MaxScrollTop => Math.Max(0, ContentHeight - ClientSize.Height);

    internal void ScrollToTop() => ScrollTo(0);

    internal void ScrollToEnd() => ScrollTo(MaxScrollTop);

    // Scrolls to a pixel offset, kept between the text's top and its end.
    internal void ScrollTo(int top)
    {
        top = Math.Clamp(top, 0, MaxScrollTop);
        if (IsHandleCreated && top != ScrollTop)
        {
            const int emSetScrollPos = 0x04DE;
            var point = new NativePoint { Y = top };
            SendMessage(Handle, emSetScrollPos, 0, ref point);
        }
    }

    // Asks for the text's full height. The box lays out long text a little at a time, so it is first made to lay out
    // through the last character; otherwise the height can come out a few lines short.
    internal void RequestResize()
    {
        if (IsHandleCreated)
        {
            _ = GetPositionFromCharIndex(TextLength);
            const int emRequestResize = 0x0441;
            SendMessage(Handle, emRequestResize, 0, 0);
        }
    }

    private void Load(string markdown)
    {
        var lines = NoteMarkdown.Parse(markdown);
        var raw = markdown.Split('\n');
        Batch(() =>
        {
            Text = string.Join("\n", lines.Select(line => line.Text));
            _bodySize = _document is null ? Font.SizeInPoints : (float)_document.Range(0, 0).Font.Size;
            var start = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                var (level, text) = lines[i];
                SetFormat(start, start + text.Length, level, false);
                if (NoteMarkdown.IsEscapedItem(raw[i]))
                {
                    _keepPlain.Add(start);
                }

                start += text.Length + 1;
            }

            _makeLists = (0, int.MaxValue);
        }, raise: false);
        ClearUndo();
    }

    // ---- paragraphs ----

    private List<(int Start, int End)> Paragraphs()
    {
        var text = Text;
        var paragraphs = new List<(int, int)>();
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i == text.Length || text[i] == '\n')
            {
                paragraphs.Add((start, i));
                start = i + 1;
            }
        }

        return paragraphs;
    }

    private int ParagraphIndex(List<(int Start, int End)> paragraphs, int position)
    {
        for (var i = 0; i < paragraphs.Count; i++)
        {
            if (position <= paragraphs[i].End)
            {
                return i;
            }
        }

        return paragraphs.Count - 1;
    }

    private string BuildMarkdown()
    {
        var text = Text;
        var paragraphs = Paragraphs();
        if (_levels.Count != paragraphs.Count)
        {
            // Normalize may restyle a line, which a read-only box refuses with E_ACCESSDENIED.
            var readOnly = ReadOnly;
            ReadOnly = false;
            try
            {
                Normalize();
                if (!_closing)
                {
                    RefreshCaret();
                }
            }
            finally
            {
                ReadOnly = readOnly;
            }
        }

        return string.Join("\r\n", paragraphs.Select((paragraph, i) =>
            NoteMarkdown.Line(i < _levels.Count ? _levels[i] : 0, text[paragraph.Start..paragraph.End], i < _lists.Count && _lists[i])));
    }

    private int LevelOf(string? family, float size)
    {
        if (family != HeadingFamily || _bodySize <= 0)
        {
            return 0;
        }

        var best = 1;
        for (var level = 2; level <= 3; level++)
        {
            if (Math.Abs(size - _bodySize * NoteMarkdown.Scale(level)) < Math.Abs(size - _bodySize * NoteMarkdown.Scale(best)))
            {
                best = level;
            }
        }

        return best;
    }

    // Applies a level's font to [start, end] including the paragraph mark, so text typed there gets it too.
    private void SetFormat(int start, int end, int level, bool dim)
    {
        if (_document is null)
        {
            return;
        }

        Apply(_document.Range(start, end + 1).Font, level, dim);

        // The caret keeps the format of text deleted at it, such as faint marks, for what is typed next.
        if (SelectionLength == 0 && SelectionStart >= start && SelectionStart <= end)
        {
            Apply(_document.Selection.Font, level, dim);
        }
    }

    private void Apply(dynamic font, int level, bool dim)
    {
        font.Name = level > 0 ? HeadingFamily : _bodyFamily;
        font.Size = _bodySize * NoteMarkdown.Scale(level);
        font.ForeColor = dim ? MarkColor : _inkColor;
    }

    // Brings every paragraph to one font: a heading's level, or body text. A paragraph of only marks with the caret in
    // it is the live preview; once the caret leaves or other text joins the marks, it is plain text again.
    private void Normalize()
    {
        _levels.Clear();
        _lists.Clear();
        _previewStart = -1;
        if (_document is null)
        {
            return;
        }

        var text = Text;
        var caret = SelectionLength == 0 ? SelectionStart : -1;
        _updating++;
        try
        {
            foreach (var (start, end) in Paragraphs())
            {
                var font = _document.Range(start, end + 1).Font;
                string family = font.Name;
                float size = font.Size;
                int color = font.ForeColor;
                var uniform = !string.IsNullOrEmpty(family) && size != TomUndefined && color != TomUndefined;
                float indent = _document.Range(start, end + 1).Para.LeftIndent;
                var marker = indent > 0.3f || (_makeLists is { } make && start >= make.From && start <= make.To && !_keepPlain.Contains(start))
                    ? NoteMarkdown.ListItem(text[start..end])?.Marker
                    : null;
                if (marker is not null && !uniform && family == _bodyFamily && Math.Abs(size - _bodySize) < 0.06f
                    && IsStyledItem(start, end, marker))
                {
                    Indent(indent, marker, start, end);
                    _levels.Add(0);
                    _lists.Add(true);
                    continue;
                }

                if (!uniform)
                {
                    var first = _document.Range(start, start + 1).Font;
                    family = first.Name;
                    size = first.Size;
                    color = first.ForeColor;
                }

                var length = end - start;
                var onlyMarks = length is >= 1 and <= 3 && text.AsSpan(start, length).IndexOfAnyExcept('#') < 0;
                if (onlyMarks && caret >= start && caret <= end && (color == MarkColor || _typedMark))
                {
                    _previewStart = start;
                    if (!uniform || color != MarkColor || LevelOf(family, size) != length)
                    {
                        SetFormat(start, end, length, true);
                    }

                    Indent(indent, null, start, end);
                    _levels.Add(0);
                    _lists.Add(false);
                    continue;
                }

                var level = color == MarkColor ? 0 : LevelOf(family, size);
                marker = level == 0 ? marker : null;
                Indent(indent, marker, start, end);
                if (marker is not null)
                {
                    WithoutUndo(() => StyleListItem(start, end, marker));
                }
                else if (indent > 0.3f && level == 0)
                {
                    WithoutUndo(() => SetFormat(start, end, level, false));
                }
                else if (!uniform || color != _inkColor || level != LevelOf(family, size) || Math.Abs(size - _bodySize * NoteMarkdown.Scale(level)) > 0.06f)
                {
                    SetFormat(start, end, level, false);
                }

                _levels.Add(level);
                _lists.Add(marker is not null);
            }

            SpaceTags(text);
        }
        finally
        {
            _updating--;
            _typedMark = false;
            _makeLists = null;
            _keepPlain.Clear();
        }
    }

    // A list line gets a hanging indent: it starts further in, and its wrapped lines start under its text.
    private void Indent(float indent, string? marker, int start, int end)
    {
        float left = 0;
        float first = 0;
        if (marker is not null)
        {
            if (!_markerWidths.TryGetValue(marker, out var width))
            {
                width = TextRenderer.MeasureText(marker, Font, Size.Empty, TextFormatFlags.NoPadding).Width * _bodySize / Font.Size;
                _markerWidths[marker] = width;
            }

            left = _bodySize + width;
            first = -width;
        }

        if (Math.Abs(indent - left) > 0.3f)
        {
            WithoutUndo(() => _document!.Range(start, end + 1).Para.SetIndents(first, left, 0f));
            _caretStale |= SelectionLength == 0 && SelectionStart >= start && SelectionStart <= end;
        }
    }

    // The box has already placed its caret when a typed key changes the line's indent, and leaves it there until the
    // selection moves. Moving it away and back puts it where the text now is.
    private void RefreshCaret()
    {
        if (!_caretStale)
        {
            return;
        }

        _caretStale = false;
        if (SelectionLength > 0 || TextLength == 0)
        {
            return;
        }

        _updating++;
        try
        {
            var caret = SelectionStart;
            Select(caret > 0 ? caret - 1 : 1, 0);
            Select(caret, 0);
        }
        finally
        {
            _updating--;
        }
    }

    private bool IsStyledItem(int start, int end, string marker)
    {
        var (markerStart, markerEnd) = MarkerRange(start, marker);
        return (int)_document!.Range(markerStart, markerEnd).Font.ForeColor == MarkerColor
            && (int)_document.Range(markerEnd, end + 1).Font.ForeColor == _inkColor;
    }

    // Only the marker is cyan, not the space after it, so text typed there is not.
    private void StyleListItem(int start, int end, string marker)
    {
        var (markerStart, markerEnd) = MarkerRange(start, marker);
        SetFormat(start, end, 0, false);
        _document!.Range(markerStart, markerEnd).Font.ForeColor = MarkerColor;
    }

    private static (int Start, int End) MarkerRange(int start, string marker) =>
        (start + marker.Length - marker.TrimStart().Length, start + marker.TrimEnd().Length);

    // Styling a list is not an edit of its own, so Ctrl+Z goes straight to the text.
    private void WithoutUndo(Action style)
    {
        const int suspend = -9999995;
        const int resume = -9999994;
        _document!.Undo(suspend);
        try
        {
            style();
        }
        finally
        {
            _document.Undo(resume);
        }
    }

    // Runs edits as one change: the box redraws once, every paragraph is normalized, and TextChanged fires once.
    private void Batch(Action edit, bool raise = true)
    {
        _updating++;
        try
        {
            _document?.Freeze();
            edit();
        }
        finally
        {
            Normalize();
            _document?.Unfreeze();
            _updating--;
        }

        RefreshCaret();
        RepaintTags();
        if (raise)
        {
            base.OnTextChanged(EventArgs.Empty);
        }
    }

    protected override void OnTextChanged(EventArgs args)
    {
        if (_updating > 0)
        {
            return;
        }

        Normalize();
        RefreshCaret();
        RepaintTags();
        base.OnTextChanged(args);
    }

    // The box draws typed text and selections straight to the screen, outside WM_PAINT, which wipes the chip outlines
    // under them. Repainting the whole box at once brings them back before the change is ever shown without them.
    private void RepaintTags()
    {
        if (_tagsSpaced && IsHandleCreated)
        {
            Invalidate();
            Update();
        }
    }

    protected override void OnSelectionChanged(EventArgs args)
    {
        base.OnSelectionChanged(args);
        if (_updating == 0)
        {
            RepaintTags();
        }

        if (_updating == 0 && _previewStart >= 0)
        {
            var paragraphs = Paragraphs();
            if (SelectionLength > 0 || paragraphs[ParagraphIndex(paragraphs, SelectionStart)].Start != _previewStart)
            {
                Batch(() => { }, raise: false);
            }
        }
    }

    // ---- keys ----

    protected override void OnKeyPress(KeyPressEventArgs args)
    {
        base.OnKeyPress(args);
        if (ReadOnly)
        {
            args.Handled = true;
        }

        if (args.Handled)
        {
            return;
        }

        if (args.KeyChar == '#')
        {
            _typedMark = true;
            _converted = null;
        }
        else if (args.KeyChar == ' ' && SelectionLength == 0)
        {
            if (TryConvert())
            {
                args.Handled = true;
                return;
            }

            var paragraphs = Paragraphs();
            var start = paragraphs[ParagraphIndex(paragraphs, SelectionStart)].Start;
            if (NoteMarkdown.ListItem(Text[start..SelectionStart] + " ") is { } item && item.Marker.TrimEnd().Length == SelectionStart - start)
            {
                _makeLists = (start, start);
                _converted = (start, string.Empty);
            }
        }
    }

    // Space right after one to three marks at a line start makes the line a heading of that level.
    private bool TryConvert()
    {
        var paragraphs = Paragraphs();
        var caret = SelectionStart;
        var (start, end) = paragraphs[ParagraphIndex(paragraphs, caret)];
        var marks = caret - start;
        if (marks is < 1 or > 3 || Text.AsSpan(start, marks).IndexOfAnyExcept('#') >= 0)
        {
            return false;
        }

        Batch(() =>
        {
            Select(start, marks);
            SelectedText = string.Empty;
            SetFormat(start, end - marks, marks, false);
        });
        _converted = (start, new string('#', marks));
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.Handled)
        {
            return;
        }

        var key = args.KeyCode;
        if (key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu)
        {
            return;
        }

        var converted = _converted;
        _converted = null;
        var control = args.Control && !args.Alt;
        if (ReadOnly)
        {
            if (control && key is Keys.C or Keys.Insert)
            {
                Suppress(args);
                CopySelection(cut: false);
            }
            else if ((control && key is not (Keys.A or Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown))
                || key is Keys.Back or Keys.Delete or Keys.Insert || (args.Modifiers == Keys.None && AtEdge(key)))
            {
                Suppress(args);
            }

            return;
        }

        if (control && key == Keys.Z && !args.Shift && converted is { } made && UndoConversion(made))
        {
            Suppress(args);
        }
        else if ((control && key == Keys.V) || (args.Shift && !args.Control && key == Keys.Insert))
        {
            Suppress(args);
            PastePlain();
        }
        else if ((control && key is Keys.C or Keys.Insert) || (control && key == Keys.X) || (args.Shift && !args.Control && key == Keys.Delete))
        {
            Suppress(args);
            CopySelection(cut: key is Keys.X or Keys.Delete);
        }
        else if (key == Keys.Back && !args.Control && !args.Alt && SelectionLength == 0 && Unheading())
        {
            Suppress(args);
        }
        else if (args.Modifiers == Keys.None && AtEdge(key))
        {
            // The box beeps when the caret cannot move; at the text's ends these keys just stay put.
            Suppress(args);
        }
        else if (control && !AllowedWithControl(key))
        {
            // The rich-text box has its own shortcuts for alignment, line spacing, font size and the like.
            Suppress(args);
        }
    }

    // True when the key would move the caret past the start or end of the text. Up and Down on the first or last line go
    // to the very start or end first, as most editors do.
    private bool AtEdge(Keys key)
    {
        if (SelectionLength > 0)
        {
            return false;
        }

        var caret = SelectionStart;
        switch (key)
        {
            case Keys.Right:
                return caret >= TextLength;
            case Keys.Left:
                return caret == 0;
            case Keys.Down or Keys.PageDown when GetLineFromCharIndex(caret) == GetLineFromCharIndex(TextLength):
                Select(TextLength, 0);
                return true;
            case Keys.Up or Keys.PageUp when GetLineFromCharIndex(caret) == 0:
                Select(0, 0);
                return true;
            default:
                return false;
        }
    }

    private static bool AllowedWithControl(Keys key) => key is Keys.A or Keys.Z or Keys.Y or Keys.Left or Keys.Right or Keys.Up
        or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Back or Keys.Delete or Keys.Enter;

    private static void Suppress(KeyEventArgs args)
    {
        args.Handled = true;
        args.SuppressKeyPress = true;
    }

    // Backspace at the start of a heading makes it plain text instead of joining it to the line above.
    private bool Unheading()
    {
        var paragraphs = Paragraphs();
        var index = ParagraphIndex(paragraphs, SelectionStart);
        if (paragraphs[index].Start != SelectionStart || index >= _levels.Count || _levels[index] == 0)
        {
            return false;
        }

        var (start, end) = paragraphs[index];
        Batch(() => SetFormat(start, end, 0, false));
        return true;
    }

    private bool UndoConversion((int Start, string Marks) made)
    {
        var paragraphs = Paragraphs();
        var index = ParagraphIndex(paragraphs, made.Start);
        if (made.Marks.Length == 0)
        {
            if (paragraphs[index].Start != made.Start || index >= _lists.Count || !_lists[index])
            {
                return false;
            }

            var (start, end) = paragraphs[index];
            Batch(() => WithoutUndo(() =>
            {
                _document!.Range(start, end + 1).Para.SetIndents(0f, 0f, 0f);
                SetFormat(start, end, 0, false);
                _caretStale = true;
            }));
            return true;
        }

        if (paragraphs[index].Start != made.Start || index >= _levels.Count || _levels[index] == 0)
        {
            return false;
        }

        Batch(() =>
        {
            var caret = SelectionStart;
            Select(made.Start, 0);
            SelectedText = made.Marks + " ";
            SetFormat(made.Start, Paragraphs()[index].End, 0, false);
            Select(caret + made.Marks.Length + 1, 0);
        });
        return true;
    }

    // Shift+Enter. A new line at either end of a heading is body text; a heading split in the middle stays a heading.
    // In a list it starts the next item, and on an item with no text it removes the marker, which ends the list.
    internal void NewLine()
    {
        var paragraphs = Paragraphs();
        var index = ParagraphIndex(paragraphs, SelectionStart);
        var (start, end) = paragraphs[index];
        var heading = index < _levels.Count && _levels[index] > 0;
        var atStart = SelectionStart == start && SelectionStart < end;
        var atEnd = SelectionStart + SelectionLength >= end;
        var list = index < _lists.Count && _lists[index] ? NoteMarkdown.ListItem(Text[start..end]) : null;
        if (list is { } item && SelectionStart >= start + item.Marker.Length)
        {
            var empty = SelectionLength == 0 && end == start + item.Marker.Length;
            Batch(() =>
            {
                if (empty)
                {
                    Select(start, end - start);
                }

                SelectedText = empty ? string.Empty : "\n" + item.Next;
                _makeLists = empty ? null : (start, SelectionStart);
            });
            return;
        }

        Batch(() =>
        {
            SelectedText = "\n";
            if (!heading)
            {
                return;
            }

            var updated = Paragraphs();
            if (atStart)
            {
                SetFormat(updated[index].Start, updated[index].End, 0, false);
            }
            else if (atEnd && index + 1 < updated.Count)
            {
                SetFormat(updated[index + 1].Start, updated[index + 1].End, 0, false);
            }
        });
    }

    // Pastes plain text only, reading its Markdown headings.
    private void PastePlain()
    {
        string text;
        try
        {
            text = Clipboard.GetText().Replace("\r\n", "\n").Replace('\r', '\n');
        }
        catch (ExternalException)
        {
            return;
        }

        if (text.Length == 0)
        {
            return;
        }

        var lines = NoteMarkdown.Parse(text);
        var raw = text.Split('\n');
        var paragraphs = Paragraphs();
        var first = ParagraphIndex(paragraphs, SelectionStart);
        var atStart = SelectionStart == paragraphs[first].Start;
        Batch(() =>
        {
            SelectedText = string.Join("\n", lines.Select(line => line.Text));
            _makeLists = (atStart ? paragraphs[first].Start : paragraphs[first].Start + 1, SelectionStart);
            var updated = Paragraphs();
            for (var i = 0; i < lines.Count && first + i < updated.Count; i++)
            {
                if (NoteMarkdown.IsEscapedItem(raw[i]))
                {
                    _keepPlain.Add(updated[first + i].Start);
                }

                if (i > 0 || (atStart && lines[0].Level > 0))
                {
                    SetFormat(updated[first + i].Start, updated[first + i].End, lines[i].Level, false);
                }
            }
        });
    }

    // Copies the selection as Markdown, so headings keep their marks in other apps and when pasted back.
    private void CopySelection(bool cut)
    {
        if (SelectionLength == 0)
        {
            return;
        }

        var text = Text;
        var from = SelectionStart;
        var to = from + SelectionLength;
        var parts = new List<string>();
        var paragraphs = Paragraphs();
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var (start, end) = paragraphs[i];
            if (end < from || start > to)
            {
                continue;
            }

            var segmentStart = Math.Max(from, start);
            var segment = text[segmentStart..Math.Min(to, end)];
            var level = i < _levels.Count ? _levels[i] : 0;
            parts.Add(segmentStart == start && (level > 0 || NoteMarkdown.Marks(segment) > 0) ? NoteMarkdown.Line(level, segment, true) : segment);
        }

        try
        {
            Clipboard.SetText(string.Join("\r\n", parts));
        }
        catch (ExternalException)
        {
            return;
        }

        if (cut)
        {
            Batch(() => SelectedText = string.Empty);
        }
    }

    private const int EmGetScrollPos = 0x04DD;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool HideCaret(nint window);

    [DllImport("user32.dll")]
    private static extern bool ShowCaret(nint window);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, out nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, ref NativePoint lParam);
}
