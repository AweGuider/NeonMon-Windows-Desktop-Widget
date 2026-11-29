namespace NeonMon.Models;

internal sealed record MonitorKey(string? Edid, string? DevicePath, string? Layout);

internal class StripSettings
{
    public bool Enabled { get; set; } = true;
    public WidgetSize Size { get; set; } = WidgetSize.Medium;
    public DockEdge DockEdge { get; set; } = DockEdge.Top;
    public double DockOffset { get; set; } = 0.5;
    public bool KeepOpen { get; set; }
    // Older settings saved a GDI name, which only means something in the session that saved it.
    public string? Monitor { get; set; }
    public MonitorKey? ConsoleMonitor { get; set; }
    public MonitorKey? RemoteMonitor { get; set; }
    public bool FollowMouse { get; set; } = true;
    public int HiddenOpacity { get; set; } = 90;
    public int BackgroundOpacity { get; set; } = 100;

    // The lowest choice is also the floor applied to hand-edited settings.
    public static int[] HiddenOpacityChoices { get; } = [35, 50, 75, 90, 100];
    public static int[] BackgroundOpacityChoices { get; } = [80, 90, 100];
}

internal sealed class AppSettings : StripSettings
{
    public bool CheckForUpdates { get; set; } = true;
    public bool HtmlBridgeEnabled { get; set; }
    public int HtmlBridgePort { get; set; } = 27171;
    public List<string> HtmlBridgeAllowedOrigins { get; set; } = [];
    public FullscreenBehavior Fullscreen { get; set; } = FullscreenBehavior.StayOnTop;
    public MenuStyle MenuStyle { get; set; } = MenuStyle.Dark;
    public TooltipSize TooltipSize { get; set; } = TooltipSize.Medium;
    public PeekValues Peek { get; set; } = PeekValues.Cpu | PeekValues.Gpu | PeekValues.Uptime;
    public List<string>? PeekDrives { get; set; }
    public List<HiddenMetric> HiddenMetrics { get; set; } = [HiddenMetric.Cpu, HiddenMetric.Gpu];
    public int HiddenMetricSeconds { get; set; } = 15;

    public static int[] HiddenMetricSecondsChoices { get; } = [1, 5, 15, 30];
    public bool PeekHotkeyEnabled { get; set; }
    public HotkeyModifiers PeekHotkeyModifiers { get; set; } = DefaultPeekHotkeyModifiers;
    public Keys PeekHotkeyKey { get; set; } = DefaultPeekHotkeyKey;

    public const HotkeyModifiers DefaultPeekHotkeyModifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift;
    public const Keys DefaultPeekHotkeyKey = Keys.Space;
    public QuotaSettings? Quota { get; set; }
    public LauncherSettings? Launcher { get; set; }
    public NotesSettings? Notes { get; set; }
    public AudioSettings? Audio { get; set; }
}

internal sealed class NotesSettings : StripSettings
{
    public NotesSettings()
    {
        Enabled = false;
        Size = WidgetSize.Small;
        DockEdge = DockEdge.Right;
    }

    // Shares of the monitor's work area, so Custom looks the same on every monitor.
    public double CustomWidth { get; set; } = 0.2;
    public double CustomHeight { get; set; } = 0.45;
    public NoteSort Sort { get; set; } = NoteSort.Manual;
    public bool HotkeyEnabled { get; set; } = true;
    public HotkeyModifiers HotkeyModifiers { get; set; } = DefaultHotkeyModifiers;
    public Keys HotkeyKey { get; set; } = DefaultHotkeyKey;

    public const HotkeyModifiers DefaultHotkeyModifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt;
    public const Keys DefaultHotkeyKey = Keys.N;
}

internal sealed class AudioSettings
{
    public bool Enabled { get; set; } = true;
    public int Volume { get; set; } = 80;
    public bool Hover { get; set; } = true;
    public bool Click { get; set; } = true;
    public bool Peek { get; set; }
    public bool Reveal { get; set; }
    public bool Results { get; set; }

    public static int[] VolumeChoices { get; } = [20, 40, 60, 80, 100];

    public int EffectiveVolume => VolumeChoices.Contains(Volume) ? Volume : 80;

    public bool Plays(SoundCue cue) => Enabled && cue switch
    {
        SoundCue.Hover => Hover,
        SoundCue.Click => Click,
        SoundCue.Peek or SoundCue.Unpeek => Peek,
        SoundCue.Open or SoundCue.Hide => Reveal,
        _ => Results
    };
}

// Each entry is only a name and a saved target (a path or a link); its kind and icon come from the target when shown.
internal sealed class LauncherEntry
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
}

internal sealed class LauncherSettings : StripSettings
{
    // An optional pulse: it starts off until it is turned on.
    public LauncherSettings()
    {
        Enabled = false;
    }

    public List<LauncherEntry> Entries { get; set; } = [];
    public bool TileLabels { get; set; } = true;

    public const int MaxRows = 3;

    public static int Columns(WidgetSize size) => size switch
    {
        WidgetSize.Small => 4,
        WidgetSize.Medium => 6,
        _ => 8
    };

    public static int Capacity(WidgetSize size) => Columns(size) * MaxRows;

    // The list holds up to what Large shows; a smaller size only shows the first part of it.
    public static int MaxEntries => Capacity(WidgetSize.Large);

    // Said after adding past what the current size shows, naming the smallest size that shows everything.
    public static string? OverflowNotice(WidgetSize size, int count)
    {
        if (count <= Capacity(size))
        {
            return null;
        }

        return $"Added. {size} shows {Capacity(size)}; switch to {SizeToShow(count)} to see it.";
    }

    // The smallest size that shows this many entries; Large when none does.
    public static WidgetSize SizeToShow(int count) =>
        new[] { WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large }.First(size => Capacity(size) >= count || size == WidgetSize.Large);
}

internal sealed class QuotaSettings : StripSettings
{
    public bool ShowClaude { get; set; } = true;
    public bool ShowCodex { get; set; } = true;
    public bool ClaudeEndpointFallback { get; set; }
    public QuotaDisplay Display { get; set; } = QuotaDisplay.Remaining;
    public HiddenTabStyle HiddenTab { get; set; } = HiddenTabStyle.TwoLines;
    public bool PeekResetWhenLow { get; set; } = true;
    public string ClaudeCliDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string CodexCliDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public int ClaudeActiveRefreshMinutes { get; set; } = DefaultClaudeActiveRefreshMinutes;
    public int CodexActiveRefreshMinutes { get; set; } = DefaultCodexActiveRefreshMinutes;
    public MinMaxGoal Goal { get; set; } = MinMaxGoal.MaxOut;
    public int MaxedPercent { get; set; } = 95;
    public bool DailyQuest { get; set; } = true;
    public bool QuestDoneRing { get; set; } = true;
    public LowQuotaColors LowQuotaColors { get; set; } = LowQuotaColors.Warn;
    public bool ResultsTab { get; set; } = true;
    public bool WeeklyEndsSoonAlert { get; set; } = true;

    public static int[] ActiveRefreshChoices { get; } = [2, 5, 10];
    public static int[] MaxedPercentChoices { get; } = [90, 95, 100];
    public const int DefaultClaudeActiveRefreshMinutes = 5;
    public const int DefaultCodexActiveRefreshMinutes = 10;

    // With both providers off the pulse is disabled, so a layout never has to draw zero providers.
    public bool Shows(QuotaProvider provider) => (!ShowClaude && !ShowCodex) || (provider == QuotaProvider.Claude ? ShowClaude : ShowCodex);

    public bool MaxingOut => Goal == MinMaxGoal.MaxOut;

    public double MaxedAt => MaxedPercentChoices.Contains(MaxedPercent) ? MaxedPercent : 95;

    public TimeSpan ActiveRefresh(QuotaProvider provider)
    {
        var (minutes, fallback) = provider == QuotaProvider.Claude
            ? (ClaudeActiveRefreshMinutes, DefaultClaudeActiveRefreshMinutes)
            : (CodexActiveRefreshMinutes, DefaultCodexActiveRefreshMinutes);
        return TimeSpan.FromMinutes(ActiveRefreshChoices.Contains(minutes) ? minutes : fallback);
    }
}
