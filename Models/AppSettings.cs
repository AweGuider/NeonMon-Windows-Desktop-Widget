namespace NeonMon.Models;

internal sealed record MonitorKey(string? Edid, string? DevicePath, string? Layout);

internal class StripSettings
{
    public bool Enabled { get; set; } = true;
    public WidgetSize Size { get; set; } = WidgetSize.Medium;
    public DockEdge DockEdge { get; set; } = DockEdge.Top;
    public double DockOffset { get; set; } = 0.5;
    // The edge last picked by hand; DockEdge moves off it while it borders another monitor.
    public DockEdge? ChosenDockEdge { get; set; }
    public bool KeepOpen { get; set; }
    // Older settings saved a GDI name, which only means something in the session that saved it.
    public string? Monitor { get; set; }
    public MonitorKey? ConsoleMonitor { get; set; }
    public MonitorKey? RemoteMonitor { get; set; }
    public bool FollowMouse { get; set; } = true;
    public int HiddenOpacity { get; set; } = 90;
    public int BackgroundOpacity { get; set; } = 100;
    // Set while the pulse ignores hovering; MuteForever until it is turned off by hand.
    public DateTimeOffset? MutedUntil { get; set; }

    public static readonly DateTimeOffset MuteForever = DateTimeOffset.MaxValue;

    public static DateTimeOffset MuteEnd(MuteLength length, DateTime now) => length switch
    {
        MuteLength.Hour => new DateTimeOffset(now.AddHours(1)),
        MuteLength.Tomorrow => new DateTimeOffset(now.Date.AddDays(1).AddHours(MuteMorningHour)),
        _ => MuteForever
    };

    private const int MuteMorningHour = 6;

    // The lowest choice is also the floor applied to hand-edited settings.
    public static int[] HiddenOpacityChoices { get; } = [35, 50, 75, 90, 100];
    public static int[] BackgroundOpacityChoices { get; } = [80, 90, 100];
}

internal sealed class AppSettings : StripSettings
{
    public bool CheckForUpdates { get; set; } = true;
    public bool OfferCrashReports { get; set; } = true;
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

    // What the hotkey, the tray list and Settings use; a pulse's own menu picks a length each time.
    public MuteLength MuteLength { get; set; } = MuteLength.Hour;
    public bool MuteHotkeyEnabled { get; set; }
    public HotkeyModifiers MuteHotkeyModifiers { get; set; } = DefaultMuteHotkeyModifiers;
    public Keys MuteHotkeyKey { get; set; } = DefaultMuteHotkeyKey;

    public const HotkeyModifiers DefaultMuteHotkeyModifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt;
    public const Keys DefaultMuteHotkeyKey = Keys.M;
    public const HotkeyModifiers DefaultPeekHotkeyModifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift;
    public const Keys DefaultPeekHotkeyKey = Keys.Space;
    public QuotaSettings? Quota { get; set; }
    public LauncherSettings? Launcher { get; set; }
    public NotesSettings? Notes { get; set; }
    public FocusSettings? Focus { get; set; }
    public AudioSettings? Audio { get; set; }
}

internal sealed class NotesSettings : StripSettings
{
    public NotesSettings()
    {
        Size = WidgetSize.Small;
        DockEdge = DockEdge.Right;
    }

    // Shares of the monitor's work area, so Custom looks the same on every monitor.
    public double CustomWidth { get; set; } = 0.2;
    public double CustomHeight { get; set; } = 0.45;
    public NoteSort Sort { get; set; } = NoteSort.Manual;
    public NoteTextSize TextSize { get; set; } = NoteTextSize.Medium;
    public bool HotkeyEnabled { get; set; } = true;
    public HotkeyModifiers HotkeyModifiers { get; set; } = DefaultHotkeyModifiers;
    public Keys HotkeyKey { get; set; } = DefaultHotkeyKey;

    public const HotkeyModifiers DefaultHotkeyModifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt;
    public const Keys DefaultHotkeyKey = Keys.N;
}

internal sealed class FocusSettings : StripSettings
{
    public FocusSettings()
    {
        Enabled = false;
        Size = WidgetSize.Large;
        DockEdge = DockEdge.Right;
        DockOffset = 0.3;
    }

    // Run by the refresh button and when the board is opened on an old file; whatever writes the board file.
    public string? RefreshCommand { get; set; }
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
    public string Id { get; set; } = LauncherSettings.NewId();
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
}

// A named set of entries, listed by id in its own order. PeekPicks are ids from Always or this profile.
internal sealed class LauncherProfile
{
    public string Id { get; set; } = LauncherSettings.NewId();
    public string Name { get; set; } = "";
    public NoteColor Color { get; set; } = NoteColor.Amber;
    public List<string> Entries { get; set; } = [];
    public List<string> PeekPicks { get; set; } = [];

    // False until the user first changes this profile's Peek; until then Peek shows the first three tiles.
    public bool PeekChosen { get; set; }
}

internal enum LauncherAdd
{
    Added,
    AlreadyShown,
    Full
}

// What a removal needs to be undone: where the entry sat, whether it left the launcher, and the profiles whose Peek pick it was.
internal sealed record LauncherRemoval(LauncherEntry Entry, bool Always, string Profile, int Index, bool Dropped, List<string> Picks);

internal sealed class LauncherSettings : StripSettings
{
    // Entries stays the store of every entry, so a version without profiles still shows them all.
    public List<LauncherEntry> Entries { get; set; } = [];
    public List<string> Always { get; set; } = [];
    public List<LauncherProfile> Profiles { get; set; } = [];
    public string? ActiveProfile { get; set; }
    public bool TileLabels { get; set; } = true;
    public bool HotkeyEnabled { get; set; } = true;
    public HotkeyModifiers HotkeyModifiers { get; set; } = DefaultHotkeyModifiers;
    public Keys HotkeyKey { get; set; } = DefaultHotkeyKey;

    public const HotkeyModifiers DefaultHotkeyModifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt;
    public const Keys DefaultHotkeyKey = Keys.L;

    public const int MaxProfiles = 5;
    public const int MaxPeekPicks = 3;
    public const string FirstProfileName = "Main";

    // Cyan belongs to Always; the most distinct colours come first.
    public static NoteColor[] ProfileColorOrder { get; } =
        [NoteColor.Amber, NoteColor.Violet, NoteColor.Blue, NoteColor.Pink, NoteColor.Yellow, NoteColor.White, NoteColor.Ice, NoteColor.Red];

    public static int MaxAlways => Columns(WidgetSize.Large);
    public static int MaxProfileEntries => Columns(WidgetSize.Large) * 2;

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    public LauncherProfile? CurrentProfile => Profiles.FirstOrDefault(profile => profile.Id == ActiveProfile) ?? Profiles.FirstOrDefault();

    public NoteColor? NextFreeColor() => ProfileColorOrder.Cast<NoteColor?>().FirstOrDefault(color => Profiles.All(profile => profile.Color != color));

    public LauncherEntry? Find(string id) => Entries.FirstOrDefault(entry => entry.Id == id);

    public List<LauncherEntry> AlwaysEntries() => [.. Always.Select(Find).OfType<LauncherEntry>()];

    public List<LauncherEntry> ProfileEntries(LauncherProfile? profile) => profile is null ? [] : [.. profile.Entries.Select(Find).OfType<LauncherEntry>()];

    public List<string> SetOf(bool always) => always ? Always : CurrentProfile?.Entries ?? [];

    public static int SetCapacity(bool always) => always ? MaxAlways : MaxProfileEntries;

    // How many of a set the size shows: one row of Always, up to two rows of the profile.
    public static int ShownCapacity(WidgetSize size, bool always) => Columns(size) * (always ? 1 : 2);

    // Peek's tiles in their Open order: exactly the profile's picks once it has chosen, the first three until then.
    public List<LauncherEntry> PeekEntries(LauncherProfile? of = null)
    {
        var profile = of ?? CurrentProfile;
        var all = AlwaysEntries().Concat(ProfileEntries(profile)).ToList();
        return profile is { PeekChosen: true } ? [.. all.Where(entry => profile.PeekPicks.Contains(entry.Id))] : [.. all.Take(MaxPeekPicks)];
    }

    // Adds a target to Always or the current profile. A target the launcher already has is listed again instead of
    // copied, and joining Always takes it out of every profile, since an entry is in Always or in profiles, never both.
    public LauncherAdd Add(string target, string name, bool always, int at) => Add(target, name, always, at, out _);

    // The undo also puts an entry that joined Always back into the profiles it left.
    public LauncherAdd Add(string target, string name, bool always, int at, out Action? undo)
    {
        undo = null;
        if (CurrentProfile is not { } profile)
        {
            return LauncherAdd.Full;
        }

        var existing = Entries.FirstOrDefault(entry => entry.Target.Equals(target, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && (Always.Contains(existing.Id) || profile.Entries.Contains(existing.Id)))
        {
            return LauncherAdd.AlreadyShown;
        }

        var set = always ? Always : profile.Entries;
        if (set.Count >= SetCapacity(always))
        {
            return LauncherAdd.Full;
        }

        var entry = existing ?? new LauncherEntry { Name = name, Target = target };
        if (existing is null)
        {
            Entries.Add(entry);
        }

        var left = new List<(LauncherProfile Profile, int Index, bool Picked)>();
        if (always)
        {
            foreach (var other in Profiles)
            {
                var index = other.Entries.IndexOf(entry.Id);
                other.Entries.Remove(entry.Id);
                var picked = other.PeekPicks.Remove(entry.Id);
                if (index >= 0)
                {
                    left.Add((other, index, picked));
                }
            }
        }

        set.Insert(Math.Clamp(at, 0, set.Count), entry.Id);
        undo = () =>
        {
            ShowIn(entry.Id, always ? null : profile.Id, false);
            foreach (var (other, index, picked) in left)
            {
                other.Entries.Insert(Math.Min(index, other.Entries.Count), entry.Id);
                if (picked && other.PeekPicks.Count < MaxPeekPicks)
                {
                    other.PeekPicks.Add(entry.Id);
                }
            }

            if (Memberships(entry.Id) == 0)
            {
                Entries.Remove(entry);
            }
        };
        return LauncherAdd.Added;
    }

    // Takes an entry out of Always or the current profile; it leaves the launcher only when no set lists it any more.
    public LauncherRemoval? Remove(string id)
    {
        if (CurrentProfile is not { } profile)
        {
            return null;
        }

        var always = Always.Contains(id);
        var set = always ? Always : profile.Entries;
        var index = set.IndexOf(id);
        if (index < 0 || Find(id) is not { } entry)
        {
            return null;
        }

        set.RemoveAt(index);
        var picks = Profiles.Where(other => (always || other == profile) && other.PeekPicks.Remove(id)).ToList();
        var dropped = !Always.Contains(id) && Profiles.All(other => !other.Entries.Contains(id));
        if (dropped)
        {
            Entries.Remove(entry);
        }

        return new LauncherRemoval(entry, always, profile.Id, index, dropped, picks.Select(other => other.Id).ToList());
    }

    public void Restore(LauncherRemoval removal)
    {
        if (removal.Dropped && Find(removal.Entry.Id) is null)
        {
            Entries.Add(removal.Entry);
        }

        var set = removal.Always ? Always : Profiles.FirstOrDefault(profile => profile.Id == removal.Profile)?.Entries;
        if (set is not null && !set.Contains(removal.Entry.Id))
        {
            set.Insert(Math.Min(removal.Index, set.Count), removal.Entry.Id);
        }

        foreach (var profile in Profiles.Where(profile => removal.Picks.Contains(profile.Id) && profile.PeekPicks.Count < MaxPeekPicks))
        {
            profile.PeekPicks.Add(removal.Entry.Id);
        }
    }

    // Show in: Always (profile null) or one profile. Joining Always leaves every profile, and joining a profile leaves
    // Always. Returns false when the set is full.
    public bool ShowIn(string id, string? profileId, bool show)
    {
        var target = profileId is null ? Always : Profiles.FirstOrDefault(profile => profile.Id == profileId)?.Entries;
        if (target is null || Find(id) is null)
        {
            return false;
        }

        if (!show)
        {
            target.Remove(id);
            foreach (var profile in Profiles.Where(profile => profileId is null || profile.Id == profileId))
            {
                profile.PeekPicks.Remove(id);
            }

            return true;
        }

        if (target.Contains(id))
        {
            return true;
        }

        if (target.Count >= SetCapacity(profileId is null))
        {
            return false;
        }

        var leaving = profileId is null ? Profiles.Select(profile => profile.Entries) : [Always];
        foreach (var set in leaving)
        {
            set.Remove(id);
        }

        // An Always entry can be picked for Peek in every profile; once it leaves Always, only its profiles keep the pick.
        if (profileId is not null)
        {
            foreach (var profile in Profiles.Where(profile => profile.Id != profileId && !profile.Entries.Contains(id)))
            {
                profile.PeekPicks.Remove(id);
            }
        }

        target.Add(id);
        return true;
    }

    public int Memberships(string id) => (Always.Contains(id) ? 1 : 0) + Profiles.Count(profile => profile.Entries.Contains(id));

    // The first change to a profile's Peek turns the default three into its own picks, so nothing shifts when it does.
    private void ChoosePeek(LauncherProfile profile)
    {
        if (!profile.PeekChosen)
        {
            profile.PeekPicks = [.. PeekEntries(profile).Select(entry => entry.Id)];
            profile.PeekChosen = true;
        }
    }

    // Show in Peek for the current profile: adds or takes out. Returns false when Peek already holds three.
    public bool TogglePeek(string id)
    {
        if (CurrentProfile is not { } profile)
        {
            return false;
        }

        ChoosePeek(profile);
        if (profile.PeekPicks.Remove(id))
        {
            return true;
        }

        if (profile.PeekPicks.Count >= MaxPeekPicks)
        {
            return false;
        }

        profile.PeekPicks.Add(id);
        return true;
    }

    // With Peek full, the user names which tile the new one replaces.
    public void ReplacePeek(string old, string id)
    {
        if (CurrentProfile is not { } profile)
        {
            return;
        }

        ChoosePeek(profile);
        var index = profile.PeekPicks.IndexOf(old);
        if (index >= 0 && !profile.PeekPicks.Contains(id))
        {
            profile.PeekPicks[index] = id;
        }
    }

    public void MoveProfile(int from, int to)
    {
        if (from < 0 || from >= Profiles.Count)
        {
            return;
        }

        var profile = Profiles[from];
        Profiles.RemoveAt(from);
        Profiles.Insert(Math.Clamp(to, 0, Profiles.Count), profile);
    }

    // Deleting a profile also deletes the entries only it listed; the returned action puts everything back.
    public Action? DeleteProfile(string id)
    {
        var index = Profiles.FindIndex(profile => profile.Id == id);
        if (index < 0 || Profiles.Count < 2)
        {
            return null;
        }

        var profile = Profiles[index];
        var wasActive = CurrentProfile == profile;
        Profiles.RemoveAt(index);
        var orphans = Entries.Where(entry => profile.Entries.Contains(entry.Id) && Memberships(entry.Id) == 0).ToList();
        Entries.RemoveAll(orphans.Contains);
        if (wasActive)
        {
            ActiveProfile = Profiles[Math.Min(index, Profiles.Count - 1)].Id;
        }

        return () =>
        {
            Entries.AddRange(orphans.Where(entry => Find(entry.Id) is null));
            Profiles.Insert(Math.Min(index, Profiles.Count), profile);
            if (wasActive)
            {
                ActiveProfile = profile.Id;
            }
        };
    }

    // A new profile takes the next free colour and becomes the active one.
    public LauncherProfile? AddProfile()
    {
        if (Profiles.Count >= MaxProfiles || NextFreeColor() is not { } color)
        {
            return null;
        }

        var number = Profiles.Count + 1;
        while (Profiles.Any(profile => profile.Name == $"Profile {number}"))
        {
            number++;
        }

        var added = new LauncherProfile { Name = $"Profile {number}", Color = color };
        Profiles.Add(added);
        ActiveProfile = added.Id;
        return added;
    }

    // Repairs the sets after loading: gives settings saved before profiles an Always set and a first profile, drops ids
    // that no longer exist, and adopts entries no set lists (added by a version without profiles) into the active
    // profile. Returns true when entries were sorted into sets for the first time.
    public bool Normalize()
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || !known.Add(entry.Id))
            {
                entry.Id = NewId();
                known.Add(entry.Id);
            }
        }

        var migrated = Profiles.Count == 0;
        if (migrated)
        {
            Always = [.. Entries.Take(MaxAlways).Select(entry => entry.Id)];
            Profiles = [new LauncherProfile { Name = FirstProfileName, Color = ProfileColorOrder[0], Entries = [.. Entries.Skip(MaxAlways).Select(entry => entry.Id)] }];
        }

        if (Profiles.Count > MaxProfiles)
        {
            Profiles.RemoveRange(MaxProfiles, Profiles.Count - MaxProfiles);
        }

        Always = [.. Always.Where(known.Contains).Distinct().Take(MaxAlways)];
        var always = Always.ToHashSet();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var colors = new HashSet<NoteColor>();
        foreach (var profile in Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id) || !ids.Add(profile.Id))
            {
                profile.Id = NewId();
                ids.Add(profile.Id);
            }

            profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? FirstProfileName : profile.Name.Trim();
            if (profile.Color is NoteColor.None or NoteColor.Cyan || !colors.Add(profile.Color))
            {
                profile.Color = ProfileColorOrder.First(color => !colors.Contains(color));
                colors.Add(profile.Color);
            }

            profile.Entries = [.. profile.Entries.Where(id => known.Contains(id) && !always.Contains(id)).Distinct().Take(MaxProfileEntries)];
            profile.PeekPicks = [.. profile.PeekPicks.Where(id => always.Contains(id) || profile.Entries.Contains(id)).Distinct().Take(MaxPeekPicks)];
        }

        if (CurrentProfile is not { } current)
        {
            return migrated;
        }

        ActiveProfile = current.Id;
        var listed = Always.Concat(Profiles.SelectMany(profile => profile.Entries)).ToHashSet();
        foreach (var entry in Entries.Where(entry => !listed.Contains(entry.Id)))
        {
            if (current.Entries.Count < MaxProfileEntries)
            {
                current.Entries.Add(entry.Id);
            }
            else if (Always.Count < MaxAlways)
            {
                Always.Add(entry.Id);
            }
        }

        return migrated;
    }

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
    public bool ShowGemini { get; set; }
    public bool ShowClaudeGpt { get; set; }
    public bool ClaudeEndpointFallback { get; set; }
    public QuotaDisplay Display { get; set; } = QuotaDisplay.Remaining;
    public HiddenTabStyle HiddenTab { get; set; } = HiddenTabStyle.TwoLines;
    public bool PeekResetWhenLow { get; set; } = true;
    public string ClaudeCliDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string CodexCliDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string AntigravityCliDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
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

    public bool ShowsNone => !ShowClaude && !ShowCodex && !ShowGemini && !ShowClaudeGpt;

    // With every provider off the pulse is disabled, so a layout never has to draw zero providers.
    public bool Shows(QuotaProvider provider) => provider switch
    {
        QuotaProvider.Claude => ShowClaude || ShowsNone,
        QuotaProvider.Codex => ShowCodex || ShowsNone,
        QuotaProvider.Gemini => ShowGemini,
        _ => ShowClaudeGpt
    };

    public void SetShown(QuotaProvider provider, bool shown)
    {
        switch (provider)
        {
            case QuotaProvider.Claude: ShowClaude = shown; break;
            case QuotaProvider.Codex: ShowCodex = shown; break;
            case QuotaProvider.Gemini: ShowGemini = shown; break;
            default: ShowClaudeGpt = shown; break;
        }
    }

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
