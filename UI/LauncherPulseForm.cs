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
    private const int LabelTop = 40;
    private const int AlwaysTop = 62;
    private const int AlwaysToPills = 24;
    private const int PillsHeight = 22;
    private const int PillsToTiles = 10;
    private const int PillGap = 6;
    private const int PeekTiles = LauncherSettings.MaxPeekPicks;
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
    private readonly System.Windows.Forms.Timer _switchTimer = new() { Interval = 1500 };
    private bool _switchShown;
    private bool _switchPeeked;
    private bool _sample;
    private int _hoverIndex = -1;
    private int _pressIndex = -1;
    private int _dragIndex = -1;
    private int _slotIndex = -1;
    private bool _slotAlways;
    private Point _dragPoint;
    private bool _externalDrag;
    private bool _externalFull;
    // The last change that can be taken back: what the bar says and how to put it back.
    private (string Text, Action Restore)? _undo;

    // What Open shows: the Always entries that fit one row, then the active profile's that fit two rows. Indexes into
    // it are what hover, press, drag and the tile menu refer to.
    private List<LauncherEntry> _view = [];
    private int _alwaysShown;
    private List<LauncherEntry> _peek = [];
    private readonly List<(RectangleF Bounds, int Profile)> _pills = [];
    private int _hoverPill = -1;
    private int _pillDrag = -1;
    private int _pillSlot = -1;
    private const int AddPill = -1;
    private Rectangle _undoHitArea;
    private OverlayTextBox? _renameBox;
    private bool _adding;
    private bool _holdUndo;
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
        _switchTimer.Tick += (_, _) => EndSwitchPeek();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ContextMenuStrip? PulseMenu { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ContextMenuStrip? TileMenu { get; set; }

    // Where the menus add entries: the section, pill or active profile under the right-click.
    internal IReadOnlyList<LauncherPlace> MenuPlaces { get; private set; } = [];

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

    private LauncherProfile? Profile => _settings.CurrentProfile;

    private int TileSize => _settings.TileLabels ? LabelTile : IconTile;

    private int Columns => LauncherSettings.Columns(_settings.Size);

    private bool _dragZoneActive;

    private int ShownCount => _view.Count;

    private void Rebuild()
    {
        var always = _settings.AlwaysEntries();
        _alwaysShown = Math.Min(always.Count, LauncherSettings.ShownCapacity(_settings.Size, true));
        _view = [.. always.Take(_alwaysShown), .. _settings.ProfileEntries(Profile).Take(LauncherSettings.ShownCapacity(_settings.Size, false))];
        _peek = _settings.PeekEntries();
    }

    private static Color ProfileColor(LauncherProfile? profile) => profile is null ? Cyan : NotesPulseForm.TagColor(profile.Color);

    private Color AccentAt(int index) => index < _alwaysShown ? Cyan : ProfileColor(Profile);

    // The Always row shows while it has entries, and while a drop could add the first one.
    private bool ShowsAlways => _alwaysShown > 0 || _externalDrag || _dragIndex >= 0;

    private bool _dragFromAlways;

    private int PillsTop => ShowsAlways ? AlwaysTop + TileSize + AlwaysToPills : LabelTop;

    private int ProfileTop => PillsTop + PillsHeight + PillsToTiles;

    private int ProfileRows(WidgetSize size) =>
        Math.Clamp((Math.Min(Profile?.Entries.Count ?? 0, LauncherSettings.ShownCapacity(size, false)) + LauncherSettings.Columns(size) - 1) / LauncherSettings.Columns(size), 1, 2);

    private float DpiScale => DeviceDpi / 96f;

    protected override bool HoldsOpen => _externalDrag || _dragIndex >= 0 || _pillDrag >= 0 || _renameBox is { IsDisposed: false }
        || _adding || _holdUndo;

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

        Rebuild();
    }

    // Shown icons only: other profiles' icons load when they are switched to.
    private IEnumerable<LauncherEntry> ShownEntries => _view.Concat(_peek);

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

        Rebuild();
        ContentSizeChanged();
        Resolve(ShownEntries.Where(entry => !_resolved.ContainsKey(entry.Target)), recheck: false);
    }

    protected override void OnRevealStateChanged(RevealState state)
    {
        Rebuild();
        if (state == RevealState.Peek)
        {
            Resolve(_peek, recheck: true);
        }
        else if (state == RevealState.Open)
        {
            Resolve(_view, recheck: true);
        }
        else
        {
            _hoverIndex = -1;
            _hoverPill = -1;
            CancelReorder();
            if (state == RevealState.Hidden)
            {
                ReturnFocus();
            }
        }
    }

    private nint _previousForeground;

    // A click on a pill lends the Launcher the keyboard, so Ctrl+Left and Ctrl+Right reach it instead of the app
    // behind; hiding gives the keyboard back to that app. Hovering never takes focus.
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

    protected override void OnDpiChanged(DpiChangedEventArgs args)
    {
        base.OnDpiChanged(args);
        if (State != RevealState.Hidden)
        {
            Resolve(ShownEntries, recheck: false);
        }
    }

    // A turned-off Launcher has no window yet, and the worker needs one to hand results back; this runs again once it exists.
    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        Rebuild();
        Resolve(ShownEntries.Where(entry => !_resolved.ContainsKey(entry.Target)), recheck: false);
    }

    internal void SwitchProfile(string id)
    {
        if (_settings.ActiveProfile == id || _settings.Profiles.All(profile => profile.Id != id))
        {
            return;
        }

        _settings.ActiveProfile = id;
        CancelReorder();
        ClearUndo();
        _hoverIndex = -1;
        CommitEntries();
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

    private Resolved? Lookup(LauncherEntry entry) => _resolved.TryGetValue(entry.Target, out var resolved) ? resolved : null;

    internal bool IsMissing(LauncherEntry entry) => Lookup(entry) is { Available: false };

    internal Image? IconOf(LauncherEntry entry) => Lookup(entry)?.Icon;

    internal bool InPeek(LauncherEntry entry) => _peek.Contains(entry);

    // ---- sizes ----

    protected override Size GetLogicalOpenSize(WidgetSize size)
    {
        Rebuild();
        var columns = LauncherSettings.Columns(size);
        var rows = ProfileRows(size);
        var tile = TileSize;
        var grid = 2 * Inset + columns * tile + (columns - 1) * Gap;
        var width = _settings.TileLabels ? Math.Max(grid, 340) : grid;
        var always = _settings.Always.Count > 0 || _externalDrag || _dragIndex >= 0 ? AlwaysTop - LabelTop + tile + AlwaysToPills : 0;
        return new Size(width, LabelTop + always + PillsHeight + PillsToTiles + rows * tile + (rows - 1) * Gap + Inset);
    }

    protected override Size GetLogicalPeekSize(bool horizontal)
    {
        var icon = horizontal ? 24 : 36;
        var length = 2 * 10 + (PeekTiles + 1) * icon + PeekTiles * PeekGap + (_switchShown ? SwitchBadgeLength(horizontal) + PeekGap : 0);
        return horizontal ? new Size(length, 38) : new Size(54, length);
    }

    private float GridLeft => (Width / DpiScale - (Columns * TileSize + (Columns - 1) * Gap)) / 2f;

    // A slot inside Always (one row) or the profile (up to two rows).
    private RectangleF SectionRect(bool always, int slot)
    {
        var tile = TileSize * DpiScale;
        var top = always ? AlwaysTop : ProfileTop + slot / Columns * (TileSize + Gap);
        return new RectangleF((GridLeft + slot % Columns * (TileSize + Gap)) * DpiScale, top * DpiScale, tile, tile);
    }

    private RectangleF TileRect(int index) => index < _alwaysShown ? SectionRect(true, index) : SectionRect(false, index - _alwaysShown);

    // The whole area a section's tiles can use, for drop outlines and empty rows.
    private RectangleF SectionArea(bool always)
    {
        var width = (Columns * TileSize + (Columns - 1) * Gap) * DpiScale;
        var rows = always ? 1 : ProfileRows(_settings.Size);
        var top = (always ? AlwaysTop : ProfileTop) * DpiScale;
        return new RectangleF(GridLeft * DpiScale, top, width, (rows * TileSize + (rows - 1) * Gap) * DpiScale);
    }

    private bool SectionAt(Point point) => ShowsAlways && point.Y < (PillsTop - AlwaysToPills / 2f) * DpiScale;

    private int SectionCount(bool always) => always ? _alwaysShown : _view.Count - _alwaysShown;

    // After a hotkey switch, Peek briefly ends in one more slot, after a separator like the others: the new profile's
    // pill, or on a side edge its initial in a circle centred in an icon-sized slot.
    private int SwitchBadgeLength(bool horizontal) => horizontal
        ? (int)Math.Ceiling(TextRenderer.MeasureText(Profile?.Name.ToUpperInvariant() ?? "", HeaderFont).Width / DpiScale) + 16
        : PeekIcon;

    private RectangleF SwitchSlot()
    {
        var after = PeekIconRect(PeekTiles);
        var length = SwitchBadgeLength(IsHorizontal) * DpiScale;
        return IsHorizontal
            ? new RectangleF(after.Right + PeekGap * DpiScale, after.Top, length, after.Height)
            : new RectangleF(after.Left, after.Bottom + PeekGap * DpiScale, after.Width, length);
    }

    private RectangleF SwitchBadgeRect()
    {
        var slot = SwitchSlot();
        var height = 20 * DpiScale;
        var circle = 22 * DpiScale;
        return IsHorizontal
            ? new RectangleF(slot.Left, slot.Top + (slot.Height - height) / 2f, slot.Width, height)
            : new RectangleF(slot.Left + (slot.Width - circle) / 2f, slot.Top + (slot.Height - circle) / 2f, circle, circle);
    }

    internal void NextProfileFromHotkey()
    {
        var profiles = _settings.Profiles;
        if (profiles.Count < 2 || Profile is not { } current)
        {
            return;
        }

        SwitchProfile(profiles[(profiles.IndexOf(current) + 1) % profiles.Count].Id);
        PlaySound(SoundCue.Click);
        if (State == RevealState.Open)
        {
            return;
        }

        _switchShown = true;
        if (State == RevealState.Hidden)
        {
            _switchPeeked = true;
            PeekHeld = true;
            SetRevealState(RevealState.Peek);
        }

        ContentSizeChanged();
        _switchTimer.Stop();
        _switchTimer.Start();
        Invalidate();
    }

    private void EndSwitchPeek()
    {
        _switchTimer.Stop();
        if (!_switchShown)
        {
            return;
        }

        _switchShown = false;
        ContentSizeChanged();
        if (_switchPeeked)
        {
            _switchPeeked = false;
            PeekHeld = false;
            if (State == RevealState.Peek && !KeptByPointer(Cursor.Position))
            {
                SetRevealState(RevealState.Hidden);
            }
        }

        Invalidate();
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

    // The slot in a section a drop or a dragged tile would land in: the nearest slot centre, at most one past the last tile.
    private int SlotAt(Point point, bool always, int count)
    {
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var slot = 0; slot <= Math.Min(count, LauncherSettings.ShownCapacity(_settings.Size, always) - 1); slot++)
        {
            var rect = SectionRect(always, slot);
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
        // Cyan squares for Always, a thin tick, then squares in the active profile's colour.
        var always = _settings.Always.Count;
        var total = always + (Profile?.Entries.Count ?? 0);
        var empty = total == 0;
        var count = empty ? 3 : Math.Min(total, MaxMarks);
        var square = 5 * DpiScale;
        var gap = 5 * DpiScale;
        var plus = 7 * DpiScale;
        var overflow = total > MaxMarks;
        var split = always > 0 && always < count;
        var tick = split ? 9 * DpiScale : 0;
        var length = count * square + (count - 1) * gap + (overflow ? plus - square : 0) + tick;
        using var profileBrush = new SolidBrush(ProfileColor(Profile));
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

            if (split && i == always)
            {
                var mid = along - gap / 2f + tick / 2f;
                using var tickPen = new Pen(Color.FromArgb(190, 205, 224, 226), Math.Max(2f, 2.2f * DpiScale));
                if (IsHorizontal)
                {
                    graphics.DrawLine(tickPen, mid, across - 4.5f * DpiScale, mid, across + 4.5f * DpiScale);
                }
                else
                {
                    graphics.DrawLine(tickPen, across - 4.5f * DpiScale, mid, across + 4.5f * DpiScale, mid);
                }

                along += tick;
            }

            var rect = IsHorizontal
                ? new RectangleF(along, across - square / 2f, square, square)
                : new RectangleF(across - square / 2f, along, square, square);
            using var path = RoundedRectangle(rect, 1.5f * DpiScale);
            graphics.FillPath(empty || i < always ? brush : profileBrush, path);
            along += square + gap;
        }
    }

    protected override void DrawPeek(Graphics graphics)
    {
        Rebuild();
        DrawPeekOutline(graphics);
        DrawSwitchBadge(graphics);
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
            else if (i < _peek.Count)
            {
                DrawIcon(graphics, _peek[i], bounds);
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

    private void DrawSwitchBadge(Graphics graphics)
    {
        if (!_switchShown || Profile is not { } profile)
        {
            return;
        }

        var slot = SwitchSlot();
        var middle = (IsHorizontal ? slot.Left : slot.Top) - PeekGap / 2f * DpiScale;
        var thickness = PeekThickness * DpiScale;
        var inset = 8 * DpiScale;
        using (var separator = new Pen(Color.FromArgb(77, Cyan), Math.Max(1f, DpiScale)))
        {
            if (IsHorizontal)
            {
                graphics.DrawLine(separator, middle, inset, middle, thickness - inset);
            }
            else
            {
                graphics.DrawLine(separator, inset, middle, thickness - inset, middle);
            }
        }

        var bounds = SwitchBadgeRect();
        var color = ProfileColor(profile);
        using var path = RoundedRectangle(bounds, Math.Min(bounds.Width, bounds.Height) / 2f);
        using var fill = new SolidBrush(Color.FromArgb(30, color));
        using var pen = new Pen(Color.FromArgb(180, color), Math.Max(1f, DpiScale));
        graphics.FillPath(fill, path);
        graphics.DrawPath(pen, path);
        var name = profile.Name.ToUpperInvariant();
        DrawCenteredText(graphics, IsHorizontal ? name : name[..1], HeaderFont, color, Rectangle.Round(bounds));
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
        Rebuild();
        if (ShowsAlways)
        {
            DrawText(graphics, "ALWAYS", HeaderFont, Cyan, new RectangleF((GridLeft + 2) * DpiScale, LabelTop * DpiScale, 120 * DpiScale, 16 * DpiScale));
            DrawSection(graphics, true);
        }

        DrawPills(graphics);
        DrawSection(graphics, false);
        DrawPillDrag(graphics);

        if (_dragIndex >= 0)
        {
            var size = TileSize * DpiScale;
            var lifted = new RectangleF(_dragPoint.X - size / 2f, _dragPoint.Y - size / 2f, size, size);
            using (var shadow = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            using (var shadowPath = RoundedRectangle(new RectangleF(lifted.X + 3 * DpiScale, lifted.Y + 6 * DpiScale, size, size), 8 * DpiScale))
            {
                graphics.FillPath(shadow, shadowPath);
            }

            DrawTile(graphics, _dragIndex, lifted, InPeek(_view[_dragIndex]), true, false);
        }

        if (_externalDrag)
        {
            DrawDropZone(graphics);
        }

        if (_undo is { } undo)
        {
            DrawUndo(graphics, undo.Text);
        }
    }

    // While a tile is dragged or something is dropped, the others in its section make room around an empty slot.
    private void DrawSection(Graphics graphics, bool always)
    {
        var first = always ? 0 : _alwaysShown;
        var order = Enumerable.Range(first, SectionCount(always)).Where(index => index != _dragIndex).ToList();
        if (_slotIndex >= 0 && _slotAlways == always)
        {
            order.Insert(Math.Min(_slotIndex, order.Count), -1);
        }

        if (order.Count == 0)
        {
            DrawEmptyRow(graphics, always);
            return;
        }

        for (var slot = 0; slot < Math.Min(order.Count, LauncherSettings.ShownCapacity(_settings.Size, always)); slot++)
        {
            var index = order[slot];
            var rect = SectionRect(always, slot);
            if (index < 0)
            {
                DrawSlot(graphics, rect);
                continue;
            }

            DrawTile(graphics, index, rect, InPeek(_view[index]), index == _hoverIndex && _dragIndex < 0, index == _pressIndex);
        }
    }

    private void DrawEmptyRow(Graphics graphics, bool always)
    {
        var row = SectionArea(always);
        row.Height = TileSize * DpiScale;
        var color = always ? Cyan : ProfileColor(Profile);
        using (var path = RoundedRectangle(row, 8 * DpiScale))
        using (var pen = new Pen(Color.FromArgb(90, color), 1.5f * DpiScale) { DashStyle = DashStyle.Dash })
        {
            graphics.DrawPath(pen, path);
        }

        var text = always ? "Drop here to keep it in every profile" : $"Drop or right-click to add to {Profile?.Name}";
        DrawCenteredText(graphics, text, DetailFont, Muted, Rectangle.Round(row));
    }

    // One pill per profile, then + while there is room for another. When the names don't fit, the other profiles
    // shrink to dots in their colour and only the active one keeps its name.
    private void LayoutPills(Graphics graphics)
    {
        _pills.Clear();
        var profiles = _settings.Profiles;
        var height = 20 * DpiScale;
        var top = (PillsTop + 1) * DpiScale;
        var room = (Columns * TileSize + (Columns - 1) * Gap) * DpiScale;
        var widths = profiles.Select(profile => graphics.MeasureString(profile.Name.ToUpperInvariant(), HeaderFont).Width
            + (profile == Profile ? 16 : 27) * DpiScale).ToList();
        var add = profiles.Count < LauncherSettings.MaxProfiles ? 26 * DpiScale : 0;
        var compact = widths.Sum() + add + PillGap * DpiScale * profiles.Count > room;
        var x = GridLeft * DpiScale;
        for (var i = 0; i < profiles.Count; i++)
        {
            var width = compact && profiles[i] != Profile ? 10 * DpiScale : widths[i];
            var pillTop = compact && profiles[i] != Profile ? top + 5 * DpiScale : top;
            _pills.Add((new RectangleF(x, pillTop, width, compact && profiles[i] != Profile ? 10 * DpiScale : height), i));
            x += width + PillGap * DpiScale;
        }

        if (add > 0)
        {
            _pills.Add((new RectangleF(x, top, add, height), AddPill));
        }
    }

    private void DrawPills(Graphics graphics)
    {
        LayoutPills(graphics);
        for (var i = 0; i < _pills.Count; i++)
        {
            var (bounds, index) = _pills[i];
            var hover = i == _hoverPill;
            if (index == AddPill)
            {
                DrawAddPill(graphics, bounds, hover);
                continue;
            }

            var profile = _settings.Profiles[index];
            var color = ProfileColor(profile);
            if (index == _pillDrag)
            {
                using var ghost = RoundedRectangle(bounds, bounds.Height / 2f);
                using var faint = new Pen(Color.FromArgb(70, color), Math.Max(1f, DpiScale)) { DashStyle = DashStyle.Dash };
                graphics.DrawPath(faint, ghost);
                continue;
            }

            if (bounds.Width <= 10 * DpiScale + 0.5f)
            {
                using var dot = new SolidBrush(hover ? color : Color.FromArgb(200, color));
                graphics.FillEllipse(dot, bounds);
                continue;
            }

            var name = profile.Name.ToUpperInvariant();
            if (profile == Profile)
            {
                using var path = RoundedRectangle(bounds, bounds.Height / 2f);
                using var fill = new SolidBrush(Color.FromArgb(30, color));
                using var pen = new Pen(Color.FromArgb(180, color), Math.Max(1f, DpiScale));
                graphics.FillPath(fill, path);
                graphics.DrawPath(pen, path);
                DrawCenteredText(graphics, name, HeaderFont, color, Rectangle.Round(bounds));
                continue;
            }

            var dotSize = 6 * DpiScale;
            using (var dot = new SolidBrush(color))
            {
                graphics.FillEllipse(dot, bounds.Left + 8 * DpiScale, bounds.Top + (bounds.Height - dotSize) / 2f, dotSize, dotSize);
            }

            var text = RectangleF.FromLTRB(bounds.Left + 19 * DpiScale, bounds.Top, bounds.Right, bounds.Bottom);
            DrawCenteredText(graphics, name, HeaderFont, hover ? Foreground : Muted, Rectangle.Round(text));
        }
    }

    // While a pill is dragged: a cyan bar where it will land, and the pill itself following the pointer.
    private void DrawPillDrag(Graphics graphics)
    {
        if (_pillDrag < 0 || _pillDrag >= _settings.Profiles.Count)
        {
            return;
        }

        var profiles = _pills.Where(item => item.Profile >= 0).ToList();
        var x = _pillSlot < profiles.Count ? profiles[_pillSlot].Bounds.Left - PillGap / 2f * DpiScale : profiles[^1].Bounds.Right + PillGap / 2f * DpiScale;
        var top = (PillsTop + 1) * DpiScale;
        using (var bar = new SolidBrush(Cyan))
        {
            graphics.FillRectangle(bar, x - DpiScale, top, 2 * DpiScale, 20 * DpiScale);
        }

        var profile = _settings.Profiles[_pillDrag];
        var color = ProfileColor(profile);
        var name = profile.Name.ToUpperInvariant();
        var width = graphics.MeasureString(name, HeaderFont).Width + 16 * DpiScale;
        var lifted = new RectangleF(_dragPoint.X - width / 2f, top - 4 * DpiScale, width, 20 * DpiScale);
        using var path = RoundedRectangle(lifted, lifted.Height / 2f);
        using var fill = new SolidBrush(Color.FromArgb(240, 12, 18, 26));
        using var pen = new Pen(Color.FromArgb(200, color), Math.Max(1f, DpiScale));
        graphics.FillPath(fill, path);
        graphics.DrawPath(pen, path);
        DrawCenteredText(graphics, name, HeaderFont, color, Rectangle.Round(lifted));
    }

    // A thin outlined pill with a plus drawn as two strokes, so it sits exactly in the middle.
    private void DrawAddPill(Graphics graphics, RectangleF bounds, bool hover)
    {
        using (var path = RoundedRectangle(bounds, bounds.Height / 2f))
        using (var pen = new Pen(hover ? Color.FromArgb(120, Cyan) : Color.FromArgb(36, 56, 62), Math.Max(1f, DpiScale)))
        {
            graphics.DrawPath(pen, path);
        }

        var center = new PointF(bounds.Left + bounds.Width / 2f, bounds.Top + bounds.Height / 2f);
        var arm = 4 * DpiScale;
        using var stroke = new Pen(hover ? Foreground : Muted, 1.3f * DpiScale);
        graphics.DrawLine(stroke, center.X - arm, center.Y, center.X + arm, center.Y);
        graphics.DrawLine(stroke, center.X, center.Y - arm, center.X, center.Y + arm);
    }

    private int PillAt(Point point)
    {
        for (var i = 0; i < _pills.Count; i++)
        {
            var bounds = _pills[i].Bounds;
            bounds.Inflate(PillGap / 2f * DpiScale, 2 * DpiScale);
            if (bounds.Contains(point))
            {
                return i;
            }
        }

        return -1;
    }

    private void DrawTile(Graphics graphics, int index, RectangleF bounds, bool inPeek, bool hover, bool pressed)
    {
        var entry = _view[index];
        var missing = IsMissing(entry);
        var accent = AccentAt(index);
        if (pressed)
        {
            bounds.Inflate(-bounds.Width * 0.025f, -bounds.Height * 0.025f);
        }

        using (var path = RoundedRectangle(bounds, 8 * DpiScale))
        {
            var fillAlpha = missing ? 14 : hover || pressed ? 34 : 26;
            using var fill = new SolidBrush(accent == Cyan ? Color.FromArgb(fillAlpha, 75, 226, 246) : Color.FromArgb(fillAlpha * 3 / 4, accent));
            graphics.FillPath(fill, path);
            if (hover && !missing)
            {
                using var glow = new Pen(Color.FromArgb(50, accent), 4 * DpiScale);
                graphics.DrawPath(glow, path);
            }

            var borderColor = missing ? Color.FromArgb(150, Critical) : Color.FromArgb(hover || pressed ? 180 : 70, accent);
            using var border = new Pen(borderColor, Math.Max(1f, DpiScale)) { DashStyle = missing ? DashStyle.Dash : DashStyle.Solid };
            graphics.DrawPath(border, path);
        }

        if (inPeek)
        {
            LitCorner.Draw(graphics, bounds, 8 * DpiScale, DpiScale, missing ? Critical : accent, topRight: false);
        }

        var icon = TileIcon * DpiScale;
        var iconTop = _settings.TileLabels ? bounds.Top + 10 * DpiScale : bounds.Top + (bounds.Height - icon) / 2f;
        DrawIcon(graphics, entry, new RectangleF(bounds.Left + (bounds.Width - icon) / 2f, iconTop, icon, icon));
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
        graphics.DrawString(entry.Name, DetailFont, brush, label, format);
    }

    private void DrawSlot(Graphics graphics, RectangleF rect)
    {
        using var path = RoundedRectangle(rect, 8 * DpiScale);
        using var pen = new Pen(Color.FromArgb(140, Cyan), 1.5f * DpiScale) { DashStyle = DashStyle.Dash };
        graphics.DrawPath(pen, path);
    }

    // Both sections get a faint outline half an inset around their tiles; the one under the pointer lights up.
    private void DrawDropZone(Graphics graphics)
    {
        var half = Inset / 2f * DpiScale;
        RectangleF zone = default;
        foreach (var always in new[] { true, false })
        {
            var area = SectionArea(always);
            area.Inflate(half, half);
            var active = (_slotIndex >= 0 || _externalFull) && _slotAlways == always;
            var tint = active && _externalFull ? Warning : always ? Cyan : ProfileColor(Profile);
            using var fill = new SolidBrush(Color.FromArgb(active ? 16 : 0, tint));
            using var pen = new Pen(Color.FromArgb(active ? 180 : 60, tint), 1.5f * DpiScale) { DashStyle = DashStyle.Dash };
            using var path = RoundedRectangle(area, 9 * DpiScale);
            graphics.FillPath(fill, path);
            graphics.DrawPath(pen, path);
            if (active)
            {
                zone = area;
            }
        }

        if (zone.IsEmpty)
        {
            return;
        }

        // Two lines over the tiles: what the size shows and what to do about it. Past the size it still adds, so it stays cyan.
        var set = _settings.SetOf(_slotAlways);
        var capacity = LauncherSettings.SetCapacity(_slotAlways);
        var shown = LauncherSettings.ShownCapacity(_settings.Size, _slotAlways);
        var where = _slotAlways ? "Always" : Profile?.Name ?? "";
        string[]? lines = _externalFull
            ? [$"{where} is full · {capacity} of {capacity}", "Remove some to add more"]
            : set.Count >= shown && SizeToShow(set.Count + 1, _slotAlways) is var next && next != _settings.Size
                ? [$"{shown} of {shown} on {_settings.Size}", $"Switch to {next} to see it"]
                : null;
        if (lines is null)
        {
            return;
        }

        var color = _externalFull ? Warning : Cyan;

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

    private void DrawUndo(Graphics graphics, string text)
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

        DrawText(graphics, text, LabelFont, Foreground,
            new RectangleF(bar.Left + 10 * DpiScale, bar.Top + 5 * DpiScale, bar.Width - 80 * DpiScale, bar.Height));
        var undoWidth = 50 * DpiScale;
        _undoHitArea = Rectangle.Round(new RectangleF(bar.Right - undoWidth - 6 * DpiScale, bar.Top, undoWidth, bar.Height));
        DrawCenteredText(graphics, "Undo", HeaderFont, Warning, _undoHitArea);
    }

    // The smallest size that shows this many of a set; Large when none does.
    private static WidgetSize SizeToShow(int count, bool always) =>
        new[] { WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large }.First(size => LauncherSettings.ShownCapacity(size, always) >= count || size == WidgetSize.Large);

    private string? OverflowNotice(bool always)
    {
        var set = _settings.SetOf(always);
        var shown = LauncherSettings.ShownCapacity(_settings.Size, always);
        return set.Count <= shown ? null
            : $"Added. {_settings.Size} shows {shown} {(always ? "in Always" : $"of {Profile?.Name}")}; switch to {SizeToShow(set.Count, always)} to see it.";
    }

    private void DrawIcon(Graphics graphics, LauncherEntry entry, RectangleF bounds)
    {
        if (Lookup(entry) is not { Icon: { } icon } resolved)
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
        var pill = State == RevealState.Open ? PillAt(args.Location) : -1;
        if (pill != _hoverPill)
        {
            _hoverPill = pill;
            Invalidate();
        }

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
        if ((_hoverIndex >= 0 || _hoverPill >= 0) && _dragIndex < 0)
        {
            _hoverIndex = -1;
            _hoverPill = -1;
            Invalidate();
        }
    }

    protected override string? GetBodyAction(Point point) =>
        _undo is not null && _undoHitArea.Contains(point) ? "undo"
        : PillAt(point) is var pill and >= 0 ? $"pill {pill}"
        : TileAt(point) is var index and >= 0 ? $"tile {index}" : null;

    protected override string? GetBodyTooltip(Point point) => PillAt(point) is var pill and >= 0
        ? _pills[pill].Profile == AddPill ? "New profile" : _settings.Profiles[_pills[pill].Profile].Name
        : TileAt(point) is var index and >= 0 ? Describe(_view[index]) : null;

    protected override string? GetPeekTooltip(Point point) => PeekIconAt(point) switch
    {
        PeekTiles => Profile is { } profile && _settings.Profiles.Count > 1 ? $"Open launcher · {profile.Name}" : "Open launcher",
        var index and >= 0 when index < _peek.Count => Describe(_peek[index]),
        >= 0 => "Empty · drop files or links on the open launcher",
        _ => null
    };

    private string Describe(LauncherEntry entry) => IsMissing(entry) ? $"{entry.Name} · missing" : entry.Name;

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

        if (PillAt(point) is var pill and >= 0)
        {
            if (_pills[pill].Profile == AddPill)
            {
                AddProfile();
            }
            else
            {
                SwitchProfile(_settings.Profiles[_pills[pill].Profile].Id);
            }

            Engage();
            return true;
        }

        var index = TileAt(point);
        if (index < 0)
        {
            return false;
        }

        // Ctrl+click is the quick Show in Peek / Remove from Peek; a full Peek still needs the menu to say which tile goes.
        if ((ModifierKeys & Keys.Control) != 0)
        {
            if (_settings.TogglePeek(_view[index].Id))
            {
                PlaySound(SoundCue.Click);
                CommitEntries();
            }
            else
            {
                ShowNotice("Peek holds 3. Right-click the tile and pick which one it replaces.");
            }

            return true;
        }

        Launch(_view[index]);
        return true;
    }

    private void AddProfile()
    {
        if (_settings.AddProfile() is null)
        {
            return;
        }

        CancelReorder();
        ClearUndo();
        CommitEntries();
    }

    protected override bool HandlePeekClick(Point point)
    {
        var index = PeekIconAt(point);
        if (index < 0 || index >= _peek.Count || index == PeekTiles)
        {
            return false;
        }

        Launch(_peek[index]);
        return true;
    }

    private void Launch(LauncherEntry entry)
    {
        if (_sample)
        {
            return;
        }

        if (IsMissing(entry))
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
        if (PillAt(start) is var pill and >= 0 && _pills[pill].Profile >= 0)
        {
            _pillDrag = _pills[pill].Profile;
            _pillSlot = _pillDrag;
            _dragPoint = start;
            _hoverPill = -1;
            Invalidate();
            return true;
        }

        var index = TileAt(start);
        if (index < 0)
        {
            return false;
        }

        _dragIndex = index;
        _dragFromAlways = index < _alwaysShown;
        _slotAlways = _dragFromAlways;
        _slotIndex = _slotAlways ? index : index - _alwaysShown;
        _dragPoint = start;
        _hoverIndex = -1;
        if (_settings.Always.Count == 0)
        {
            ContentSizeChanged();
        }

        Invalidate();
        return true;
    }

    protected override void MoveBodyDrag(Point point)
    {
        if (_pillDrag >= 0)
        {
            _dragPoint = point;
            _pillSlot = _pills.Count(item => item.Profile >= 0 && item.Bounds.Left + item.Bounds.Width / 2f < point.X);
            Invalidate();
            return;
        }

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

        // Dropping into the other section moves the entry there: into Always it leaves every profile, out of Always it
        // joins the active profile. A full section takes nothing.
        _dragPoint = point;
        _slotAlways = SectionAt(point);
        var others = SectionCount(_slotAlways) - (_slotAlways == _dragFromAlways ? 1 : 0);
        var full = _slotAlways != _dragFromAlways && _settings.SetOf(_slotAlways).Count >= LauncherSettings.SetCapacity(_slotAlways);
        _slotIndex = full ? -1 : SlotAt(point, _slotAlways, others);
        Invalidate();
    }

    protected override void EndBodyDrag(Point point)
    {
        if (_pillDrag >= 0)
        {
            var moved = _pillDrag;
            var landing = _pillSlot > moved ? _pillSlot - 1 : _pillSlot;
            _pillDrag = -1;
            _pillSlot = -1;
            if (landing >= 0 && landing != moved)
            {
                _settings.MoveProfile(moved, landing);
                CommitEntries();
            }

            Invalidate();
            return;
        }

        if (_dragIndex < 0)
        {
            return;
        }

        var entry = _view[_dragIndex];
        var always = _slotAlways;
        var to = _slotIndex;
        var crossed = always != _dragFromAlways;
        var from = _dragFromAlways ? _dragIndex : _dragIndex - _alwaysShown;
        _dragIndex = -1;
        _slotIndex = -1;
        if (to >= 0 && crossed && _settings.ShowIn(entry.Id, always ? null : Profile?.Id, true))
        {
            var target = _settings.SetOf(always);
            target.Remove(entry.Id);
            target.Insert(Math.Min(to, target.Count), entry.Id);
            CommitEntries();
        }
        else if (to >= 0 && !crossed && to != from)
        {
            var set = _settings.SetOf(always);
            if (from < set.Count)
            {
                set.RemoveAt(from);
                set.Insert(Math.Min(to, set.Count), entry.Id);
                CommitEntries();
            }
        }
        else if (_settings.Always.Count == 0)
        {
            ContentSizeChanged();
        }

        Invalidate();
    }

    private void CancelReorder()
    {
        _pillDrag = -1;
        _pillSlot = -1;
        if (_dragIndex < 0)
        {
            return;
        }

        _dragIndex = -1;
        _slotIndex = -1;
        if (_settings.Always.Count == 0 && IsHandleCreated)
        {
            ContentSizeChanged();
        }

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
            var open = State == RevealState.Open && packed != -1;
            var index = open ? TileAt(PointToClient(screen)) : -1;
            var pill = open ? PillAt(PointToClient(screen)) : -1;
            MenuTileIndex = index;
            _menuPillId = pill >= 0 && _pills[pill].Profile >= 0 ? _settings.Profiles[_pills[pill].Profile].Id : null;
            MenuPlaces = PlacesAt(PointToClient(screen), open, index);
            ContextMenuStrip = index >= 0 && TileMenu is not null ? TileMenu
                : MenuPillIndex >= 0 && PillMenu is not null ? PillMenu
                : PulseMenu;
        }

        base.WndProc(ref message);
    }

    // An empty Always has no row to right-click, so the pulse menu offers it beside the active profile.
    private IReadOnlyList<LauncherPlace> PlacesAt(Point point, bool open, int tile) =>
        MenuPill is { } pill ? [Place(pill)]
        : open && point.Y >= HeaderHeight * DpiScale && SectionAt(point) ? [Place(null)]
        : tile < 0 && _settings.Always.Count == 0 ? [Place(Profile), Place(null)]
        : [Place(Profile)];

    private LauncherPlace Place(LauncherProfile? profile)
    {
        var capacity = LauncherSettings.SetCapacity(profile is null);
        return new LauncherPlace(profile?.Name ?? "Always", profile?.Id, (profile?.Entries ?? _settings.Always).Count >= capacity, capacity);
    }

    // Runs a picker over the pulse, which stays open behind it, and adds what was picked to the end of the place. Adding
    // to another profile switches to it, so the new tile is in view beside its Undo.
    internal void AddFromMenu(LauncherPlace place, Func<(string Target, string Name)?> pick)
    {
        (string Target, string Name)? picked;
        _adding = true;
        try
        {
            picked = pick();
        }
        finally
        {
            _adding = false;
            ScheduleCollapse();
        }

        if (picked is not var (target, name))
        {
            return;
        }

        var always = place.Profile is null;
        var previous = _settings.ActiveProfile;
        if (!always)
        {
            _settings.ActiveProfile = place.Profile;
        }

        var outcome = _settings.Add(target, name, always, int.MaxValue, out var undo);
        if (outcome != LauncherAdd.Added)
        {
            _settings.ActiveProfile = previous;
            ShowNotice(outcome == LauncherAdd.Full ? $"{place.Name} is full: {place.Capacity} entries. Remove some to add more." : $"{name} is already here.");
            return;
        }

        CancelReorder();
        _hoverIndex = -1;
        var shown = LauncherSettings.ShownCapacity(_settings.Size, always);
        OfferUndo(_settings.SetOf(always).Count > shown ? $"Added \"{name}\". {_settings.Size} shows {shown} of {place.Name}" : $"Added \"{name}\" to {place.Name}", () =>
        {
            _settings.ActiveProfile = previous;
            undo?.Invoke();
        });
        _holdUndo = true;
        CommitEntries();
        SetRevealState(RevealState.Open);
    }

    private LauncherEntry? MenuTileEntry => MenuTileIndex >= 0 && MenuTileIndex < _view.Count ? _view[MenuTileIndex] : null;

    // Remove only deletes an entry no other set lists; otherwise it says which set it leaves.
    internal string MenuTileRemoveText => MenuTileEntry is { } entry && !_settings.Always.Contains(entry.Id) && _settings.Memberships(entry.Id) > 1
        ? $"Remove from {Profile?.Name}" : "Remove";

    internal IReadOnlyList<(string Name, Color Color, string? Profile, bool Shown)> MenuTileSets => MenuTileEntry is not { } entry ? []
        : [("Always", Cyan, null, _settings.Always.Contains(entry.Id)),
           .. _settings.Profiles.Select(profile => (profile.Name, ProfileColor(profile), (string?)profile.Id, profile.Entries.Contains(entry.Id)))];

    internal void ShowMenuTileIn(string? profile, bool show)
    {
        if (MenuTileEntry is not { } entry)
        {
            return;
        }

        // Unticking the only set an entry is in removes it, with the same Undo as Remove.
        if (!show && _settings.Memberships(entry.Id) <= 1)
        {
            RemoveMenuTile();
            return;
        }

        if (!_settings.ShowIn(entry.Id, profile, show))
        {
            var name = profile is null ? "Always" : _settings.Profiles.First(other => other.Id == profile).Name;
            ShowNotice($"{name} is full: {LauncherSettings.SetCapacity(profile is null)} entries. Remove some to add more.");
            return;
        }

        CommitEntries();
    }

    // Ticked for every tile Peek shows, whether picked or one of the first three before any choice.
    internal bool MenuTileInPeek => MenuTileEntry is { } entry && _peek.Contains(entry);

    // Peek is full and this tile isn't in it: the menu offers to replace one of Peek's tiles instead.
    internal IReadOnlyList<(string Name, string Id)> MenuTilePeekReplacements =>
        MenuTileEntry is { } entry && !_peek.Contains(entry) && _peek.Count >= PeekTiles ? [.. _peek.Select(other => (other.Name, other.Id))] : [];

    internal void ToggleMenuTilePeek()
    {
        if (MenuTileEntry is { } entry && _settings.TogglePeek(entry.Id))
        {
            CommitEntries();
        }
    }

    internal void ReplaceMenuTilePeek(string old)
    {
        if (MenuTileEntry is { } entry)
        {
            _settings.ReplacePeek(old, entry.Id);
            CommitEntries();
        }
    }

    // ---- profile pill menu ----

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ContextMenuStrip? PillMenu { get; set; }

    // The profile the pill menu was opened on.
    // Held by id, not position: moving profiles changes positions while the menu is still open.
    private string? _menuPillId;

    internal int MenuPillIndex => MenuPill is { } pill ? _settings.Profiles.IndexOf(pill) : -1;

    private LauncherProfile? MenuPill => _settings.Profiles.FirstOrDefault(profile => profile.Id == _menuPillId);

    internal string MenuPillName => MenuPill?.Name ?? "";

    internal bool CanMovePill(int delta) => MenuPill is not null && MenuPillIndex + delta >= 0 && MenuPillIndex + delta < _settings.Profiles.Count;

    internal bool CanAddProfile => _settings.Profiles.Count < LauncherSettings.MaxProfiles;

    internal bool CanDeletePill => MenuPill is not null && _settings.Profiles.Count > 1;

    // Every profile colour, whether it is this profile's, and which other profile already uses it.
    internal IReadOnlyList<(NoteColor Color, Color Shade, bool Current, string? UsedBy)> MenuPillColors => MenuPill is not { } pill ? []
        : [.. LauncherSettings.ProfileColorOrder.Select(color => (color, NotesPulseForm.TagColor(color), pill.Color == color,
            _settings.Profiles.FirstOrDefault(other => other != pill && other.Color == color)?.Name))];

    internal void SetMenuPillColor(NoteColor color)
    {
        if (MenuPill is { } pill && _settings.Profiles.All(other => other == pill || other.Color != color))
        {
            pill.Color = color;
            CommitEntries();
        }
    }

    internal void MoveMenuPill(int delta)
    {
        if (CanMovePill(delta))
        {
            _settings.MoveProfile(MenuPillIndex, MenuPillIndex + delta);
            CommitEntries();
        }
    }

    internal void AddProfileFromMenu() => AddProfile();

    // With the Launcher focused (opened by a click), Ctrl+Left and Ctrl+Right move the selected profile's pill. The
    // pill menu handles the same keys itself, for the pill it was opened on.
    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (State == RevealState.Open && keyData is (Keys.Control | Keys.Left) or (Keys.Control | Keys.Right) && Profile is { } profile)
        {
            var from = _settings.Profiles.IndexOf(profile);
            var to = from + (keyData == (Keys.Control | Keys.Left) ? -1 : 1);
            if (to >= 0 && to < _settings.Profiles.Count)
            {
                _settings.MoveProfile(from, to);
                CommitEntries();
            }

            return true;
        }

        return base.ProcessCmdKey(ref message, keyData);
    }

    // After a tile or pill menu closes, its shortcuts must not keep acting on the tile or pill it was opened on.
    internal void RestorePulseMenu() => ContextMenuStrip = PulseMenu;

    internal void DeleteMenuPill()
    {
        if (MenuPill is not { } pill || _settings.DeleteProfile(pill.Id) is not { } restore)
        {
            return;
        }

        OfferUndo($"Deleted {pill.Name}", restore);
        CommitEntries();
    }

    internal void RenameMenuPill()
    {
        var at = _pills.FindIndex(item => item.Profile == MenuPillIndex);
        if (MenuPill is not { } pill || at < 0)
        {
            return;
        }

        _renameBox?.Close();
        var bounds = _pills[at].Bounds;
        var width = Math.Max(bounds.Width, 120 * DpiScale);
        var box = new OverlayTextBox(pill.Name, RectangleToScreen(Rectangle.Round(new RectangleF(bounds.Left, bounds.Top, width, bounds.Height))), HeaderFont,
            new OverlayTextOptions(Alignment: HorizontalAlignment.Left));
        box.Finished += (name, end) =>
        {
            if (end == OverlayTextEnd.Commit && !string.IsNullOrWhiteSpace(name))
            {
                pill.Name = name.Trim()[..Math.Min(name.Trim().Length, 20)];
                CommitEntries();
            }
        };
        box.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_renameBox, box))
            {
                _renameBox = null;
            }

            Invalidate();
            ScheduleCollapse();
        };
        _renameBox = box;
        box.ShowOver();
        Invalidate();
    }

    internal bool MenuTileIsLink => MenuTileEntry is { } entry && LauncherTargets.IsLink(entry.Target, out _);

    internal void CopyMenuTile()
    {
        if (MenuTileEntry is { } entry)
        {
            Clipboard.SetText(entry.Target);
        }
    }

    internal void ShowMenuTileLocation()
    {
        if (MenuTileEntry is { } entry && !LauncherTargets.ShowInExplorer(entry.Target))
        {
            ShowNotice($"{entry.Name}: {entry.Target} can't be shown in Explorer.");
        }
    }

    internal void RemoveMenuTile()
    {
        if (MenuTileEntry is not { } entry || _settings.Remove(entry.Id) is not { } removal)
        {
            return;
        }

        OfferUndo($"Removed \"{entry.Name}\"", () => _settings.Restore(removal));
        CommitEntries();
    }

    private void OfferUndo(string text, Action restore)
    {
        _undo = (text, restore);
        _holdUndo = false;
        _undoTimer.Stop();
        _undoTimer.Interval = (int)UndoTime.TotalMilliseconds;
        _undoTimer.Start();
    }

    private void RestoreUndo()
    {
        if (_undo is not { } undo)
        {
            return;
        }

        ClearUndo();
        undo.Restore();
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
        if (_holdUndo)
        {
            _holdUndo = false;
            ScheduleCollapse();
        }

        Invalidate();
    }

    internal void RenameMenuTile()
    {
        if (MenuTileEntry is not { } entry)
        {
            return;
        }

        _renameBox?.Close();
        var index = MenuTileIndex;
        var tile = TileRect(index);
        var top = _settings.TileLabels ? tile.Top + 46 * DpiScale : tile.Bottom - 22 * DpiScale;
        var label = Rectangle.Round(new RectangleF(tile.Left + 3 * DpiScale, top, tile.Width - 6 * DpiScale, 18 * DpiScale));
        var box = new OverlayTextBox(entry.Name, RectangleToScreen(label), DetailFont,
            new OverlayTextOptions(Alignment: HorizontalAlignment.Center));
        box.Finished += (name, end) =>
        {
            if (end == OverlayTextEnd.Commit && !string.IsNullOrWhiteSpace(name))
            {
                entry.Name = name.Trim();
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
        if (_settings.Always.Count == 0)
        {
            Rebuild();
            ContentSizeChanged();
        }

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
        var always = _slotAlways;
        var open = State == RevealState.Open;
        EndExternalDrag();
        if (!open || targets.Count == 0)
        {
            return;
        }

        var where = always ? "Always" : Profile?.Name;
        var at = slot < 0 ? int.MaxValue : slot;
        var outcomes = targets.Select(target => _settings.Add(target, LauncherTargets.DefaultName(target), always, at++)).ToList();
        var added = outcomes.Count(outcome => outcome == LauncherAdd.Added);
        var full = outcomes.Count(outcome => outcome == LauncherAdd.Full);
        var shown = outcomes.Count(outcome => outcome == LauncherAdd.AlreadyShown);
        if (added == 0 && full > 0)
        {
            ShowNotice($"{where} is full: {LauncherSettings.SetCapacity(always)} entries. Remove some to add more.");
            return;
        }

        if (added == 0)
        {
            ShowNotice(targets.Count == 1 ? $"{LauncherTargets.DefaultName(targets[0])} is already here." : "These are already here.");
            return;
        }

        if (full > 0)
        {
            ShowNotice($"Added {added} of {targets.Count}; {where} holds {LauncherSettings.SetCapacity(always)} at most.");
        }
        else if (shown > 0)
        {
            ShowNotice($"Added {added}; {shown} already here.");
        }
        else if (OverflowNotice(always) is { } overflow)
        {
            ShowNotice(overflow);
        }

        CommitEntries();
    }

    private void UpdateExternalDrag(DragEventArgs args)
    {
        var accepted = LauncherTargets.FromData(args.Data).Count > 0;
        var open = State == RevealState.Open;
        var point = PointToClient(new Point(args.X, args.Y));
        _slotAlways = open && SectionAt(point);
        _externalFull = open && accepted && _settings.SetOf(_slotAlways).Count >= LauncherSettings.SetCapacity(_slotAlways);
        args.Effect = accepted && !_externalFull && open ? DragDropEffects.Link : DragDropEffects.None;
        _slotIndex = open && accepted && !_externalFull ? SlotAt(point, _slotAlways, SectionCount(_slotAlways)) : -1;
        Invalidate();
    }

    private void EndExternalDrag()
    {
        _dragOpenTimer.Stop();
        _externalDrag = false;
        _externalFull = false;
        _slotIndex = -1;
        if (_settings.Always.Count == 0)
        {
            ContentSizeChanged();
        }

        Invalidate();
        ScheduleCollapse();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dragOpenTimer.Dispose();
            _undoTimer.Dispose();
            _switchTimer.Dispose();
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

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);
}

// Always when Profile is null.
internal sealed record LauncherPlace(string Name, string? Profile, bool Full, int Capacity);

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
