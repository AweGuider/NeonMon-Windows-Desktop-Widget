using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using NeonMon.Models;
using NeonMon.Services;

namespace NeonMon.UI;

internal sealed record DiagnosticInputs(
    string Trigger,
    string PulseText,
    string PulseTextWithNames,
    AppSettings Settings,
    int NoteCount,
    CliSetupStatus Setup,
    CliVersions Versions,
    QuotaSnapshot Quota,
    bool? PreviousEndedCleanly = null,
    string? UpdatedFrom = null,
    DateTime? UpdatedAt = null,
    CrashRecord? Crash = null);

// Everything a diagnostics snapshot may hold. It is an allowlist: each line names one value, so a new setting or field
// stays out until it is added here. Note text, Launcher entries, paths, accounts and quota values are never read, and
// other apps' names are only in the variant a person has to ask for. Runs only when asked.
internal static class DiagnosticReport
{
    private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static IReadOnlyList<DiagnosticSection> Build(DiagnosticInputs inputs) =>
    [
        Section("App", () => App(inputs)),
        Section("Windows and PC", Pc),
        Section("Monitors", VisibilityDiagnostics.Monitors),
        new DiagnosticSection("Pulses", inputs.PulseText.TrimEnd(), inputs.PulseTextWithNames.TrimEnd()),
        Section("Quota and CLI", () => Quota(inputs)),
        Section("Health", () => Health(inputs)),
        Section("Settings", () => Settings(inputs.Settings)),
        Section("Recent events", () => FlightRecorder.Events()),
        .. inputs.Crash is { } crash ? [new DiagnosticSection(CrashTitle, crash.ToText())] : Array.Empty<DiagnosticSection>()
    ];

    public const string CrashTitle = "Crash record";

    public static string ToText(IReadOnlyList<DiagnosticSection> sections) =>
        $"=== {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}{Environment.NewLine}"
        + string.Join(Environment.NewLine, sections.Select(section => $"[{section.Title}]{Environment.NewLine}{section.Text}{Environment.NewLine}"));

    // One failing section never costs the rest of the snapshot.
    private static DiagnosticSection Section(string title, Func<string> read)
    {
        try
        {
            return new DiagnosticSection(title, read().TrimEnd());
        }
        catch (Exception exception)
        {
            return new DiagnosticSection(title, $"not available ({exception.GetType().Name})");
        }
    }

    private static string App(DiagnosticInputs inputs)
    {
        var standalone = File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"));
        var installed = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
        using var process = Process.GetCurrentProcess();
        return $"""
            NeonMon {Application.ProductVersion}
            build {(standalone ? "standalone" : "small")}, {(installed ? "installed" : "not installed")}
            running {Span(DateTime.Now - process.StartTime)}
            previous run {inputs.PreviousEndedCleanly switch { true => "ended cleanly", false => "ended unexpectedly", _ => "not known" }}
            updated from {(inputs.UpdatedFrom is { } from ? $"{from}{(inputs.UpdatedAt is { } at ? $", {Span(DateTime.Now - at)} ago" : "")}" : "not known")}
            captured by {inputs.Trigger}
            """;
    }

    private static string Pc()
    {
        var text = new StringBuilder();
        using (var windows = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
        {
            text.AppendLine($"Windows {(Environment.OSVersion.Version.Build >= 22000 ? 11 : 10)} build {Environment.OSVersion.Version.Build}.{windows?.GetValue("UBR")} {windows?.GetValue("DisplayVersion")}");
        }

        text.AppendLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}");
        using (var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            text.AppendLine($"CPU {cpu?.GetValue("ProcessorNameString")?.ToString()?.Trim()}, {Environment.ProcessorCount} threads");
        }

        var gpus = new List<string>();
        using (var adapters = Registry.LocalMachine.OpenSubKey(DisplayClass))
        {
            foreach (var name in (adapters?.GetSubKeyNames() ?? []).Where(name => name.Length == 4 && name.All(char.IsAsciiDigit)))
            {
                try
                {
                    using var adapter = adapters!.OpenSubKey(name);
                    if (adapter?.GetValue("DriverDesc") is string description)
                    {
                        gpus.Add($"GPU {description}, driver {adapter.GetValue("DriverVersion")}");
                    }
                }
                catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException)
                {
                }
            }
        }

        // Remote sessions add one display adapter per connection, all alike.
        foreach (var gpu in gpus.GroupBy(line => line))
        {
            text.AppendLine(gpu.Count() > 1 ? $"{gpu.Key} x{gpu.Count()}" : gpu.Key);
        }

        var memory = new NativeMethods.MemoryStatusEx();
        NativeMethods.GlobalMemoryStatusEx(memory);
        var boot = TimeSpan.FromMilliseconds(Environment.TickCount64);
        text.AppendLine($"RAM {memory.TotalPhysical / 1073741824d:0.0} GB");
        text.AppendLine($"since boot {Span(boot)}, since wake {Span(TelemetryService.SinceLastWake(boot))}");
        text.AppendLine($"remote session {MonitorIdentity.IsRemoteSession}");
        return text.ToString();
    }

    private static string Quota(DiagnosticInputs inputs)
    {
        var now = DateTimeOffset.Now;
        var settings = inputs.Settings.Quota ?? new QuotaSettings();
        string Cli(QuotaProvider provider, CliInstall? install, ProviderQuota quota) =>
            $"{provider}: shown {settings.Shows(provider)}, "
            + (install is null ? "not found" : $"found {install.Source}, version {inputs.Versions.Installed(provider, install) ?? "not checked"}")
            + $", data {(quota.HasData ? "yes" : "none")}, source {Source(quota.Source)}"
            + (quota.CapturedAt is { } at ? $", {Span(now - at)} old" : "");

        return $"""
            {Cli(QuotaProvider.Claude, inputs.Setup.Claude, inputs.Quota[QuotaProvider.Claude])}
            {Cli(QuotaProvider.Codex, inputs.Setup.Codex, inputs.Quota[QuotaProvider.Codex])}
            {Cli(QuotaProvider.Gemini, inputs.Setup.Antigravity, inputs.Quota[QuotaProvider.Gemini])}
            {Cli(QuotaProvider.ClaudeGpt, inputs.Setup.Antigravity, inputs.Quota[QuotaProvider.ClaudeGpt])}
            statusLine {inputs.Setup.StatusLine.State}, Antigravity statusLine {inputs.Setup.AntigravityStatusLine.State}, endpoint fallback {settings.ClaudeEndpointFallback}, requests {inputs.Quota.ClaudeEndpointRequests}
            Node {inputs.Setup.Node is not null}, npm {inputs.Setup.Npm is not null}, winget {inputs.Setup.Winget is not null}
            Codex app-server:
            {FlightRecorder.Events(FlightSource.Codex)}
            Codex session logs:
            {FlightRecorder.Events(FlightSource.CodexLog)}
            Claude statusline:
            {FlightRecorder.Events(FlightSource.ClaudeStatusline)}
            Claude endpoint:
            {FlightRecorder.Events(FlightSource.ClaudeEndpoint)}
            Antigravity statusline:
            {FlightRecorder.Events(FlightSource.Antigravity)}
            """;
    }

    private static string Source(string source) => source switch
    {
        "app-server" or "session log" or "CLI statusline" or "agy statusline" or "usage endpoint" or "no data" => source,
        _ => "other"
    };

    private static string Health(DiagnosticInputs inputs)
    {
        using var process = Process.GetCurrentProcess();
        return $"""
            private {process.PrivateMemorySize64 / 1048576} MB, working set {process.WorkingSet64 / 1048576} MB, managed {GC.GetTotalMemory(false) / 1048576} MB
            GDI {VisibilityDiagnostics.GuiResources(process.Handle, 0)}, USER {VisibilityDiagnostics.GuiResources(process.Handle, 1)}, handles {process.HandleCount}, threads {process.Threads.Count}
            CPU time {process.TotalProcessorTime.TotalSeconds:0.0} s
            notes {inputs.NoteCount}, Launcher entries {inputs.Settings.Launcher?.Entries.Count ?? 0}, profiles {inputs.Settings.Launcher?.Profiles.Count ?? 0}
            private memory over time: {FlightRecorder.MemoryTrend()}
            """;
    }

    private static string Settings(AppSettings settings)
    {
        var text = new StringBuilder();
        var defaults = new AppSettings();
        void Line(string name, object value, object standard)
        {
            if (!Equals(value, standard))
            {
                text.AppendLine($"{name}: {value}");
            }
        }

        void Strip(string name, StripSettings? strip, StripSettings standard)
        {
            if (strip is null)
            {
                return;
            }

            Line($"{name} enabled", strip.Enabled, standard.Enabled);
            Line($"{name} size", strip.Size, standard.Size);
            Line($"{name} dock", strip.DockEdge, standard.DockEdge);
            Line($"{name} keep open", strip.KeepOpen, standard.KeepOpen);
            Line($"{name} follow mouse", strip.FollowMouse, standard.FollowMouse);
            Line($"{name} hidden opacity", strip.HiddenOpacity, standard.HiddenOpacity);
            Line($"{name} background opacity", strip.BackgroundOpacity, standard.BackgroundOpacity);
        }

        Strip("System", settings, defaults);
        Strip("Quota", settings.Quota, new QuotaSettings());
        Strip("Launcher", settings.Launcher, new LauncherSettings());
        Strip("Notes", settings.Notes, new NotesSettings());
        Line("update checks", settings.CheckForUpdates, defaults.CheckForUpdates);
        Line("crash offers", settings.OfferCrashReports, defaults.OfferCrashReports);
        Line("JSON bridge", settings.HtmlBridgeEnabled, defaults.HtmlBridgeEnabled);
        Line("fullscreen", settings.Fullscreen, defaults.Fullscreen);
        Line("menu style", settings.MenuStyle, defaults.MenuStyle);
        Line("tooltip size", settings.TooltipSize, defaults.TooltipSize);
        Line("notes text size", settings.Notes?.TextSize ?? NoteTextSize.Medium, NoteTextSize.Medium);
        Line("peek values", settings.Peek, defaults.Peek);
        Line("hidden metrics", string.Join("+", settings.HiddenMetrics), string.Join("+", defaults.HiddenMetrics));
        Line("hidden metric seconds", settings.HiddenMetricSeconds, defaults.HiddenMetricSeconds);
        Line("peek hotkey", settings.PeekHotkeyEnabled, defaults.PeekHotkeyEnabled);
        if (settings.Quota is { } quota)
        {
            var standard = new QuotaSettings();
            Line("quota display", quota.Display, standard.Display);
            Line("quota hidden tab", quota.HiddenTab, standard.HiddenTab);
            Line("quota goal", quota.Goal, standard.Goal);
            Line("Claude refresh minutes", quota.ClaudeActiveRefreshMinutes, standard.ClaudeActiveRefreshMinutes);
            Line("Codex refresh minutes", quota.CodexActiveRefreshMinutes, standard.CodexActiveRefreshMinutes);
        }

        if (settings.Audio is { } audio)
        {
            var standard = new AudioSettings();
            Line("audio", audio.Enabled, standard.Enabled);
            Line("result sounds", audio.Results, standard.Results);
        }

        return text.Length == 0 ? "all default" : text.ToString();
    }

    private static string Span(TimeSpan span) => span.TotalDays >= 1
        ? $"{(int)span.TotalDays} d {span.Hours} h"
        : span.TotalHours >= 1 ? $"{span.Hours} h {span.Minutes} min" : $"{(int)span.TotalMinutes} min";
}
