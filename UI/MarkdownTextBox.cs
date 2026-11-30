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

    private readonly List<int> _levels = [];
    private string _markdown;
    private dynamic? _document;
    private string _bodyFamily = "Segoe UI";
    private float _bodySize;
    private int _inkColor;
    private int _updating;
    private bool _typedMark;
    private int _previewStart = -1;
    // The paragraph the last Space made a heading, and its marks, so Ctrl+Z right after can give them back as text.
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
            undo.Enabled = CanUndo || _converted is not null;
            cut.Enabled = copy.Enabled = SelectionLength > 0;
            selectAll.Enabled = TextLength > 0;
            try
            {
                paste.Enabled = Clipboard.ContainsText();
            }
            catch (ExternalException)
            {
                paste.Enabled = false;
            }
        };
        return menu;
    }

    private void UndoEdit()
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

        _bodyFamily = Font.Name;
        _inkColor = ColorTranslator.ToWin32(ForeColor);
        Load(_markdown);
    }

    protected override void OnHandleDestroyed(EventArgs args)
    {
        if (IsHandleCreated)
        {
            _markdown = BuildMarkdown();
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

    private int MaxScrollTop => Math.Max(0, ContentHeight - ClientSize.Height);

    internal void ScrollToTop() => ScrollTo(0);

    internal void ScrollToEnd() => ScrollTo(MaxScrollTop);

    // Scrolls by pixels, kept between the text's top and its end.
    internal void ScrollBy(int pixels) => ScrollTo(ScrollTop + pixels);

    private void ScrollTo(int top)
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
        Batch(() =>
        {
            Text = string.Join("\n", lines.Select(line => line.Text));
            _bodySize = _document is null ? Font.SizeInPoints : (float)_document.Range(0, 0).Font.Size;
            var start = 0;
            foreach (var (level, text) in lines)
            {
                SetFormat(start, start + text.Length, level, false);
                start += text.Length + 1;
            }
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
            Normalize();
        }

        return string.Join("\r\n", paragraphs.Select((paragraph, i) =>
            NoteMarkdown.Line(i < _levels.Count ? _levels[i] : 0, text[paragraph.Start..paragraph.End])));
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

                    _levels.Add(0);
                    continue;
                }

                var level = color == MarkColor ? 0 : LevelOf(family, size);
                if (!uniform || color != _inkColor || level != LevelOf(family, size) || Math.Abs(size - _bodySize * NoteMarkdown.Scale(level)) > 0.06f)
                {
                    SetFormat(start, end, level, false);
                }

                _levels.Add(level);
            }
        }
        finally
        {
            _updating--;
            _typedMark = false;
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
        base.OnTextChanged(args);
    }

    protected override void OnSelectionChanged(EventArgs args)
    {
        base.OnSelectionChanged(args);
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
        if (args.Handled)
        {
            return;
        }

        if (args.KeyChar == '#')
        {
            _typedMark = true;
            _converted = null;
        }
        else if (args.KeyChar == ' ' && SelectionLength == 0 && TryConvert())
        {
            args.Handled = true;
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
    internal void NewLine()
    {
        var paragraphs = Paragraphs();
        var index = ParagraphIndex(paragraphs, SelectionStart);
        var (start, end) = paragraphs[index];
        var heading = index < _levels.Count && _levels[index] > 0;
        var atStart = SelectionStart == start && SelectionStart < end;
        var atEnd = SelectionStart + SelectionLength >= end;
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
        var paragraphs = Paragraphs();
        var first = ParagraphIndex(paragraphs, SelectionStart);
        var atStart = SelectionStart == paragraphs[first].Start;
        Batch(() =>
        {
            SelectedText = string.Join("\n", lines.Select(line => line.Text));
            var updated = Paragraphs();
            for (var i = 0; i < lines.Count && first + i < updated.Count; i++)
            {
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
            parts.Add(segmentStart == start ? NoteMarkdown.Line(i < _levels.Count ? _levels[i] : 0, segment) : segment);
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
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, out nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, ref NativePoint lParam);
}
