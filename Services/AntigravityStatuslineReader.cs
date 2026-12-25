using System.Text.Json;
using NeonMon.Models;

namespace NeonMon.Services;

// Reads the limits Antigravity's CLI hands to NeonMon's status line script. NeonMon never starts agy itself: Google
// does not support apps that run it in the background on consumer plans.
internal sealed class AntigravityStatuslineReader
{
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon", "antigravity-statusline.json");

    private DateTime _lastWrite;
    private IReadOnlyList<ProviderQuota> _latest = [];

    public IReadOnlyList<ProviderQuota> Read()
    {
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists)
            {
                FlightRecorder.Add(FlightSource.Antigravity, FlightCode.NotFound);
                return _latest;
            }

            if (info.LastWriteTimeUtc == _lastWrite)
            {
                return _latest;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
            var quotas = Parse(document.RootElement);
            _lastWrite = info.LastWriteTimeUtc;
            FlightRecorder.Add(FlightSource.Antigravity, quotas.Count == 0 ? FlightCode.FormatChanged : FlightCode.Ok);
            if (quotas.Count > 0)
            {
                _latest = quotas;
            }
        }
        catch (Exception exception)
        {
            FlightRecorder.Add(FlightSource.Antigravity, FlightCode.Unreadable, exception.HResult);
        }

        return _latest;
    }

    internal static IReadOnlyList<ProviderQuota> Parse(JsonElement root)
    {
        if (!root.TryGetProperty("quota", out var buckets) || buckets.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("savedAt", out var saved) || !saved.TryGetDateTimeOffset(out var savedAt))
        {
            return [];
        }

        // "Google AI Pro" is shown as "Pro", like the other providers' plans.
        var plan = QuotaJson.PlanName(QuotaJson.ReadString(root, "plan")?.Replace("Google AI", "", StringComparison.OrdinalIgnoreCase).Trim());
        var quotas = new List<ProviderQuota>();
        foreach (var (provider, prefix) in new[] { (QuotaProvider.Gemini, "gemini"), (QuotaProvider.ClaudeGpt, "3p") })
        {
            var quota = new ProviderQuota
            {
                Provider = provider,
                Plan = plan,
                FiveHour = ReadWindow(buckets, $"{prefix}-5h", 300, savedAt),
                Weekly = ReadWindow(buckets, $"{prefix}-weekly", 10080, savedAt),
                Source = "agy statusline",
                CapturedAt = savedAt
            };
            if (quota.HasData)
            {
                quotas.Add(quota);
            }
        }

        return quotas;
    }

    // An untouched window reports a reset time that moves along with every read, or none at all. Taken at face value it
    // would look like a new week each time.
    private static QuotaWindow? ReadWindow(JsonElement buckets, string id, int minutes, DateTimeOffset savedAt)
    {
        if (!buckets.TryGetProperty(id, out var bucket) || bucket.ValueKind != JsonValueKind.Object
            || QuotaJson.ReadNumber(bucket, "remaining_fraction") is not { } remaining)
        {
            return null;
        }

        var used = Math.Clamp((1 - remaining) * 100, 0, 100);
        var resetsAt = QuotaJson.ReadEpoch(bucket, "reset_time");
        var untouched = used == 0 && (resetsAt is null || resetsAt - savedAt >= TimeSpan.FromMinutes(minutes * 0.95));
        return new QuotaWindow(used, untouched ? null : resetsAt, minutes) { NotStarted = untouched };
    }
}
