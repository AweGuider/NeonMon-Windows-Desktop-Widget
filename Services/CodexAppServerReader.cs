using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using NeonMon.Models;

namespace NeonMon.Services;

// Reads Codex plan limits and reset credits through the local `codex app-server` JSON-RPC protocol.
// Only `initialize` and `account/rateLimits/read` are sent; the read does not consume quota.
internal sealed class CodexAppServerReader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public Task<ProviderQuota?> ReadAsync(CancellationToken cancellationToken) => ReadAsync(FindCodexExecutable(), Timeout, cancellationToken);

    internal async Task<ProviderQuota?> ReadAsync(string? executable, TimeSpan limit, CancellationToken cancellationToken)
    {
        if (executable is null)
        {
            return Failed(FlightCode.NotFound);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable, "app-server")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            }
        };

        try
        {
            process.Start();
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();

            await SendAsync(process, new
            {
                id = 1,
                method = "initialize",
                @params = new { clientInfo = new { name = "neonmon", title = (string?)null, version = "1.0" }, capabilities = (object?)null }
            }).ConfigureAwait(false);

            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                if (line is null)
                {
                    return process.WaitForExit(500) ? Failed(FlightCode.ExitedEarly, process.ExitCode) : Failed(FlightCode.ExitedEarly);
                }

                using var document = JsonDocument.Parse(line);
                var message = document.RootElement;
                if (!message.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || message.TryGetProperty("method", out _))
                {
                    continue;
                }

                if (id.GetInt32() == 1)
                {
                    if (ErrorOf(message) is { } refused)
                    {
                        return Failed(refused.Code, refused.Number);
                    }

                    await SendAsync(process, new { method = "initialized" }).ConfigureAwait(false);
                    await SendAsync(process, new { id = 2, method = "account/rateLimits/read", @params = new { } }).ConfigureAwait(false);
                }
                else if (id.GetInt32() == 2)
                {
                    return Interpret(message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return cancellationToken.IsCancellationRequested ? null : Failed(FlightCode.TimedOut);
        }
        catch (Win32Exception exception)
        {
            return Failed(FlightCode.StartFailed, exception.NativeErrorCode);
        }
        catch (IOException)
        {
            return Failed(FlightCode.ExitedEarly);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return Failed(FlightCode.BadReply);
        }
        catch (Exception exception)
        {
            return Failed(FlightCode.Failed, exception.HResult);
        }
        finally
        {
            Shutdown(process);
        }
    }

    private static ProviderQuota? Failed(FlightCode code, int? number = null)
    {
        FlightRecorder.Add(FlightSource.Codex, code, number);
        return null;
    }

    internal static ProviderQuota? Interpret(JsonElement message)
    {
        if (ErrorOf(message) is { } refused)
        {
            return Failed(refused.Code, refused.Number);
        }

        if (!message.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
        {
            return Failed(FlightCode.BadReply);
        }

        var quota = Parse(result);
        if (quota is null || !quota.HasData)
        {
            Failed(FlightCode.NoRateLimits);
            return quota;
        }

        FlightRecorder.Add(FlightSource.Codex, FlightCode.Ok);
        return quota;
    }

    private static (FlightCode Code, int? Number)? ErrorOf(JsonElement message)
    {
        if (!message.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var signIn = error.TryGetProperty("message", out var text) && text.ValueKind == JsonValueKind.String
            && text.GetString()!.Contains("authentication required", StringComparison.OrdinalIgnoreCase);
        return (signIn ? FlightCode.NotSignedIn : FlightCode.ErrorReply,
            error.TryGetProperty("code", out var code) && code.TryGetInt32(out var number) ? number : null);
    }

    private static async Task SendAsync(Process process, object message)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message)).ConfigureAwait(false);
        await process.StandardInput.FlushAsync().ConfigureAwait(false);
    }

    private static void Shutdown(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                return;
            }

            process.StandardInput.Close();
            if (!process.WaitForExit(2000))
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }

    private static ProviderQuota? Parse(JsonElement result)
    {
        if (!result.TryGetProperty("rateLimits", out var limits) || limits.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var (fiveHour, weekly) = QuotaJson.SplitWindows(ReadWindow(limits, "primary"), ReadWindow(limits, "secondary"));
        var credits = new List<ResetCredit>();
        var creditCount = 0;
        if (result.TryGetProperty("rateLimitResetCredits", out var summary) && summary.ValueKind == JsonValueKind.Object)
        {
            creditCount = (int)(QuotaJson.ReadNumber(summary, "availableCount") ?? 0);
            if (summary.TryGetProperty("credits", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var credit in list.EnumerateArray())
                {
                    if (QuotaJson.ReadString(credit, "status") == "available")
                    {
                        credits.Add(new ResetCredit(QuotaJson.ReadEpoch(credit, "expiresAt"), QuotaJson.ReadString(credit, "title")));
                    }
                }
            }
        }

        return new ProviderQuota
        {
            Provider = QuotaProvider.Codex,
            Plan = QuotaJson.PlanName(QuotaJson.ReadString(limits, "planType")),
            FiveHour = fiveHour,
            Weekly = weekly,
            ResetCreditCount = creditCount,
            ResetCredits = credits,
            Source = "app-server",
            CapturedAt = DateTimeOffset.Now
        };
    }

    private static QuotaWindow? ReadWindow(JsonElement limits, string name)
    {
        if (!limits.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object
            || QuotaJson.ReadNumber(window, "usedPercent") is not { } used)
        {
            return null;
        }

        return new QuotaWindow(used, QuotaJson.ReadEpoch(window, "resetsAt"), (int)(QuotaJson.ReadNumber(window, "windowDurationMins") ?? 0));
    }

    internal static string? FindCodexExecutable()
    {
        try
        {
            return CliLocator.FindCodex()?.Path;
        }
        catch
        {
            return null;
        }
    }
}
