using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using NeonMon.Models;
using NeonMon.Services;

namespace NeonMon.UI;

// Reports a problem in two pages: what happened, then what is included and where it goes. Nothing leaves the PC from
// here; the person saves a file or finishes the report on GitHub. Closing keeps the draft until NeonMon exits.
internal sealed class ReportForm : Form
{
    private enum Page
    {
        Describe,
        Check,
        GitHub,
        Saved
    }

    private const int LogicalWidth = 640;
    private const int Edge = 24;
    private const int Group = 24;
    private const int Gap = 8;
    private const int ControlHeight = 32;
    private const int FootHeight = 65;

    private readonly Func<IReadOnlyList<DiagnosticSection>> _capture;
    private readonly string _version;
    private readonly Image _thanks;
    private readonly Panel _viewport;
    private readonly Panel _canvas;
    private readonly Panel _foot;
    private readonly List<Font> _fonts = [];
    private Font _body = null!;
    private Font _bold = null!;
    private Font _help = null!;
    private Font _heading = null!;
    private Font _mono = null!;
    private ProblemReport _report = new();
    private Page _page;
    private bool _more;
    private string? _shown;
    private string? _error;
    private string? _savedPath;
    private ReportSlide? _slide;
    private ReportButton? _primary;
    private Action? _primaryAction;
    private ReportDropZone? _dropZone;
    private int _y;
    private int _fitting;
    private DateTime? _crashedAt;
    private string? _crashTitle;
    private bool _exiting;

    public ReportForm(Func<IReadOnlyList<DiagnosticSection>> capture, string version, Image thanks)
    {
        _capture = capture;
        _version = version;
        _thanks = thanks;
        Text = "Report a problem";
        using (var bitmap = BugIcon.Render(32, NeonInput.Ice))
        {
            var handle = bitmap.GetHicon();
            using var icon = Icon.FromHandle(handle);
            Icon = (Icon)icon.Clone();
            DestroyIcon(handle);
        }

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = NeonInput.Background;
        ForeColor = NeonInput.Foreground;
        KeyPreview = true;
        AllowDrop = true;
        DoubleBuffered = true;
        _canvas = new Panel { BackColor = NeonInput.Background };
        _viewport = new Panel { BackColor = NeonInput.Background };
        _viewport.Controls.Add(_canvas);
        _foot = new Panel { BackColor = NeonInput.Background };
        _foot.Paint += (_, args) =>
        {
            using var pen = new Pen(Color.FromArgb(28, 75, 226, 246));
            args.Graphics.DrawLine(pen, 0, 0, _foot.Width, 0);
        };
        Controls.AddRange([_viewport, _foot]);
        _canvas.MouseDown += (_, _) => ActiveControl = null;
    }

    internal event Action<SoundCue>? SoundRequested;

    // A window that is already open, or a draft that was closed, keeps its own snapshot and text.
    public void Open(IReadOnlyList<DiagnosticSection> sections, int area, DateTime capturedAt, CrashRecord? crash = null)
    {
        if (!Visible)
        {
            var untouched = _crashTitle is not null && _report.Title == _crashTitle && _report.Details.Trim().Length == 0 && _report.Files.Count == 0;
            if (_page is Page.GitHub or Page.Saved || untouched)
            {
                Reset();
            }

            if (!_report.Ready)
            {
                _report.Area = area;
                if (crash is not null)
                {
                    _report.Impact = 0;
                    _report.Title = _crashTitle = crash.Title.Length > ProblemReport.MaxTitle ? crash.Title[..ProblemReport.MaxTitle] : crash.Title;
                }
            }

            _crashedAt = crash?.At;

            UseSnapshot(sections, capturedAt);
            var screen = Screen.FromPoint(Cursor.Position);
            Location = screen.WorkingArea.Location;
            _ = Handle;
            Build();
            var target = new Point(screen.WorkingArea.X + (screen.WorkingArea.Width - Width) / 2, screen.WorkingArea.Y + (screen.WorkingArea.Height - Height) / 2);
            Location = target;
            Opacity = Motion.Enabled ? 0 : 1;
            Show();
            Motion.Run(this, 250, progress =>
            {
                Opacity = progress;
                Location = target with { Y = target.Y + (int)Math.Round(Px(12) * (1 - Motion.Glide(progress))) };
            });
        }

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Activate();
        if (_page == Page.Describe)
        {
            FindField("title")?.Focus();
        }
    }

    public void CloseForExit()
    {
        _exiting = true;
        Close();
    }

    private void UseSnapshot(IReadOnlyList<DiagnosticSection> sections, DateTime capturedAt)
    {
        _report.Sections = sections;
        _report.CapturedAt = capturedAt;
    }

    private void Reset()
    {
        foreach (var file in _report.Files)
        {
            file.Thumbnail?.Dispose();
        }

        _report = new ProblemReport { Sections = _report.Sections, CapturedAt = _report.CapturedAt };
        _page = Page.Describe;
        _more = false;
        _shown = _error = _savedPath = null;
        _crashedAt = null;
        _crashTitle = null;
    }

    protected override void OnFormClosing(FormClosingEventArgs args)
    {
        if (!_exiting && args.CloseReason == CloseReason.UserClosing)
        {
            args.Cancel = true;
            if (_page is Page.GitHub or Page.Saved)
            {
                Reset();
            }

            Hide();
        }

        base.OnFormClosing(args);
    }

    // Draws the window and everything in it in one go, so a rebuilt page never shows half finished.
    protected override CreateParams CreateParams
    {
        get
        {
            const int composited = 0x02000000;
            var parameters = base.CreateParams;
            parameters.ExStyle |= composited;
            return parameters;
        }
    }

    private void Frozen(Action change)
    {
        if (!Visible)
        {
            change();
            return;
        }

        const int setRedraw = 0x000B;
        SendMessage(Handle, setRedraw, 0, 0);
        try
        {
            change();
        }
        finally
        {
            SendMessage(Handle, setRedraw, 1, 0);
            const uint invalidateEraseAllUpdateFrame = 0x1 | 0x4 | 0x80 | 0x100 | 0x400;
            RedrawWindow(Handle, 0, 0, invalidateEraseAllUpdateFrame);
        }
    }

    private int Px(float logical) => (int)Math.Round(logical * DeviceDpi / 96f);

    private void CreateFonts()
    {
        Font Make(string family, float pixels, FontStyle style = FontStyle.Regular)
        {
            var font = new Font(family, pixels * DeviceDpi / 96f, style, GraphicsUnit.Pixel);
            _fonts.Add(font);
            return font;
        }

        _body = Make("Segoe UI", 14);
        _bold = Make("Segoe UI Semibold", 14);
        _help = Make("Segoe UI", 12);
        _heading = Make("Segoe UI Semibold", 18);
        _mono = Make("Consolas", 12);
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        var dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        var menu = GetSystemMenu(Handle, false);
        AppendMenu(menu, 0x800, 0, null);
        AppendMenu(menu, 0, SnapshotCommand, "Take a new snapshot");
        CreateFonts();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs args)
    {
        base.OnDpiChanged(args);
        var old = _fonts.ToList();
        _fonts.Clear();
        CreateFonts();
        Build();
        old.ForEach(font => font.Dispose());
    }

    protected override void WndProc(ref Message message)
    {
        const int sysCommand = 0x0112;
        if (message.Msg == sysCommand && (int)(message.WParam & 0xFFF0) == SnapshotCommand)
        {
            UseSnapshot(_capture(), DateTime.Now);
            SoundRequested?.Invoke(SoundCue.Success);
            Build();
            return;
        }

        base.WndProc(ref message);
    }

    // ---- pages ----

    private void Go(Page page, int direction)
    {
        if (!Visible || !Motion.Enabled)
        {
            _page = page;
            _shown = null;
            Build();
            return;
        }

        // The slide covers the page with a picture of the old one before anything under it changes.
        _slide?.Dispose();
        var slide = _slide = new ReportSlide(Snapshot(_viewport), direction) { BackColor = NeonInput.Background, Bounds = _viewport.Bounds };
        Controls.Add(slide);
        slide.BringToFront();
        slide.Update();
        _page = page;
        _shown = null;
        Build();
        slide.Play(Snapshot(_canvas), () =>
        {
            Frozen(slide.Dispose);
            if (ReferenceEquals(_slide, slide))
            {
                _slide = null;
            }
        });
    }

    private void Build() => Frozen(Rebuild);

    private void Rebuild()
    {
        var focus = (ActiveControl is { } active ? Deepest(active) : null)?.Tag as string;
        SuspendLayout();
        _canvas.SuspendLayout();
        foreach (var control in _canvas.Controls.Cast<Control>().Concat(_foot.Controls.Cast<Control>()).ToList())
        {
            control.Dispose();
        }

        _primary = null;
        _primaryAction = null;
        _dropZone = null;
        _y = Px(Edge);
        _canvas.Top = 0;
        _canvas.Width = Px(LogicalWidth);
        switch (_page)
        {
            case Page.Describe:
                BuildDescribe();
                break;
            case Page.Check:
                BuildCheck();
                break;
            case Page.GitHub:
                BuildGitHub();
                break;
            default:
                BuildSaved();
                break;
        }

        _canvas.Height = _y + Px(Edge);
        _canvas.ResumeLayout();
        Fit();
        ResumeLayout();
        if (focus is not null)
        {
            (FindField(focus) ?? _canvas.Controls.Cast<Control>().FirstOrDefault(control => control.Tag as string == focus))?.Focus();
        }
    }

    private static Control Deepest(Control control) =>
        control is ContainerControl { ActiveControl: { } inner } ? Deepest(inner) : control;

    private void Fit()
    {
        var frame = Height - ClientSize.Height;
        var most = Screen.FromControl(this).WorkingArea.Height - frame - Px(16);
        var height = Math.Min(_canvas.Height + Px(FootHeight), most);
        var from = ClientSize.Height;
        var fitting = ++_fitting;
        if (!Visible || !Motion.Enabled || from == height || ClientSize.Width != Px(LogicalWidth))
        {
            SetHeight(height);
            return;
        }

        SetHeight(from);
        Motion.Run(this, 240, progress =>
        {
            if (fitting == _fitting)
            {
                SetHeight((int)Math.Round(from + (height - from) * Motion.Glide(progress)));
            }
        });
    }

    private void SetHeight(int height)
    {
        ClientSize = new Size(Px(LogicalWidth), height);
        _viewport.Bounds = new Rectangle(0, 0, ClientSize.Width, height - Px(FootHeight));
        _foot.Bounds = new Rectangle(0, _viewport.Bottom, ClientSize.Width, Px(FootHeight));
        if (_slide is { IsDisposed: false } slide)
        {
            slide.Bounds = _viewport.Bounds;
        }

        if (Visible)
        {
            var area = Screen.FromControl(this).WorkingArea;
            Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
        }
    }

    private void BuildDescribe()
    {
        Text_("What went wrong?", _heading, NeonInput.Foreground);
        _y += Px(4);
        Text_(_crashedAt is { } crashed
            ? $"The crash record from {crashed.ToString("d MMMM, HH:mm", CultureInfo.InvariantCulture)} is included. Nothing is sent yet."
            : $"Snapshot saved at {_report.CapturedAt.ToString("HH:mm", CultureInfo.InvariantCulture)}. Nothing is sent yet.", _help, NeonInput.Muted);
        _y += Px(12);
        Field("title", "What went wrong?", _report.Title, ProblemReport.MaxTitle, text => _report.Title = text);

        NewGroup();
        Label("Details", optional: true);
        _y -= Px(4);
        Text_("What were you doing, and what did you expect instead?", _help, NeonInput.Muted);
        _y += Px(Gap);
        Field("details", "Details", _report.Details, 8000, text => _report.Details = text, 56);

        NewGroup();
        Label("How bad is it?");
        Chips("impact", ProblemReport.Impacts, _report.Impact, true, value => _report.Impact = value);

        NewGroup();
        Label("Pictures", optional: true);
        BuildFiles();

        if (_more)
        {
            NewGroup();
            Label("Where");
            Chips("area", ["Whole app", "System", "Quota", "Launcher", "Notes", "Focus"], _report.Area, true, value => _report.Area = value,
                [SettingsIcon.None, SettingsIcon.System, SettingsIcon.Quota, SettingsIcon.Launcher, SettingsIcon.Notes, SettingsIcon.Focus]);
            NewGroup();
            Label("How often");
            Chips("often", ProblemReport.Frequencies, _report.Frequency, true, value => _report.Frequency = value);
            NewGroup();
            Label("Contact", optional: true);
            _y -= Px(4);
            Text_("Email, Discord or GitHub name, for questions. Never put in a public issue.", _help, NeonInput.Muted);
            _y += Px(Gap);
            Field("contact", "Contact", _report.Contact, 200, text => _report.Contact = text);
        }

        FootLink(_more ? "Fewer details" : "Add more details", ToggleMore);
        Primary("Continue", () => Go(Page.Check, 1));
        _primary!.Enabled = _report.Ready;
    }

    private void ToggleMore()
    {
        _more = !_more;
        Build();
    }

    private void BuildFiles()
    {
        var add = new ReportButton("Add picture", false) { Enabled = _report.Files.Count < ProblemReport.MaxFiles, Tag = "add", BackColor = Color.Transparent };
        _dropZone = new ReportDropZone { Font = _help };
        Place(_dropZone, Px(Edge), Px(LogicalWidth - 2 * Edge), 56);
        add.Font = _body;
        add.Bounds = new Rectangle(Px(12), Px(12), Wide(add), Px(ControlHeight));
        add.Click += (_, _) => Browse();
        _dropZone.TextLeft = add.Right + Px(12);
        _dropZone.Controls.Add(add);
        _y += Px(56);
        for (var index = 0; index < _report.Files.Count; index++)
        {
            var file = _report.Files[index];
            var row = index;
            _y += Px(Gap);
            var thumbnail = new ReportThumbnail(file.Thumbnail) { Font = _help };
            Place(thumbnail, Px(Edge), Px(48), ControlHeight);
            var caption = NewField($"caption{row}", $"Caption for file {row + 1}", file.Caption, 200, text => file.Caption = text);
            caption.Box.PlaceholderText = "Add a caption";
            Place(caption, Px(Edge + 48 + Gap), Px(LogicalWidth - 2 * Edge - 48 - 32 - 2 * Gap), ControlHeight);
            var remove = new ReportRemove($"Remove file {row + 1}");
            Place(remove, Px(LogicalWidth - Edge - 32), Px(32), ControlHeight);
            remove.Click += (_, _) =>
            {
                file.Thumbnail?.Dispose();
                _report.Files.Remove(file);
                _error = null;
                SoundRequested?.Invoke(SoundCue.Click);
                Build();
            };
            _y += Px(ControlHeight);
        }

        if (_error is not null)
        {
            _y += Px(Gap);
            var message = Text_(_error, _help, NeonInput.Warning);
            message.AccessibleRole = AccessibleRole.Alert;
        }
    }

    private void BuildCheck()
    {
        var included = _report.Sections.Count(section => _report.Includes(section.Title));
        Text_("Check and send", _heading, NeonInput.Foreground);
        _y += Px(4);
        var files = _report.Files.Count;
        Text_($"Your text{(files > 0 ? $", {files} file{(files > 1 ? "s" : "")}" : "")} and {included} section{(included == 1 ? "" : "s")}. Nothing is sent yet.", _help, NeonInput.Muted);

        NewGroup();
        Label("What is included");
        _y -= Px(4);
        Text_("Never included: notes, Launcher items, accounts, your user name.", _help, NeonInput.Muted);
        _y += Px(Gap);
        var column = Px((LogicalWidth - 2 * Edge - 32) / 2f);
        for (var index = 0; index < _report.Sections.Count; index++)
        {
            var section = _report.Sections[index];
            var left = Px(Edge) + (index % 2) * (column + Px(32));
            var view = new ReportLink(_shown == section.Title ? "Hide" : "View") { Font = _help, AccessibleName = $"View {section.Title}", Tag = $"view{section.Title}" };
            var viewWidth = Px(36);
            var check = new ReportCheck(section.Title, _report.Includes(section.Title)) { Font = _body, Tag = $"check{section.Title}" };
            Place(check, left, column - viewWidth - Px(8), ControlHeight);
            check.Click += (_, _) =>
            {
                if (!(check.Selected ? _report.LeftOut.Remove(section.Title) : _report.LeftOut.Add(section.Title)))
                {
                    return;
                }

                SoundRequested?.Invoke(SoundCue.Click);
            };
            Place(view, left + column - viewWidth, viewWidth, ControlHeight);
            view.Click += (_, _) =>
            {
                _shown = _shown == section.Title ? null : section.Title;
                SoundRequested?.Invoke(SoundCue.Click);
                Build();
            };
            if (index % 2 == 1 || index == _report.Sections.Count - 1)
            {
                _y += Px(ControlHeight);
            }
        }

        if (_report.Sections.FirstOrDefault(section => section.Title == _shown) is { } shown)
        {
            _y += Px(Gap);
            var field = new NeonField(shown.TextFor(_report.AppNames).ReplaceLineEndings("\r\n"), multiline: true) { BackColor = NeonInput.Background };
            field.Box.ReadOnly = true;
            field.Box.Font = _mono;
            field.Box.ScrollBars = ScrollBars.Vertical;
            field.Box.HandleCreated += (_, _) => SetWindowTheme(field.Box.Handle, "DarkMode_Explorer", null);
            field.Box.AccessibleName = shown.Title;
            Place(field, Px(Edge), Px(LogicalWidth - 2 * Edge), 150);
            _y += Px(150);
            if (shown.WithNames is not null)
            {
                _y += Px(Gap);
                var names = new ReportCheck("Show names of other apps", _report.AppNames) { Font = _body, Tag = "names" };
                Place(names, Px(Edge), Px(300), ControlHeight);
                names.Click += (_, _) =>
                {
                    _report.AppNames = names.Selected;
                    field.Box.Text = shown.TextFor(_report.AppNames).ReplaceLineEndings("\r\n");
                    SoundRequested?.Invoke(SoundCue.Click);
                };
                _y += Px(ControlHeight);
            }
        }

        NewGroup();
        Label("Where should it go?");
        Destination("Open GitHub issue", "Public.", "Needs a GitHub account. You finish it there.", true, OpenGitHub);
        _y += Px(Gap);
        Destination("Save as file", null, "Stays on this PC until you share it.", false, SaveFile);
        if (_error is not null)
        {
            _y += Px(Gap);
            Text_(_error, _help, NeonInput.Warning).AccessibleRole = AccessibleRole.Alert;
        }

        _primaryAction = OpenGitHub;
        FootButton("Back", () =>
        {
            _error = null;
            Go(Page.Describe, -1);
        }, left: true);
    }

    private void BuildGitHub()
    {
        Text_("Two steps left on GitHub", _heading, NeonInput.Foreground);
        _y += Px(4);
        Text_(_error ?? "Your browser and the report folder are open.", _help, _error is null ? NeonInput.Muted : NeonInput.Warning);
        NewGroup();
        Step("✓", "Report saved and GitHub form filled in", Path.GetFileName(_savedPath));
        Step("1", "Drag the file into \"Report file\"", null);
        Step("2", "Press Create on GitHub. Anyone can read it.", null);
        _y -= Px(16);
        Primary("Done", Close);
        FootButton("Open GitHub again", OpenIssuePage);
        FootButton("Show file", ShowFile);
    }

    private void BuildSaved()
    {
        var mark = new ReportMark(null);
        Place(mark, Px(Edge), Px(32), 32);
        mark.DrawPulse();
        _y += Px(32 + Gap);
        Text_("Report saved", _heading, NeonInput.Foreground);
        _y += Px(4);
        Text_($"{Path.GetFileName(_savedPath)}. Nothing has been sent.", _help, NeonInput.Muted);
        var thanks = Text_("Whenever you share it, thank you", _help, NeonInput.Muted);
        var emoji = new PictureBox { Image = _thanks, SizeMode = PictureBoxSizeMode.Zoom };
        _canvas.Controls.Add(emoji);
        emoji.Bounds = new Rectangle(thanks.Right + Px(2), thanks.Top + (thanks.Height - Px(16)) / 2, Px(16), Px(16));
        Primary("Done", Close);
        FootButton("Show in Explorer", ShowFile);
    }

    // ---- pieces ----

    private void NewGroup() => _y += Px(Group);

    private void Place(Control control, int left, int width, int height)
    {
        _canvas.Controls.Add(control);
        control.Bounds = new Rectangle(left, _y, width, Px(height));
        if (control is ReportButton)
        {
            control.Font = _body;
        }
    }

    private int Wide(Control control) => TextRenderer.MeasureText(control.Text, _body).Width + Px(28);

    private Label Text_(string text, Font font, Color color)
    {
        var label = new Label
        {
            Text = text,
            Font = font,
            ForeColor = color,
            AutoSize = true,
            UseMnemonic = false,
            Margin = Padding.Empty,
            MaximumSize = new Size(Px(LogicalWidth - 2 * Edge), 0)
        };
        _canvas.Controls.Add(label);
        label.Location = new Point(Px(Edge) - (int)Math.Round(font.Size * 0.27f), _y);
        _y += label.Height;
        return label;
    }

    private void Label(string text, bool optional = false)
    {
        var label = Text_(text, _bold, NeonInput.Foreground);
        if (optional)
        {
            var note = new Label { Text = "optional", Font = _help, ForeColor = NeonInput.Muted, AutoSize = true };
            _canvas.Controls.Add(note);
            note.Location = new Point(label.Right, label.Bottom - note.Height - Px(1));
        }

        _y += Px(Gap);
    }

    private NeonField NewField(string tag, string name, string text, int limit, Action<string> changed, bool multiline = false)
    {
        var field = new NeonField(text.ReplaceLineEndings("\r\n"), multiline) { BackColor = NeonInput.Background, Tag = tag };
        field.Box.Font = _body;
        field.Box.MaxLength = limit;
        field.Box.Tag = tag;
        field.Box.AccessibleName = name;
        field.Box.TextChanged += (_, _) =>
        {
            changed(field.Box.Text);
            if (_primary is not null && _page == Page.Describe)
            {
                _primary.Enabled = _report.Ready;
            }
        };
        field.Box.Enter += (_, _) => Reveal(field);
        return field;
    }

    private void Field(string tag, string name, string text, int limit, Action<string> changed, int height = ControlHeight)
    {
        var field = NewField(tag, name, text, limit, changed, height > ControlHeight);
        Place(field, Px(Edge), Px(LogicalWidth - 2 * Edge), height);
        _y += Px(height);
    }

    private TextBox? FindField(string tag) => _canvas.Controls.OfType<NeonField>().FirstOrDefault(field => field.Tag as string == tag)?.Box;

    private void Chips(string tag, string[] names, int selected, bool canClear, Action<int> choose, SettingsIcon[]? icons = null)
    {
        var chips = new List<ReportChip>();
        var x = Px(Edge);
        for (var index = 0; index < names.Length; index++)
        {
            var value = index;
            var chip = new ReportChip(names[index], index == selected, icons?[index] ?? SettingsIcon.None) { Font = _body, Tag = $"{tag}{index}" };
            // Chips with icons sit closer, so the row of pulses still fits the window.
            Place(chip, x, Wide(chip) + (icons?[index] > SettingsIcon.None ? Px(9) : 0), ControlHeight);
            x = chip.Right + Px(icons is null ? Gap : 6);
            chips.Add(chip);
            chip.Click += (_, _) =>
            {
                var clear = canClear && chip.Selected;
                foreach (var other in chips)
                {
                    other.Selected = !clear && ReferenceEquals(other, chip);
                }

                choose(clear ? -1 : value);
                SoundRequested?.Invoke(SoundCue.Click);
            };
        }

        _y += Px(ControlHeight);
    }

    private void Destination(string text, string? warning, string meaning, bool main, Action go)
    {
        var card = new ReportDestination(text, warning, meaning, main) { HelpFont = _help, BoldFont = _bold, Tag = text };
        Place(card, Px(Edge), Px(LogicalWidth - 2 * Edge), 60);
        card.Click += (_, _) =>
        {
            SoundRequested?.Invoke(SoundCue.Click);
            go();
        };
        _y += Px(60);
    }

    private void Step(string mark, string text, string? detail)
    {
        var circle = new ReportMark(mark) { Font = _help };
        Place(circle, Px(Edge), Px(24), 24);
        var label = new Label { Text = text, Font = _body, ForeColor = NeonInput.Foreground, AutoSize = true, UseMnemonic = false };
        _canvas.Controls.Add(label);
        label.Location = new Point(Px(Edge + 24 + 9), _y + (Px(24) - label.Height) / 2);
        _y += Px(24);
        if (detail is not null)
        {
            var small = new Label { Text = detail, Font = _help, ForeColor = NeonInput.Muted, AutoSize = true, UseMnemonic = false };
            _canvas.Controls.Add(small);
            small.Location = new Point(label.Left, _y);
            _y += small.Height;
        }

        _y += Px(16);
    }

    private ReportButton FootButton(string text, Action click, bool primary = false, bool left = false)
    {
        var button = new ReportButton(text, primary) { Font = primary ? _bold : _body };
        var right = _foot.Controls.Cast<Control>().OfType<ReportButton>().Select(control => control.Left - Px(Gap)).DefaultIfEmpty(Px(LogicalWidth - Edge)).Min();
        var width = Wide(button) + (primary ? Px(8) : 0);
        _foot.Controls.Add(button);
        button.Bounds = new Rectangle(left ? Px(Edge) : right - width, Px(16), width, Px(ControlHeight));
        button.Click += (_, _) =>
        {
            SoundRequested?.Invoke(SoundCue.Click);
            click();
        };
        return button;
    }

    private void Primary(string text, Action click)
    {
        _primary = FootButton(text, click, primary: true);
        _primaryAction = click;
    }

    private void FootLink(string text, Action click)
    {
        var link = new ReportLink(text) { Font = _body };
        _foot.Controls.Add(link);
        link.Bounds = new Rectangle(Px(Edge), Px(16), TextRenderer.MeasureText(text, _body).Width + Px(4), Px(ControlHeight));
        link.Click += (_, _) =>
        {
            SoundRequested?.Invoke(SoundCue.Click);
            click();
        };
    }

    // ---- input ----

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                Close();
                return true;
            case Keys.Control | Keys.Enter when _primaryAction is not null && _primary?.Enabled != false:
                _primaryAction();
                return true;
            case Keys.Control | Keys.V when _page == Page.Describe && PasteFiles():
                return true;
        }

        return base.ProcessCmdKey(ref message, keyData);
    }

    // Text on the clipboard wins while a text box has the focus, since copied cells and web text also carry a picture.
    private bool PasteFiles()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                AddFiles(Clipboard.GetFileDropList().Cast<string>());
                return true;
            }

            if ((Clipboard.ContainsText() && Deepest(this) is TextBox) || !Clipboard.ContainsImage() || Clipboard.GetImage() is not { } image)
            {
                return false;
            }

            using (image)
            {
                _error = _report.Add("Picture", image);
            }

            AfterAdd();
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    private void Browse()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Add a picture or text file",
            Filter = "Pictures and text|*.png;*.jpg;*.jpeg;*.bmp;*.txt;*.log",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            AddFiles(dialog.FileNames);
        }
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        _error = null;
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            string? problem;
            try
            {
                problem = new FileInfo(path).Length > ProblemReport.MaxFileBytes
                    ? $"{name} was not added: it is larger than 10 MB."
                    : _report.Add(name, File.ReadAllBytes(path));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problem = $"{name} was not added: it could not be read.";
            }

            _error ??= problem;
        }

        AfterAdd();
    }

    private void AfterAdd()
    {
        SoundRequested?.Invoke(_error is null ? SoundCue.Success : SoundCue.Failure);
        Frozen(() =>
        {
            Rebuild();
            if (_error is not null || _report.Files.Count == 0)
            {
                return;
            }

            var row = _canvas.Controls.OfType<ReportThumbnail>().Last();
            var parts = _canvas.Controls.Cast<Control>().Where(control => control.Top == row.Top).Select(control => (Control: control, control.Left)).ToList();
            Motion.Run(_canvas, 280, progress =>
            {
                foreach (var part in parts.Where(part => !part.Control.IsDisposed))
                {
                    part.Control.Left = part.Left - (int)Math.Round(Px(40) * (1 - Motion.Spring(progress)));
                }
            });
        });
    }

    protected override void OnDragEnter(DragEventArgs args)
    {
        base.OnDragEnter(args);
        args.Effect = _page == Page.Describe && args.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        _dropZone?.Light(args.Effect == DragDropEffects.Copy);
        if (args.Effect == DragDropEffects.Copy && _dropZone is not null)
        {
            Reveal(_dropZone);
        }
    }

    protected override void OnDragLeave(EventArgs args)
    {
        base.OnDragLeave(args);
        _dropZone?.Light(false);
    }

    protected override void OnDragDrop(DragEventArgs args)
    {
        base.OnDragDrop(args);
        _dropZone?.Light(false);
        if (_page == Page.Describe && args.Data?.GetData(DataFormats.FileDrop) is string[] paths)
        {
            AddFiles(paths);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs args)
    {
        base.OnMouseWheel(args);
        ScrollTo(_canvas.Top + args.Delta * Px(48) / 120);
    }

    private void ScrollTo(int top) => _canvas.Top = Math.Clamp(top, Math.Min(0, _viewport.Height - _canvas.Height), 0);

    private void Reveal(Control control)
    {
        var top = control.Top + _canvas.Top;
        if (top < Px(Gap))
        {
            ScrollTo(Px(Gap) - control.Top);
        }
        else if (top + control.Height > _viewport.Height - Px(Gap))
        {
            ScrollTo(_viewport.Height - Px(Gap) - control.Height - control.Top);
        }
    }

    // ---- where it goes ----

    private static string ReportFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon", "reports");

    private void OpenGitHub()
    {
        _error = null;
        try
        {
            _savedPath = _report.SaveForGitHub(ReportFolder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Fail("Could not save the report file. Your report is still here.");
            return;
        }

        ShowFile();
        OpenIssuePage();
        Go(Page.GitHub, 1);
    }

    private void OpenIssuePage()
    {
        var url = _report.IssueUrl(UpdateChecker.RepositoryUrl, _version);
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            _error = null;
        }
        catch
        {
            _error = "Could not open the browser. The report file is saved.";
            SoundRequested?.Invoke(SoundCue.Failure);
        }
    }

    private void SaveFile()
    {
        _error = null;
        using var dialog = new SaveFileDialog
        {
            Title = "Save report",
            FileName = _report.FileName(),
            Filter = "Report|*.zip",
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            _report.SaveTo(dialog.FileName, contact: true);
            _savedPath = dialog.FileName;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Fail("Could not save there. Your report is still here.");
            return;
        }

        SoundRequested?.Invoke(SoundCue.Success);
        Go(Page.Saved, 1);
    }

    private void Fail(string message)
    {
        _error = message;
        SoundRequested?.Invoke(SoundCue.Failure);
        Build();
    }

    private void ShowFile()
    {
        try
        {
            Process.Start("explorer.exe", $"/select,\"{_savedPath}\"");
        }
        catch
        {
            SoundRequested?.Invoke(SoundCue.Failure);
        }
    }

    // ---- rendering ----

    private static Bitmap Snapshot(Control control)
    {
        var bitmap = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height));
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(NeonInput.Background);
        DrawChildren(graphics, control, Point.Empty);
        return bitmap;
    }

    private static void DrawChildren(Graphics graphics, Control parent, Point offset)
    {
        foreach (var control in parent.Controls.Cast<Control>().Reverse())
        {
            if (!control.Visible || control.Width <= 0 || control.Height <= 0)
            {
                continue;
            }

            var at = new Point(offset.X + control.Left, offset.Y + control.Top);
            if (control is Panel and not NeonField)
            {
                DrawChildren(graphics, control, at);
                continue;
            }

            using var part = new Bitmap(control.Width, control.Height);
            control.DrawToBitmap(part, new Rectangle(Point.Empty, control.Size));
            graphics.DrawImage(part, at);
        }
    }

    internal void SavePreview(string path, string state)
    {
        using var still = Motion.Off();
        UseSnapshot(SampleSections, new DateTime(2026, 12, 3, 18, 42, 7));
        if (!state.Equals("empty", StringComparison.OrdinalIgnoreCase))
        {
            _report.Title = "Notes pulse stays hidden on the second monitor";
            _report.Details = "After I unplug the first monitor the Notes tab is gone. I expected it to move to the other one.";
            _report.Impact = 1;
            _report.Area = 4;
            using var sample = new Bitmap(120, 80);
            using (var graphics = Graphics.FromImage(sample))
            {
                graphics.Clear(Color.FromArgb(34, 65, 75));
            }

            _report.Add("sample.png", sample);
            _report.Add("sample.png", sample);
            _report.Files[0].Caption = "The tab should be here";
        }

        switch (state.ToLowerInvariant())
        {
            case "more":
                _more = true;
                break;
            case "crash":
                _report.Title = "Crash in NotesPulseForm.DrawRow";
                _report.Details = "";
                _report.Impact = 0;
                _report.Files.Clear();
                _crashedAt = new DateTime(2026, 12, 2, 22, 14, 0);
                break;
            case "drop":
                _report.Files.RemoveAt(1);
                break;
            case "refused":
                _error = "clip.mp4 was not added: videos are not supported yet.";
                break;
            case "check":
                _page = Page.Check;
                break;
            case "text":
                _page = Page.Check;
                _shown = "Pulses";
                break;
            case "github":
                _page = Page.GitHub;
                _savedPath = _report.FileName();
                break;
            case "saved":
                _page = Page.Saved;
                _savedPath = _report.FileName();
                break;
        }

        Location = new Point(-32000, -32000);
        Opacity = 0;
        Show();
        Build();
        ActiveControl = null;
        if (state.Equals("drop", StringComparison.OrdinalIgnoreCase))
        {
            _dropZone?.Light(true);
        }

        Application.DoEvents();
        using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(BackColor);
            DrawChildren(graphics, this, Point.Empty);
        }

        bitmap.Save(path);
        CloseForExit();
    }

    private static IReadOnlyList<DiagnosticSection> SampleSections { get; } =
    [
        new("App", "NeonMon 0.14.0"),
        new("Windows and PC", "Windows 11 build 26200"),
        new("Monitors", "DISPLAY1 (primary) bounds 0,0 2560x1440 scale 100%"),
        new("Pulses", "foreground another app\nSystem pulse: enabled True visible True state Hidden dpi 96\nNotes pulse: enabled True visible True state Hidden dpi 120\n  under another app topmost covering 15x140", "foreground example"),
        new("Quota and CLI", "Codex: found Npm, data none"),
        new("Health", "private 36 MB"),
        new("Settings", "all default"),
        new("Recent events", "none")
    ];

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var file in _report.Files)
            {
                file.Thumbnail?.Dispose();
            }

            _fonts.ForEach(font => font.Dispose());
        }

        base.Dispose(disposing);
    }

    private const int SnapshotCommand = 0x1010;

    [DllImport("user32.dll")]
    private static extern nint GetSystemMenu(nint window, bool revert);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nint id, string? text);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(nint window, nint rectangle, nint region, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(nint window, string app, string? ids);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
