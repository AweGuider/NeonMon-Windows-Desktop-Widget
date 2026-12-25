namespace NeonMon.Models;

// One row of the Quota pulse. Antigravity has two separate limits, so it takes two rows.
internal enum QuotaProvider
{
    Claude,
    Codex,
    Gemini,
    ClaudeGpt
}

internal static class QuotaProviders
{
    public static IReadOnlyList<QuotaProvider> All { get; } = Enum.GetValues<QuotaProvider>();

    public static bool IsAntigravity(this QuotaProvider provider) => provider is QuotaProvider.Gemini or QuotaProvider.ClaudeGpt;

    public static string LimitName(this QuotaProvider provider) => provider == QuotaProvider.ClaudeGpt ? "Claude and GPT" : provider.ToString();

    public static string CliName(this QuotaProvider provider) => provider.IsAntigravity() ? "Antigravity" : provider.ToString();
}

internal sealed record QuotaWindow(double UsedPercent, DateTimeOffset? ResetsAt, int WindowMinutes)
{
    // Antigravity starts a window with the first prompt; until then there is no real reset time.
    public bool NotStarted { get; init; }

    public bool HasReset(DateTimeOffset now) => ResetsAt is { } resetsAt && resetsAt <= now;

    public double Remaining(DateTimeOffset now) => HasReset(now) ? 100 : Math.Clamp(100 - UsedPercent, 0, 100);

    public double Used(DateTimeOffset now) => 100 - Remaining(now);

    public TimeSpan? TimeLeft(DateTimeOffset now) => ResetsAt is { } resetsAt
        ? resetsAt > now ? resetsAt - now : TimeSpan.Zero
        : null;

    public double? TimeLeftFraction(DateTimeOffset now) => ResetsAt is null || WindowMinutes <= 0
        ? null
        : Math.Clamp((ResetsAt.Value - now).TotalMinutes / WindowMinutes, 0, 1);
}

internal sealed record ResetCredit(DateTimeOffset? ExpiresAt, string? Title);

internal sealed record ProviderQuota
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(45);

    public required QuotaProvider Provider { get; init; }
    public string? Plan { get; init; }
    public QuotaWindow? FiveHour { get; init; }
    public QuotaWindow? Weekly { get; init; }
    public int ResetCreditCount { get; init; }
    public IReadOnlyList<ResetCredit> ResetCredits { get; init; } = [];
    public string Source { get; init; } = "no data";
    public DateTimeOffset? CapturedAt { get; init; }

    // A one-way hash that only tells two sign-ins apart; Claude only.
    public string? Account { get; init; }

    // Claude is signed in to another account that has not sent any limits yet.
    public bool SwitchedAccount { get; init; }

    public bool HasData => FiveHour is not null || Weekly is not null;

    public bool IsOld(DateTimeOffset now) => CapturedAt is null || now - CapturedAt.Value > StaleAfter;

    // agy sends limits only while it is used, so an old Antigravity reading means a quiet spell, not a failed refresh.
    public bool IsStale(DateTimeOffset now) => IsOld(now) && !(Provider.IsAntigravity() && CapturedAt is not null);

    public double? WorstRemaining(DateTimeOffset now) => (FiveHour, Weekly) switch
    {
        ({ } fiveHour, { } weekly) => Math.Min(fiveHour.Remaining(now), weekly.Remaining(now)),
        ({ } fiveHour, null) => fiveHour.Remaining(now),
        (null, { } weekly) => weekly.Remaining(now),
        _ => null
    };

    public QuotaWindow? WorstWindow(DateTimeOffset now) => WeeklyRunsOutFirst(now) ? Weekly : FiveHour ?? Weekly;

    public bool WeeklyRunsOutFirst(DateTimeOffset now) =>
        FiveHour is not null && Weekly is not null && Weekly.Remaining(now) < FiveHour.Remaining(now);

    public bool UseItOrLoseIt(DateTimeOffset now) =>
        FiveHour is { } fiveHour
        && !fiveHour.HasReset(now)
        && fiveHour.TimeLeft(now) is { } left && left <= TimeSpan.FromHours(1)
        && fiveHour.Remaining(now) >= 50
        && (Weekly?.Remaining(now) ?? 100) >= 25;

    public double? WeeklyBudgetPerDay(DateTimeOffset now) => Weekly?.TimeLeft(now) is { } left
        ? Weekly.Remaining(now) / Math.Max(left.TotalDays, 1d / 24)
        : null;

    public bool WeeklyEndsSoon(DateTimeOffset now) =>
        Weekly is { } weekly
        && !weekly.HasReset(now)
        && weekly.TimeLeft(now) is { } left && left <= TimeSpan.FromHours(24)
        && weekly.Remaining(now) >= 25;

    // Weekly use at reset if the rest of the week runs at the average rate so far; too early in the week to say is null.
    public double? ProjectedWeeklyUsed(DateTimeOffset now) => Weekly is { } weekly && !weekly.HasReset(now)
        && weekly.TimeLeftFraction(now) is { } fraction && 1 - fraction >= 0.1
            ? Math.Min(100, weekly.Used(now) / (1 - fraction))
            : null;

    public DateTimeOffset? EarliestCreditExpiry => ResetCredits
        .Where(credit => credit.ExpiresAt is not null)
        .Select(credit => credit.ExpiresAt)
        .Min();
}

internal sealed record QuotaSnapshot(IReadOnlyList<ProviderQuota> Providers)
{
    public static QuotaSnapshot Empty { get; } = new([]);

    public static QuotaSnapshot Sample(DateTimeOffset now) => new(
    [
        new ProviderQuota
        {
            Provider = QuotaProvider.Claude,
            Plan = "Pro",
            FiveHour = new QuotaWindow(19, now.AddHours(3).AddMinutes(25), 300),
            Weekly = new QuotaWindow(27, now.AddDays(4).AddHours(17), 10080),
            Source = "sample data",
            CapturedAt = now.AddMinutes(-12)
        },
        new ProviderQuota
        {
            Provider = QuotaProvider.Codex,
            Plan = "Plus",
            FiveHour = new QuotaWindow(23, now.AddMinutes(48), 300),
            Weekly = new QuotaWindow(4, now.AddDays(6).AddHours(3), 10080),
            ResetCreditCount = 2,
            ResetCredits = [new ResetCredit(now.AddDays(17), null), new ResetCredit(now.AddDays(24), null)],
            Source = "sample data",
            CapturedAt = now.AddMinutes(-1)
        },
        new ProviderQuota
        {
            Provider = QuotaProvider.Gemini,
            Plan = "Pro",
            FiveHour = new QuotaWindow(36, now.AddHours(2).AddMinutes(10), 300),
            Weekly = new QuotaWindow(12, now.AddDays(2).AddHours(21), 10080),
            Source = "sample data",
            CapturedAt = now.AddMinutes(-4)
        },
        new ProviderQuota
        {
            Provider = QuotaProvider.ClaudeGpt,
            Plan = "Pro",
            FiveHour = new QuotaWindow(62, now.AddHours(1).AddMinutes(35), 300),
            Weekly = new QuotaWindow(48, now.AddDays(3).AddHours(22), 10080),
            Source = "sample data",
            CapturedAt = now.AddMinutes(-4)
        }
    ]);

    public int ClaudeEndpointRequests { get; init; }

    public string? ClaudeEndpointStatus { get; init; }

    // A provider without a reading is an empty record, never null.
    public ProviderQuota this[QuotaProvider provider] =>
        Providers.FirstOrDefault(quota => quota.Provider == provider) ?? new ProviderQuota { Provider = provider };

    public QuotaSnapshot With(ProviderQuota quota) =>
        this with { Providers = [.. Providers.Where(other => other.Provider != quota.Provider), quota] };
}
