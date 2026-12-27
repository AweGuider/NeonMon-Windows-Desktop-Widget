namespace NeonMon.Models;

// Min-max history kept on this machine: today's daily quest and recent finished weeks, per provider.
internal sealed class QuotaHistory
{
    public const int KeptWeeks = 8;

    public ProviderHistory Claude { get; set; } = new();
    public ProviderHistory Codex { get; set; } = new();
    public ProviderHistory Gemini { get; set; } = new();
    public ProviderHistory ClaudeGpt { get; set; } = new();
    public bool ResultsUnseen { get; set; }

    // Claude holds the history of this account; the others wait here until they sign in again.
    public string? ClaudeAccount { get; set; }
    public Dictionary<string, ProviderHistory> OtherClaudeAccounts { get; set; } = [];

    public ProviderHistory this[QuotaProvider provider] => provider switch
    {
        QuotaProvider.Claude => Claude,
        QuotaProvider.Codex => Codex,
        QuotaProvider.Gemini => Gemini,
        _ => ClaudeGpt
    };

    // True when something changed that should be saved.
    public bool Observe(QuotaSnapshot snapshot, DateTimeOffset now, TimeZoneInfo zone)
    {
        var changed = FollowClaudeAccount(snapshot[QuotaProvider.Claude].Account);
        foreach (var provider in QuotaProviders.All)
        {
            changed |= this[provider].Observe(snapshot[provider], now, zone, out var weekEnded);
            ResultsUnseen |= weekEnded;
        }

        return changed;
    }

    private bool FollowClaudeAccount(string? account)
    {
        if (account is null || account == ClaudeAccount)
        {
            return false;
        }

        // History from before accounts were told apart belongs to the first account seen.
        if (ClaudeAccount is not null)
        {
            OtherClaudeAccounts[ClaudeAccount] = Claude;
            Claude = OtherClaudeAccounts.Remove(account, out var known) ? known : new ProviderHistory();
        }

        ClaudeAccount = account;
        return true;
    }

    public static QuotaHistory Sample(QuotaSnapshot snapshot, DateTimeOffset now, TimeZoneInfo zone) => new()
    {
        Claude = ProviderHistory.Sample(snapshot[QuotaProvider.Claude], now, zone, 88, 15, [true, true, false, true], [52, 78, 88, 47, 91, 98, 96, 97]),
        Codex = ProviderHistory.Sample(snapshot[QuotaProvider.Codex], now, zone, 98, 16, [true, false, false, false], [35, 70, 31, 81, 55, 84, 62, 74]),
        Gemini = ProviderHistory.Sample(snapshot[QuotaProvider.Gemini], now, zone, 100, 29, [false, false, true, false], [12, 0, 45, 38, 71, 26, 64, 58]),
        ClaudeGpt = ProviderHistory.Sample(snapshot[QuotaProvider.ClaudeGpt], now, zone, 57, 13, [true, false, true, true], [20, 44, 60, 52, 83, 77, 90, 96]),
        ResultsUnseen = true
    };
}

internal sealed record QuestDay(DateOnly Date, bool Done);

internal sealed record FinishedWeek(DateTimeOffset EndedAt, double Used);

internal readonly record struct DailyQuest(double Progress, double Target, bool Done)
{
    public double Left => Math.Max(0, Target - Progress);
}

internal enum QuestDayState
{
    Done,
    Missed,
    Today,
    Ahead,
    Unknown
}

internal sealed class ProviderHistory
{
    // Reset times drift by seconds between reads; a reset later by more than this starts a new week.
    private static readonly TimeSpan NewWeekGap = TimeSpan.FromHours(1);
    private static readonly TimeSpan ResetDrift = TimeSpan.FromMinutes(2);

    public DateTimeOffset? WeekResetsAt { get; set; }
    public double WeekUsed { get; set; }
    public DateOnly? Day { get; set; }
    public double DayStartRemaining { get; set; }
    public double DayTarget { get; set; }

    // Progress made today before a limit reset, and the least left since the day began or that reset.
    public double DayCarried { get; set; }
    public double? DayLowest { get; set; }
    public DateTimeOffset? LastReadAt { get; set; }
    public List<QuestDay> Days { get; set; } = [];
    public List<FinishedWeek> Weeks { get; set; } = [];
    public bool Backfilled { get; set; }

    // Rebuilds finished weeks from past weekly readings, such as Codex session logs: each week's result is its highest reading.
    public void Backfill(IEnumerable<(DateTimeOffset At, QuotaWindow Weekly)> readings, DateTimeOffset now)
    {
        Backfilled = true;
        var weeks = new List<(DateTimeOffset EndedAt, double Used)>();
        foreach (var (_, weekly) in readings
            .Where(reading => reading.Weekly.ResetsAt is { } end && reading.At < end)
            .OrderBy(reading => reading.Weekly.ResetsAt))
        {
            var end = weekly.ResetsAt!.Value;
            if (weeks.Count > 0 && end - weeks[^1].EndedAt <= NewWeekGap)
            {
                weeks[^1] = (weeks[^1].EndedAt, Math.Max(weeks[^1].Used, weekly.UsedPercent));
            }
            else
            {
                weeks.Add((end, weekly.UsedPercent));
            }
        }

        foreach (var (end, used) in weeks)
        {
            if (end > now)
            {
                if (WeekResetsAt is { } current && (end - current).Duration() <= NewWeekGap)
                {
                    WeekUsed = Math.Max(WeekUsed, used);
                }

                continue;
            }

            if (!Weeks.Any(week => (week.EndedAt - end).Duration() <= NewWeekGap))
            {
                Weeks.Add(new FinishedWeek(end, Math.Clamp(used, 0, 100)));
            }
        }

        Weeks.Sort((first, second) => first.EndedAt.CompareTo(second.EndedAt));
        if (Weeks.Count > QuotaHistory.KeptWeeks)
        {
            Weeks.RemoveRange(0, Weeks.Count - QuotaHistory.KeptWeeks);
        }
    }

    public bool Observe(ProviderQuota quota, DateTimeOffset now, TimeZoneInfo zone, out bool weekEnded)
    {
        weekEnded = false;
        if (quota.Weekly is not { ResetsAt: { } resetsAt } weekly || weekly.HasReset(now) || quota.CapturedAt is null)
        {
            return false;
        }

        // After a restart the first reading can be an older one, such as an old session log. A time ahead of the clock
        // was saved before the clock was set back, so it blocks nothing.
        if (quota.CapturedAt < LastReadAt && LastReadAt <= now)
        {
            return false;
        }

        LastReadAt = quota.CapturedAt;
        var changed = false;
        var today = LocalDate(now, zone);
        var remaining = weekly.Remaining(now);
        var early = WeekResetsAt is { } planned && planned - resetsAt.AddDays(-7) > ResetDrift;
        if (WeekResetsAt is { } known && resetsAt - known > NewWeekGap)
        {
            // Codex moves an unused week's reset along with the clock, which ends nothing.
            if (early && WeekUsed <= 0)
            {
                WeekResetsAt = resetsAt;
                changed = true;
            }
            else
            {
                EndWeek(known, early && Day == today);
                weekEnded = true;
            }
        }

        if (WeekResetsAt is null || weekEnded)
        {
            WeekResetsAt = resetsAt;
            changed = true;
        }

        var used = weekly.Used(now);
        if (used > WeekUsed)
        {
            // Saving on whole-point steps keeps last week's result close without a write on every read.
            changed |= Math.Floor(used) > Math.Floor(WeekUsed);
            WeekUsed = used;
        }

        if (Day != today)
        {
            Day = today;
            DayStartRemaining = remaining;
            DayCarried = 0;
            DayLowest = remaining;
            DayTarget = DayStartRemaining / Math.Max(1, Math.Ceiling(weekly.TimeLeft(now)!.Value.TotalDays));
            Days.RemoveAll(day => day.Date == today);
            Days.Add(new QuestDay(today, false));
            changed = true;
        }

        var lowest = DayLowest ?? Math.Min(DayStartRemaining, remaining);
        if (remaining >= 95 && remaining - lowest >= 5)
        {
            // Reset without a new reset time. A small rise is only two sources disagreeing.
            CarryDay(lowest);
            lowest = 100;
            changed = true;
        }

        changed |= DayLowest is null || Math.Floor(remaining) < Math.Floor(lowest);
        DayLowest = Math.Min(lowest, remaining);

        if (Quest(quota, now, zone) is { Done: true } && Days.FindIndex(day => day.Date == today && !day.Done) is var index and >= 0)
        {
            Days[index] = Days[index] with { Done = true };
            changed = true;
        }

        return changed;
    }

    // A limit reset before its time, by a used reset or by the provider, starts a new week but keeps today's quest.
    private void EndWeek(DateTimeOffset end, bool keepsDay)
    {
        Weeks.Add(new FinishedWeek(end, WeekUsed));
        if (Weeks.Count > QuotaHistory.KeptWeeks)
        {
            Weeks.RemoveRange(0, Weeks.Count - QuotaHistory.KeptWeeks);
        }

        if (keepsDay)
        {
            Days.RemoveAll(day => day.Date != Day);
            CarryDay(DayLowest ?? 100 - WeekUsed);
        }
        else
        {
            Days.Clear();
            Day = null;
        }

        WeekUsed = 0;
    }

    private void CarryDay(double lowest)
    {
        DayCarried += Math.Max(0, DayStartRemaining - lowest);
        DayStartRemaining = 100;
        DayLowest = 100;
    }

    public DailyQuest? Quest(ProviderQuota quota, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (quota.Weekly is not { NotStarted: false } weekly || weekly.HasReset(now) || Day != LocalDate(now, zone))
        {
            return null;
        }

        var progress = DayCarried + Math.Max(0, DayStartRemaining - (DayLowest ?? weekly.Remaining(now)));
        var done = progress >= DayTarget - 0.05 || Days.Any(day => day.Date == Day && day.Done);
        return new DailyQuest(progress, DayTarget, done);
    }

    public bool QuestDoneToday(DateTimeOffset now, TimeZoneInfo zone) =>
        Days.Any(day => day.Done && day.Date == LocalDate(now, zone));

    // Every calendar day the current week touches, oldest first: eight when the reset is not at midnight.
    public IReadOnlyList<QuestDayState> WeekDays(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (WeekResetsAt is not { } resetsAt)
        {
            return [];
        }

        var today = LocalDate(now, zone);
        var last = LocalDate(resetsAt.AddSeconds(-1), zone);
        var states = new List<QuestDayState>();
        for (var date = LocalDate(resetsAt.AddDays(-7), zone); date <= last; date = date.AddDays(1))
        {
            var record = Days.Find(day => day.Date == date);
            states.Add(record is { Done: true } ? QuestDayState.Done
                : date == today ? QuestDayState.Today
                : date > today ? QuestDayState.Ahead
                : record is not null ? QuestDayState.Missed
                : QuestDayState.Unknown);
        }

        return states;
    }

    public int Streak(double maxedAt)
    {
        var streak = 0;
        for (var i = Weeks.Count - 1; i >= 0 && Weeks[i].Used >= maxedAt; i--)
        {
            streak++;
        }

        return streak;
    }

    private static DateOnly LocalDate(DateTimeOffset value, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, zone).DateTime);

    public static ProviderHistory Sample(ProviderQuota quota, DateTimeOffset now, TimeZoneInfo zone, double dayStart, double target,
        bool[] pastDays, double[] weeks)
    {
        var resetsAt = quota.Weekly!.ResetsAt!.Value;
        var today = LocalDate(now, zone);
        var days = new List<QuestDay>();
        var index = 0;
        for (var date = LocalDate(resetsAt.AddDays(-7), zone); date < today; date = date.AddDays(1))
        {
            days.Add(new QuestDay(date, pastDays[index++ % pastDays.Length]));
        }

        days.Add(new QuestDay(today, false));
        return new ProviderHistory
        {
            WeekResetsAt = resetsAt,
            WeekUsed = quota.Weekly.Used(now),
            Day = today,
            DayStartRemaining = dayStart,
            DayTarget = target,
            Days = days,
            Weeks = [.. weeks.Select((used, i) => new FinishedWeek(resetsAt.AddDays(-7 * (weeks.Length - i)), used))]
        };
    }
}
