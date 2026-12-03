using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using NeonMon.Services;

namespace NeonMon.UI;

internal static class NeonInput
{
    public static readonly Color Background = Color.FromArgb(10, 21, 26);
    public static readonly Color Field = Color.FromArgb(6, 17, 26);
    public static readonly Color Foreground = Color.FromArgb(224, 246, 249);
    public static readonly Color Muted = Color.FromArgb(104, 147, 157);
    public static readonly Color Cyan = Color.FromArgb(49, 247, 210);
    public static readonly Color Ice = Color.FromArgb(117, 241, 255);
    public static readonly Color Warning = Color.FromArgb(255, 173, 84);
    public static readonly Color Line = Color.FromArgb(90, 75, 226, 246);

    public static GraphicsPath Rounded(RectangleF rectangle, float radius)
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

    // Pixel fonts follow the window's own monitor; point sizes would follow the primary monitor's DPI.
    public static Font CreateFont(Control control, float points, FontStyle style = FontStyle.Regular) =>
        new("Segoe UI", points * control.DeviceDpi / 72f, style, GraphicsUnit.Pixel);
}

// A borderless text box inside a rounded outline that turns cyan while it has focus.
internal sealed class NeonField : Panel
{
    public NeonField(string text, bool multiline = false)
    {
        DoubleBuffered = true;
        BackColor = NeonInput.Background;
        Box = new TextBox
        {
            Text = text,
            BorderStyle = BorderStyle.None,
            BackColor = NeonInput.Field,
            ForeColor = NeonInput.Foreground,
            MaxLength = 2048,
            Multiline = multiline
        };
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Controls.Add(Box);
    }

    public TextBox Box { get; }

    protected override void OnLayout(LayoutEventArgs args)
    {
        base.OnLayout(args);
        var padX = (int)Math.Round(9 * DeviceDpi / 96f);
        if (Box.Multiline)
        {
            var padY = (int)Math.Round(7 * DeviceDpi / 96f);
            // A multiline text box insets its text by a few pixels of its own.
            var inset = (int)Math.Round(4 * DeviceDpi / 96f);
            Box.Bounds = new Rectangle(padX - inset, padY, Width - 2 * (padX - inset), Height - 2 * padY);
            return;
        }

        Box.Width = Width - 2 * padX;
        Box.Location = new Point(padX, (Height - Box.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var scale = DeviceDpi / 96f;
        using var path = NeonInput.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 6 * scale);
        using var fill = new SolidBrush(NeonInput.Field);
        graphics.FillPath(fill, path);
        using var pen = new Pen(Box.Focused ? NeonInput.Cyan : NeonInput.Line, Math.Max(1f, scale));
        graphics.DrawPath(pen, path);
    }
}

// A rounded outline button that lights up on hover and press, like the buttons in Settings.
internal sealed class NeonButton : Control, IButtonControl
{
    private readonly bool _primary;
    private bool _hover;
    private bool _pressed;

    public NeonButton(string text, bool primary)
    {
        Text = text;
        _primary = primary;
        DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        BackColor = NeonInput.Background;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public DialogResult DialogResult { get; set; }

    public void NotifyDefault(bool value)
    {
    }

    public void PerformClick() => OnClick(EventArgs.Empty);

    protected override void OnClick(EventArgs args)
    {
        base.OnClick(args);
        if (DialogResult != DialogResult.None && FindForm() is { } form)
        {
            form.DialogResult = DialogResult;
        }
    }

    protected override void OnMouseEnter(EventArgs args)
    {
        base.OnMouseEnter(args);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        base.OnMouseLeave(args);
        _hover = _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs args)
    {
        base.OnMouseDown(args);
        _pressed = args.Button == MouseButtons.Left;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs args)
    {
        base.OnMouseUp(args);
        _pressed = false;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs args)
    {
        base.OnGotFocus(args);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs args)
    {
        base.OnLostFocus(args);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyUp(KeyEventArgs args)
    {
        base.OnKeyUp(args);
        if (args.KeyCode is Keys.Enter or Keys.Space)
        {
            PerformClick();
        }
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        var graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var scale = DeviceDpi / 96f;
        var accent = _primary ? NeonInput.Cyan : NeonInput.Muted;
        using var path = NeonInput.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 6 * scale);
        if (_hover || _pressed)
        {
            using var fill = new SolidBrush(Color.FromArgb(_pressed ? 60 : 30, accent));
            graphics.FillPath(fill, path);
        }

        using var pen = new Pen(Color.FromArgb(_hover || Focused ? 230 : 130, accent), Math.Max(1f, scale));
        graphics.DrawPath(pen, path);
        TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, _primary ? NeonInput.Ice : NeonInput.Foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

// A dialog for typing a link and its name, or a new name. Its fields are real text boxes, so Paste and undo work as usual.
internal sealed class LauncherLinkDialog : Form
{
    private readonly NeonField? _address;
    private readonly NeonField _name;
    private readonly Label _title;
    private readonly Label? _addressCaption;
    private readonly Label _nameCaption;
    private readonly Label _error;
    private readonly NeonButton _save;
    private readonly NeonButton _cancel;
    private bool _nameEdited;
    private bool _settingName;

    public LauncherLinkDialog(string title, string? address, string name, Icon icon)
    {
        Text = title;
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = NeonInput.Background;
        ForeColor = NeonInput.Foreground;

        _title = new Label { Text = title, AutoSize = true, ForeColor = NeonInput.Foreground };
        Controls.Add(_title);
        if (address is not null)
        {
            _addressCaption = Caption("Address (web or app link)");
            _address = new NeonField(address);
            Controls.Add(_addressCaption);
            Controls.Add(_address);
        }

        _nameCaption = Caption("Name");
        _name = new NeonField(name);
        _error = new Label { AutoSize = true, ForeColor = NeonInput.Warning };
        _save = new NeonButton(address is null ? "Rename" : "Add", primary: true);
        _cancel = new NeonButton("Cancel", primary: false) { DialogResult = DialogResult.Cancel };
        _save.Click += (_, _) => Accept();
        Controls.AddRange([_nameCaption, _name, _error, _cancel, _save]);
        AcceptButton = _save;
        CancelButton = _cancel;

        if (_address is not null)
        {
            _address.Box.TextChanged += (_, _) =>
            {
                if (!_nameEdited && LauncherTargets.TryNormalize(_address.Box.Text, out var target) && LauncherTargets.IsLink(target, out _))
                {
                    _settingName = true;
                    _name.Box.Text = LauncherTargets.DefaultName(target);
                    _settingName = false;
                }
            };
            _name.Box.TextChanged += (_, _) => _nameEdited |= !_settingName;
        }

        Shown += (_, _) =>
        {
            Activate();
            var first = (_address ?? _name).Box;
            first.Focus();
            first.SelectAll();
        };
    }

    internal string Target { get; private set; } = "";

    internal void SavePreview(string path, string? error)
    {
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        Opacity = 0;
        Show();
        _error.Text = error ?? "";
        Application.DoEvents();
        using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(BackColor);
        }

        foreach (Control control in Controls)
        {
            if (control.Width <= 0 || control.Height <= 0)
            {
                continue;
            }

            using var part = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height));
            control.DrawToBitmap(part, new Rectangle(Point.Empty, control.Size));
            using var graphics = Graphics.FromImage(bitmap);
            graphics.DrawImage(part, control.Location);
        }

        bitmap.Save(path);
        Close();
    }

    internal string EntryName => _name.Box.Text.Trim();

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        var dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        ApplyLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs args)
    {
        base.OnDpiChanged(args);
        ApplyLayout();
    }

    // Laid out by hand on a 4 px grid, the way the mockup spaces it: 16 px inset, 6 px under captions, 12 px between groups.
    private void ApplyLayout()
    {
        var scale = DeviceDpi / 96f;
        int Px(float value) => (int)Math.Round(value * scale);
        var previous = Font;
        Font = NeonInput.CreateFont(this, 9f);
        if (!ReferenceEquals(previous, DefaultFont))
        {
            previous.Dispose();
        }

        _title.Font = NeonInput.CreateFont(this, 9.5f, FontStyle.Bold);
        var width = Px(340);
        var left = Px(16);
        var y = Px(14);
        _title.Location = new Point(left, y);
        y += _title.PreferredHeight + Px(10);
        foreach (var (caption, field) in new[] { (_addressCaption, _address), (_nameCaption, _name) })
        {
            if (caption is null || field is null)
            {
                continue;
            }

            caption.Location = new Point(left, y);
            y += caption.PreferredHeight + Px(6);
            field.Box.Font = NeonInput.CreateFont(this, 9f);
            field.Bounds = new Rectangle(left, y, width, field.Box.PreferredHeight + Px(14));
            y += field.Height + Px(12);
        }

        _error.Location = new Point(left, y - Px(6));
        y += _error.PreferredHeight + Px(4);
        var buttonHeight = Px(28);
        foreach (var button in new[] { _save, _cancel })
        {
            button.Font = Font;
            button.Size = new Size(TextRenderer.MeasureText(button.Text, Font).Width + Px(32), buttonHeight);
        }

        _save.Location = new Point(left + width - _save.Width, y);
        _cancel.Location = new Point(_save.Left - Px(8) - _cancel.Width, y);
        ClientSize = new Size(width + 2 * left, y + buttonHeight + Px(16));
    }

    private void Accept()
    {
        if (_address is not null)
        {
            if (!LauncherTargets.TryNormalize(_address.Box.Text, out var target) || !LauncherTargets.IsLink(target, out _))
            {
                _error.Text = "Enter a full link, like https://example.com or ms-settings:.";
                return;
            }

            Target = target;
        }

        if (EntryName.Length == 0)
        {
            _error.Text = "Enter a name.";
            return;
        }

        DialogResult = DialogResult.OK;
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, ForeColor = NeonInput.Muted };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
