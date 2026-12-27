using System.ComponentModel;
using System.Drawing.Drawing2D;
using NeonMon.Models;

namespace NeonMon.UI;

internal sealed class QuotaPulseForm : WidgetForm
{
    private const float PeekPadding = 12;
    private const float PeekIcon = 13;
    private const float PeekIconGap = 5;
    private const float PeekSeparator = 18;
    private const float PeekDivider = 11;
    private const float PeekCharWidth = 8.2f;
    private const float ChipGap = 5;
    private const float CountdownGap = 4;

    private static readonly Color ClaudeTint = Color.FromArgb(217, 119, 87);
    private static readonly Color CodexTint = Color.FromArgb(237, 237, 237);
    private static readonly Color AntigravityTint = Color.FromArgb(110, 160, 255);
    private static readonly Color ExhaustedText = Color.FromArgb(170, 70, 84);

    private readonly QuotaSettings _quotaSettings;
    private Font _peekFont = null!;
    private Font _chipFont = null!;
    private readonly System.Windows.Forms.Timer _pulseTimer;
    private QuotaSnapshot _snapshot = QuotaSnapshot.Empty;
    private readonly Dictionary<QuotaProvider, Rectangle> _launchAreas = [];
    private readonly Dictionary<QuotaProvider, Rectangle> _creditAreas = [];
    private readonly Dictionary<QuotaProvider, Rectangle> _noticeAreas = [];
    private IReadOnlySet<QuotaProvider> _installed = QuotaProviders.All.ToHashSet();
    private bool _claudeStatusLine = true;
    private bool _antigravityStatusLine = true;
    private QuotaProvider? _hoveredLaunch;
    private Rectangle _setupPanelArea;
    private string? _hoveredSetup;
    private bool _pulseOn = true;
    private bool _showResults;
    private Rectangle _quotaTabArea;
    private Rectangle _resultsTabArea;
    private string? _hiddenKey;

    public QuotaPulseForm(QuotaSettings settings, Action saveSettings)
        : base(settings, saveSettings)
    {
        _quotaSettings = settings;
        _pulseTimer = new System.Windows.Forms.Timer { Interval = 800 };
        _pulseTimer.Tick += (_, _) =>
        {
            _pulseOn = !_pulseOn;
            Invalidate();
        };
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Local;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal QuotaHistory History { get; set; } = new();

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action? HistoryChanged { get; set; }

    protected override string Title => "QUOTA PULSE";

    private bool ShowRemaining => _quotaSettings.Display == QuotaDisplay.Remaining;

    private bool MaxingOut => _quotaSettings.MaxingOut;

    private bool ShowsQuest => MaxingOut && _quotaSettings.DailyQuest;

    private bool ResultsVisible => _showResults && _quotaSettings.ResultsTab;

    private DailyQuest? Quest(ProviderQuota quota, DateTimeOffset now) => ShowsQuest ? History[quota.Provider].Quest(quota, now, TimeZone) : null;

    private bool RingLit(ProviderQuota quota, DateTimeOffset now) =>
        ShowsQuest && _quotaSettings.QuestDoneRing && History[quota.Provider].QuestDoneToday(now, TimeZone);

    // Four rows leave no room for min-max marks on the hidden tab; the open pulse still shows them.
    private bool TabShowsMinMax => RowCount < 4;

    private bool TabWeeklyAlert(ProviderQuota quota, DateTimeOffset now) => TabShowsMinMax && WeeklyAlert(quota, now);

    private bool WeeklyAlert(ProviderQuota quota, DateTimeOffset now) => MaxingOut && _quotaSettings.WeeklyEndsSoonAlert && quota.WeeklyEndsSoon(now);

    internal void ApplyCodexBackfill(IReadOnlyList<(DateTimeOffset At, QuotaWindow Weekly)> readings)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        BeginInvoke(new Action(() =>
        {
            History[QuotaProvider.Codex].Backfill(readings, Clock());
            HistoryChanged?.Invoke();
            Invalidate();
        }));
    }

    internal void ShowResults(bool show)
    {
        _showResults = show;
        if (ResultsVisible && History.ResultsUnseen)
        {
            History.ResultsUnseen = false;
            HistoryChanged?.Invoke();
        }

        Invalidate();
    }

    internal void PostSnapshot(QuotaSnapshot snapshot)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        BeginInvoke(new Action(() => SetSnapshot(snapshot)));
    }

    internal void SetSnapshot(QuotaSnapshot snapshot)
    {
        var now = Clock();
        var previousPeek = GetLogicalPeekSize(IsHorizontal);
        _snapshot = snapshot;
        if (History.Observe(snapshot, now, TimeZone))
        {
            HistoryChanged?.Invoke();
        }

        // Compared with the last key, not the old snapshot now: a limit can expire or go stale without new data.
        var hiddenKey = HiddenKey(now);
        var hiddenChanged = hiddenKey != _hiddenKey;
        _hiddenKey = hiddenKey;
        UpdatePulseTimer();
        if (State == RevealState.Peek && GetLogicalPeekSize(IsHorizontal) != previousPeek)
        {
            ContentSizeChanged();
        }
        else if (State != RevealState.Hidden || hiddenChanged)
        {
            Invalidate();
        }
    }

    private string HiddenKey(DateTimeOffset now) => string.Join('|', VisibleQuotas.Select(quota =>
        $"{SegmentKey(quota, quota.WorstWindow(now), now)},{SegmentKey(quota, quota.Weekly, now)},{SegmentKey(quota, quota.FiveHour, now)},{RingLit(quota, now)}"));

    private int SegmentKey(ProviderQuota quota, QuotaWindow? window, DateTimeOffset now)
    {
        if (window is null)
        {
            return -1;
        }

        var flags = (quota.IsStale(now) ? 1 : 0) | (quota.UseItOrLoseIt(now) ? 2 : 0) | (WeeklyAlert(quota, now) ? 4 : 0);
        return (int)Math.Round(DisplayValue(window, now)) * 8 + flags;
    }

    internal event Action<QuotaProvider>? CliRequested;

    internal event Action? SetupRequested;

    internal void SetCliAvailability(IReadOnlySet<QuotaProvider> installed, bool claudeStatusLine = true, bool antigravityStatusLine = true)
    {
        if (installed.SetEquals(_installed) && claudeStatusLine == _claudeStatusLine && antigravityStatusLine == _antigravityStatusLine)
        {
            return;
        }

        _installed = installed;
        _claudeStatusLine = claudeStatusLine;
        _antigravityStatusLine = antigravityStatusLine;
        Invalidate();
    }

    private bool IsCliInstalled(QuotaProvider provider) => _installed.Contains(provider);

    private bool IsMissing(ProviderQuota quota) => !IsCliInstalled(quota.Provider) && !quota.HasData;

    // Claude and Antigravity data only arrives through a status line, so an installed CLI without it still shows nothing.
    private bool NeedsStatusLine(ProviderQuota quota) =>
        IsCliInstalled(quota.Provider) && !quota.HasData
        && (quota.Provider == QuotaProvider.Claude ? !_claudeStatusLine : quota.Provider.IsAntigravity() && !_antigravityStatusLine);

    // What a row says instead of its limits, and whether its link opens the CLI or Setup.
    private (string Message, string Link, bool OpensCli)? RowNotice(ProviderQuota quota)
    {
        var name = quota.Provider.CliName();
        if (IsMissing(quota))
        {
            return ($"Install the {name} CLI to see {quota.Provider.LimitName()} limits here.", $"Set up {name}", false);
        }

        if (NeedsStatusLine(quota))
        {
            return ($"{name} sends limits through its status line.", "Connect status line", false);
        }

        if (quota.SwitchedAccount)
        {
            return ("Claude is signed in to another account.", "Open claude", true);
        }

        return quota.Provider.IsAntigravity() && !quota.HasData ? ("Limits arrive the next time you use agy.", "Open agy", true) : null;
    }

    private bool NothingSetUp => !ResultsVisible && VisibleQuotas.All(IsMissing);

    private string? SetupAt(Point point) =>
        _setupPanelArea.Contains(point) ? "panel"
        : ProviderAt(_noticeAreas, point)?.ToString();

    private QuotaProvider? LaunchAreaAt(Point point) => ProviderAt(_launchAreas, point);

    private static QuotaProvider? ProviderAt(Dictionary<QuotaProvider, Rectangle> areas, Point point)
    {
        foreach (var (provider, area) in areas)
        {
            if (area.Contains(point))
            {
                return provider;
            }
        }

        return null;
    }

    protected override bool HandleBodyClick(Point point)
    {
        if (_quotaSettings.ResultsTab && (_quotaTabArea.Contains(point) || _resultsTabArea.Contains(point)))
        {
            ShowResults(_resultsTabArea.Contains(point));
            return true;
        }

        if (ProviderAt(_noticeAreas, point) is { } noticed && RowNotice(_snapshot[noticed]) is { OpensCli: true })
        {
            CliRequested?.Invoke(noticed);
            return true;
        }

        if (SetupAt(point) is not null)
        {
            SetupRequested?.Invoke();
            return true;
        }

        if (LaunchAreaAt(point) is not { } provider)
        {
            return false;
        }

        if (IsCliInstalled(provider))
        {
            CliRequested?.Invoke(provider);
        }
        else
        {
            SetupRequested?.Invoke();
        }

        return true;
    }

    protected override string? GetBodyAction(Point point)
    {
        if (_quotaSettings.ResultsTab && _quotaTabArea.Contains(point))
        {
            return "quota tab";
        }

        if (_quotaSettings.ResultsTab && _resultsTabArea.Contains(point))
        {
            return "results tab";
        }

        if (SetupAt(point) is { } setup)
        {
            return $"setup {setup}";
        }

        return LaunchAreaAt(point) is { } provider ? $"launch {provider}" : null;
    }

    protected override string? GetBodyTooltip(Point point)
    {
        if (_quotaSettings.ResultsTab && _quotaTabArea.Contains(point))
        {
            return "Show quota";
        }

        if (_quotaSettings.ResultsTab && _resultsTabArea.Contains(point))
        {
            return "Show quests and past weeks";
        }

        var setup = SetupAt(point);
        SetHoveredSetup(setup);
        if (setup is not null)
        {
            return ProviderAt(_noticeAreas, point) is { } noticed && RowNotice(_snapshot[noticed]) is { OpensCli: true }
                ? $"Open the {noticed.CliName()} CLI"
                : "Open Setup in Settings";
        }

        var provider = LaunchAreaAt(point);
        SetHoveredLaunch(provider);
        if (ProviderAt(_creditAreas, point) is { } creditProvider && _snapshot[creditProvider].ResetCreditCount > 0)
        {
            return CreditTooltip(_snapshot[creditProvider], Clock());
        }

        return provider is not { } launched ? null
            : !IsCliInstalled(launched) ? $"Set up the {launched.CliName()} CLI"
            : launched == QuotaProvider.Codex ? "Open the Codex CLI"
            : $"Open the {launched.CliName()} CLI to refresh {launched.LimitName()} data";
    }

    private void SetHoveredSetup(string? setup)
    {
        if (setup != _hoveredSetup)
        {
            _hoveredSetup = setup;
            Invalidate();
        }
    }

    private void SetHoveredLaunch(QuotaProvider? provider)
    {
        if (provider != _hoveredLaunch)
        {
            _hoveredLaunch = provider;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHoveredLaunch(null);
        SetHoveredSetup(null);
    }

    internal void RefreshDisplay()
    {
        UpdatePulseTimer();
        ContentSizeChanged();
    }

    protected override void OnRevealStateChanged(RevealState state)
    {
        base.OnRevealStateChanged(state);
        if (state == RevealState.Hidden)
        {
            _showResults = false;
        }

        UpdatePulseTimer();
    }

    // The weekly alert can last a day, so it only blinks while the strip is open; hidden it stays lit.
    private void UpdatePulseTimer()
    {
        var now = Clock();
        var pulsing = _snapshot.Providers.Any(quota => quota.UseItOrLoseIt(now) || (State != RevealState.Hidden && WeeklyAlert(quota, now)));
        if (pulsing && !_pulseTimer.Enabled)
        {
            _pulseTimer.Start();
        }
        else if (!pulsing && _pulseTimer.Enabled)
        {
            _pulseTimer.Stop();
            _pulseOn = true;
        }
    }

    private bool TwoLines => _quotaSettings.HiddenTab != HiddenTabStyle.OneLine;

    private ProviderQuota[] VisibleQuotas => [.. QuotaProviders.All.Where(_quotaSettings.Shows).Select(provider => _snapshot[provider])];

    private int RowCount => QuotaProviders.All.Count(_quotaSettings.Shows);

    // From three rows, Large names its columns once and each row is one line of numbers.
    private bool SharedHeadings => Settings.Size == WidgetSize.Large && RowCount > 2;

    private static Color Tint(QuotaProvider provider) => provider switch
    {
        QuotaProvider.Claude => ClaudeTint,
        QuotaProvider.Codex => CodexTint,
        _ => AntigravityTint
    };

    private static string RowLabel(QuotaProvider provider) => provider switch
    {
        QuotaProvider.Claude => "CLAUDE",
        QuotaProvider.Codex => "CODEX",
        QuotaProvider.Gemini => "GEMINI",
        _ => "CLAUDE + GPT"
    };

    // Antigravity's two limits share one plan, so Medium names the limit before the plan.
    private static IEnumerable<string> CompactChips(ProviderQuota quota)
    {
        if (quota.Provider.IsAntigravity())
        {
            yield return quota.Provider == QuotaProvider.Gemini ? "Gemini" : "C + GPT";
        }

        if (quota.Plan is { } plan)
        {
            yield return plan;
        }
    }

    // One provider keeps the same bar length as each half of the two-provider tab.
    protected override Size GetLogicalHiddenSize(bool horizontal)
    {
        var thickness = TwoLines ? TwoLineTabThickness : 9;
        var length = RowCount > 1 ? 132 : 68;
        return horizontal ? new Size(length, thickness) : new Size(thickness, length);
    }

    // The Quota / Results switch is a bordered control, so the header is taller than System pulse's plain title.
    protected override int HeaderHeight => 28 + (int)BodyShift;

    private const float BodyShift = 4;

    protected override Size GetLogicalOpenSize(WidgetSize size) => (size, RowCount) switch
    {
        (WidgetSize.Small, var rows) => new Size(400, 74 + (rows - 1) * 38 + (int)BodyShift),
        (WidgetSize.Medium, var rows) => new Size(520, 89 + (rows - 1) * 51 + (int)BodyShift),
        (_, > 2 and var rows) => new Size(660, 52 + rows * 52 + (int)BodyShift),
        (_, var rows) => new Size(660, 120 + (rows - 1) * 80 + (int)BodyShift)
    };

    protected override Size GetLogicalPeekSize(bool horizontal)
    {
        var now = Clock();
        return PeekSize(horizontal, VisibleQuotas.Select(quota => GetPeekItem(quota, now)).ToList());
    }

    protected override Size GetLogicalPeekReserve(bool horizontal)
    {
        var widest = new PeekItem("100%", Foreground, "100%");
        return PeekSize(horizontal, VisibleQuotas.Select(_ => widest).ToList());
    }

    private static Size PeekSize(bool horizontal, IReadOnlyList<PeekItem> items)
    {
        var length = 2 * PeekPadding;
        for (var index = 0; index < items.Count; index++)
        {
            length += index == 0 ? 0 : horizontal ? PeekSeparator : PeekDivider;
            length += horizontal ? PeekBlockWidth(items[index]) : PeekBlockHeight(items[index]);
        }

        return horizontal ? new Size((int)Math.Ceiling(length), 28) : new Size(54, (int)Math.Ceiling(length));
    }

    private static float PeekTextWidth(string text) => text.Length * PeekCharWidth;

    private static float PeekBlockWidth(PeekItem item) =>
        PeekIcon + PeekIconGap + PeekTextWidth(item.Primary) + (item.Chip is null ? 0 : ChipGap + PeekTextWidth(item.Chip) + 10)
        + (item.Countdown is null ? 0 : CountdownGap + PeekTextWidth(item.Countdown));

    private static float PeekBlockHeight(PeekItem item) => 14 + 3 + 16 + (item.Chip is null ? 0 : 4 + 17)
        + (item.Countdown is null ? 0 : 15) + (item.Chip?.Contains(' ') == true ? 15 : 0);

    private PeekItem GetPeekItem(ProviderQuota quota, DateTimeOffset now)
    {
        var primary = quota.FiveHour ?? quota.Weekly;
        if (primary is null)
        {
            return new PeekItem("—", Muted, null);
        }

        var color = quota.IsStale(now)
            ? Muted
            : StatusColor(primary.Remaining(now)) == Cyan
                ? quota.UseItOrLoseIt(now) ? Ice : Foreground
                : StatusColor(primary.Remaining(now));
        var stale = quota.IsStale(now);
        var chip = quota.WeeklyRunsOutFirst(now) ? WithReset(FormatPercent(quota.Weekly!, now), quota.Weekly!, now) : null;
        if (!ShowsReset(primary, now))
        {
            return new PeekItem(FormatPercent(primary, now), color, chip);
        }

        var exhausted = IsExhausted(primary, now);
        return new PeekItem(FormatPercent(primary, now), exhausted && !stale ? ExhaustedText : color, chip,
            PeekSpan(primary.TimeLeft(now)), exhausted && !stale ? Foreground : Muted);
    }

    // At 0% the reset time always shows; from 1% to 10% it follows the setting.
    private bool ShowsReset(QuotaWindow window, DateTimeOffset now) =>
        window.ResetsAt is not null && !window.HasReset(now)
        && (IsExhausted(window, now) || (IsLow(window.Remaining(now)) && _quotaSettings.PeekResetWhenLow));

    private string WithReset(string text, QuotaWindow window, DateTimeOffset now) =>
        ShowsReset(window, now) ? $"{text} {PeekSpan(window.TimeLeft(now))}" : text;

    private static string PeekSpan(TimeSpan? span)
    {
        var value = span ?? TimeSpan.Zero;
        return value.TotalHours < 1 ? $"{Math.Max(0, (int)value.TotalMinutes)}m"
            : value.TotalDays < 1 ? $"{(int)value.TotalHours}h{value.Minutes:00}"
            : $"{(int)value.TotalDays}d{value.Hours}h";
    }

    private string FormatPercent(QuotaWindow window, DateTimeOffset now) => $"{DisplayValue(window, now):0}%";

    private double DisplayValue(QuotaWindow window, DateTimeOffset now) => ShowRemaining ? window.Remaining(now) : window.Used(now);

    private static bool IsExhausted(QuotaWindow window, DateTimeOffset now) => Math.Round(window.Remaining(now), MidpointRounding.AwayFromZero) <= 0;

    private static bool IsLow(double remaining) => Math.Round(remaining, MidpointRounding.AwayFromZero) <= 10;

    private Color StatusColor(double remaining) =>
        remaining > 25 ? Cyan
        : MaxingOut && _quotaSettings.LowQuotaColors == LowQuotaColors.Reward ? Ice
        : IsLow(remaining) ? Critical : Warning;

    protected override void DrawHidden(Graphics graphics)
    {
        if (!TwoLines)
        {
            DrawOneLineHidden(graphics);
            return;
        }

        var scale = DeviceDpi / 96f;
        var weeklyThickness = 4f * scale;
        var lineGap = 1.5f * scale;
        var fiveHourThickness = 3.5f * scale;
        var core = ShiftTowardEdge(DrawHiddenTab(graphics, (weeklyThickness + lineGap + fiveHourThickness) / scale), 0.5f * scale);
        var now = Clock();
        var length = IsHorizontal ? core.Width : core.Height;
        var circle = 8.5f * scale;
        var circleGap = 4 * scale;
        var middleGap = 4 * scale;
        var visible = VisibleQuotas;
        if (visible.Length > 2 && _quotaSettings.HiddenTab == HiddenTabStyle.Beads)
        {
            DrawBeads(graphics, core, visible, length, now);
            return;
        }

        var weeklyOnFarSide = Settings.DockEdge is DockEdge.Bottom or DockEdge.Right;
        var weekly = Across(core, weeklyOnFarSide ? weeklyThickness + lineGap : 0, weeklyThickness);
        var fiveHour = Across(core, weeklyOnFarSide ? 0 : weeklyThickness + lineGap, fiveHourThickness);

        // The amber outline is one pixel wide and centred on the weekly line's edge, so that edge sits on a half
        // pixel; anywhere else the outline smears across two rows.
        if (IsHorizontal)
        {
            weekly.Y = MathF.Round(weekly.Y - 0.5f) + 0.5f;
        }
        else
        {
            weekly.X = MathF.Round(weekly.X - 0.5f) + 0.5f;
        }

        var segments = new List<(ProviderQuota, float)>();
        float segment;
        if (visible.Length <= 2)
        {
            // One row, or two with a dot at each end.
            segment = visible.Length == 2 ? (length - 2 * (circle + circleGap) - middleGap) / 2f : length - (circle + circleGap);
            DrawTabDot(graphics, core, visible[0], 0, circle, now);
            segments.Add((visible[0], circle + circleGap));
            if (visible.Length == 2)
            {
                DrawTabDot(graphics, core, visible[1], length - circle, circle, now);
                segments.Add((visible[1], circle + circleGap + segment + middleGap));
            }
        }
        else
        {
            // Every row starts with its mark. Four rows trade the dots for thin caps, which leaves the lines readable.
            var caps = visible.Length > 3;
            var mark = caps ? 3.5f * scale : circle;
            var markGap = (caps ? 2 : 3) * scale;
            var rowGap = 5 * scale;
            segment = (length - visible.Length * (mark + markGap) - (visible.Length - 1) * rowGap) / visible.Length;
            for (var index = 0; index < visible.Length; index++)
            {
                var start = index * (mark + markGap + segment + rowGap);
                if (caps)
                {
                    DrawTabCap(graphics, core, visible[index], start, mark);
                }
                else
                {
                    DrawTabDot(graphics, core, visible[index], start, mark, now);
                }

                segments.Add((visible[index], start + mark + markGap));
            }
        }

        foreach (var (quota, start) in segments)
        {
            DrawStripSegment(graphics, weekly, quota, quota.Weekly, TabWeeklyAlert(quota, now), now, start, segment);
            StrokeAlong(graphics, weekly, start, segment);
            DrawStripSegment(graphics, fiveHour, quota, quota.FiveHour, quota.UseItOrLoseIt(now), now, start, segment);
        }
    }

    private void DrawOneLineHidden(Graphics graphics)
    {
        var core = DrawHiddenTab(graphics);
        var scale = DeviceDpi / 96f;
        var now = Clock();
        var length = IsHorizontal ? core.Width : core.Height;
        var cap = 4 * scale;
        var capGap = 2 * scale;
        var middleGap = 4 * scale;
        var visible = VisibleQuotas;
        if (visible.Length > 2)
        {
            var share = (length - visible.Length * (cap + capGap) - (visible.Length - 1) * middleGap) / visible.Length;
            for (var index = 0; index < visible.Length; index++)
            {
                var quota = visible[index];
                var start = index * (cap + capGap + share + middleGap);
                DrawTabCap(graphics, core, quota, start, cap);
                DrawStripSegment(graphics, core, quota, quota.WorstWindow(now), OneLinePulsing(quota, now), now, start + cap + capGap, share);
            }

            return;
        }

        var segment = visible.Length == 2 ? (length - 2 * (cap + capGap) - middleGap) / 2f : length - (cap + capGap);

        var first = visible[0];
        FillAlong(graphics, core, Tint(first.Provider), 0, cap, 1);
        DrawStripSegment(graphics, core, first, first.WorstWindow(now), OneLinePulsing(first, now), now, cap + capGap, segment);
        if (visible.Length == 2)
        {
            var second = visible[1];
            FillAlong(graphics, core, Tint(second.Provider), length - cap, cap, 1);
            DrawStripSegment(graphics, core, second, second.WorstWindow(now), OneLinePulsing(second, now), now,
                cap + capGap + segment + middleGap, segment);
        }
    }

    private bool OneLinePulsing(ProviderQuota quota, DateTimeOffset now) =>
        quota.UseItOrLoseIt(now) || (TabWeeklyAlert(quota, now) && quota.WorstWindow(now) == quota.Weekly);

    private RectangleF Across(RectangleF core, float offset, float thickness) => IsHorizontal
        ? new RectangleF(core.Left, core.Top + offset, core.Width, thickness)
        : new RectangleF(core.Left + offset, core.Top, thickness, core.Height);

    private void DrawStripSegment(Graphics graphics, RectangleF core, ProviderQuota quota, QuotaWindow? window, bool pulsing, DateTimeOffset now,
        float start, float length)
    {
        FillAlong(graphics, core, StripTrack, start, length, 1);
        if (window is null)
        {
            return;
        }

        var remaining = window.Remaining(now);
        if (ShowRemaining && IsExhausted(window, now))
        {
            FillAlong(graphics, core, Color.FromArgb(quota.IsStale(now) ? 60 : 120, Critical), start, length, 1);
            return;
        }

        var color = pulsing ? Ice : StatusColor(remaining);
        var alpha = quota.IsStale(now) ? 110 : pulsing && !_pulseOn ? 140 : 255;
        FillPart(graphics, core, Color.FromArgb(alpha, color), start, length, DisplayValue(window, now), 3.75f, pulsing ? 1.4f : 1);
    }

    // Fills the line up to a percent and cuts it flat there, so the length reads true. A cut on a whole pixel stays sharp.
    private void FillPart(Graphics graphics, RectangleF core, Color color, float start, float length, double percent, float shortest, float widen = 1)
    {
        if (Math.Round(percent, MidpointRounding.AwayFromZero) <= 0)
        {
            return;
        }

        var line = AlongBounds(core, start, length, widen);
        var filled = Math.Max(shortest * DeviceDpi / 96f, length * (float)Math.Clamp(percent / 100, 0, 1));
        var end = MathF.Round((IsHorizontal ? line.Left : line.Top) + filled, MidpointRounding.AwayFromZero);
        var state = graphics.Save();
        if (percent < 100)
        {
            graphics.SetClip(IsHorizontal ? new RectangleF(0, 0, end, Height) : new RectangleF(0, 0, Width, end), CombineMode.Intersect);
        }

        FillPill(graphics, color, line);
        graphics.Restore(state);
    }

    // Fills part of the hidden-strip bar; start and length run along the strip, widen scales it across.
    private void FillAlong(Graphics graphics, RectangleF core, Color color, float start, float length, float widen) =>
        FillPill(graphics, color, AlongBounds(core, start, length, widen));

    private void StrokeAlong(Graphics graphics, RectangleF core, float start, float length, float logicalWidth = 1)
    {
        var width = logicalWidth * DeviceDpi / 96f;
        var bounds = AlongBounds(core, start, length, 1);
        bounds.Inflate(-width / 2f, -width / 2f);
        using var path = RoundedRectangle(bounds, Math.Min(bounds.Width, bounds.Height) / 2f);
        using var pen = new Pen(Color.FromArgb(230, Warning), width);
        graphics.DrawPath(pen, path);
    }

    // Antigravity's second limit shares the first one's colour, so its mark is hollow.
    private static bool IsHollow(ProviderQuota quota) => quota.Provider == QuotaProvider.ClaudeGpt;

    private RectangleF CircleAlong(RectangleF core, float start, float diameter) => IsHorizontal
        ? new RectangleF(core.Left + start, core.Top + (core.Height - diameter) / 2f, diameter, diameter)
        : new RectangleF(core.Left + (core.Width - diameter) / 2f, core.Top + start, diameter, diameter);

    private void DrawTabDot(Graphics graphics, RectangleF core, ProviderQuota quota, float start, float diameter, DateTimeOffset now)
    {
        var scale = DeviceDpi / 96f;
        var bounds = CircleAlong(core, start, diameter);
        var lit = TabShowsMinMax && RingLit(quota, now);
        if (IsHollow(quota))
        {
            var width = 1.8f * scale;
            var inset = width / 2f + (lit ? 1.25f * scale : 0);
            using var outline = new Pen(Tint(quota.Provider), width);
            graphics.DrawEllipse(outline, RectangleF.Inflate(bounds, -inset, -inset));
        }
        else
        {
            using var brush = new SolidBrush(Tint(quota.Provider));
            graphics.FillEllipse(brush, bounds);
        }

        if (lit)
        {
            // Inside the dot's edge, so the lit dot stays the same size.
            var width = 1.25f * DeviceDpi / 96f;
            bounds.Inflate(-width / 2f, -width / 2f);
            using var pen = new Pen(Ice, width);
            graphics.DrawEllipse(pen, bounds);
        }
    }

    private void DrawTabCap(Graphics graphics, RectangleF core, ProviderQuota quota, float start, float length)
    {
        var scale = DeviceDpi / 96f;
        var bounds = AlongBounds(core, start, length, 1);
        if (!IsHollow(quota))
        {
            using var brush = new SolidBrush(Tint(quota.Provider));
            using var fill = RoundedRectangle(bounds, 1.6f * scale);
            graphics.FillPath(brush, fill);
            return;
        }

        var width = Math.Max(1f, scale);
        bounds.Inflate(-width / 2f, -width / 2f);
        using var path = RoundedRectangle(bounds, 1.2f * scale);
        using var pen = new Pen(Tint(quota.Provider), width);
        graphics.DrawPath(pen, path);
    }

    // Three or four rows as beads on a string: the ring around each dot is the 5-hour limit, the string below it the weekly one.
    private void DrawBeads(Graphics graphics, RectangleF core, ProviderQuota[] quotas, float length, DateTimeOffset now)
    {
        var scale = DeviceDpi / 96f;
        var bead = 11.2f * scale;
        var beadGap = 2.4f * scale;
        var rowGap = 3.4f * scale;
        var line = 2 * scale;
        var segment = (length - quotas.Length * (bead + beadGap) - (quotas.Length - 1) * rowGap) / quotas.Length;
        var weekly = Across(core, ((IsHorizontal ? core.Height : core.Width) - 6 * scale) / 2f, 6 * scale);
        for (var index = 0; index < quotas.Length; index++)
        {
            var quota = quotas[index];
            var start = index * (bead + beadGap + segment + rowGap);
            var ring = RectangleF.Inflate(CircleAlong(core, start, bead), -line / 2f, -line / 2f);
            using (var track = new Pen(StripTrack, line))
            {
                graphics.DrawEllipse(track, ring);
            }

            if (quota.FiveHour is { } window)
            {
                var stale = quota.IsStale(now);
                var pulsing = quota.UseItOrLoseIt(now);
                var empty = ShowRemaining && IsExhausted(window, now);
                var color = empty ? Color.FromArgb(stale ? 60 : 120, Critical)
                    : Color.FromArgb(stale ? 110 : pulsing && !_pulseOn ? 140 : 255, pulsing ? Ice : StatusColor(window.Remaining(now)));
                using var arc = new Pen(color, line);
                graphics.DrawArc(arc, ring, -90, empty ? 360 : (float)Math.Clamp(DisplayValue(window, now) * 3.6, 12, 360));
            }

            var dot = CircleAlong(core, start + (bead - 4.6f * scale) / 2f, 4.6f * scale);
            var lit = TabShowsMinMax && RingLit(quota, now);
            if (IsHollow(quota))
            {
                using var outline = new Pen(lit ? Ice : Tint(quota.Provider), 1.2f * scale);
                graphics.DrawEllipse(outline, RectangleF.Inflate(dot, -0.6f * scale, -0.6f * scale));
            }
            else
            {
                using var brush = new SolidBrush(Tint(quota.Provider));
                graphics.FillEllipse(brush, dot);
                if (lit)
                {
                    using var pen = new Pen(Ice, scale);
                    graphics.DrawEllipse(pen, dot);
                }
            }

            DrawBeadLine(graphics, weekly, quota, now, start + bead + beadGap, segment);
            StrokeAlong(graphics, weekly, start + bead + beadGap, segment, 1.5f);
        }
    }

    // The fill sits inside the outline, so the round start stays visible.
    private void DrawBeadLine(Graphics graphics, RectangleF core, ProviderQuota quota, DateTimeOffset now, float start, float length)
    {
        FillAlong(graphics, core, StripTrack, start, length, 1);
        if (quota.Weekly is not { } window)
        {
            return;
        }

        var inset = 1.25f * DeviceDpi / 96f;
        core = IsHorizontal ? RectangleF.Inflate(core, 0, -inset) : RectangleF.Inflate(core, -inset, 0);
        start += inset;
        length -= 2 * inset;
        var stale = quota.IsStale(now);
        if (ShowRemaining && IsExhausted(window, now))
        {
            FillAlong(graphics, core, Color.FromArgb(stale ? 60 : 120, Critical), start, length, 1);
            return;
        }

        var color = Color.FromArgb(stale ? 110 : 255, TabWeeklyAlert(quota, now) ? Ice : StatusColor(window.Remaining(now)));
        FillPart(graphics, core, color, start, length, DisplayValue(window, now), 2.5f);
    }

    private RectangleF AlongBounds(RectangleF core, float start, float length, float widen)
    {
        if (IsHorizontal)
        {
            var thickness = core.Height * widen;
            return new RectangleF(core.Left + start, core.Top + (core.Height - thickness) / 2f, length, thickness);
        }

        var across = core.Width * widen;
        return new RectangleF(core.Left + (core.Width - across) / 2f, core.Top + start, across, length);
    }

    protected override void DrawPeek(Graphics graphics)
    {
        DrawPeekOutline(graphics);
        var scale = DeviceDpi / 96f;
        var now = Clock();
        var items = VisibleQuotas.Select(quota => (quota.Provider, Item: GetPeekItem(quota, now))).ToList();
        if (IsHorizontal)
        {
            var widths = items.Select(item => MeasurePeekBlock(graphics, item.Item)).ToList();
            var total = widths[0];
            foreach (var width in widths.Skip(1))
            {
                total = total + PeekSeparator * scale + width;
            }

            var x = (Width - total) / 2f;
            var centerY = Height / 2f;
            for (var index = 0; index < items.Count; index++)
            {
                if (index > 0)
                {
                    DrawPeekSeparator(graphics, x + PeekSeparator * scale / 2f, centerY, line: items.Count > 2);
                    x += PeekSeparator * scale;
                }

                DrawPeekBlock(graphics, items[index].Provider, items[index].Item, x, centerY);
                x += widths[index];
            }

            return;
        }

        var y = 12 * scale;
        using var divider = new Pen(Color.FromArgb(64, 75, 226, 246));
        for (var index = 0; index < items.Count; index++)
        {
            if (index > 0)
            {
                graphics.DrawLine(divider, Width / 2f - 11 * scale, y + 5 * scale, Width / 2f + 11 * scale, y + 5 * scale);
                y += PeekDivider * scale;
            }

            y = DrawPeekColumn(graphics, items[index].Provider, items[index].Item, y);
        }
    }

    private void DrawPeekSeparator(Graphics graphics, float x, float centerY, bool line)
    {
        var scale = DeviceDpi / 96f;
        if (line)
        {
            using var pen = new Pen(Color.FromArgb(64, 75, 226, 246));
            graphics.DrawLine(pen, x, centerY - 6 * scale, x, centerY + 6 * scale);
            return;
        }

        using var separator = new SolidBrush(Muted);
        graphics.FillEllipse(separator, x - 1.2f * scale, centerY - 1.2f * scale, 2.4f * scale, 2.4f * scale);
    }

    private float MeasurePeekBlock(Graphics graphics, PeekItem item)
    {
        var scale = DeviceDpi / 96f;
        var width = (PeekIcon + PeekIconGap) * scale + MeasureText(graphics, item.Primary, _peekFont);
        if (item.Countdown is not null)
        {
            width += CountdownGap * scale + MeasureText(graphics, item.Countdown, _peekFont);
        }

        if (item.Chip is not null)
        {
            width += ChipGap * scale + MeasureText(graphics, item.Chip, _peekFont) + 8 * scale;
        }

        return width;
    }

    private void DrawPeekBlock(Graphics graphics, QuotaProvider provider, PeekItem item, float x, float centerY)
    {
        var scale = DeviceDpi / 96f;
        DrawGlyph(graphics, provider, new RectangleF(x, centerY - PeekIcon * scale / 2f, PeekIcon * scale, PeekIcon * scale));
        x += (PeekIcon + PeekIconGap) * scale;
        var textHeight = TextLineHeight(graphics, _peekFont, 0);
        var textWidth = MeasureText(graphics, item.Primary, _peekFont);
        DrawText(graphics, item.Primary, _peekFont, item.Color, new RectangleF(x, centerY - textHeight / 2f, textWidth + 2 * scale, textHeight));
        if (item.Countdown is not null)
        {
            var countdownWidth = MeasureText(graphics, item.Countdown, _peekFont);
            DrawText(graphics, item.Countdown, _peekFont, item.CountdownColor,
                new RectangleF(x + textWidth + CountdownGap * scale, centerY - textHeight / 2f, countdownWidth + 2 * scale, textHeight));
            textWidth += CountdownGap * scale + countdownWidth;
        }

        if (item.Chip is not null)
        {
            DrawWeeklyChip(graphics, item.Chip, x + textWidth + ChipGap * scale, centerY);
        }
    }

    private float DrawPeekColumn(Graphics graphics, QuotaProvider provider, PeekItem item, float y)
    {
        var scale = DeviceDpi / 96f;
        var centerX = Width / 2f;
        DrawGlyph(graphics, provider, new RectangleF(centerX - 7 * scale, y, 14 * scale, 14 * scale));
        y += 17 * scale;
        var textHeight = TextLineHeight(graphics, _peekFont, 0);
        var textWidth = MeasureText(graphics, item.Primary, _peekFont);
        DrawText(graphics, item.Primary, _peekFont, item.Color, new RectangleF(centerX - textWidth / 2f, y, textWidth + 2 * scale, textHeight));
        y += 16 * scale;
        if (item.Countdown is not null)
        {
            var countdownWidth = MeasureText(graphics, item.Countdown, _peekFont);
            DrawText(graphics, item.Countdown, _peekFont, item.CountdownColor, new RectangleF(centerX - countdownWidth / 2f, y - scale, countdownWidth + 2 * scale, textHeight));
            y += 15 * scale;
        }

        if (item.Chip is not null)
        {
            // The side column is too narrow for "3% 2d3h", so the chip's reset time goes underneath.
            var parts = item.Chip.Split(' ', 2);
            var chipWidth = MeasureText(graphics, parts[0], _peekFont) + 8 * scale;
            DrawWeeklyChip(graphics, parts[0], centerX - chipWidth / 2f, y + 4 * scale + 8.5f * scale);
            y += 21 * scale;
            if (parts.Length == 2)
            {
                var resetWidth = MeasureText(graphics, parts[1], _peekFont);
                DrawText(graphics, parts[1], _peekFont, Color.FromArgb(200, Warning), new RectangleF(centerX - resetWidth / 2f, y, resetWidth + 2 * scale, textHeight));
                y += 15 * scale;
            }
        }

        return y;
    }

    private void DrawWeeklyChip(Graphics graphics, string text, float x, float centerY)
    {
        var scale = DeviceDpi / 96f;
        var textWidth = MeasureText(graphics, text, _peekFont);
        var textHeight = TextLineHeight(graphics, _peekFont, 0);
        var chip = new RectangleF(x, centerY - 8.5f * scale, textWidth + 8 * scale, 17 * scale);
        using var path = RoundedRectangle(chip, 4 * scale);
        using var fill = new SolidBrush(Color.FromArgb(42, Warning));
        using var border = new Pen(Color.FromArgb(170, Warning));
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
        DrawText(graphics, text, _peekFont, Warning, new RectangleF(x + 4 * scale, centerY - textHeight / 2f, textWidth + 2 * scale, textHeight));
    }

    protected override void DrawTitle(Graphics graphics)
    {
        _quotaTabArea = Rectangle.Empty;
        _resultsTabArea = Rectangle.Empty;
        if (!_quotaSettings.ResultsTab)
        {
            base.DrawTitle(graphics);
            return;
        }

        var scale = DeviceDpi / 96f;
        var x = 10 * scale;
        var top = (HeaderHeight - 18) / 2f * scale;
        var height = 18 * scale;
        var quotaWidth = MeasureText(graphics, "QUOTA", HeaderFont) + 16 * scale;
        var resultsWidth = MeasureText(graphics, "RESULTS", HeaderFont) + 16 * scale;
        _quotaTabArea = Rectangle.Round(new RectangleF(x, top, quotaWidth, height));
        _resultsTabArea = Rectangle.Round(new RectangleF(x + quotaWidth, top, resultsWidth, height));

        using var outline = RoundedRectangle(new RectangleF(x + 0.5f, top + 0.5f, quotaWidth + resultsWidth - 1, height - 1), 4 * scale);
        using (var selected = new SolidBrush(Color.FromArgb(35, Cyan)))
        {
            var state = graphics.Save();
            graphics.SetClip(outline);
            graphics.FillRectangle(selected, ResultsVisible ? _resultsTabArea : _quotaTabArea);
            graphics.Restore(state);
        }

        using (var border = new Pen(Color.FromArgb(72, 75, 226, 246)))
        {
            graphics.DrawPath(border, outline);
        }

        DrawCenteredText(graphics, "QUOTA", HeaderFont, ResultsVisible ? Muted : Cyan, _quotaTabArea);
        DrawCenteredText(graphics, "RESULTS", HeaderFont, ResultsVisible ? Cyan : Muted, _resultsTabArea);
        if (History.ResultsUnseen && !ResultsVisible)
        {
            using var dot = new SolidBrush(Cyan);
            graphics.FillEllipse(dot, _resultsTabArea.Right - 5.5f * scale, top + 2.5f * scale, 3.5f * scale, 3.5f * scale);
        }
    }

    protected override void DrawBody(Graphics graphics)
    {
        var now = Clock();
        var scale = DeviceDpi / 96f;
        var visible = VisibleQuotas;
        var size = Settings.Size;
        var shared = SharedHeadings;
        var (cardX, cardWidth, cardHeight, firstCard, pitch, inset) = size switch
        {
            WidgetSize.Small => (8f, 56f, 32f, 34f, 38f, 2f),
            WidgetSize.Medium => (8f, 100f, 45f, 33f, 51f, 5f),
            _ when shared => (10f, 142f, 44f, 50f, 52f, 4f),
            _ => (10f, 142f, 72f, 34f, 80f, 4f)
        };
        float CardTop(int index) => (firstCard + index * pitch + BodyShift) * scale;

        _launchAreas.Clear();
        _creditAreas.Clear();
        _noticeAreas.Clear();
        _setupPanelArea = Rectangle.Empty;
        if (NothingSetUp)
        {
            var lastCard = firstCard + (visible.Length - 1) * pitch;
            DrawSetupPanel(graphics, RectangleF.FromLTRB(cardX * scale, (firstCard + BodyShift) * scale, Width - cardX * scale,
                (lastCard + cardHeight + BodyShift) * scale), size);
            return;
        }

        for (var index = 0; index < visible.Length; index++)
        {
            var area = Rectangle.Round(new RectangleF(cardX * scale, CardTop(index), cardWidth * scale, cardHeight * scale));
            _launchAreas[visible[index].Provider] = area;
            DrawLaunchOutline(graphics, visible[index].Provider, area);
        }

        if (shared)
        {
            DrawSharedHeadings(graphics);
        }

        for (var index = 1; index < visible.Length && !shared; index++)
        {
            var above = firstCard + (index - 1) * pitch;
            var y = ((above + cardHeight + above + pitch) / 2f + BodyShift) * scale;
            using var divider = new Pen(Color.FromArgb(22, 75, 226, 246));
            graphics.DrawLine(divider, 16 * scale, y, Width - 16 * scale, y);
        }

        for (var index = 0; index < visible.Length; index++)
        {
            var quota = visible[index];
            var top = (firstCard + index * pitch + inset + BodyShift) * scale;
            var cardTop = CardTop(index);
            if (!ResultsVisible && RowNotice(quota) is { } notice)
            {
                if (shared)
                {
                    DrawSharedCard(graphics, quota, now, top);
                }
                else if (size == WidgetSize.Large)
                {
                    DrawLargeCard(graphics, quota, now, top);
                }
                else
                {
                    DrawCompactCard(graphics, quota, now, top, size);
                }

                var cellsLeft = size switch { WidgetSize.Small => 68f, WidgetSize.Medium => 112f, _ => 160f };
                DrawNoticeRow(graphics, quota.Provider, notice.Message, notice.Link, RectangleF.FromLTRB(cellsLeft * scale, cardTop, Width - cardX * scale, cardTop + cardHeight * scale), size);
                continue;
            }

            if (shared)
            {
                DrawSharedCard(graphics, quota, now, top);
                if (ResultsVisible)
                {
                    DrawSharedResults(graphics, quota, now, cardTop + 3 * scale);
                }
                else
                {
                    DrawSharedColumns(graphics, quota, now, cardTop + 3 * scale);
                }

                continue;
            }

            if (size == WidgetSize.Large)
            {
                DrawLargeCard(graphics, quota, now, top);
                if (ResultsVisible)
                {
                    DrawLargeResultsColumns(graphics, quota, now, top);
                }
                else
                {
                    DrawLargeColumns(graphics, quota, now, top);
                }

                continue;
            }

            DrawCellOutlines(graphics, cardTop, cardHeight * scale, size);
            DrawCompactCard(graphics, quota, now, top, size);
            var small = size == WidgetSize.Small;
            var first = new RectangleF((small ? 72 : 116) * scale, top, (small ? 150 : 186) * scale, 30 * scale);
            var second = new RectangleF((small ? 236 : 318) * scale, top, (small ? 150 : 188) * scale, 30 * scale);
            if (ResultsVisible)
            {
                DrawQuestDots(graphics, quota, now, first.X, top + (small ? 8 : 4) * scale, small ? null : first.Width);
                DrawLastWeekCompact(graphics, quota, now, second, size);
            }
            else
            {
                DrawCompactCell(graphics, quota, quota.FiveHour, now, first, fiveHour: true, size);
                DrawCompactCell(graphics, quota, quota.Weekly, now, second, fiveHour: false, size);
            }
        }
    }

    // Empty state when no visible provider has a CLI or data: one invitation instead of rows of dashes.
    private void DrawSetupPanel(Graphics graphics, RectangleF area, WidgetSize size)
    {
        var scale = DeviceDpi / 96f;
        _setupPanelArea = Rectangle.Round(area);
        var hovered = _hoveredSetup == "panel";
        using (var path = RoundedRectangle(new RectangleF(area.X + 0.5f, area.Y + 0.5f, area.Width - 1, area.Height - 1), 5 * scale))
        {
            if (hovered)
            {
                using var fill = new SolidBrush(Color.FromArgb(18, 75, 226, 246));
                graphics.FillPath(fill, path);
            }

            using var border = new Pen(Color.FromArgb(hovered ? 165 : 72, 75, 226, 246));
            graphics.DrawPath(border, path);
        }

        using (var accent = new SolidBrush(Cyan))
        {
            graphics.FillRectangle(accent, area.X, area.Y + 8 * scale, 2 * scale, area.Height - 16 * scale);
        }

        var button = MeasureText(graphics, "Set up", DetailFont) + 20 * scale;
        var buttonArea = new RectangleF(area.Right - 12 * scale - button, area.Y + area.Height / 2f - 11 * scale, button, 22 * scale);
        using (var path = RoundedRectangle(buttonArea, 5 * scale))
        using (var border = new Pen(Cyan))
        {
            graphics.DrawPath(border, path);
        }

        DrawCenteredText(graphics, "Set up", DetailFont, Cyan, Rectangle.Round(buttonArea));

        var left = area.X + 14 * scale;
        var textWidth = buttonArea.X - 12 * scale - left;
        var titleHeight = TextLineHeight(graphics, LabelFont, 2 * scale);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        var detail = size == WidgetSize.Small
            ? "Needs a CLI and a paid plan."
            : "Quota pulse shows their usage limits. Each needs its CLI and a paid plan.";
        var lines = size == WidgetSize.Large ? 2 : 1;
        var top = area.Y + (area.Height - titleHeight - lines * detailHeight) / 2f;
        DrawText(graphics, "Set up Claude Code or Codex", LabelFont, Foreground, new RectangleF(left, top, textWidth, titleHeight));
        if (lines == 1)
        {
            DrawText(graphics, detail, DetailFont, Muted, new RectangleF(left, top + titleHeight, textWidth, detailHeight));
        }
        else
        {
            DrawText(graphics, "Quota pulse shows their usage limits.", DetailFont, Muted, new RectangleF(left, top + titleHeight, textWidth, detailHeight));
            DrawText(graphics, "Each needs its CLI and a paid plan. NeonMon walks you through it.", DetailFont, Muted,
                new RectangleF(left, top + titleHeight + detailHeight, textWidth, detailHeight));
        }
    }

    // Row-level empty state: the metric cells become one line that says what is missing and links to the next step.
    private void DrawNoticeRow(Graphics graphics, QuotaProvider provider, string message, string link, RectangleF area, WidgetSize size)
    {
        var scale = DeviceDpi / 96f;
        var hovered = _hoveredSetup == provider.ToString();
        _noticeAreas[provider] = Rectangle.Round(area);

        using (var path = RoundedRectangle(new RectangleF(area.X + 0.5f, area.Y + 0.5f, area.Width - 1, area.Height - 1), 5 * scale))
        {
            if (hovered)
            {
                using var fill = new SolidBrush(Color.FromArgb(18, 75, 226, 246));
                graphics.FillPath(fill, path);
            }

            using var border = new Pen(Color.FromArgb(hovered ? 165 : 34, 75, 226, 246));
            graphics.DrawPath(border, path);
        }

        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        var textTop = area.Y + (area.Height - detailHeight) / 2f;
        var linkWidth = MeasureText(graphics, link, DetailFont) + 2 * scale;
        var linkArea = new RectangleF(area.Right - 12 * scale - linkWidth, textTop, linkWidth, detailHeight);
        DrawText(graphics, link, DetailFont, Ice, linkArea with { Width = linkArea.Width + 10 * scale });
        using (var underline = new Pen(Color.FromArgb(hovered ? 255 : 110, Ice), scale))
        {
            var y = textTop + detailHeight - 2 * scale;
            graphics.DrawLine(underline, linkArea.X, y, linkArea.X + linkWidth - 2 * scale, y);
        }

        if (size != WidgetSize.Small)
        {
            DrawText(graphics, message, DetailFont, Muted, new RectangleF(area.X + 10 * scale, textTop, linkArea.X - 12 * scale - area.X - 10 * scale, detailHeight));
        }
    }

    // Faint outlines around the two metric cells of a Small or Medium row, lined up with the provider card.
    private void DrawCellOutlines(Graphics graphics, float top, float height, WidgetSize size)
    {
        var scale = DeviceDpi / 96f;
        var cells = size == WidgetSize.Small ? new[] { (68f, 158f), (232f, 158f) } : [(112f, 194f), (314f, 196f)];
        using var pen = new Pen(Color.FromArgb(34, 75, 226, 246));
        foreach (var (x, width) in cells)
        {
            using var path = RoundedRectangle(new RectangleF(x * scale + 0.5f, top + 0.5f, width * scale - 1, height - 1), 5 * scale);
            graphics.DrawPath(pen, path);
        }
    }

    private void DrawSharedHeadings(Graphics graphics)
    {
        var scale = DeviceDpi / 96f;
        var verb = ShowRemaining ? "LEFT" : "USED";
        string[] headings = ResultsVisible
            ? [ShowsQuest ? "QUESTS THIS WEEK" : "QUESTS", "LAST WEEK", "LAST 8 WEEKS"]
            : [$"5-HOUR {verb}", $"WEEKLY {verb}", ShowsQuest ? "DAILY QUEST" : "WEEKLY BUDGET"];
        var height = TextLineHeight(graphics, LabelFont, 2 * scale);
        for (var index = 0; index < headings.Length; index++)
        {
            DrawText(graphics, headings[index], LabelFont, Muted, new RectangleF((166 + index * 164) * scale, (31 + BodyShift) * scale, 150 * scale, height));
        }
    }

    private void DrawSharedCard(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float top)
    {
        var scale = DeviceDpi / 96f;
        var left = 16 * scale;
        DrawCardTitle(graphics, quota, left, top);
        var lineTop = top + 20 * scale;
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        if (quota.ResetCreditCount > 0)
        {
            var chip = $"↻ {quota.ResetCreditCount} {(quota.ResetCreditCount == 1 ? "reset" : "resets")}";
            DrawCreditChip(graphics, quota, now, chip, left, lineTop);
            left += MeasureText(graphics, chip, _chipFont) + 14 * scale;
        }

        var (text, color) = CardAge(quota, now);
        DrawText(graphics, text, DetailFont, color, new RectangleF(left, lineTop, 148 * scale - left, detailHeight));
    }

    private void DrawSharedColumns(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float top)
    {
        var scale = DeviceDpi / 96f;
        DrawSharedCell(graphics, quota, quota.FiveHour, now, new RectangleF(166 * scale, top, 146 * scale, 40 * scale), fiveHour: true);
        DrawSharedCell(graphics, quota, quota.Weekly, now, new RectangleF(330 * scale, top, 146 * scale, 40 * scale), fiveHour: false);
        var area = new RectangleF(494 * scale, top, 150 * scale, 40 * scale);
        if (!ShowsQuest)
        {
            var budget = quota.WeeklyBudgetPerDay(now);
            DrawSharedValue(graphics, budget is null ? "—" : $"{budget.Value:0.0}%", budget is null || quota.IsStale(now) ? Muted : Ice,
                budget is null ? "" : "/day", "", Muted, area);
            return;
        }

        var stale = quota.IsStale(now);
        if (Quest(quota, now) is not { } quest)
        {
            DrawSharedValue(graphics, "—", Muted, "", quota.Weekly is { NotStarted: true } ? "waiting for first use" : "waiting for weekly data", Muted, area);
            DrawSharedBar(graphics, area, 0, stale);
            return;
        }

        var (detail, color) = QuestVerdict(quota, quest, now);
        DrawSharedValue(graphics, $"{quest.Progress:0}", stale ? Muted : Foreground, $"/ {quest.Target:0}%", detail, color, area);
        DrawSharedBar(graphics, area, quest.Target <= 0 ? 1 : (float)Math.Clamp(quest.Progress / quest.Target, 0, 1), stale);
    }

    private void DrawSharedCell(Graphics graphics, ProviderQuota quota, QuotaWindow? window, DateTimeOffset now, RectangleF area, bool fiveHour)
    {
        var scale = DeviceDpi / 96f;
        var flagged = fiveHour ? quota.UseItOrLoseIt(now) : WeeklyAlert(quota, now);
        var detail = window is null ? "no data"
            : NoResetText(window, now) is { } text ? text
            : flagged ? $"▲ ends in {FormatSpan(window.TimeLeft(now))}"
            : fiveHour ? $"{FormatSpan(window.TimeLeft(now))} · {Local(window.ResetsAt!.Value):HH:mm}"
            : $"{Local(window.ResetsAt!.Value):ddd HH:mm} · {FormatSpan(window.TimeLeft(now))}";
        DrawSharedValue(graphics, window is null ? "—" : FormatPercent(window, now), window is null ? Muted : ValueColor(quota, window, now, fiveHour),
            "", detail, flagged ? PulseColor(Warning) : Muted, area);
        DrawBar(graphics, quota, window, now, new RectangleF(area.X, area.Y + SharedBarTop * scale, area.Width, 3 * scale));
    }

    private const float SharedBarTop = 27;

    private void DrawSharedValue(Graphics graphics, string value, Color valueColor, string unit, string detail, Color detailColor, RectangleF area)
    {
        var scale = DeviceDpi / 96f;
        var valueHeight = TextLineHeight(graphics, ValueFont, 2 * scale);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        var valueWidth = MeasureText(graphics, value, ValueFont);
        var detailTop = area.Y + valueHeight - detailHeight - 2 * scale;
        DrawText(graphics, value, ValueFont, valueColor, new RectangleF(area.X, area.Y, valueWidth + 2 * scale, valueHeight));
        DrawText(graphics, unit, DetailFont, Muted, new RectangleF(area.X + valueWidth + 4 * scale, detailTop, 60 * scale, detailHeight));
        DrawTextRight(graphics, detail, DetailFont, detailColor, new RectangleF(area.X, detailTop, area.Width, detailHeight));
    }

    private void DrawSharedBar(Graphics graphics, RectangleF area, float fraction, bool stale)
    {
        var scale = DeviceDpi / 96f;
        using var track = new SolidBrush(Track);
        graphics.FillRectangle(track, area.X, area.Y + SharedBarTop * scale, area.Width, 3 * scale);
        if (fraction > 0)
        {
            using var fill = new SolidBrush(Color.FromArgb(stale ? 110 : 255, Cyan));
            graphics.FillRectangle(fill, area.X, area.Y + SharedBarTop * scale, Math.Max(2, area.Width * fraction), 3 * scale);
        }
    }

    private void DrawSharedResults(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float top)
    {
        var scale = DeviceDpi / 96f;
        DrawQuestDots(graphics, quota, now, 166 * scale, top + 6 * scale, 146 * scale);
        var area = new RectangleF(330 * scale, top, 146 * scale, 40 * scale);
        var history = History[quota.Provider];
        if (history.Weeks.Count == 0)
        {
            var current = CurrentWeekUsed(quota, now);
            DrawSharedValue(graphics, current is { } soFar ? $"{soFar:0}%" : "—", current is null ? Muted : Foreground, "", "this week so far", Muted, area);
        }
        else
        {
            var used = history.Weeks[^1].Used;
            var maxed = MaxingOut && used >= _quotaSettings.MaxedAt;
            var streak = history.Streak(_quotaSettings.MaxedAt);
            DrawSharedValue(graphics, $"{used:0}%", maxed ? Ice : Foreground, "",
                maxed ? streak > 1 ? $"★ maxed · {streak} weeks" : "★ maxed" : MaxingOut ? $"{100 - used:0}% unused" : "used",
                maxed ? Ice : MaxingOut ? Warning : Muted, area);
        }

        DrawWeekBars(graphics, quota, now, new RectangleF(494 * scale, top + 4 * scale, 150 * scale, 32 * scale));
    }

    private void DrawLargeResultsColumns(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float top)
    {
        var scale = DeviceDpi / 96f;
        var labelHeight = TextLineHeight(graphics, LabelFont, 2 * scale);
        var valueHeight = TextLineHeight(graphics, UptimeFont, 0);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);

        DrawText(graphics, ShowsQuest ? "QUESTS THIS WEEK" : "QUESTS", LabelFont, Muted, new RectangleF(166 * scale, top, 146 * scale, labelHeight));
        DrawQuestDots(graphics, quota, now, 166 * scale, top + labelHeight + 6 * scale, 146 * scale);

        var history = History[quota.Provider];
        var valueTop = top + labelHeight;
        var detailTop = valueTop + valueHeight + 8 * scale;
        if (history.Weeks.Count == 0)
        {
            // Until a week has finished, the current one keeps the column alive.
            DrawText(graphics, "THIS WEEK SO FAR", LabelFont, Muted, new RectangleF(330 * scale, top, 146 * scale, labelHeight));
            var current = CurrentWeekUsed(quota, now);
            DrawText(graphics, current is { } used ? $"{used:0}%" : "—", UptimeFont, current is null ? Muted : Foreground,
                new RectangleF(330 * scale, valueTop, 146 * scale, valueHeight + 2));
            var left = quota.Weekly?.TimeLeft(now) is { } span ? $" · {FormatSpan(span)} left" : string.Empty;
            DrawText(graphics, $"first week tracked{left}", DetailFont, Muted, new RectangleF(330 * scale, detailTop, 146 * scale, detailHeight));
        }
        else
        {
            DrawText(graphics, "LAST WEEK", LabelFont, Muted, new RectangleF(330 * scale, top, 146 * scale, labelHeight));
            var used = history.Weeks[^1].Used;
            var maxed = MaxingOut && used >= _quotaSettings.MaxedAt;
            var value = $"{used:0}%";
            var valueWidth = MeasureText(graphics, value, UptimeFont);
            DrawText(graphics, value, UptimeFont, maxed ? Ice : Foreground, new RectangleF(330 * scale, valueTop, valueWidth + 2 * scale, valueHeight + 2));
            if (maxed)
            {
                DrawText(graphics, "★ maxed", DetailFont, Ice,
                    new RectangleF(330 * scale + valueWidth + 5 * scale, valueTop + valueHeight - detailHeight - scale, 70 * scale, detailHeight));
                var streak = history.Streak(_quotaSettings.MaxedAt);
                DrawText(graphics, streak == 1 ? "streak 1 week" : $"streak {streak} weeks", DetailFont, Muted,
                    new RectangleF(330 * scale, detailTop, 146 * scale, detailHeight));
            }
            else if (MaxingOut)
            {
                DrawText(graphics, $"{100 - used:0}% left on the table", DetailFont, Warning, new RectangleF(330 * scale, detailTop, 146 * scale, detailHeight));
            }
            else
            {
                DrawText(graphics, "of the weekly limit used", DetailFont, Muted, new RectangleF(330 * scale, detailTop, 146 * scale, detailHeight));
            }
        }

        DrawText(graphics, "LAST 8 WEEKS", LabelFont, Muted, new RectangleF(494 * scale, top, 150 * scale, labelHeight));
        DrawWeekBars(graphics, quota, now, new RectangleF(494 * scale, top + labelHeight + 4 * scale, 150 * scale, 34 * scale));
    }

    private static double? CurrentWeekUsed(ProviderQuota quota, DateTimeOffset now) =>
        quota.Weekly is { } weekly && !weekly.HasReset(now) ? weekly.Used(now) : null;

    private void DrawLastWeekCompact(Graphics graphics, ProviderQuota quota, DateTimeOffset now, RectangleF area, WidgetSize size)
    {
        var scale = DeviceDpi / 96f;
        var history = History[quota.Provider];
        var valueHeight = TextLineHeight(graphics, ValueFont, 2 * scale);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        var detailArea = new RectangleF(area.X, area.Y + valueHeight - detailHeight - 2 * scale, area.Width, detailHeight);
        if (history.Weeks.Count == 0)
        {
            var current = CurrentWeekUsed(quota, now);
            DrawText(graphics, current is { } soFar ? $"{soFar:0}%" : "—", ValueFont, current is null ? Muted : Foreground,
                new RectangleF(area.X, area.Y, area.Width * 0.45f, valueHeight));
            var left = quota.Weekly?.TimeLeft(now) is { } span ? $" · {FormatSpan(span)} left" : string.Empty;
            DrawTextRight(graphics, size == WidgetSize.Small ? "this wk" : $"this week so far{left}", DetailFont, Muted, detailArea);
            if (size == WidgetSize.Medium)
            {
                DrawWeekBars(graphics, quota, now, new RectangleF(area.X, area.Y + valueHeight + 3 * scale, area.Width, 9 * scale));
            }

            return;
        }

        var used = history.Weeks[^1].Used;
        var maxed = MaxingOut && used >= _quotaSettings.MaxedAt;
        DrawText(graphics, $"{used:0}%", ValueFont, maxed ? Ice : Foreground, new RectangleF(area.X, area.Y, area.Width * 0.45f, valueHeight));
        var streak = history.Streak(_quotaSettings.MaxedAt);
        var detail = (size, maxed) switch
        {
            (WidgetSize.Small, true) => "last wk ★",
            (WidgetSize.Small, false) => "last wk",
            (_, true) => streak > 1 ? $"last wk ★ maxed · {streak} wk streak" : "last wk ★ maxed",
            _ => MaxingOut ? $"last wk · {100 - used:0}% unused" : "last week"
        };
        DrawTextRight(graphics, detail, DetailFont, maxed ? Ice : Muted, detailArea);
        if (size == WidgetSize.Medium)
        {
            DrawWeekBars(graphics, quota, now, new RectangleF(area.X, area.Y + valueHeight + 3 * scale, area.Width, 9 * scale));
        }
    }

    // Done days fill ice, missed days ring amber, today is a dashed ring and days still ahead are faint.
    private void DrawQuestDots(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float x, float y, float? textWidth)
    {
        var scale = DeviceDpi / 96f;
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        if (!ShowsQuest)
        {
            DrawText(graphics, "daily quest is off", DetailFont, Muted, new RectangleF(x, y, (textWidth ?? 150 * scale), detailHeight));
            return;
        }

        var days = History[quota.Provider].WeekDays(now, TimeZone);
        if (days.Count == 0)
        {
            DrawText(graphics, "waiting for weekly data", DetailFont, Muted, new RectangleF(x, y, (textWidth ?? 150 * scale), detailHeight));
            return;
        }

        var size = 8 * scale;
        var gap = 4 * scale;
        var width = Math.Max(1f, scale);
        for (var i = 0; i < days.Count; i++)
        {
            var bounds = new RectangleF(x + i * (size + gap) + width / 2f, y + width / 2f, size - width, size - width);
            switch (days[i])
            {
                case QuestDayState.Done:
                    using (var brush = new SolidBrush(Ice))
                    {
                        graphics.FillEllipse(brush, x + i * (size + gap), y, size, size);
                    }

                    break;
                case QuestDayState.Missed:
                    using (var pen = new Pen(Warning, width))
                    {
                        graphics.DrawEllipse(pen, bounds);
                    }

                    break;
                case QuestDayState.Today:
                    using (var pen = new Pen(Cyan, width) { DashStyle = DashStyle.Dash })
                    {
                        graphics.DrawEllipse(pen, bounds);
                    }

                    break;
                default:
                    using (var pen = new Pen(Color.FromArgb(90, Muted), width))
                    {
                        graphics.DrawEllipse(pen, bounds);
                    }

                    break;
            }
        }

        if (textWidth is not { } available)
        {
            return;
        }

        var done = days.Count(day => day == QuestDayState.Done);
        var counted = days.Count(day => day != QuestDayState.Ahead);
        var today = History[quota.Provider].QuestDoneToday(now, TimeZone) ? "today done" : "today in progress";
        var text = Settings.Size == WidgetSize.Large ? $"{done} of {counted} · {today}" : $"{done} of {counted} quests";
        DrawText(graphics, text, DetailFont, Muted, new RectangleF(x, y + size + 5 * scale, available, detailHeight));
    }

    // Finished weeks, then the current week as an open bar that fills as it is used.
    private void DrawWeekBars(Graphics graphics, ProviderQuota quota, DateTimeOffset now, RectangleF area)
    {
        var scale = DeviceDpi / 96f;
        var history = History[quota.Provider];
        var slots = QuotaHistory.KeptWeeks;
        var gap = 3 * scale;
        var width = Math.Min(9 * scale, (area.Width - gap * (slots - 1)) / slots);
        var finished = history.Weeks.TakeLast(slots - 1).ToList();
        var offset = slots - 1 - finished.Count;
        using var empty = new SolidBrush(Track);
        for (var i = 0; i < slots - 1; i++)
        {
            var x = area.X + i * (width + gap);
            if (i < offset)
            {
                graphics.FillRectangle(empty, x, area.Bottom - 2 * scale, width, 2 * scale);
                continue;
            }

            var used = finished[i - offset].Used;
            using var brush = new SolidBrush(!MaxingOut ? Cyan : used >= _quotaSettings.MaxedAt ? Ice : used >= 70 ? Cyan : Warning);
            graphics.FillRectangle(brush, x, area.Bottom - BarHeight(used), width, BarHeight(used));
        }

        var currentX = area.X + (slots - 1) * (width + gap);
        if (CurrentWeekUsed(quota, now) is not { } current)
        {
            graphics.FillRectangle(empty, currentX, area.Bottom - 2 * scale, width, 2 * scale);
            return;
        }

        var line = Math.Max(1f, scale);
        using (var outline = new Pen(Color.FromArgb(150, Cyan), line) { DashStyle = DashStyle.Dash })
        {
            graphics.DrawRectangle(outline, currentX + line / 2f, area.Y + line / 2f, width - line, area.Height - line);
        }

        using var fill = new SolidBrush(Cyan);
        graphics.FillRectangle(fill, currentX, area.Bottom - BarHeight(current), width, BarHeight(current));

        float BarHeight(double used) => Math.Max(2 * scale, area.Height * (float)Math.Clamp(used / 100, 0, 1));
    }

    private void DrawLaunchOutline(Graphics graphics, QuotaProvider provider, Rectangle area)
    {
        if (area.IsEmpty || !IsCliInstalled(provider))
        {
            return;
        }

        var scale = DeviceDpi / 96f;
        var hovered = _hoveredLaunch == provider;
        using var path = RoundedRectangle(new RectangleF(area.X + 0.5f, area.Y + 0.5f, area.Width - 1, area.Height - 1), 5 * scale);
        if (hovered)
        {
            using var fill = new SolidBrush(Color.FromArgb(18, 75, 226, 246));
            graphics.FillPath(fill, path);
        }

        using var border = new Pen(Color.FromArgb(hovered ? 165 : 72, 75, 226, 246));
        graphics.DrawPath(border, path);
    }

    private void DrawCompactCard(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float top, WidgetSize size)
    {
        var scale = DeviceDpi / 96f;
        var small = size == WidgetSize.Small;
        DrawGlyph(graphics, quota.Provider, new RectangleF(14 * scale, top + 3 * scale, 15 * scale, 15 * scale), IsCliInstalled(quota.Provider) ? 255 : 90);

        if (small)
        {
            if (quota.ResetCreditCount > 0)
            {
                DrawCreditChip(graphics, quota, now, $"↻{quota.ResetCreditCount}", 33 * scale, top + 2.5f * scale);
            }
        }
        else
        {
            var chipRight = 33 * scale;
            foreach (var chip in CompactChips(quota).Where(chip => ChipFits(graphics, chip, chipRight, 106 * scale)))
            {
                chipRight += DrawOutlineChip(graphics, chip, chipRight, top + 2.5f * scale, Muted, Color.FromArgb(46, 75, 226, 246)) + 4 * scale;
            }

            if (quota.ResetCreditCount > 0)
            {
                DrawCreditChip(graphics, quota, now, $"↻{quota.ResetCreditCount}", chipRight, top + 2.5f * scale);
            }

            var (age, color) = CardAge(quota, now);
            DrawText(graphics, age, DetailFont, color, new RectangleF(14 * scale, top + 23 * scale, 92 * scale, TextLineHeight(graphics, DetailFont, 2 * scale)));
        }
    }

    // One line for the card: how old the numbers are, or why there are none.
    private (string Text, Color Color) CardAge(ProviderQuota quota, DateTimeOffset now) =>
        IsMissing(quota) ? ("not set up", Muted)
        : quota.SwitchedAccount ? ("new account", Muted)
        : NeedsStatusLine(quota) || (quota.Provider.IsAntigravity() && !quota.HasData) ? ("no data yet", AgeColor(quota, now))
        : (EndpointNote(quota, now) is { } note ? note[^1] : AgeText(quota, now), AgeColor(quota, now));

    private void DrawCompactCell(Graphics graphics, ProviderQuota quota, QuotaWindow? window, DateTimeOffset now, RectangleF area, bool fiveHour, WidgetSize size)
    {
        var scale = DeviceDpi / 96f;
        var valueHeight = TextLineHeight(graphics, ValueFont, 2 * scale);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        var value = window is null ? "—" : FormatPercent(window, now);
        var valueColor = window is null ? Muted : ValueColor(quota, window, now, fiveHour);
        DrawText(graphics, value, ValueFont, valueColor, new RectangleF(area.X, area.Y, area.Width * 0.45f, valueHeight));

        var detail = window is null ? IsMissing(quota) ? "not installed" : "no data" : fiveHour ? FiveHourDetail(window, now, size) : WeeklyDetail(window, now, size);
        var flagged = fiveHour ? quota.UseItOrLoseIt(now) : WeeklyAlert(quota, now);
        DrawTextRight(graphics, detail, DetailFont, flagged ? PulseColor(Warning) : Muted,
            new RectangleF(area.X, area.Y + valueHeight - detailHeight - 2 * scale, area.Width, detailHeight));
        DrawBar(graphics, quota, window, now, new RectangleF(area.X, area.Y + valueHeight + scale, area.Width, 3 * scale),
            fiveHour ? null : QuestSlice(quota, now));
    }

    // Today's quest as a fixed span of the weekly bar: from where the bar stood at midnight, or at a reset today, to today's
    // target. Progress from before a reset shortens it, and a quest finished before one has nothing left to mark.
    private (float Start, float End)? QuestSlice(ProviderQuota quota, DateTimeOffset now)
    {
        if (Quest(quota, now) is null)
        {
            return null;
        }

        var history = History[quota.Provider];
        var span = history.DayTarget - history.DayCarried;
        if (history.DayCarried > 0 && span <= 0)
        {
            return null;
        }

        var start = ShowRemaining ? history.DayStartRemaining - span : 100 - history.DayStartRemaining;
        return ((float)Math.Clamp(start / 100, 0, 1), (float)Math.Clamp((start + span) / 100, 0, 1));
    }

    private void DrawLargeCard(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float top)
    {
        var scale = DeviceDpi / 96f;
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        var left = 16 * scale;

        DrawCardTitle(graphics, quota, left, top);
        var lineTop = top + 20 * scale;
        if (quota.ResetCreditCount > 0)
        {
            var expiry = quota.EarliestCreditExpiry is { } expires ? $" · exp {Local(expires):MMM d}" : string.Empty;
            var noun = quota.ResetCreditCount == 1 ? "reset" : "resets";
            DrawCreditChip(graphics, quota, now, $"↻ {quota.ResetCreditCount} {noun}{expiry}", left, lineTop - 1 * scale);
            lineTop += 19 * scale;
            DrawText(graphics, $"{quota.Source} · {AgeText(quota, now)}", DetailFont, AgeColor(quota, now), new RectangleF(left, lineTop, 132 * scale, detailHeight));
        }
        else if (EndpointNote(quota, now) is { } note)
        {
            DrawText(graphics, quota.CapturedAt is null ? quota.Source : $"{quota.Source} · {AgeText(quota, now)}", DetailFont, Muted,
                new RectangleF(left, lineTop, 132 * scale, detailHeight));
            for (var i = 0; i < Math.Min(2, note.Length); i++)
            {
                DrawText(graphics, note[i], DetailFont, Warning, new RectangleF(left, lineTop + (i + 1) * 14 * scale, 132 * scale, detailHeight));
            }
        }
        else if (RowNotice(quota) is not null)
        {
            DrawText(graphics, CardAge(quota, now).Text, DetailFont, Muted, new RectangleF(left, lineTop, 132 * scale, detailHeight));
        }
        else
        {
            DrawText(graphics, quota.Source, DetailFont, Muted, new RectangleF(left, lineTop, 132 * scale, detailHeight));
            DrawText(graphics, AgeText(quota, now), DetailFont, AgeColor(quota, now), new RectangleF(left, lineTop + 14 * scale, 132 * scale, detailHeight));
        }
    }

    private void DrawCardTitle(Graphics graphics, ProviderQuota quota, float left, float top)
    {
        var scale = DeviceDpi / 96f;
        DrawGlyph(graphics, quota.Provider, new RectangleF(left, top, 14 * scale, 14 * scale), IsCliInstalled(quota.Provider) ? 255 : 90);
        var name = RowLabel(quota.Provider);
        var nameWidth = MeasureText(graphics, name, LabelFont);
        DrawText(graphics, name, LabelFont, Muted, new RectangleF(left + 19 * scale, top + scale, nameWidth + 12 * scale, TextLineHeight(graphics, LabelFont, 2 * scale)));
        if (quota.Plan is not null && ChipFits(graphics, quota.Plan, left + 25 * scale + nameWidth, 150 * scale))
        {
            DrawOutlineChip(graphics, quota.Plan, left + 25 * scale + nameWidth, top, Muted, Color.FromArgb(46, 75, 226, 246));
        }
    }

    private void DrawLargeColumns(Graphics graphics, ProviderQuota quota, DateTimeOffset now, float top)
    {
        var scale = DeviceDpi / 96f;
        var verb = ShowRemaining ? "LEFT" : "USED";
        var weeklyLabel = quota.Provider == QuotaProvider.Claude ? $"WEEKLY {verb} · ALL MODELS" : $"WEEKLY {verb}";
        DrawLargeCell(graphics, quota, quota.FiveHour, now, new RectangleF(166 * scale, top, 146 * scale, 64 * scale), $"5-HOUR {verb}", fiveHour: true);
        DrawLargeCell(graphics, quota, quota.Weekly, now, new RectangleF(330 * scale, top, 146 * scale, 64 * scale), weeklyLabel, fiveHour: false);
        var lastColumn = new RectangleF(494 * scale, top, 150 * scale, 64 * scale);
        if (ShowsQuest)
        {
            DrawQuest(graphics, quota, now, lastColumn);
        }
        else
        {
            DrawBudget(graphics, quota, now, lastColumn);
        }
    }

    private void DrawQuest(Graphics graphics, ProviderQuota quota, DateTimeOffset now, RectangleF area)
    {
        var scale = DeviceDpi / 96f;
        var labelHeight = TextLineHeight(graphics, LabelFont, 2 * scale);
        var valueHeight = TextLineHeight(graphics, UptimeFont, 0);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        DrawText(graphics, "DAILY QUEST", LabelFont, Muted, new RectangleF(area.X, area.Y, area.Width, labelHeight));

        var barTop = area.Y + labelHeight + valueHeight + scale;
        if (Quest(quota, now) is not { } quest)
        {
            DrawText(graphics, "—", UptimeFont, Muted, new RectangleF(area.X, area.Y + labelHeight, area.Width, valueHeight + 2));
            DrawBar(graphics, quota, null, now, new RectangleF(area.X, barTop, area.Width, 3 * scale));
            DrawText(graphics, "waiting for weekly data", DetailFont, Muted, new RectangleF(area.X, barTop + 7 * scale, area.Width, detailHeight));
            return;
        }

        var stale = quota.IsStale(now);
        var value = $"{quest.Progress:0}";
        var valueWidth = MeasureText(graphics, value, UptimeFont);
        DrawText(graphics, value, UptimeFont, stale ? Muted : Foreground, new RectangleF(area.X, area.Y + labelHeight, valueWidth + 2 * scale, valueHeight + 2));
        DrawText(graphics, $"/ {quest.Target:0}%", DetailFont, Muted,
            new RectangleF(area.X + valueWidth + 4 * scale, area.Y + labelHeight + valueHeight - detailHeight - scale, 60 * scale, detailHeight));

        using (var trackBrush = new SolidBrush(Track))
        using (var fill = new SolidBrush(Color.FromArgb(stale ? 110 : 255, Cyan)))
        {
            graphics.FillRectangle(trackBrush, area.X, barTop, area.Width, 3 * scale);
            var fraction = quest.Target <= 0 ? 1 : (float)Math.Clamp(quest.Progress / quest.Target, 0, 1);
            if (fraction > 0)
            {
                graphics.FillRectangle(fill, area.X, barTop, Math.Max(2, area.Width * fraction), 3 * scale);
            }
        }

        var (detail, color) = QuestVerdict(quota, quest, now);
        DrawText(graphics, detail, DetailFont, color, new RectangleF(area.X, barTop + 7 * scale, area.Width, detailHeight));
    }

    private (string Text, Color Color) QuestVerdict(ProviderQuota quota, DailyQuest quest, DateTimeOffset now)
    {
        if (quest.Done)
        {
            return ("done for today", Ice);
        }

        var projected = quota.ProjectedWeeklyUsed(now);
        if (projected >= _quotaSettings.MaxedAt)
        {
            return ("on track to max out", Ice);
        }

        // A quarter of the week in, the average rate says enough to warn about.
        if (projected is { } used && quota.Weekly?.TimeLeftFraction(now) <= 0.75 && 100 - used >= 15)
        {
            return ($"~{100 - used:0}% will go unused", Warning);
        }

        return ($"{Math.Max(1, Math.Ceiling(quest.Left)):0}% to go today", Muted);
    }

    private void DrawLargeCell(Graphics graphics, ProviderQuota quota, QuotaWindow? window, DateTimeOffset now, RectangleF area, string label, bool fiveHour)
    {
        var scale = DeviceDpi / 96f;
        var labelHeight = TextLineHeight(graphics, LabelFont, 2 * scale);
        var valueHeight = TextLineHeight(graphics, UptimeFont, 0);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        DrawText(graphics, label, LabelFont, Muted, new RectangleF(area.X, area.Y, area.Width, labelHeight));

        var value = window is null ? "—" : FormatPercent(window, now);
        var valueColor = window is null ? Muted : ValueColor(quota, window, now, fiveHour);
        DrawText(graphics, value, UptimeFont, valueColor, new RectangleF(area.X, area.Y + labelHeight, area.Width, valueHeight + 2));

        var barTop = area.Y + labelHeight + valueHeight + scale;
        DrawBar(graphics, quota, window, now, new RectangleF(area.X, barTop, area.Width, 3 * scale));

        string detail;
        var detailColor = Muted;
        if (window is null)
        {
            detail = IsMissing(quota) ? "not installed" : "no data";
        }
        else if (fiveHour ? quota.UseItOrLoseIt(now) : WeeklyAlert(quota, now))
        {
            detail = $"▲ {window.Remaining(now):0}% left · resets in {FormatSpan(window.TimeLeft(now))}";
            detailColor = PulseColor(Warning);
        }
        else
        {
            detail = fiveHour ? FiveHourDetail(window, now, WidgetSize.Large) : WeeklyDetail(window, now, WidgetSize.Large);
        }

        DrawText(graphics, detail, DetailFont, detailColor, new RectangleF(area.X, barTop + 7 * scale, area.Width, detailHeight));
    }

    private void DrawBudget(Graphics graphics, ProviderQuota quota, DateTimeOffset now, RectangleF area)
    {
        var scale = DeviceDpi / 96f;
        var labelHeight = TextLineHeight(graphics, LabelFont, 2 * scale);
        var valueHeight = TextLineHeight(graphics, ValueFont, 2 * scale);
        var detailHeight = TextLineHeight(graphics, DetailFont, 2 * scale);
        DrawText(graphics, "WEEKLY BUDGET", LabelFont, Muted, new RectangleF(area.X, area.Y, area.Width, labelHeight));

        var budget = quota.WeeklyBudgetPerDay(now);
        if (budget is null)
        {
            DrawText(graphics, "—", ValueFont, Muted, new RectangleF(area.X, area.Y + labelHeight, area.Width, valueHeight));
            return;
        }

        var value = $"{budget.Value:0.0}%";
        var valueWidth = MeasureText(graphics, value, ValueFont);
        var valueTop = area.Y + labelHeight;
        DrawText(graphics, value, ValueFont, quota.IsStale(now) ? Muted : Ice, new RectangleF(area.X, valueTop, valueWidth + 2 * scale, valueHeight));
        DrawText(graphics, "/day", DetailFont, Muted, new RectangleF(area.X + valueWidth + 4 * scale, valueTop + valueHeight - detailHeight - 2 * scale, 40 * scale, detailHeight));
    }

    private void DrawBar(Graphics graphics, ProviderQuota quota, QuotaWindow? window, DateTimeOffset now, RectangleF track,
        (float Start, float End)? slice = null)
    {
        var scale = DeviceDpi / 96f;
        using var trackBrush = new SolidBrush(Track);
        graphics.FillRectangle(trackBrush, track);
        if (window is null)
        {
            return;
        }

        var color = StatusColor(window.Remaining(now));
        var alpha = quota.IsStale(now) ? 110 : 255;
        using var fill = new SolidBrush(Color.FromArgb(alpha, color));
        var fraction = (float)Math.Clamp(DisplayValue(window, now) / 100d, 0, 1);
        if (Math.Round(DisplayValue(window, now), MidpointRounding.AwayFromZero) > 0)
        {
            graphics.FillRectangle(fill, track.X, track.Y, Math.Max(2, track.Width * fraction), track.Height);
        }

        if (slice is { } quest)
        {
            // Inside the slice, the part still filled is lighter and the part not filled is tinted track.
            using var light = new SolidBrush(Color.FromArgb(alpha, (color.R + 255) / 2, (color.G + 255) / 2, (color.B + 255) / 2));
            using var tint = new SolidBrush(Color.FromArgb(quota.IsStale(now) ? 40 : 70, Cyan));
            if (fraction > quest.Start)
            {
                var end = Math.Min(fraction, quest.End);
                graphics.FillRectangle(light, track.X + track.Width * quest.Start, track.Y, track.Width * (end - quest.Start), track.Height);
            }

            if (quest.End > fraction)
            {
                var start = Math.Max(fraction, quest.Start);
                graphics.FillRectangle(tint, track.X + track.Width * start, track.Y, track.Width * (quest.End - start), track.Height);
            }
        }

        if (window.TimeLeftFraction(now) is { } timeLeft)
        {
            var tickFraction = ShowRemaining ? timeLeft : 1 - timeLeft;
            var x = track.X + track.Width * (float)tickFraction;
            using var tick = new SolidBrush(Color.FromArgb(215, Ice));
            graphics.FillRectangle(tick, x - 0.5f * scale, track.Y - 3 * scale, Math.Max(1f, scale), 9 * scale);
        }
    }

    private Color ValueColor(ProviderQuota quota, QuotaWindow window, DateTimeOffset now, bool fiveHour)
    {
        if (quota.IsStale(now))
        {
            return Muted;
        }

        var status = StatusColor(window.Remaining(now));
        if (status != Cyan)
        {
            return status;
        }

        return (fiveHour ? quota.UseItOrLoseIt(now) : WeeklyAlert(quota, now)) ? Ice : Foreground;
    }

    private Color PulseColor(Color color) => _pulseOn ? color : Color.FromArgb(150, color);

    private DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, TimeZone);

    private string FiveHourDetail(QuotaWindow window, DateTimeOffset now, WidgetSize size)
    {
        if (NoResetText(window, now) is { } text)
        {
            return size == WidgetSize.Large ? text : $"5h · {ShortNoReset(window)}";
        }

        var left = FormatSpan(window.TimeLeft(now));
        var at = Local(window.ResetsAt!.Value).ToString("HH:mm");
        return size switch
        {
            WidgetSize.Small => $"5h · {left}",
            WidgetSize.Medium => $"5h · {left} · {at}",
            _ => $"resets in {left} · {at}"
        };
    }

    private string WeeklyDetail(QuotaWindow window, DateTimeOffset now, WidgetSize size)
    {
        if (NoResetText(window, now) is { } text)
        {
            return size == WidgetSize.Large ? text : $"wk · {ShortNoReset(window)}";
        }

        var left = FormatSpan(window.TimeLeft(now));
        var at = Local(window.ResetsAt!.Value).ToString("ddd HH:mm");
        return size switch
        {
            WidgetSize.Small => $"wk · {at}",
            WidgetSize.Medium => $"wk · {at} · {left}",
            _ => $"resets {at} · {left}"
        };
    }

    // Why a window has no reset time to count down to, or null when it has one.
    private static string? NoResetText(QuotaWindow window, DateTimeOffset now) =>
        window.NotStarted ? "starts when you use it" : window.HasReset(now) || window.ResetsAt is null ? "reset · awaiting fresh data" : null;

    private static string ShortNoReset(QuotaWindow window) => window.NotStarted ? "not started" : "reset";

    private static string FormatSpan(TimeSpan? span)
    {
        if (span is not { } value)
        {
            return "—";
        }

        return value.TotalDays >= 1
            ? $"{(int)value.TotalDays}d{value.Hours:00}h"
            : $"{(int)value.TotalHours}h{value.Minutes:00}m";
    }

    private static string AgeText(ProviderQuota quota, DateTimeOffset now)
    {
        if (quota.CapturedAt is not { } captured)
        {
            return quota.Provider switch
            {
                QuotaProvider.Claude => "open the claude CLI to sync",
                QuotaProvider.Codex => "open Codex to sync",
                _ => "open agy to sync"
            };
        }

        var age = now - captured;
        var text = age.TotalMinutes < 1 ? "just now"
            : age.TotalMinutes < 60 ? $"{(int)age.TotalMinutes} min ago"
            : age.TotalHours < 48 ? $"{(int)age.TotalHours}h ago"
            : $"{(int)age.TotalDays}d ago";
        return quota.IsStale(now) ? $"{text} · stale"
            : quota.Provider.IsAntigravity() && age.TotalHours >= 1 ? $"last used {text}"
            : text;
    }

    private static Color AgeColor(ProviderQuota quota, DateTimeOffset now) => quota.IsStale(now) ? Warning : Muted;

    // Why the Claude endpoint fallback could not refresh stale data, split into "reason" and "action" lines.
    private string[]? EndpointNote(ProviderQuota quota, DateTimeOffset now) =>
        quota.Provider == QuotaProvider.Claude && quota.IsStale(now) && _snapshot.ClaudeEndpointStatus is { } status
            ? status.Split(" · ")
            : null;

    private void DrawCreditChip(Graphics graphics, ProviderQuota quota, DateTimeOffset now, string text, float x, float y)
    {
        var expiringSoon = quota.EarliestCreditExpiry is { } expires && expires - now <= TimeSpan.FromDays(3);
        var color = expiringSoon ? Warning : Ice;
        var width = DrawOutlineChip(graphics, text, x, y, color, Color.FromArgb(100, color));
        var height = Math.Max(14 * DeviceDpi / 96f, TextLineHeight(graphics, _chipFont, 0) + 2 * DeviceDpi / 96f);
        _creditAreas[quota.Provider] = Rectangle.Round(new RectangleF(x, y, width, height));
    }

    private string CreditTooltip(ProviderQuota quota, DateTimeOffset now)
    {
        var expiries = quota.ResetCredits.Select(credit => credit.ExpiresAt).OfType<DateTimeOffset>().Order().ToList();
        var lines = new List<string>();
        if (expiries.Count == 0)
        {
            lines.Add(quota.ResetCreditCount == 1 ? "1 reset available" : $"{quota.ResetCreditCount} resets available");
        }
        else
        {
            lines.Add($"Next reset expires {Local(expiries[0]):MMM d, HH:mm} (in {FormatSpan(expiries[0] - now)})");
            var more = quota.ResetCreditCount - 1;
            if (more > 0)
            {
                lines.Add(expiries.Count > 1 ? $"{more} more · last expires {Local(expiries[^1]):MMM d}" : $"{more} more");
            }
        }

        var name = quota.Provider.CliName();
        lines.Add(IsCliInstalled(quota.Provider) ? $"Click to open the {name} CLI" : $"Click to set up the {name} CLI");
        return string.Join("\n", lines);
    }

    private bool ChipFits(Graphics graphics, string text, float x, float right) =>
        x + MeasureText(graphics, text, _chipFont) + 9 * DeviceDpi / 96f <= right;

    private float DrawOutlineChip(Graphics graphics, string text, float x, float y, Color textColor, Color borderColor)
    {
        var scale = DeviceDpi / 96f;
        var textWidth = MeasureText(graphics, text, _chipFont);
        var textHeight = TextLineHeight(graphics, _chipFont, 0);
        var chip = new RectangleF(x, y, textWidth + 9 * scale, Math.Max(14 * scale, textHeight + 2 * scale));
        using var path = RoundedRectangle(chip, 3.5f * scale);
        using var border = new Pen(borderColor);
        graphics.DrawPath(border, path);
        DrawText(graphics, text, _chipFont, textColor, new RectangleF(x + 4.5f * scale, y + (chip.Height - textHeight) / 2f, textWidth + 4 * scale, textHeight));
        return chip.Width;
    }

    internal static void DrawGlyph(Graphics graphics, QuotaProvider provider, RectangleF box, int alpha = 255)
    {
        var size = Math.Min(box.Width, box.Height);
        var centerX = box.X + box.Width / 2f;
        var centerY = box.Y + box.Height / 2f;

        if (provider == QuotaProvider.Claude)
        {
            using var pen = new Pen(Color.FromArgb(alpha, ClaudeTint), Math.Max(1.2f, size * 0.12f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var radius = size * 0.42f;
            for (var i = 0; i < 4; i++)
            {
                var angle = i * Math.PI / 4;
                var dx = (float)(Math.Cos(angle) * radius);
                var dy = (float)(Math.Sin(angle) * radius);
                graphics.DrawLine(pen, centerX - dx, centerY - dy, centerX + dx, centerY + dy);
            }

            return;
        }

        if (provider.IsAntigravity())
        {
            DrawAntigravityGlyph(graphics, provider, centerX, centerY, size, alpha);
            return;
        }

        using var stroke = new Pen(Color.FromArgb(alpha, CodexTint), Math.Max(1f, size * 0.09f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var frame = new RectangleF(centerX - size * 0.45f, centerY - size * 0.4f, size * 0.9f, size * 0.8f);
        using var framePath = RoundedRectangle(frame, size * 0.18f);
        graphics.DrawPath(stroke, framePath);
        graphics.DrawLines(stroke, new[]
        {
            new PointF(frame.X + size * 0.2f, centerY - size * 0.14f),
            new PointF(frame.X + size * 0.34f, centerY),
            new PointF(frame.X + size * 0.2f, centerY + size * 0.14f)
        });
        graphics.DrawLine(stroke, centerX + size * 0.02f, centerY + size * 0.16f, centerX + size * 0.24f, centerY + size * 0.16f);
    }

    // A spark for Gemini and an arch for Antigravity's Claude and GPT limit, drawn on a 15 by 15 grid.
    private static void DrawAntigravityGlyph(Graphics graphics, QuotaProvider provider, float centerX, float centerY, float size, int alpha)
    {
        PointF At(float x, float y) => new(centerX + (x - 7.5f) * size / 15f, centerY + (y - 7.5f) * size / 15f);
        using var path = new GraphicsPath();
        if (provider == QuotaProvider.Gemini)
        {
            path.AddBezier(At(7.5f, 0.8f), At(8.1f, 5), At(10, 6.9f), At(14.2f, 7.5f));
            path.AddBezier(At(14.2f, 7.5f), At(10, 8.1f), At(8.1f, 10), At(7.5f, 14.2f));
            path.AddBezier(At(7.5f, 14.2f), At(6.9f, 10), At(5, 8.1f), At(0.8f, 7.5f));
            path.AddBezier(At(0.8f, 7.5f), At(5, 6.9f), At(6.9f, 5), At(7.5f, 0.8f));
            path.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(alpha, AntigravityTint));
            graphics.FillPath(fill, path);
            return;
        }

        path.AddBezier(At(1.6f, 13), At(5.2f, 12.6f), At(5.4f, 2.2f), At(7.5f, 2.2f));
        path.AddBezier(At(7.5f, 2.2f), At(9.6f, 2.2f), At(9.8f, 12.6f), At(13.4f, 13));
        using var pen = new Pen(Color.FromArgb(alpha, AntigravityTint), Math.Max(1.2f, size * 0.127f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawPath(pen, path);
    }

    private static float MeasureText(Graphics graphics, string text, Font font) =>
        graphics.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;

    private static void DrawTextRight(Graphics graphics, string value, Font font, Color color, RectangleF bounds)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Far,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        graphics.DrawString(value, font, brush, bounds, format);
    }

    protected override void CreateFonts()
    {
        base.CreateFonts();
        _peekFont?.Dispose();
        _chipFont?.Dispose();
        _peekFont = CreateFont("Consolas", 10.5f, FontStyle.Regular);
        _chipFont = CreateFont("Segoe UI Symbol", 7f, FontStyle.Regular);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pulseTimer.Dispose();
            _peekFont?.Dispose();
            _chipFont?.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed record PeekItem(string Primary, Color Color, string? Chip, string? Countdown = null, Color CountdownColor = default);
}
