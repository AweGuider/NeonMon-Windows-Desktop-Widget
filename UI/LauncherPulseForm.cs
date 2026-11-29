using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using NeonMon.Models;
using NeonMon.Services;

namespace NeonMon.UI;

// A grid of quick-launch tiles. While hidden it only draws a dot per entry; icons and target checks run when Peek or
// Open shows, or when an entry changes, on a background STA thread.
internal sealed class LauncherPulseForm : WidgetForm
{
    private const int LabelTile = 72;
    private const int IconTile = 56;
    private const int Gap = 8;
    private const int Inset = 14;
    private const int BodyTop = 42;
    private const int PeekTiles = 3;
    private int PeekIcon => IsHorizontal ? 24 : 36;

    private int PeekThickness => IsHorizontal ? 38 : 54;
    private const int PeekGap = 12;
    private const int MaxMarks = 10;
    private const int DragZoneDepth = 48;
    private const int TileIcon = 32;
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(6);

    private readonly LauncherSettings _settings;
    private readonly Dictionary<string, Resolved> _resolved = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _resolving = new(StringComparer.OrdinalIgnoreCase);

    // Revealing re-checks whether targets still exist, but not again within RecheckInterval, so quick repeated peeks
    // do not each start a worker thread.
    private const long RecheckInterval = 30_000;
    private readonly Dictionary<string, long> _checkedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(Bitmap Icon, Size Size), Bitmap> _scaledIcons = [];
    private readonly System.Windows.Forms.Timer _dragOpenTimer = new() { Interval = 450 };
    private readonly System.Windows.Forms.Timer _undoTimer = new();
    private bool _sample;
    private int _hoverIndex = -1;
    private int _pressIndex = -1;
    private int _dragIndex = -1;
    private int _slotIndex = -1;
    private Point _dragPoint;
    private bool _externalDrag;
    private bool _externalFull;
    private (LauncherEntry Entry, int Index)? _undo;
    private Rectangle _undoHitArea;
    private OverlayTextBox? _renameBox;
    private int _renameIndex = -1;

    private sealed record Resolved(Bitmap? Icon, bool Available, int Pixels);

    public LauncherPulseForm(LauncherSettings settings, Action saveSettings) : base(settings, saveSettings)
    {
        _settings = settings;
        AllowDrop = true;
        _dragOpenTimer.Tick += (_, _) =>
        {
            _dragOpenTimer.Stop();
            if (_externalDrag && State != RevealState.Open)
            {
                SetRevealState(RevealState.Open);
            }
        };
        _undoTimer.Tick += (_, _) => ClearUndo();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ContextMenuStrip? PulseMenu { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ContextMenuStrip? TileMenu { get; set; }

    // The tile the tile menu was opened on.
    internal int MenuTileIndex { get; private set; } = -1;

    internal event Action? EntriesChanged;

    protected override string Title => "LAUNCHER";

    // A narrow pulse (Small with labels off) keeps only the live dot, so the header fits the tiles.
    private bool CompactHeader => GetLogicalOpenSize(_settings.Size).Width < 340;

    protected override void DrawTitle(Graphics graphics)
    {
        if (!CompactHeader)
        {
            base.DrawTitle(graphics);
            return;
        }

        using var live = new SolidBrush(Cyan);
        graphics.FillEllipse(live, 12 * DpiScale, 10 * DpiScale, 6 * DpiScale, 6 * DpiScale);
    }

    // While a mouse button is held near the tab (a file drag, not a window being moved), the zone grows to twice the
    // tab's length and reaches further toward the screen centre, and reaching it opens the pulse with its drop zone.
    protected override Rectangle GetHiddenHoverBounds(Rectangle tabZone)
    {
        _dragZoneActive = Visible && (GetAsyncKeyState(LeftButton) & 0x8000) != 0 && !WindowBeingMoved();
        if (!_dragZoneActive)
        {
            return tabZone;
        }

        var depth = (int)Math.Round(DragZoneDepth * DpiScale);
        var zone = tabZone;
        if (IsHorizontal)
        {
            zone.Inflate(tabZone.Width / 2, 0);
            zone = Settings.DockEdge == DockEdge.Top ? zone with { Height = zone.Height + depth } : zone with { Y = zone.Y - depth, Height = zone.Height + depth };
        }
        else
        {
            zone.Inflate(0, tabZone.Height / 2);
            zone = Settings.DockEdge == DockEdge.Left ? zone with { Width = zone.Width + depth } : zone with { X = zone.X - depth, Width = zone.Width + depth };
        }

        return zone;
    }

    protected override RevealState HiddenRevealTarget => _dragZoneActive ? RevealState.Open : RevealState.Peek;

    private static bool WindowBeingMoved()
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        const int inMoveSize = 0x2;
        return GetGUIThreadInfo(0, ref info) && (info.Flags & inMoveSize) != 0;
    }

    private const int LeftButton = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public int Flags;
        public nint Active;
        public nint Focus;
        public nint Capture;
        public nint MenuOwner;
        public nint MoveSize;
        public nint Caret;
        public Rectangle CaretRect;
    }

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(int thread, ref GuiThreadInfo info);

    private List<LauncherEntry> Entries => _settings.Entries;

    private int TileSize => _settings.TileLabels ? LabelTile : IconTile;

    private int Columns => LauncherSettings.Columns(_settings.Size);

    private int Capacity => LauncherSettings.Capacity(_settings.Size);

    private bool ListFull => Entries.Count >= LauncherSettings.MaxEntries;

    private bool _dragZoneActive;

    private int ShownCount => Math.Min(Entries.Count, Capacity);

    private float DpiScale => DeviceDpi / 96f;

    protected override bool HoldsOpen => _externalDrag || _dragIndex >= 0 || _renameBox is { IsDisposed: false };

    // Renders use Windows stock icons with fixed availability, so previews never touch real targets.
    internal void UseSample(IReadOnlyList<LauncherTile> tiles)
    {
        _sample = true;
        Entries.Clear();
        _resolved.Clear();
        foreach (var tile in tiles)
        {
            Entries.Add(new LauncherEntry { Name = tile.Name, Target = tile.Target });
            _resolved[tile.Target] = new Resolved(tile.Icon, tile.Available, 0);
        }
    }

    // The list changed: drop what no entry uses any more and look up any new targets.
    internal void RefreshEntries()
    {
        foreach (var target in _resolved.Keys.Where(target => !Entries.Any(entry => entry.Target.Equals(target, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            if (_resolved[target].Icon is { } icon)
            {
                ForgetScaled(icon);
                icon.Dispose();
            }

            _resolved.Remove(target);
            _checkedAt.Remove(target);
        }

        ContentSizeChanged();
        Resolve(Entries.Where(entry => !_resolved.ContainsKey(entry.Target)), recheck: false);
    }

    protected override void OnRevealStateChanged(RevealState state)
    {
        if (state == RevealState.Peek)
        {
            Resolve(Entries.Take(PeekTiles), recheck: true);
        }
        else if (state == RevealState.Open)
        {
            Resolve(Entries.Take(Capacity), recheck: true);
        }
        else
        {
            _hoverIndex = -1;
            CancelReorder();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs args)
    {
        base.OnDpiChanged(args);
        if (State != RevealState.Hidden)
        {
            Resolve(Entries.Take(Capacity), recheck: false);
        }
    }

    // A turned-off Launcher has no window yet, and the worker needs one to hand results back; this runs again once it exists.
    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        Resolve(Entries.Where(entry => !_resolved.ContainsKey(entry.Target)), recheck: false);
    }

    private void Resolve(IEnumerable<LauncherEntry> entries, bool recheck)
    {
        if (!IsHandleCreated)
        {
            return;
        }

        if (_sample)
        {
            return;
        }

        var pixels = (int)Math.Round(36 * DpiScale);
        var now = Environment.TickCount64;
        var targets = entries.Select(entry => entry.Target)
            .Where(target => !_resolving.Contains(target)
                && ((recheck && (!_checkedAt.TryGetValue(target, out var checkedAt) || now - checkedAt >= RecheckInterval))
                    || !_resolved.TryGetValue(target, out var known) || known.Pixels != pixels))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (targets.Count == 0)
        {
            return;
        }

        foreach (var target in targets)
        {
            _resolving.Add(target);
            _checkedAt[target] = now;
        }

        // Icons already held at this size are kept; only the availability is checked again.
        var haveIcon = targets.Where(target => _resolved.TryGetValue(target, out var known) && known.Pixels == pixels && known.Icon is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var worker = new Thread(() =>
        {
            var results = targets.Select(target => (Target: target,
                Icon: haveIcon.Contains(target) ? null : LauncherTargets.ResolveIcon(target, pixels),
                Available: LauncherTargets.IsAvailable(target))).ToList();
            try
            {
                BeginInvoke(() => ApplyResolved(results, pixels));
            }
            catch (InvalidOperationException)
            {
                results.ForEach(result => result.Icon?.Dispose());
            }
        })
        {
            IsBackground = true,
            Name = "Launcher icons"
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    private void ApplyResolved(List<(string Target, Bitmap? Icon, bool Available)> results, int pixels)
    {
        foreach (var (target, icon, available) in results)
        {
            _resolving.Remove(target);
            _resolved.TryGetValue(target, out var known);
            var keep = icon is null && known is not null && known.Pixels == pixels ? known.Icon : null;
            if (known?.Icon is { } old && !ReferenceEquals(old, keep))
            {
                ForgetScaled(old);
                old.Dispose();
            }

            _resolved[target] = new Resolved(icon ?? keep, available, pixels);
        }

        Invalidate();
    }

    private Resolved? Lookup(int index) => index < Entries.Count && _resolved.TryGetValue(Entries[index].Target, out var resolved) ? resolved : null;

    private bool IsMissing(int index) => Lookup(index) is { Available: false };

    internal Image? IconAt(int index) => Lookup(index)?.Icon;

    internal bool IsMissingAt(int index) => IsMissing(index);

    // ---- sizes ----

    protected override Size GetLogicalOpenSize(WidgetSize size)
    {
        var columns = LauncherSettings.Columns(size);
        var rows = Math.Clamp((Math.Min(Entries.Count, LauncherSettings.Capacity(size)) + columns - 1) / columns, 1, LauncherSettings.MaxRows);
        var tile = TileSize;
        var grid = 2 * Inset + columns * tile + (columns - 1) * Gap;
        var width = _settings.TileLabels ? Math.Max(grid, 340) : grid;
        return new Size(width, BodyTop + rows * tile + (rows - 1) * Gap + Inset);
    }

    protected override Size GetLogicalPeekSize(bool horizontal)
    {
        var icon = horizontal ? 24 : 36;
        var length = 2 * 10 + (PeekTiles + 1) * icon + PeekTiles * PeekGap;
        return horizontal ? new Size(length, 38) : new Size(54, length);
    }

    private RectangleF TileRect(int slot)
    {
        var tile = TileSize * DpiScale;
        var gridWidth = Columns * TileSize + (Columns - 1) * Gap;
        var left = (Width / DpiScale - gridWidth) / 2f;
        return new RectangleF((left + slot % Columns * (TileSize + Gap)) * DpiScale, (BodyTop + slot / Columns * (TileSize + Gap)) * DpiScale, tile, tile);
    }

    private RectangleF PeekIconRect(int index)
    {
        var along = (10 + index * (PeekIcon + PeekGap)) * DpiScale;
        var across = (PeekThickness - PeekIcon) / 2f * DpiScale;
        var size = PeekIcon * DpiScale;
        return IsHorizontal ? new RectangleF(along, across, size, size) : new RectangleF(across, along, size, size);
    }

    private int TileAt(Point point)
    {
        for (var i = 0; i < ShownCount; i++)
        {
            if (TileRect(i).Contains(point))
            {
                return i;
            }
        }

        return -1;
    }

    private int PeekIconAt(Point point)
    {
        for (var i = 0; i <= PeekTiles; i++)
        {
            var rect = PeekIconRect(i);
            rect.Inflate(PeekGap / 2f * DpiScale, PeekGap / 2f * DpiScale);
            if (rect.Contains(point))
            {
                return i;
            }
        }

        return -1;
    }

    // The slot a drop or a dragged tile would land in: the nearest slot centre, at most one past the last tile.
    private int SlotAt(Point point, int count)
    {
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var slot = 0; slot <= Math.Min(count, Capacity - 1); slot++)
        {
            var rect = TileRect(slot);
            var distance = Math.Pow(rect.X + rect.Width / 2 - point.X, 2) + Math.Pow(rect.Y + rect.Height / 2 - point.Y, 2);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = slot;
            }
        }

        return best;
    }

    // ---- drawing ----

    protected override Size GetLogicalHiddenSize(bool horizontal) => horizontal ? new Size(132, TwoLineTabThickness) : new Size(TwoLineTabThickness, 132);

    // One rounded square per entry, echoing the tiles; past ten the tenth becomes an orange plus so the tab never grows.
    // An empty launcher shows three faint squares.
    protected override void DrawHidden(Graphics graphics)
    {
        var core = ShiftTowardEdge(DrawHiddenTab(graphics, 5), 0.5f * DpiScale);
        var empty = Entries.Count == 0;
        var count = empty ? 3 : Math.Min(Entries.Count, MaxMarks);
        var square = 5 * DpiScale;
        var gap = 5 * DpiScale;
        var plus = 7 * DpiScale;
        var overflow = Entries.Count > MaxMarks;
        var length = count * square + (count - 1) * gap + (overflow ? plus - square : 0);
        var along = (IsHorizontal ? core.Left + core.Width / 2f : core.Top + core.Height / 2f) - length / 2f;
        var across = IsHorizontal ? core.Top + core.Height / 2f : core.Left + core.Width / 2f;
        using var brush = new SolidBrush(empty ? Color.FromArgb(70, Cyan) : Cyan);
        for (var i = 0; i < count; i++)
        {
            if (overflow && i == count - 1)
            {
                var center = IsHorizontal ? new PointF(along + plus / 2f, across) : new PointF(across, along + plus / 2f);
                using var pen = new Pen(Warning, 1.8f * DpiScale);
                graphics.DrawLine(pen, center.X - plus / 2f, center.Y, center.X + plus / 2f, center.Y);
                graphics.DrawLine(pen, center.X, center.Y - plus / 2f, center.X, center.Y + plus / 2f);
                break;
            }

            var rect = IsHorizontal
                ? new RectangleF(along, across - square / 2f, square, square)
                : new RectangleF(across - square / 2f, along, square, square);
            using var path = RoundedRectangle(rect, 1.5f * DpiScale);
            graphics.FillPath(brush, path);
            along += square + gap;
        }
    }

    protected override void DrawPeek(Graphics graphics)
    {
        DrawPeekOutline(graphics);
        var thickness = PeekThickness * DpiScale;
        var inset = 8 * DpiScale;
        using var separator = new Pen(Color.FromArgb(77, Cyan), Math.Max(1f, DpiScale));
        for (var i = 0; i <= PeekTiles; i++)
        {
            var bounds = PeekIconRect(i);
            if (i == _hoverIndex)
            {
                var glow = bounds;
                glow.Inflate(3 * DpiScale, 3 * DpiScale);
                using var path = RoundedRectangle(glow, 5 * DpiScale);
                using var fill = new SolidBrush(Color.FromArgb(40, Cyan));
                graphics.FillPath(fill, path);
            }

            if (i == PeekTiles)
            {
                DrawOpenGlyph(graphics, bounds);
            }
            else if (i < Entries.Count)
            {
                DrawIcon(graphics, i, bounds);
            }
            else
            {
                DrawCenteredText(graphics, "+", IconFont, Color.FromArgb(i == _hoverIndex ? 200 : 110, Muted), Rectangle.Round(bounds));
            }

            if (i == 0)
            {
                continue;
            }

            var middle = (IsHorizontal ? bounds.Left : bounds.Top) - PeekGap / 2f * DpiScale;
            if (IsHorizontal)
            {
                graphics.DrawLine(separator, middle, inset, middle, thickness - inset);
            }
            else
            {
                graphics.DrawLine(separator, inset, middle, thickness - inset, middle);
            }
        }
    }

    // A small 3 x 3 grid of squares: the whole launcher.
    private void DrawOpenGlyph(Graphics graphics, RectangleF bounds)
    {
        var cell = 4 * DpiScale;
        var gap = 2 * DpiScale;
        var size = 3 * cell + 2 * gap;
        var left = bounds.Left + (bounds.Width - size) / 2f;
        var top = bounds.Top + (bounds.Height - size) / 2f;
        using var brush = new SolidBrush(Cyan);
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                using var path = RoundedRectangle(new RectangleF(left + column * (cell + gap), top + row * (cell + gap), cell, cell), 1 * DpiScale);
                graphics.FillPath(brush, path);
            }
        }
    }

    protected override void DrawBody(Graphics graphics)
    {
        if (Entries.Count == 0 && !_externalDrag)
        {
            DrawCenteredText(graphics, "Drop apps, files or links here", DetailFont, Muted,
                Rectangle.Round(RectangleF.FromLTRB(0, BodyTop * DpiScale, Width, Height - Inset * DpiScale)));
            return;
        }

        // While a tile is dragged or something is dropped, the others make room around an empty slot.
        var order = Enumerable.Range(0, ShownCount).Where(index => index != _dragIndex).ToList();
        if (_slotIndex >= 0)
        {
            order.Insert(Math.Min(_slotIndex, order.Count), -1);
        }

        for (var slot = 0; slot < Math.Min(order.Count, Capacity); slot++)
        {
            var index = order[slot];
            var rect = TileRect(slot);
            if (index < 0)
            {
                DrawSlot(graphics, rect);
                continue;
            }

            DrawTile(graphics, index, rect, slot < PeekTiles, index == _hoverIndex && _dragIndex < 0, index == _pressIndex);
        }

        if (_dragIndex >= 0)
        {
            var size = TileSize * DpiScale;
            var lifted = new RectangleF(_dragPoint.X - size / 2f, _dragPoint.Y - size / 2f, size, size);
            using (var shadow = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            using (var shadowPath = RoundedRectangle(new RectangleF(lifted.X + 3 * DpiScale, lifted.Y + 6 * DpiScale, size, size), 8 * DpiScale))
            {
                graphics.FillPath(shadow, shadowPath);
            }

            DrawTile(graphics, _dragIndex, lifted, _slotIndex < PeekTiles, true, false);
        }

        if (_externalDrag)
        {
            DrawDropZone(graphics);
        }

        if (_undo is { } undo)
        {
            DrawUndo(graphics, undo.Entry.Name);
        }
    }

    private void DrawTile(Graphics graphics, int index, RectangleF bounds, bool inPeek, bool hover, bool pressed)
    {
        var missing = IsMissing(index);
        if (pressed)
        {
            bounds.Inflate(-bounds.Width * 0.025f, -bounds.Height * 0.025f);
        }

        using (var path = RoundedRectangle(bounds, 8 * DpiScale))
        {
            var fillAlpha = missing ? 14 : hover || pressed ? 34 : 26;
            using var fill = new SolidBrush(Color.FromArgb(fillAlpha, 75, 226, 246));
            graphics.FillPath(fill, path);
            if (hover && !missing)
            {
                using var glow = new Pen(Color.FromArgb(50, Cyan), 4 * DpiScale);
                graphics.DrawPath(glow, path);
            }

            var borderColor = missing ? Color.FromArgb(150, Critical) : Color.FromArgb(hover || pressed ? 180 : 70, Cyan);
            using var border = new Pen(borderColor, Math.Max(1f, DpiScale)) { DashStyle = missing ? DashStyle.Dash : DashStyle.Solid };
            graphics.DrawPath(border, path);
        }

        if (inPeek)
        {
            LitCorner.Draw(graphics, bounds, 8 * DpiScale, DpiScale, missing ? Critical : Cyan, topRight: false);
        }

        var icon = TileIcon * DpiScale;
        var iconTop = _settings.TileLabels ? bounds.Top + 10 * DpiScale : bounds.Top + (bounds.Height - icon) / 2f;
        DrawIcon(graphics, index, new RectangleF(bounds.Left + (bounds.Width - icon) / 2f, iconTop, icon, icon));
        if (missing)
        {
            var badge = new RectangleF(bounds.Right - 18 * DpiScale, bounds.Top + 5 * DpiScale, 13 * DpiScale, 13 * DpiScale);
            using var badgeBrush = new SolidBrush(Critical);
            graphics.FillEllipse(badgeBrush, badge);
            DrawCenteredText(graphics, "!", HeaderFont, Color.FromArgb(7, 16, 21), Rectangle.Round(badge));
        }

        if (!_settings.TileLabels || (_renameBox is { IsDisposed: false } && _renameIndex == index))
        {
            return;
        }

        var label = new RectangleF(bounds.Left + 4 * DpiScale, bounds.Top + 48 * DpiScale, bounds.Width - 8 * DpiScale, 16 * DpiScale);
        using var brush = new SolidBrush(missing ? Muted : Foreground);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        graphics.DrawString(Entries[index].Name, DetailFont, brush, label, format);
    }

    private void DrawSlot(Graphics graphics, RectangleF rect)
    {
        using var path = RoundedRectangle(rect, 8 * DpiScale);
        using var pen = new Pen(Color.FromArgb(140, Cyan), 1.5f * DpiScale) { DashStyle = DashStyle.Dash };
        graphics.DrawPath(pen, path);
    }

    // Keeps the same gap around the tiles on every side: half the inset, clear of the header line.
    private void DrawDropZone(Graphics graphics)
    {
        var half = Inset / 2f * DpiScale;
        var zone = RectangleF.FromLTRB(half, (BodyTop - Inset / 2f) * DpiScale, Width - half, Height - half);
        var color = _externalFull ? Warning : Cyan;
        using (var fill = new SolidBrush(Color.FromArgb(16, color)))
        using (var pen = new Pen(Color.FromArgb(180, color), 1.5f * DpiScale) { DashStyle = DashStyle.Dash })
        using (var path = BottomRoundedRectangle(zone, 9 * DpiScale))
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(pen, path);
        }

        // Two lines over the tiles: what the size shows and what to do about it. Past the size it still adds, so it stays cyan.
        string[]? lines = _externalFull
            ? [$"Full · {LauncherSettings.MaxEntries} of {LauncherSettings.MaxEntries}", "Remove some to add more"]
            : Entries.Count >= Capacity && LauncherSettings.SizeToShow(Entries.Count + 1) is var next && next != _settings.Size
                ? [$"{Capacity} of {Capacity} on {_settings.Size}", $"Switch to {next} to see it"]
                : null;
        if (lines is null)
        {
            return;
        }

        var lineHeight = TextLineHeight(graphics, LabelFont, 2 * DpiScale);
        var width = lines.Max(line => graphics.MeasureString(line, LabelFont).Width) + 24 * DpiScale;
        var height = 2 * lineHeight + 10 * DpiScale;
        var pill = new RectangleF(zone.Left + (zone.Width - width) / 2f, zone.Top + (zone.Height - height) / 2f, width, height);
        using (var back = new SolidBrush(Color.FromArgb(240, 7, 16, 21)))
        using (var border = new Pen(Color.FromArgb(150, color)))
        using (var path = RoundedRectangle(pill, 6 * DpiScale))
        {
            graphics.FillPath(back, path);
            graphics.DrawPath(border, path);
        }

        var top = pill.Top + 5 * DpiScale;
        DrawCenteredText(graphics, lines[0], HeaderFont, color, Rectangle.Round(new RectangleF(pill.Left, top, pill.Width, lineHeight)));
        DrawCenteredText(graphics, lines[1], LabelFont, Foreground, Rectangle.Round(new RectangleF(pill.Left, top + lineHeight, pill.Width, lineHeight)));
    }

    private void DrawUndo(Graphics graphics, string name)
    {
        var height = 24 * DpiScale;
        var bar = new RectangleF(Inset * DpiScale, Height - Inset / 2f * DpiScale - height, Width - 2 * Inset * DpiScale, height);
        using (var back = new SolidBrush(Color.FromArgb(245, 12, 22, 26)))
        using (var border = new Pen(Color.FromArgb(130, Warning)))
        using (var path = RoundedRectangle(bar, 6 * DpiScale))
        {
            graphics.FillPath(back, path);
            graphics.DrawPath(border, path);
        }

        DrawText(graphics, $"Removed \"{name}\"", LabelFont, Foreground,
            new RectangleF(bar.Left + 10 * DpiScale, bar.Top + 5 * DpiScale, bar.Width - 80 * DpiScale, bar.Height));
        var undoWidth = 50 * DpiScale;
        _undoHitArea = Rectangle.Round(new RectangleF(bar.Right - undoWidth - 6 * DpiScale, bar.Top, undoWidth, bar.Height));
        DrawCenteredText(graphics, "Undo", HeaderFont, Warning, _undoHitArea);
    }

    private static GraphicsPath BottomRoundedRectangle(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddLine(rect.Left, rect.Top, rect.Right, rect.Top);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void DrawIcon(Graphics graphics, int index, RectangleF bounds)
    {
        if (Lookup(index) is not { Icon: { } icon } resolved)
        {
            using var placeholder = new SolidBrush(Color.FromArgb(30, 75, 226, 246));
            using var path = RoundedRectangle(bounds, 6 * DpiScale);
            graphics.FillPath(placeholder, path);
            return;
        }

        var target = Rectangle.Round(bounds);
        var scaled = ScaledIcon(icon, target.Size);
        if (resolved.Available)
        {
            graphics.DrawImageUnscaled(scaled, target.Location);
            return;
        }

        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix
        {
            Matrix00 = 0.33f, Matrix01 = 0.33f, Matrix02 = 0.33f,
            Matrix10 = 0.33f, Matrix11 = 0.33f, Matrix12 = 0.33f,
            Matrix20 = 0.33f, Matrix21 = 0.33f, Matrix22 = 0.33f,
            Matrix33 = 0.4f
        });
        graphics.DrawImage(scaled, target, 0, 0, scaled.Width, scaled.Height, GraphicsUnit.Pixel, attributes);
    }

    // Icons are scaled once per size and copied after that; high-quality scaling every animation frame is slow.
    private Bitmap ScaledIcon(Bitmap icon, Size size)
    {
        if (icon.Size == size)
        {
            return icon;
        }

        if (_scaledIcons.TryGetValue((icon, size), out var scaled))
        {
            return scaled;
        }

        scaled = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(scaled))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(icon, new Rectangle(Point.Empty, size));
        }

        _scaledIcons[(icon, size)] = scaled;
        return scaled;
    }

    private void ForgetScaled(Bitmap icon)
    {
        foreach (var key in _scaledIcons.Keys.Where(key => ReferenceEquals(key.Icon, icon)).ToList())
        {
            _scaledIcons[key].Dispose();
            _scaledIcons.Remove(key);
        }
    }

    // ---- pointer ----

    protected override void OnMouseMove(MouseEventArgs args)
    {
        base.OnMouseMove(args);
        if (_dragIndex >= 0)
        {
            return;
        }

        var hover = State switch
        {
            RevealState.Open => TileAt(args.Location),
            RevealState.Peek => PeekIconAt(args.Location),
            _ => -1
        };
        if (hover != _hoverIndex)
        {
            _hoverIndex = hover;
            if (hover >= 0 && State == RevealState.Peek)
            {
                PlaySound(SoundCue.Hover);
            }

            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        base.OnMouseLeave(args);
        if (_hoverIndex >= 0 && _dragIndex < 0)
        {
            _hoverIndex = -1;
            Invalidate();
        }
    }

    protected override string? GetBodyAction(Point point) =>
        _undo is not null && _undoHitArea.Contains(point) ? "undo" : TileAt(point) is var index and >= 0 ? $"tile {index}" : null;

    protected override string? GetBodyTooltip(Point point) => TileAt(point) is var index and >= 0 ? Describe(index) : null;

    protected override string? GetPeekTooltip(Point point) => PeekIconAt(point) switch
    {
        PeekTiles => "Open launcher",
        var index and >= 0 when index < Entries.Count => Describe(index),
        >= 0 => "Empty · drop files or links on the open launcher",
        _ => null
    };

    private string Describe(int index) => IsMissing(index) ? $"{Entries[index].Name} · missing" : Entries[index].Name;

    protected override void SetBodyPressed(Point? point)
    {
        var index = point is { } at ? TileAt(at) : -1;
        if (index != _pressIndex)
        {
            _pressIndex = index;
            Invalidate();
        }
    }

    protected override bool HandleBodyClick(Point point)
    {
        if (_undo is not null && _undoHitArea.Contains(point))
        {
            RestoreUndo();
            return true;
        }

        var index = TileAt(point);
        if (index < 0)
        {
            return false;
        }

        Launch(index);
        return true;
    }

    protected override bool HandlePeekClick(Point point)
    {
        var index = PeekIconAt(point);
        if (index < 0 || index >= Entries.Count || index == PeekTiles)
        {
            return false;
        }

        Launch(index);
        return true;
    }

    private void Launch(int index)
    {
        if (_sample)
        {
            return;
        }

        var entry = Entries[index];
        if (IsMissing(index))
        {
            ShowNotice($"{entry.Name}: {entry.Target} is missing.");
            return;
        }

        try
        {
            LauncherTargets.Open(entry.Target);
        }
        catch (Exception exception)
        {
            ShowNotice($"Couldn't open {entry.Name}: {exception.Message}");
        }
    }

    protected override bool BeginBodyDrag(Point start)
    {
        var index = TileAt(start);
        if (index < 0)
        {
            return false;
        }

        _dragIndex = index;
        _slotIndex = index;
        _dragPoint = start;
        _hoverIndex = -1;
        Invalidate();
        return true;
    }

    protected override void MoveBodyDrag(Point point)
    {
        if (_dragIndex < 0)
        {
            return;
        }

        const int escape = 0x1B;
        if ((GetAsyncKeyState(escape) & 0x8000) != 0)
        {
            CancelReorder();
            return;
        }

        _dragPoint = point;
        _slotIndex = SlotAt(point, ShownCount - 1);
        Invalidate();
    }

    protected override void EndBodyDrag(Point point)
    {
        if (_dragIndex < 0)
        {
            return;
        }

        var from = _dragIndex;
        var to = Math.Min(_slotIndex, ShownCount - 1);
        _dragIndex = -1;
        _slotIndex = -1;
        if (to >= 0 && to != from)
        {
            var entry = Entries[from];
            Entries.RemoveAt(from);
            Entries.Insert(to, entry);
            CommitEntries();
        }

        Invalidate();
    }

    private void CancelReorder()
    {
        if (_dragIndex < 0)
        {
            return;
        }

        _dragIndex = -1;
        _slotIndex = -1;
        Invalidate();
    }

    // ---- menus ----

    // A tile gets its own short menu; anywhere else gets the pulse menu.
    protected override void WndProc(ref Message message)
    {
        const int contextMenu = 0x007B;
        if (message.Msg == contextMenu)
        {
            var packed = message.LParam.ToInt64();
            var screen = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
            var index = State == RevealState.Open && packed != -1 ? TileAt(PointToClient(screen)) : -1;
            MenuTileIndex = index;
            ContextMenuStrip = index >= 0 && TileMenu is not null ? TileMenu : PulseMenu;
        }

        base.WndProc(ref message);
    }

    internal bool MenuTileIsLink => MenuTileIndex >= 0 && MenuTileIndex < Entries.Count && LauncherTargets.IsLink(Entries[MenuTileIndex].Target, out _);

    internal void CopyMenuTile()
    {
        if (MenuTileIndex >= 0 && MenuTileIndex < Entries.Count)
        {
            Clipboard.SetText(Entries[MenuTileIndex].Target);
        }
    }

    internal void ShowMenuTileLocation()
    {
        if (MenuTileIndex < 0 || MenuTileIndex >= Entries.Count)
        {
            return;
        }

        var entry = Entries[MenuTileIndex];
        if (!LauncherTargets.ShowInExplorer(entry.Target))
        {
            ShowNotice($"{entry.Name}: {entry.Target} can't be shown in Explorer.");
        }
    }

    internal void RemoveMenuTile()
    {
        if (MenuTileIndex < 0 || MenuTileIndex >= Entries.Count)
        {
            return;
        }

        var index = MenuTileIndex;
        _undo = (Entries[index], index);
        Entries.RemoveAt(index);
        _undoTimer.Stop();
        _undoTimer.Interval = (int)UndoTime.TotalMilliseconds;
        _undoTimer.Start();
        CommitEntries();
    }

    private void RestoreUndo()
    {
        if (_undo is not { } undo)
        {
            return;
        }

        Entries.Insert(Math.Min(undo.Index, Entries.Count), undo.Entry);
        ClearUndo();
        CommitEntries();
    }

    private void ClearUndo()
    {
        _undoTimer.Stop();
        if (_undo is null)
        {
            return;
        }

        _undo = null;
        Invalidate();
    }

    internal void RenameMenuTile()
    {
        if (MenuTileIndex < 0 || MenuTileIndex >= ShownCount)
        {
            return;
        }

        _renameBox?.Close();
        var index = MenuTileIndex;
        var tile = TileRect(index);
        var top = _settings.TileLabels ? tile.Top + 46 * DpiScale : tile.Bottom - 22 * DpiScale;
        var label = Rectangle.Round(new RectangleF(tile.Left + 3 * DpiScale, top, tile.Width - 6 * DpiScale, 18 * DpiScale));
        var box = new OverlayTextBox(Entries[index].Name, RectangleToScreen(label), DetailFont,
            new OverlayTextOptions(Alignment: HorizontalAlignment.Center));
        box.Finished += (name, end) =>
        {
            if (end == OverlayTextEnd.Commit && index < Entries.Count && !string.IsNullOrWhiteSpace(name))
            {
                Entries[index].Name = name.Trim();
                CommitEntries();
            }
        };
        box.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_renameBox, box))
            {
                _renameBox = null;
                _renameIndex = -1;
            }

            Invalidate();
            ScheduleCollapse();
        };
        _renameBox = box;
        _renameIndex = index;
        box.ShowOver();
        Invalidate();
    }

    private void CommitEntries()
    {
        SaveStripSettings();
        RefreshEntries();
        Invalidate();
        EntriesChanged?.Invoke();
    }

    // ---- file and link drops ----

    protected override void OnDragEnter(DragEventArgs args)
    {
        base.OnDragEnter(args);
        _externalDrag = true;
        if (State != RevealState.Open)
        {
            _dragOpenTimer.Start();
        }

        UpdateExternalDrag(args);
    }

    protected override void OnDragOver(DragEventArgs args)
    {
        base.OnDragOver(args);
        UpdateExternalDrag(args);
    }

    protected override void OnDragLeave(EventArgs args)
    {
        base.OnDragLeave(args);
        EndExternalDrag();
    }

    protected override void OnDragDrop(DragEventArgs args)
    {
        base.OnDragDrop(args);
        var targets = LauncherTargets.FromData(args.Data);
        var slot = _slotIndex;
        var open = State == RevealState.Open;
        EndExternalDrag();
        if (!open || targets.Count == 0)
        {
            return;
        }

        var room = LauncherSettings.MaxEntries - Entries.Count;
        if (room <= 0)
        {
            ShowNotice($"The launcher is full: {LauncherSettings.MaxEntries} entries. Remove some to add more.");
            return;
        }

        var fresh = targets.Where(target => !Entries.Any(entry => entry.Target.Equals(target, StringComparison.OrdinalIgnoreCase))).ToList();
        if (fresh.Count == 0)
        {
            ShowNotice(targets.Count == 1 ? $"{LauncherTargets.DefaultName(targets[0])} is already in the launcher." : "These are already in the launcher.");
            return;
        }

        var at = Math.Clamp(slot < 0 ? Entries.Count : slot, 0, Entries.Count);
        foreach (var target in fresh.Take(room))
        {
            Entries.Insert(at++, new LauncherEntry { Name = LauncherTargets.DefaultName(target), Target = target });
        }

        if (fresh.Count > room)
        {
            ShowNotice($"Added {room} of {fresh.Count}; the launcher holds {LauncherSettings.MaxEntries} at most.");
        }
        else if (fresh.Count < targets.Count)
        {
            ShowNotice($"Added {fresh.Count}; {targets.Count - fresh.Count} already in the launcher.");
        }
        else if (LauncherSettings.OverflowNotice(_settings.Size, Entries.Count) is { } overflow)
        {
            ShowNotice(overflow);
        }

        CommitEntries();
    }

    private void UpdateExternalDrag(DragEventArgs args)
    {
        var accepted = LauncherTargets.FromData(args.Data).Count > 0;
        _externalFull = ListFull;
        args.Effect = accepted && !_externalFull && State == RevealState.Open ? DragDropEffects.Link : DragDropEffects.None;
        _slotIndex = State == RevealState.Open && accepted && !_externalFull ? SlotAt(PointToClient(new Point(args.X, args.Y)), ShownCount) : -1;
        Invalidate();
    }

    private void EndExternalDrag()
    {
        _dragOpenTimer.Stop();
        _externalDrag = false;
        _externalFull = false;
        _slotIndex = -1;
        Invalidate();
        ScheduleCollapse();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dragOpenTimer.Dispose();
            _undoTimer.Dispose();
            _renameBox?.Dispose();
            foreach (var resolved in _resolved.Values)
            {
                resolved.Icon?.Dispose();
            }

            foreach (var scaled in _scaledIcons.Values)
            {
                scaled.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}

internal sealed record LauncherTile(string Name, string Target, Bitmap? Icon, bool Available)
{
    // Windows stock icons only, so mockups carry no personal or machine-specific data.
    public static IReadOnlyList<LauncherTile> Sample()
    {
        static Bitmap Stock(StockIconId id) => SystemIcons.GetStockIcon(id, 64).ToBitmap();
        return
        [
            new("Terminal", @"C:\Program Files\WindowsApps\…\wt.exe", Stock(StockIconId.Application), true),
            new("Projects", @"D:\Projects", Stock(StockIconId.Folder), true),
            new("Docs site", "https://learn.microsoft.com", Stock(StockIconId.Internet), true),
            new("Notes.txt", @"D:\Notes.txt", Stock(StockIconId.DocumentWithAssociation), true),
            new("This PC", "shell:MyComputerFolder", Stock(StockIconId.DesktopPC), true),
            new("Downloads", @"C:\Users\you\Downloads", Stock(StockIconId.Folder), true),
            new("Old tool", @"C:\Tools\old.exe", Stock(StockIconId.Application), false),
            new("Music", @"D:\Music", Stock(StockIconId.AudioFiles), true),
            new("Shared drive", @"\\nas\shared", Stock(StockIconId.DriveNet), true),
            new("Mail", "https://mail.example.com", Stock(StockIconId.Users), true)
        ];
    }
}
