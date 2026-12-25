using System.Text.Json;
using NeonMon.Models;

namespace NeonMon.Services;

internal sealed class ClaudeStatuslineReader
{
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon", "claude-statusline.json");

    private DateTime _lastWrite;
    private ProviderQuota? _latest;

    public ProviderQuota? Read()
    {
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists)
            {
                FlightRecorder.Add(FlightSource.ClaudeStatusline, FlightCode.NotFound);
                return _latest;
            }

            if (_latest is not null && info.LastWriteTimeUtc == _lastWrite)
            {
                return _latest;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
            var root = document.RootElement;
            _lastWrite = info.LastWriteTimeUtc;
            // Early probe builds stored the whole statusline payload under "payload".
            if (!root.TryGetProperty("rate_limits", out var limits)
                && !(root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object
                    && payload.TryGetProperty("rate_limits", out limits)))
            {
                FlightRecorder.Add(FlightSource.ClaudeStatusline, FlightCode.NoRateLimits);
                return _latest;
            }

            if (limits.ValueKind != JsonValueKind.Object)
            {
                FlightRecorder.Add(FlightSource.ClaudeStatusline, FlightCode.NoRateLimits);
                return _latest;
            }

            var account = QuotaJson.ReadString(root, "account");
            var signedIn = QuotaJson.ReadString(root, "signedIn");
            if (account is not null && signedIn is not null && account != signedIn)
            {
                _latest = new ProviderQuota { Provider = QuotaProvider.Claude, Account = signedIn, SwitchedAccount = true };
                FlightRecorder.Add(FlightSource.ClaudeStatusline, FlightCode.Ok);
                return _latest;
            }

            _latest = new ProviderQuota
            {
                Provider = QuotaProvider.Claude,
                Account = account,
                FiveHour = ReadWindow(limits, "five_hour", 300),
                Weekly = ReadWindow(limits, "seven_day", 10080),
                Source = "CLI statusline",
                CapturedAt = root.TryGetProperty("savedAt", out var saved) && saved.TryGetDateTimeOffset(out var savedAt)
                    ? savedAt
                    : new DateTimeOffset(info.LastWriteTimeUtc)
            };
            FlightRecorder.Add(FlightSource.ClaudeStatusline, FlightCode.Ok);
            return _latest;
        }
        catch (Exception exception)
        {
            FlightRecorder.Add(FlightSource.ClaudeStatusline, FlightCode.Unreadable, exception.HResult);
            return _latest;
        }
    }

    private static QuotaWindow? ReadWindow(JsonElement limits, string name, int windowMinutes)
    {
        if (!limits.TryGetProperty(name, out var window)
            || window.ValueKind != JsonValueKind.Object
            || !window.TryGetProperty("used_percentage", out var used)
            || used.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        return new QuotaWindow(used.GetDouble(), QuotaJson.ReadEpoch(window, "resets_at"), windowMinutes);
    }
}
