using NeonMon.Models;
using NeonMon.Services;
using NeonMon.UI;
using Microsoft.Win32;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NeonMon;

internal static class Program
{
    private const string InstanceMutexName = @"Local\NeonMon.Instance";
    private const string OpenSignalName = @"Local\NeonMon.Open";
    private const string ExitSignalName = @"Local\NeonMon.Exit";
    private static readonly string[] ToolArguments = ["--render-settings", "--render-preview", "--render-statusline-confirm", "--render-launcher-dialog", "--render-report", "--render-crash-offer", "--render-peek-preview", "--render-focus-overlay", "--show-focus-overlay", "--self-test", "--dump-quota", "--dump-monitors", "--export-icon"];

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
        {
            SignalRunningInstance(ExitSignalName);
            return 0;
        }

        Mutex? instance = null;
        EventWaitHandle? openSignal = null;
        EventWaitHandle? exitSignal = null;
        if (!args.Any(argument => ToolArguments.Contains(argument, StringComparer.OrdinalIgnoreCase)))
        {
            instance = new Mutex(true, InstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                instance.Dispose();
                SignalRunningInstance(OpenSignalName);
                return 0;
            }

            openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, OpenSignalName);
            exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ExitSignalName);
        }

        if (ArgumentValue(args, "--export-icon") is { } iconPath)
        {
            TrayIcon.Export(iconPath);
            return 0;
        }

        if (args.Contains("--dump-monitors", StringComparer.OrdinalIgnoreCase))
        {
            if (ArgumentValue(args, "--dump-monitors") is not { } monitorsPath)
            {
                return 1;
            }

            File.WriteAllText(monitorsPath, MonitorIdentity.Dump());
            return 0;
        }

        using var instanceLease = instance;
        using var openSignalLease = openSignal;
        using var exitSignalLease = exitSignal;
        using var settingsStore = new SettingsStore();
        var useSample = args.Contains("--sample", StringComparer.OrdinalIgnoreCase);
        var settingsPreviewIndex = Array.FindIndex(args, argument => argument.Equals("--render-settings", StringComparison.OrdinalIgnoreCase));
        var rendering = args.Any(argument => argument.StartsWith("--render-", StringComparison.OrdinalIgnoreCase));
        if (rendering && int.TryParse(ArgumentValue(args, "--scale"), out var scalePercent) && scalePercent is >= 100 and <= 300)
        {
            WidgetForm.RenderDpi = SettingsForm.RenderDpi = (int)Math.Round(96 * scalePercent / 100.0);
        }

        var settings = rendering && useSample ? SampleSettings() : settingsStore.Load();
        if (rendering && useSample && SettingsPreviewPage(args)?.StartsWith("Focus", StringComparison.OrdinalIgnoreCase) == true)
        {
            settings.Focus = new FocusSettings { Enabled = true };
        }
        using var telemetry = new TelemetryService();
        using var quota = new QuotaService(
            () => settings.Quota?.ClaudeEndpointFallback == true,
            provider => settings.Quota?.ActiveRefresh(provider) ?? TimeSpan.FromMinutes(QuotaSettings.ActiveRefreshChoices[0]),
            provider => settings.Quota?.Shows(provider) ?? true);
        using var bridge = new MetricsBridge(() => telemetry.Latest, () => quota.Latest, () => settings.HtmlBridgeAllowedOrigins);
        using var updates = new UpdateChecker(() => settings.CheckForUpdates, Application.ProductVersion);
        var crashes = instance is null ? null : new CrashLog(CrashLog.DefaultDirectory, Application.ProductVersion);
        if (instance is not null)
        {
            NotesAgentSkill.Refresh();
        }

        if (crashes is not null)
        {
            WatchForCrashes(crashes);
            crashes.Start();
            SystemEvents.SessionEnded += (_, _) => crashes.MarkClean();
        }

        using var context = new NeonMonContext(settings, settingsStore, telemetry, quota, bridge, updates, crashes);

        if (rendering && int.TryParse(ArgumentValue(args, "--rows"), out var previewRows) && settings.Quota is { } rowsQuota)
        {
            rowsQuota.ShowGemini = previewRows > 2;
            rowsQuota.ShowClaudeGpt = previewRows > 3;
        }

        if (settingsPreviewIndex >= 0 && settingsPreviewIndex + 1 < args.Length)
        {
            var pageName = settingsPreviewIndex + 2 < args.Length ? args[settingsPreviewIndex + 2] : "General";
            if (useSample && pageName.StartsWith("Launcher", StringComparison.OrdinalIgnoreCase))
            {
                context.UseLauncherSample(int.TryParse(ArgumentValue(args, "--entries"), out var sampleEntries) ? Math.Clamp(sampleEntries, 0, 24) : 10, ArgumentValue(args, "--profile"));
            }

            if (useSample)
            {
                context.FocusForm.BoardPath = Path.Combine(Path.GetTempPath(), "neonmon-preview-none", "focus-board.json");
            }

            context.SaveSettingsPreview(args[settingsPreviewIndex + 1], pageName, useSample ? "updated 12 min ago" : null);
            return 0;
        }

        if (ArgumentValue(args, "--render-launcher-dialog") is { } dialogPath)
        {
            context.SaveLauncherDialogPreview(dialogPath, args.Contains("--rename", StringComparer.OrdinalIgnoreCase),
                args.Contains("--error", StringComparer.OrdinalIgnoreCase));
            return 0;
        }

        if (ArgumentValue(args, "--render-report") is { } reportPath)
        {
            context.SaveReportPreview(reportPath, ArgumentValue(args, "--state") ?? "filled");
            return 0;
        }

        if (ArgumentValue(args, "--render-focus-overlay") is { } overlayPath)
        {
            PrepareFocusPreview(context.FocusForm, null, true);
            using var picture = context.FocusForm.RenderOverlayPreview(null);
            picture.Save(overlayPath, System.Drawing.Imaging.ImageFormat.Png);
            return 0;
        }

        // Shows the sample card's overlay in the middle of the primary screen for a few seconds, to check the glass live.
        if (args.Contains("--show-focus-overlay", StringComparer.OrdinalIgnoreCase))
        {
            PrepareFocusPreview(context.FocusForm, null, true);
            using var closeTimer = new System.Windows.Forms.Timer { Interval = 6000 };
            closeTimer.Tick += (_, _) => Application.ExitThread();
            closeTimer.Start();
            context.FocusForm.ShowOverlayDemo();
            Application.Run();
            return 0;
        }

        if (ArgumentValue(args, "--render-crash-offer") is { } offerPath)
        {
            NeonMonContext.SaveCrashOfferPreview(offerPath);
            return 0;
        }

        if (ArgumentValue(args, "--render-statusline-confirm") is { } confirmPath)
        {
            context.SaveStatusLinePreview(confirmPath, args.Contains("--replace", StringComparer.OrdinalIgnoreCase));
            return 0;
        }

        var previewStrip = ArgumentValue(args, "--strip");
        WidgetForm previewTarget = string.Equals(previewStrip, "quota", StringComparison.OrdinalIgnoreCase)
            ? context.QuotaForm
            : string.Equals(previewStrip, "launcher", StringComparison.OrdinalIgnoreCase)
                ? context.LauncherForm
                : string.Equals(previewStrip, "notes", StringComparison.OrdinalIgnoreCase)
                    ? context.NotesForm
                    : string.Equals(previewStrip, "focus", StringComparison.OrdinalIgnoreCase)
                        ? context.FocusForm
                        : context.SystemForm;
        if (ReferenceEquals(previewTarget, context.LauncherForm))
        {
            context.UseLauncherSample(int.TryParse(ArgumentValue(args, "--entries"), out var previewEntries) ? Math.Clamp(previewEntries, 0, 24) : 10, ArgumentValue(args, "--profile"));
        }

        if (rendering && ReferenceEquals(previewTarget, context.FocusForm))
        {
            PrepareFocusPreview(context.FocusForm, ArgumentValue(args, "--view"), useSample);
        }

        if (rendering && ReferenceEquals(previewTarget, context.NotesForm))
        {
            PrepareNotesPreview(context.NotesForm, ArgumentValue(args, "--view"), useSample);
        }

        if (Enum.TryParse<DockEdge>(ArgumentValue(args, "--dock"), true, out var previewDock))
        {
            previewTarget.Settings.DockEdge = previewDock;
        }

        if (rendering && args.Contains("--muted", StringComparer.OrdinalIgnoreCase))
        {
            previewTarget.Settings.MutedUntil = StripSettings.MuteForever;
        }

        if (Enum.TryParse<QuotaProvider>(ArgumentValue(args, "--provider"), true, out var onlyProvider) && settings.Quota is { } previewQuota)
        {
            foreach (var provider in QuotaProviders.All)
            {
                previewQuota.SetShown(provider, provider == onlyProvider);
            }
        }

        if (rendering && Enum.TryParse<HiddenTabStyle>(ArgumentValue(args, "--tab"), true, out var previewTab) && settings.Quota is { } tabQuota)
        {
            tabQuota.HiddenTab = previewTab;
        }

        if (rendering && Enum.TryParse<MinMaxGoal>(ArgumentValue(args, "--goal"), true, out var previewGoal) && settings.Quota is { } goalQuota)
        {
            goalQuota.Goal = previewGoal;
        }

        if (rendering && Enum.TryParse<LowQuotaColors>(ArgumentValue(args, "--colors"), true, out var previewColors) && settings.Quota is { } colorQuota)
        {
            colorQuota.LowQuotaColors = previewColors;
        }

        if (rendering && Enum.TryParse<NoteTextSize>(ArgumentValue(args, "--text"), true, out var previewText))
        {
            context.NotesForm.SetTextSize(previewText);
        }

        var peekPreviewIndex = Array.FindIndex(args, argument => argument.Equals("--render-peek-preview", StringComparison.OrdinalIgnoreCase));
        if (peekPreviewIndex >= 0 && peekPreviewIndex + 1 < args.Length)
        {
            PreparePreview(context, telemetry, quota, useSample);
            previewTarget.SavePreview(args[peekPreviewIndex + 1], WidgetSize.Large, RevealState.Peek);
            return 0;
        }

        var previewIndex = Array.FindIndex(args, argument => argument.Equals("--render-preview", StringComparison.OrdinalIgnoreCase));
        if (previewIndex >= 0 && previewIndex + 1 < args.Length)
        {
            if (!useSample)
            {
                telemetry.SetActive(true);
                Thread.Sleep(250);
            }

            PreparePreview(context, telemetry, quota, useSample);
            if (useSample)
            {
                PrepareSetupPreview(context, ArgumentValue(args, "--setup"));
            }

            if (string.Equals(ArgumentValue(args, "--view"), "results", StringComparison.OrdinalIgnoreCase))
            {
                context.QuotaForm.ShowResults(true);
            }

            var previewSize = previewIndex + 2 < args.Length && Enum.TryParse<WidgetSize>(args[previewIndex + 2], true, out var requestedSize)
                ? requestedSize
                : WidgetSize.Large;
            var previewState = Enum.TryParse<RevealState>(ArgumentValue(args, "--state"), true, out var requestedState)
                ? requestedState
                : RevealState.Open;
            previewTarget.SavePreview(args[previewIndex + 1], previewSize, previewState);
            return 0;
        }

        if (ArgumentValue(args, "--dump-quota") is { } dumpPath)
        {
            File.WriteAllText(dumpPath, MetricsBridge.SerializeQuota(quota.RefreshAllAsync().GetAwaiter().GetResult()));
            return 0;
        }

        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                _ = context.SystemForm.Handle;
                if (!bridge.Start(0))
                {
                    return 2;
                }

                if (!SelfTestClaudeEndpoint(settings, quota))
                {
                    return 4;
                }

                if (!SelfTestCodexMerge())
                {
                    return 6;
                }

                if (!SelfTestRefreshPolicy())
                {
                    return 7;
                }

                if (!SelfTestUpdateParsing())
                {
                    return 8;
                }

                if (!SelfTestDailyQuest())
                {
                    return 9;
                }

                if (!SelfTestSounds())
                {
                    return 10;
                }

                if (!SelfTestMonitorIdentity())
                {
                    return 11;
                }

                if (!SelfTestStatusLineConnect())
                {
                    return 12;
                }

                if (!SelfTestPulseSpacing())
                {
                    return 14;
                }

                if (!SelfTestLauncherTargets())
                {
                    return 15;
                }

                if (!SelfTestNotesStore())
                {
                    return 16;
                }

                if (!SelfTestNoteMarkdown())
                {
                    return 17;
                }

                if (!SelfTestLauncherProfiles())
                {
                    return 18;
                }

                if (!SelfTestDiagnosticPrivacy(context))
                {
                    return 19;
                }

                if (!SelfTestFlightCodes())
                {
                    return 20;
                }

                if (!SelfTestCrashLog())
                {
                    return 22;
                }

                if (!SelfTestNotesAgentSkill())
                {
                    return 23;
                }

                if (!SelfTestNotesTextSizes())
                {
                    return 29;
                }

                if (!SelfTestNotesTransfer())
                {
                    return 24;
                }

                if (!SelfTestProblemReport())
                {
                    return 21;
                }

                if (!SelfTestFocusBoard())
                {
                    return 23;
                }

                if (!SelfTestAntigravity() || !SelfTestClaudeAccounts())
                {
                    return 25;
                }

                if (!SelfTestHiddenMetrics())
                {
                    return 26;
                }

                if (!context.SelfTestSettingsPages())
                {
                    return 27;
                }

                if (!SelfTestMute(context))
                {
                    return 28;
                }

                if (!SelfTestMenuLayout())
                {
                    return 30;
                }

                if (!context.SelfTestOpenedMenus())
                {
                    return 31;
                }

                if (!(CliVersions.IsNewer("2.1.323", "2.1.310") && CliVersions.IsNewer("0.169.0", "0.130.0-alpha.5")
                      && CliVersions.IsNewer("1.0.0", "1.0.0-beta") && !CliVersions.IsNewer("1.0.0", "1.0.0")
                      && !CliVersions.IsNewer("0.167.2", "0.169.0") && !CliVersions.IsNewer("unknown", "1.0.0")
                      && CliVersions.FirstVersion("codex-cli 0.130.0-alpha.5") == "0.130.0-alpha.5"
                      && CliVersions.FirstVersion("2.1.323 (Claude Code)") == "2.1.323"))
                {
                    return 13;
                }

                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                var json = client.GetStringAsync($"http://127.0.0.1:{bridge.Port}/api/v1/metrics").GetAwaiter().GetResult();
                using var document = JsonDocument.Parse(json);
                var quotaJson = client.GetStringAsync($"http://127.0.0.1:{bridge.Port}/api/v1/quota").GetAwaiter().GetResult();
                using var quotaDocument = JsonDocument.Parse(quotaJson);
                if (!SelfTestBridgeOrigins(client, bridge.Port))
                {
                    return 5;
                }

                return document.RootElement.TryGetProperty("cpuPercent", out _)
                    && quotaDocument.RootElement.TryGetProperty("claude", out _)
                    && quotaDocument.RootElement.TryGetProperty("codex", out _)
                    && quotaDocument.RootElement.TryGetProperty("antigravityGemini", out _) ? 0 : 3;
            }
            catch
            {
                return 1;
            }
        }

        var openRegistration = openSignal is null
            ? null
            : ThreadPool.RegisterWaitForSingleObject(openSignal, (_, _) => context.ActivateFromSecondInstance(), null, Timeout.Infinite, executeOnlyOnce: false);
        var exitRegistration = exitSignal is null
            ? null
            : ThreadPool.RegisterWaitForSingleObject(exitSignal, (_, _) => context.ExitFromSignal(), null, Timeout.Infinite, executeOnlyOnce: true);
        context.Start();
        Application.Run(context);
        crashes?.MarkClean();
        openRegistration?.Unregister(null);
        exitRegistration?.Unregister(null);
        return 0;
    }

    // Windows Forms keeps its own error window, where the person can continue. Only quitting there, or an error on
    // another thread, is a crash.
    private static void WatchForCrashes(CrashLog crashes)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                crashes.Record(exception);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) => FlightRecorder.Add(FlightSource.App, FlightCode.TaskFailed, args.Exception.InnerException?.HResult);
        Application.ThreadException += (_, args) =>
        {
            var before = crashes.Record(args.Exception);
            using var dialog = new ThreadExceptionDialog(args.Exception);
            if (dialog.ShowDialog() == DialogResult.Abort)
            {
                Application.Exit();
                Environment.Exit(1);
            }

            FlightRecorder.Add(FlightSource.App, FlightCode.Failed, args.Exception.HResult);
            crashes.Withdraw(before);
        };
    }

    private static void SignalRunningInstance(string signalName)
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(signalName);
            signal.Set();
        }
        catch
        {
        }
    }

    private static string? SettingsPreviewPage(string[] args)
    {
        var index = Array.FindIndex(args, argument => argument.Equals("--render-settings", StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 2 < args.Length ? args[index + 2] : null;
    }

    private static AppSettings SampleSettings() => new()
    {
        FollowMouse = true,
        BackgroundOpacity = 100,
        Quota = new QuotaSettings
        {
            FollowMouse = true,
            BackgroundOpacity = 100,
            ClaudeCliDirectory = @"C:\Users\you\Projects",
            CodexCliDirectory = @"C:\Users\you",
            AntigravityCliDirectory = @"C:\Users\you"
        },
        Notes = new NotesSettings { Enabled = true, FollowMouse = true, BackgroundOpacity = 100 },
        Focus = new FocusSettings { Enabled = true, FollowMouse = true, BackgroundOpacity = 100 }
    };

    // Renders never read or write the real board or moves. Views: unsorted (the Unsorted box open), moved (one card
    // moved by hand), empty (no board file yet).
    private static void PrepareFocusPreview(FocusPulseForm form, string? view, bool useSample)
    {
        form.StoreOverrides = _ => true;
        form.BoardPath = Path.Combine(Path.GetTempPath(), "neonmon-preview-none", "focus-board.json");
        var now = TelemetrySnapshot.Sample.CapturedAt.LocalDateTime;
        form.Clock = () => now;
        form.Board = useSample && !string.Equals(view, "empty", StringComparison.OrdinalIgnoreCase) ? FocusBoard.Sample(now) : null;
        form.Overrides = string.Equals(view, "moved", StringComparison.OrdinalIgnoreCase)
            ? new FocusOverrides { Overrides = { ["Tidy dashboard links"] = FocusBox.Handoff } }
            : new FocusOverrides();
        form.PreviewUnsortedOpen = string.Equals(view, "unsorted", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(view, "example", StringComparison.OrdinalIgnoreCase))
        {
            form.Board = null;
            form.ShowExample();
        }
    }

    // The board file as the vault exporter writes it reads back with its boxes, dates and flags; moves save and reload;
    // chips and links follow their rules.
    private static bool SelfTestFocusBoard() => SelfTestFocusSubtasks() && SelfTestFocusBoardFile() && SelfTestFocusPrompt();

    // The setup prompt names the real board file and the fields the reader expects.
    private static bool SelfTestFocusPrompt()
    {
        var text = FocusSetupPrompt.Text(@"C:\Users\you\AppData\Local\NeonMon\focus-board.json");
        return text.Contains(@"C:\Users\you\AppData\Local\NeonMon\focus-board.json", StringComparison.Ordinal)
            && new[] { "\"id\"", "\"title\"", "\"auto\"", "\"step\"", "\"subtasks\"", "\"depth\"", "\"late\"" }.All(field => text.Contains(field, StringComparison.Ordinal))
            && !text.Contains("{{", StringComparison.Ordinal);
    }

    // Twelve subtasks, some nested: the overlay keeps three open ones, fills with the latest done ones, and never shows a
    // nested done subtask without its parent.
    private static bool SelfTestFocusSubtasks()
    {
        int[] depths = [0, 1, 1, 0, 1, 0, 0, 1, 0, 0, 0, 0];
        List<FocusSubtask> Done(int count) => [.. depths.Select((depth, index) => new FocusSubtask { Text = $"{index}", Depth = depth, Done = index < count })];
        var eight = FocusSubtaskView.Pick(Done(8));
        var nine = FocusSubtaskView.Pick(Done(9));
        var none = FocusSubtaskView.Pick(Done(0));
        var shortList = FocusSubtaskView.Pick(Done(8)[..5]);
        var openChild = Done(8);
        openChild[7].Done = null;
        var child = FocusSubtaskView.Pick(openChild);
        return eight.Shown.SequenceEqual([3, 4, 5, 6, 7, 8, 9, 10]) && eight is { MoreOpen: 1, EarlierDone: 3 }
            && nine.Shown.SequenceEqual([5, 6, 7, 8, 9, 10, 11]) && nine is { MoreOpen: 0, EarlierDone: 5 }
            && none.Shown.SequenceEqual([0, 1, 2, 3, 4, 5, 6, 7]) && none is { MoreOpen: 4, EarlierDone: 0 }
            && shortList.Shown.Count == 5 && shortList is { MoreOpen: 0, EarlierDone: 0 }
            && child.Shown.Contains(6) && child.Shown.Contains(7) && child.Shown.Count <= FocusSubtaskView.Lines;
    }

    private static bool SelfTestFocusBoardFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"neonmon-focus-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            var boardPath = Path.Combine(folder, "focus-board.json");
            File.WriteAllText(boardPath, """
                { "version": 1, "generated_at": "2026-12-06T10:00:00+00:00", "today": "2026-12-06",
                  "counts": { "do": 1 },
                  "cards": [
                    { "id": "a", "title": "Apply", "auto": "do", "box": "plan", "fav": false, "step": "open the post",
                      "date": "2026-12-08", "goal": "job", "link": "obsidian://open?vault=V&file=Note" },
                    { "id": "b", "title": "Later", "auto": "handoff", "box": "handoff", "fav": true, "date": "2026-09-01", "late": true },
                    { "id": "", "title": "no id" } ] }
                """);
            if (FocusBoardStore.Read(boardPath) is not { Cards: [var a, var b] } board || board.GeneratedAt is null
                || a.Auto != FocusBox.Do || a.Step != "open the post" || a.Day != new DateOnly(2026, 12, 8) || a.Goal != "job"
                || b.Auto != FocusBox.Handoff || !b.Fav || !b.Late)
            {
                return false;
            }

            File.WriteAllText(boardPath, "{ broken");
            if (FocusBoardStore.Read(boardPath) is not null || FocusBoardStore.Read(Path.Combine(folder, "missing.json")) is not null)
            {
                return false;
            }

            var overridesPath = Path.Combine(folder, "focus-overrides.json");
            var overrides = new FocusOverrides { Overrides = { ["a"] = FocusBox.Plan } };
            if (!FocusBoardStore.SaveOverrides(overrides, overridesPath)
                || !File.ReadAllText(overridesPath).Contains("\"a\": \"plan\"", StringComparison.Ordinal)
                || FocusBoardStore.ReadOverrides(overridesPath).Overrides.GetValueOrDefault("a") != FocusBox.Plan)
            {
                return false;
            }

            var today = new DateOnly(2026, 12, 6);
            static FocusCard Dated(string? date, bool late = false, string? goal = null) => new() { Id = "x", Title = "x", Date = date, Late = late, Goal = goal };
            var chips = FocusPulseForm.Chip(Dated("2026-12-07"), today, false) == ("Mon", FocusPulseForm.ChipTone.Hot)
                && FocusPulseForm.Chip(Dated("2026-12-11"), today, false) == ("Fri", FocusPulseForm.ChipTone.Plain)
                && FocusPulseForm.Chip(Dated("2026-12-20"), today, false) == ("Dec 20", FocusPulseForm.ChipTone.Plain)
                && FocusPulseForm.Chip(Dated("2026-12-01"), today, false) == ("overdue", FocusPulseForm.ChipTone.Hot)
                && FocusPulseForm.Chip(Dated("2026-09-01", late: true), today, false) == ("late", FocusPulseForm.ChipTone.Plain)
                && FocusPulseForm.Chip(Dated(null, goal: "job"), today, false) == ("job", FocusPulseForm.ChipTone.Plain)
                && FocusPulseForm.Chip(Dated(null), today, false) is null
                && FocusPulseForm.Chip(Dated("2026-12-07"), today, true) == ("manual", FocusPulseForm.ChipTone.Manual);
            var links = FocusPulseForm.IsOpenableLink("obsidian://open?vault=V&file=N") && FocusPulseForm.IsOpenableLink("https://example.com")
                && !FocusPulseForm.IsOpenableLink(@"C:\Windows\System32\calc.exe") && !FocusPulseForm.IsOpenableLink("file:///C:/x.exe")
                && !FocusPulseForm.IsOpenableLink(null);
            return chips && links;
        }
        catch
        {
            return false;
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch
            {
            }
        }
    }

    // Renders never write notes. Sample notes use a fixed clock, so the ages in screenshots stay the same.
    private static void PrepareNotesPreview(NotesPulseForm form, string? view, bool useSample)
    {
        form.Store = _ => true;
        form.Backup = _ => true;
        if (useSample)
        {
            var now = TelemetrySnapshot.Sample.CapturedAt.UtcDateTime;
            form.Clock = () => now;
            form.Data = NotesData.Sample(now);
            form.HotkeyText = HotkeyWindow.Describe(NotesSettings.DefaultHotkeyModifiers, NotesSettings.DefaultHotkeyKey);
        }

        form.PreviewArchive = string.Equals(view, "archive", StringComparison.OrdinalIgnoreCase);
        form.PreviewResize = string.Equals(view, "resize", StringComparison.OrdinalIgnoreCase);
        form.PreviewSelect = string.Equals(view, "select", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(view, "import", StringComparison.OrdinalIgnoreCase))
        {
            form.Import([.. form.Data.Notes.Select(note => note.Copy()), new Note { Text = "Packing list #travel", Color = NoteColor.Blue }, new Note { Text = "Ask about the spare key" }]);
        }

        if (string.Equals(view, "read", StringComparison.OrdinalIgnoreCase))
        {
            form.PreviewReadText = "# Release checklist\ndotnet build -c Release -o C:\\tmp\\nm\n## Tests\nrun --self-test, check exit 0";
        }

        if (string.Equals(view, "edit", StringComparison.OrdinalIgnoreCase))
        {
            form.PreviewEditText = "# Release checklist\ndotnet build -c Release -o C:\\tmp\\nm\n## Tests\nrun --self-test, check exit 0";
        }
    }

    private static void PreparePreview(NeonMonContext context, TelemetryService telemetry, QuotaService quota, bool useSample)
    {
        context.QuotaForm.HistoryChanged = null;
        context.SystemForm.SetSnapshot(useSample ? TelemetrySnapshot.Sample : telemetry.Latest);
        if (useSample)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            context.QuotaForm.SetCliAvailability(QuotaProviders.All.ToHashSet());
            var now = TelemetrySnapshot.Sample.CapturedAt;
            context.QuotaForm.Clock = () => now;
            context.QuotaForm.TimeZone = TimeZoneInfo.Utc;
            var sample = QuotaSnapshot.Sample(now);
            context.QuotaForm.History = QuotaHistory.Sample(sample, now, TimeZoneInfo.Utc);
            context.QuotaForm.SetSnapshot(sample);
        }
        else
        {
            context.QuotaForm.SetSnapshot(quota.RefreshAllAsync().GetAwaiter().GetResult());
        }
    }

    // Notes survive a save and reload in a temporary folder, text with line breaks, colors and flags included.
    // Plants a marker everywhere private text can live and checks that no section of a snapshot carries it.
    private static bool SelfTestDiagnosticPrivacy(NeonMonContext context)
    {
        const string marker = "CANARY7f3a";
        var path = $@"C:\Users\{marker}\tool.exe";
        var monitor = new MonitorKey(marker, marker, marker);
        StripSettings Planted(StripSettings strip)
        {
            strip.Monitor = marker;
            strip.ConsoleMonitor = strip.RemoteMonitor = monitor;
            return strip;
        }

        var settings = new AppSettings
        {
            HtmlBridgeAllowedOrigins = [$"https://{marker}.example"],
            PeekDrives = [marker],
            TooltipSize = TooltipSize.Large,
            Quota = (QuotaSettings)Planted(new QuotaSettings { ClaudeCliDirectory = path, CodexCliDirectory = path, AntigravityCliDirectory = path }),
            Notes = (NotesSettings)Planted(new NotesSettings()),
            Launcher = (LauncherSettings)Planted(new LauncherSettings
            {
                Entries = [new LauncherEntry { Id = marker, Name = marker, Target = path }],
                Always = [marker],
                Profiles = [new LauncherProfile { Id = marker, Name = marker }],
                ActiveProfile = marker
            })
        };
        Planted(settings);
        var quota = new ProviderQuota
        {
            Provider = QuotaProvider.Codex,
            Plan = marker,
            Account = marker,
            Source = marker,
            FiveHour = new QuotaWindow(73.219, DateTimeOffset.Now, 300),
            ResetCredits = [new ResetCredit(null, marker)],
            CapturedAt = DateTimeOffset.Now
        };
        var install = new CliInstall(path, CliSource.Npm);
        var notes = context.NotesForm.Data;
        FlightRecorder.Clear();
        try
        {
            context.NotesForm.Data = new NotesData { Notes = [new Note { Text = marker }] };
            using var error = JsonDocument.Parse($$$"""{"id":2,"error":{"code":-32000,"message":"{{{marker}}}"}}""");
            CodexAppServerReader.Interpret(error.RootElement);
            new CodexAppServerReader().ReadAsync(path, TimeSpan.FromSeconds(5), CancellationToken.None).GetAwaiter().GetResult();
            var crash = CrashRecord.From(new InvalidOperationException(marker, new IOException(path)), "0.0.0");
            var sections = DiagnosticReport.Build(context.DiagnosticInputs("self-test") with
            {
                Crash = crash,
                UpdatedFrom = "0.0.1",
                PreviousEndedCleanly = false,
                Settings = settings,
                Quota = new QuotaSnapshot([.. QuotaProviders.All.Select(provider => quota with { Provider = provider })]),
                Setup = new CliSetupStatus(install, install, path, path, path, true, true, new StatusLineSetting(StatusLineState.Other, path),
                    install, true, new StatusLineSetting(StatusLineState.Other, path))
            });
            var text = DiagnosticReport.ToText(sections);
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return sections.Count == 9
                && sections.All(section => section.Text.Length > 0 && !section.Text.StartsWith("not available", StringComparison.Ordinal))
                && !text.Contains(marker, StringComparison.OrdinalIgnoreCase)
                && !text.Contains("73.2", StringComparison.Ordinal)
                && !text.Contains(profile, StringComparison.OrdinalIgnoreCase)
                && !text.Contains(@"\" + Environment.UserName, StringComparison.OrdinalIgnoreCase)
                && !text.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                && text.Contains("InvalidOperationException", StringComparison.Ordinal) && text.Contains("caused by System.IO.IOException", StringComparison.Ordinal)
                && text.Contains("ended unexpectedly", StringComparison.Ordinal) && text.Contains("updated from 0.0.1", StringComparison.Ordinal)
                && text.Contains("tooltip size: Large", StringComparison.Ordinal)
                && text.Contains("notes 1, Launcher entries 1", StringComparison.Ordinal)
                && text.Contains("Codex ErrorReply -32000", StringComparison.Ordinal)
                && text.Contains("Codex StartFailed", StringComparison.Ordinal);
        }
        finally
        {
            context.NotesForm.Data = notes;
            FlightRecorder.Clear();
        }
    }

    // Each way a Codex read can fail leaves its own code. The stand-ins are Windows tools given the same argument.
    private static bool SelfTestFlightCodes()
    {
        FlightCode? Read(string? executable, double seconds = 10)
        {
            FlightRecorder.Clear();
            new CodexAppServerReader().ReadAsync(executable, TimeSpan.FromSeconds(seconds), CancellationToken.None).GetAwaiter().GetResult();
            return FlightRecorder.Latest(FlightSource.Codex);
        }

        FlightCode? Reply(string json)
        {
            FlightRecorder.Clear();
            using var document = JsonDocument.Parse(json);
            CodexAppServerReader.Interpret(document.RootElement);
            return FlightRecorder.Latest(FlightSource.Codex);
        }

        string Tool(string name) => Path.Combine(Environment.SystemDirectory, name);
        var reads = Read(null) == FlightCode.NotFound
            && Read(@"C:\missing\codex.exe") == FlightCode.StartFailed
            && Read(Tool("sort.exe")) == FlightCode.ExitedEarly
            && Read(Tool("cmd.exe")) == FlightCode.BadReply
            && Read(Tool("findstr.exe"), 1) == FlightCode.TimedOut;
        var replies = Reply("""{"id":2,"result":{}}""") == FlightCode.NoRateLimits
            && Reply("""{"id":2}""") == FlightCode.BadReply
            && Reply("""{"id":2,"error":{"code":-32600,"message":"nope"}}""") == FlightCode.ErrorReply
            && Reply("""{"id":2,"error":{"code":-32600,"message":"codex account authentication required to read rate limits"}}""") == FlightCode.NotSignedIn
            && Reply("""{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":5,"windowDurationMins":300}}}}""") == FlightCode.Ok;

        FlightRecorder.Clear();
        for (var index = 0; index < 500; index++)
        {
            FlightRecorder.Add(FlightSource.Codex, FlightCode.Ok);
        }

        var collapsed = FlightRecorder.Count == 1;
        for (var index = 0; index < 500; index++)
        {
            FlightRecorder.Add(FlightSource.Codex, FlightCode.Failed, index);
        }

        var capped = FlightRecorder.Count == 200;
        FlightRecorder.Clear();
        return reads && replies && collapsed && capped;
    }

    private static bool SelfTestCrashLog()
    {
        static Exception Thrown(bool other)
        {
            try
            {
                throw other ? new FormatException("CANARY7f3a") : new InvalidOperationException(@"C:\Users\CANARY7f3a\file");
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        var folder = Path.Combine(Path.GetTempPath(), $"NeonMon-crash-test-{Environment.ProcessId}");
        try
        {
            CrashLog Open(string version = "1.0.0")
            {
                var log = new CrashLog(folder, version);
                log.Start();
                return log;
            }

            var first = Open();
            var run = first.PreviousEndedCleanly is null && first.UpdatedFrom is null && first.Load() is null;
            first.MarkClean();
            run &= Open().PreviousEndedCleanly == true && Open().PreviousEndedCleanly == false;
            var updated = Open("1.1.0");
            run &= updated.UpdatedFrom == "1.0.0" && Open("1.1.0").UpdatedFrom == "1.0.0";

            var log = Open("1.1.0");
            log.Record(Thrown(false));
            var one = log.Load();
            var record = one!.Title.StartsWith("Crash in Program.", StringComparison.Ordinal);
            record &= one is { Count: 1, Offered: false, Frames.Count: > 0 } && one.Type == typeof(InvalidOperationException).FullName
                && !File.ReadAllText(Path.Combine(folder, "crash.json")).Contains("CANARY", StringComparison.Ordinal)
                && one.Frames.All(frame => !frame.Contains('\\') && !frame.Contains(".cs", StringComparison.Ordinal));
            log.MarkOffered(one!);
            log.Record(Thrown(false));
            record &= log.Load() is { Count: 2, Offered: true };
            var before = log.Record(Thrown(true));
            record &= log.Load() is { Count: 1, Offered: false } changed && changed.Type == typeof(FormatException).FullName;
            log.Withdraw(before);
            record &= log.Load() is { Count: 2, Offered: true };
            log.Withdraw(null);
            record &= log.Load() is null;

            File.WriteAllText(Path.Combine(folder, "crash.json"), "{ broken");
            File.WriteAllText(Path.Combine(folder, "run.json"), "{ broken");
            var damaged = Open();
            var tolerant = damaged.Load() is null && damaged.PreviousEndedCleanly is null;
            File.WriteAllText(Path.Combine(folder, "crash.json"), JsonSerializer.Serialize(one! with { At = DateTime.Now.AddDays(-31) }));
            return run && record && tolerant && damaged.Load() is null;
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    private static bool SelfTestProblemReport()
    {
        const string contact = "CONTACT7f3a";
        const string place = "GPSCANARY7f3a";
        var report = new ProblemReport
        {
            Title = "Notes & tabs #1",
            Details = string.Concat(Enumerable.Repeat("long \U0001F600 text & more\r\n", 400)),
            Contact = contact,
            Area = 4,
            Impact = 1,
            Sections = [new DiagnosticSection("App", "SECRET-APP"), new DiagnosticSection("Pulses", "plain", "NAMED")]
        };

        // A JPEG comment segment right after the start marker stands in for a camera's hidden data.
        byte[] jpeg;
        using (var bitmap = new Bitmap(40, 30))
        using (var stream = new MemoryStream())
        {
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Jpeg);
            var plain = stream.ToArray();
            var comment = Encoding.ASCII.GetBytes(place);
            jpeg = [0xFF, 0xD8, 0xFF, 0xFE, 0, (byte)(comment.Length + 2), .. comment, .. plain[2..]];
        }

        var added = report.Add("C0NFIDENTIAL.jpg", jpeg) is null
            && report.Add("clip.mp4", [1]) is not null && report.Add("a.gif", [1]) is not null && report.Add("a.docx", [1]) is not null
            && report.Add("broken.png", [1, 2, 3]) is not null
            && report.Add("big.txt", new byte[ProblemReport.MaxFileBytes + 1]) is not null
            && report.Add("a.txt", [65]) is null && report.Add("b.log", [65]) is null && report.Add("c.txt", [65]) is null
            && report.Add("d.txt", [65]) is null && report.Add("e.txt", [65]) is not null && report.Files.Count == ProblemReport.MaxFiles;
        report.LeftOut.Add("App");
        using var zip = new MemoryStream();
        report.WriteZip(zip, contact: false);
        zip.Position = 0;
        using var archive = new System.IO.Compression.ZipArchive(zip);
        string publicText;
        using (var reader = new StreamReader(archive.GetEntry("report.txt")!.Open()))
        {
            publicText = reader.ReadToEnd();
        }

        using var picture = new MemoryStream();
        using (var entry = archive.GetEntry("picture-1.jpg")!.Open())
        {
            entry.CopyTo(picture);
        }

        var clean = archive.Entries.Count == 6 && !archive.Entries.Any(entry => entry.Name.Contains("C0NF", StringComparison.Ordinal))
            && !Encoding.ASCII.GetString(picture.ToArray()).Contains(place, StringComparison.Ordinal)
            && !publicText.Contains(contact, StringComparison.Ordinal) && !publicText.Contains("SECRET-APP", StringComparison.Ordinal)
            && !publicText.Contains("NAMED", StringComparison.Ordinal) && publicText.Contains("[App]", StringComparison.Ordinal)
            && report.ToText(contact: true).Contains(contact, StringComparison.Ordinal);
        report.AppNames = true;
        clean &= report.ToText(contact: false).Contains("NAMED", StringComparison.Ordinal);
        var url = report.IssueUrl("https://github.com/owner/repo", "0.0.0");
        var link = url.Length <= ProblemReport.MaxUrl && Uri.TryCreate(url, UriKind.Absolute, out _)
            && url.Contains("title=Notes%20%26%20tabs%20%231", StringComparison.Ordinal) && url.Contains("area=Notes%20pulse", StringComparison.Ordinal)
            && url.Contains("report%20file", StringComparison.Ordinal) && !url.Contains(contact, StringComparison.Ordinal)
            && url.Contains("neonmon-area=Notes%20pulse", StringComparison.Ordinal)
            && !url.Contains("version=", StringComparison.Ordinal);
        var fallback = new ProblemReport { Area = 4 };
        var title = !fallback.Ready && fallback.EffectiveTitle == "Notes pulse: problem"
            && new ProblemReport { Details = "first\nsecond" }.EffectiveTitle == "first"
            && new ProblemReport().EffectiveTitle == "NeonMon: problem"
            && new ProblemReport { Impact = 1 }.IssueUrl("https://github.com/owner/repo", "0.0.0").Contains("&neonmon-impact=Can%27t%20use%20it", StringComparison.Ordinal);

        var folder = Path.Combine(Path.GetTempPath(), $"NeonMon-report-test-{Environment.ProcessId}");
        try
        {
            for (var index = 0; index < 8; index++)
            {
                report.CapturedAt = new DateTime(2026, 1, 1).AddMinutes(index);
                report.SaveForGitHub(folder);
            }

            return added && clean && link && title && Directory.GetFiles(folder).Length == 5;
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    // Sample notes, plus long lines, long words and a tag at the length limit, wrap without losing a letter.
    private static bool SelfTestNotesTextSizes()
    {
        var notes = NotesData.Sample(DateTime.UtcNow);
        notes.Notes.AddRange(
        [
            new Note { Text = "Will William fill twelve little tin windows with milky willow filler until it is still, illicitly tilting it? " + string.Join(' ', Enumerable.Repeat("illumination WAVE Tomorrow", 30)) },
            new Note { Text = string.Concat(Enumerable.Repeat("unbrokenword", 40)), Pinned = true },
            new Note { Text = "Tags #" + new string('w', 32) + " #a #neonmon #quick-notes" }
        ]);
        using var form = new NotesPulseForm(new NotesSettings(), () => { }) { Data = notes };
        return form.SelfTestTextSizes();
    }

    // Notes leave and come back through both formats in a temporary folder, merging only adds, and undo takes out only what was added.
    private static bool SelfTestNotesTransfer()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"neonmon-selftest-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            var now = new DateTime(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);
            var notes = NotesData.Sample(now).Notes;
            notes.AddRange(
            [
                new Note { Text = "---\nnot: front matter\n---\n\\# plain\n1\\. plain\n  - item\n\n", Color = NoteColor.Pink, Pinned = true, Created = now, Edited = now.AddMinutes(1) },
                new Note { Text = "\nCON", Color = NoteColor.Red, Created = now, Edited = now.AddMinutes(2) },
                new Note { Text = "a/b: [c]? \U0001F600", Created = now, Edited = now.AddMinutes(3) },
                new Note { Text = "Same title\none", Created = now, Edited = now.AddMinutes(4) },
                new Note { Text = "Same title\r\ntwo", Created = now, Edited = now.AddMinutes(5) }
            ]);
            static bool Same(Note a, Note b) => a.Text == b.Text && a.Color == b.Color && a.Pinned == b.Pinned && a.Archived == b.Archived
                && a.Created == b.Created && a.Edited == b.Edited && a.ArchivedAt == b.ArchivedAt;

            var markdown = NotesTransfer.ExportMarkdown(notes, folder, now);
            var second = NotesTransfer.ExportMarkdown(notes, folder, now);
            var read = NotesTransfer.ReadMarkdown(markdown);
            var markdownKept = second != markdown && Directory.GetFiles(markdown).Length == notes.Count && read.Count == notes.Count
                && notes.All(note => read.Count(other => Same(note, other)) == 1);

            var backup = NotesTransfer.ExportBackup(notes, folder, now);
            var restored = backup is null ? null : NotesTransfer.ReadBackup(backup);
            var backupKept = restored is not null && restored.Count == notes.Count
                && notes.Zip(restored).All(pair => pair.First.Id == pair.Second.Id && Same(pair.First, pair.Second))
                && NotesTransfer.ExportBackup(notes, folder, now) is { } another && another != backup;

            var other = Path.Combine(folder, "other");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "Trip.md"), "---\r\ntags: [a]\r\ncreated: 2026-01-02\r\n---\r\nPack bags\r\n");
            File.WriteAllText(Path.Combine(other, "Rule.md"), "---\nfirst part\n---\n# Rest");
            File.WriteAllText(Path.Combine(other, "Empty.md"), "\n");
            File.WriteAllText(Path.Combine(other, "other.json"), "{ \"Pulses\": 1 }");
            var foreign = NotesTransfer.ReadMarkdown(other);
            var foreignRead = foreign.Count == 2 && foreign.Any(note => note.Text == "---\nfirst part\n---\n# Rest")
                && foreign.Any(note => note.Text == "# Trip\nPack bags" && note.Created == new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Local).ToUniversalTime())
                && NotesTransfer.ReadBackup(Path.Combine(other, "other.json")) is null && NotesTransfer.ReadBackup(Path.Combine(other, "Trip.md")) is null;

            var backups = 0;
            using var form = new NotesPulseForm(new NotesSettings(), () => { })
            {
                Data = new NotesData { Notes = [.. notes.Take(4).Select(note => note.Copy())] },
                Backup = _ => ++backups > 0
            };
            var before = form.Data.Notes.Select(note => note.Copy()).ToList();
            restored![0].Text += " changed";
            var imported = form.Import(restored);
            var merged = imported == (true, $"Imported {notes.Count - 3} notes, 3 already here") && backups == 1 && form.Data.Notes.Count == notes.Count + 1
                && before.All(note => form.Data.Notes.Count(found => found.Id == note.Id && Same(found, note)) == 1)
                && form.Data.Notes.DistinctBy(note => note.Id).Count() == form.Data.Notes.Count
                && form.Import(restored) is (true, var again) && again == $"All {notes.Count} notes are already here" && backups == 1 && form.CanUndoImport;
            form.Data.Notes.First(note => note.Text == "Gift ideas for the holidays").Text = "edited after the import";
            var undone = form.UndoImport() == $"Took out {notes.Count - 4} notes, kept 1 you edited" && !form.CanUndoImport && form.Data.Notes.Count == 5
                && before.All(note => form.Data.Notes.Any(found => found.Id == note.Id && Same(found, note)));

            form.Backup = _ => false;
            var refused = form.Import(NotesTransfer.ReadBackup(backup!)!) is (false, _) && form.Data.Notes.Count == 5;

            var kept = Path.Combine(folder, "backups");
            var rotated = Enumerable.Range(0, 7).All(hour => NotesStore.Backup(form.Data, kept, now.AddHours(hour)))
                && Directory.GetFiles(kept) is { Length: 5 } files && files.All(file => !file.Contains("-120000") && !file.Contains("-130000"));
            return markdownKept && backupKept && foreignRead && merged && undone && refused && rotated;
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch
            {
            }
        }
    }

    private static bool SelfTestNotesStore()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"neonmon-selftest-{Guid.NewGuid():N}");
        try
        {
            var path = Path.Combine(folder, "notes.json");
            var now = new DateTime(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);
            var data = NotesData.Sample(now);
            if (!NotesStore.Save(data, path) || NotesStore.Read(path) is not { } read || read.Notes.Count != data.Notes.Count)
            {
                return false;
            }

            var roundTrip = read.Notes.Zip(data.Notes).All(pair => pair.First.Id == pair.Second.Id && pair.First.Text == pair.Second.Text
                && pair.First.Color == pair.Second.Color && pair.First.Pinned == pair.Second.Pinned && pair.First.Archived == pair.Second.Archived
                && pair.First.Edited == pair.Second.Edited)
                && read.Notes[1].Headline == "Release checklist";

            // Notes saved before the wider palette called the red "Pink"; they must stay red.
            File.WriteAllText(path, """{ "Notes": [ { "Text": "old", "Color": "Pink" }, { "Text": "new", "Color": "Rose" } ] }""");
            return roundTrip && NotesStore.Read(path) is { Notes: [{ Color: NoteColor.Red }, { Color: NoteColor.Pink }] };
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch
            {
            }
        }
    }

    // Markdown lines read and write back unchanged, and the note editor turns "## " into a heading as it is typed and
    // Backspace at its start back into plain text.
    private static bool SelfTestNoteMarkdown()
    {
        string[] lines = ["# Title", "## Sub", "### Small", "#### four", "#tag", @"\## literal", @"\#x", "# ", "plain", "", "  # spaced",
            "- item", @"\- plain", @"  \* plain", "1. item", @"1\. plain", @"12\) plain", @"\\- kept", "a - b", "-x", "1.5 kg", @"C:\- x"];
        var model = lines.All(line => NoteMarkdown.ParseLine(line) is var (level, text) && NoteMarkdown.Line(level, text, !NoteMarkdown.IsEscapedItem(line)) == line)
            && new Note { Text = "intro\n# Release\nbody" }.Headline == "Release"
            && new Note { Text = @"\# not a title" }.Headline == "# not a title";

        const int keyDown = 0x0100;
        const int character = 0x0102;
        using var font = new Font("Segoe UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        var markdown = string.Join("\r\n", lines);
        using var box = new MarkdownTextBox(markdown) { Font = font, ForeColor = Color.White, BackColor = Color.Black };
        box.CreateControl();
        var loaded = box.Markdown == markdown;
        box.Select(box.TextLength, 0);
        box.NewLine();
        foreach (var letter in "## Tests")
        {
            SendMessage(box.Handle, character, letter, 0);
        }

        var typed = box.Markdown == markdown + "\r\n## Tests";
        box.Select(box.TextLength - "Tests".Length, 0);
        SendMessage(box.Handle, keyDown, (nint)Keys.Back, 0);
        var plain = box.Markdown == markdown + "\r\nTests";
        box.Select(box.TextLength, 0);
        box.NewLine();
        foreach (var letter in "#x")
        {
            SendMessage(box.Handle, character, letter, 0);
        }

        var tag = box.Markdown == markdown + "\r\nTests\r\n#x";
        box.Select(box.TextLength, 0);
        box.NewLine();
        foreach (var letter in "9. nine")
        {
            SendMessage(box.Handle, character, letter, 0);
        }

        box.NewLine();
        var numbered = box.Markdown.EndsWith("\r\n9. nine\r\n10. ", StringComparison.Ordinal);
        box.NewLine();
        var ended = box.Markdown.EndsWith("\r\n9. nine\r\n", StringComparison.Ordinal);
        foreach (var letter in "  - one")
        {
            SendMessage(box.Handle, character, letter, 0);
        }

        box.NewLine();
        var bulleted = box.Markdown.EndsWith("\r\n  - one\r\n  - ", StringComparison.Ordinal);
        box.Select(box.TextLength, 0);
        var styled = box.SelectionIndent + box.SelectionHangingIndent > 0;
        box.Select(0, 0);
        styled &= box.SelectionIndent + box.SelectionHangingIndent == 0;
        box.Select(box.TextLength - 2, 1);
        styled &= box.SelectionColor.ToArgb() == Color.FromArgb(49, 247, 210).ToArgb();
        var limit = NoteMarkdown.Length("ab\r\ncd") == 5
            && NoteMarkdown.Limit("ab\r\ncd", 5) == "ab\r\ncd"
            && NoteMarkdown.Limit("ab\r\ncd", 3) == "ab\r\n"
            && NoteMarkdown.Limit("ab\r\ncd", 2) == "ab"
            && NoteMarkdown.Limit("a\uD83D\uDE00", 2) == "a";
        using var lists = new MarkdownTextBox(" text") { Font = font, ForeColor = Color.White, BackColor = Color.Black };
        lists.CreateControl();
        lists.Select(0, 0);
        SendMessage(lists.Handle, character, '-', 0);
        var byAction = lists.SelectionIndent + lists.SelectionHangingIndent == 0;
        lists.NewLine();
        byAction &= lists.Markdown == "-\r\n text";
        lists.Select(1, 0);
        SendMessage(lists.Handle, character, ' ', 0);
        byAction &= lists.SelectionIndent + lists.SelectionHangingIndent > 0;
        SendMessage(lists.Handle, keyDown, (nint)Keys.Back, 0);
        SendMessage(lists.Handle, character, (nint)Keys.Back, 0);
        byAction &= lists.SelectionIndent + lists.SelectionHangingIndent == 0;
        lists.Select(lists.TextLength, 0);
        lists.NewLine();
        foreach (var letter in "- ")
        {
            SendMessage(lists.Handle, character, letter, 0);
        }

        byAction &= lists.Markdown.EndsWith("\r\n- ", StringComparison.Ordinal);
        lists.UndoEdit();
        byAction &= lists.Markdown.EndsWith("\r\n\\- ", StringComparison.Ordinal) && lists.SelectionIndent + lists.SelectionHangingIndent == 0;
        SendMessage(lists.Handle, character, 'x', 0);
        byAction &= lists.Markdown.EndsWith("\r\n\\- x", StringComparison.Ordinal);
        using var escaped = new MarkdownTextBox(@"\- plain") { Font = font, ForeColor = Color.White, BackColor = Color.Black };
        escaped.CreateControl();
        byAction &= escaped.Text == "- plain" && escaped.Markdown == @"\- plain" && escaped.SelectionIndent + escaped.SelectionHangingIndent == 0;
        byAction &= NoteMarkdown.WithoutItemEscapes("\\- a\r\n1\\. b\r\n\\## c\r\nC:\\- x") == "- a\r\n1. b\r\n\\## c\r\nC:\\- x";
        using var heading = new MarkdownTextBox("") { Font = font, ForeColor = Color.White, BackColor = Color.Black };
        heading.CreateControl();
        foreach (var letter in "# ")
        {
            SendMessage(heading.Handle, character, letter, 0);
        }

        heading.UndoEdit();
        byAction &= heading.Markdown == @"\# ";
        var counts = NotesPulseForm.CountText(999, 3001, true) == "999"
            && NotesPulseForm.CountText(1000, 3000, true) == "1.0K"
            && NotesPulseForm.CountText(3999, 1, true) == "3.9K"
            && NotesPulseForm.CountText(4000, 0, true) == "4K"
            && NotesPulseForm.CountText(4001, -1, true) == "\u22121"
            && NotesPulseForm.CountText(5000, -1000, true) == "\u22121K"
            && NotesPulseForm.CountText(5550, -1550, true) == "\u22121.5K"
            && NotesPulseForm.CountText(3875, 125, false) == "3,875";
        var tags = NoteMarkdown.Tags("# Title\nFix #NeonMon and #ui-polish, see #3, page#part, \\#not, ##x\n#neonmon #Bug") is ["NeonMon", "ui-polish", "Bug"]
            && NoteMarkdown.IsTagLine("  #neonmon #bug ") && !NoteMarkdown.IsTagLine("Fix #bug") && !NoteMarkdown.IsTagLine("# Title")
            && new Note { Text = "#work\nCall the bank" }.Headline == "Call the bank";
        return model && loaded && typed && plain && tag && numbered && ended && bulleted && styled && limit && byAction && counts && tags;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    // Installs into a temporary home: both folders get the shipped file with the real notes path, and removing it keeps
    // the user's own files there.
    private static bool SelfTestNotesAgentSkill()
    {
        var home = Path.Combine(Path.GetTempPath(), $"neonmon-selftest-{Guid.NewGuid():N}");
        try
        {
            if (NotesAgentSkill.SourcePath() is not { } source || !File.ReadAllText(source).ReplaceLineEndings("\n").StartsWith("---\nname: neonmon-notes\n", StringComparison.Ordinal))
            {
                return false;
            }

            const string notes = @"D:\Profile\AppData\Local\NeonMon\notes.json";
            var installed = NotesAgentSkill.Install(source, home, notes) is null && NotesAgentSkill.IsInstalled(home)
                && NotesAgentSkill.Targets(home).All(target => File.ReadAllText(target) is var text
                    && text.Contains($"File: `{notes}`", StringComparison.Ordinal) && !text.Contains("%LOCALAPPDATA%", StringComparison.Ordinal));
            var own = Path.Combine(Path.GetDirectoryName(NotesAgentSkill.Targets(home)[0])!, "mine.md");
            File.WriteAllText(own, "mine");
            var removed = NotesAgentSkill.Remove(home) is null && !NotesAgentSkill.IsInstalled(home) && File.Exists(own)
                && !Directory.Exists(Path.GetDirectoryName(NotesAgentSkill.Targets(home)[1]));
            return installed && removed;
        }
        catch
        {
            return false;
        }
        finally
        {
            try
            {
                Directory.Delete(home, recursive: true);
            }
            catch
            {
            }
        }
    }

    // Connects in a temporary folder: other settings and their text survive, the old file is backed up, and the
    // status line is replaced; a file with comments is refused untouched.
    private static bool SelfTestStatusLineConnect()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"neonmon-selftest-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            var settings = Path.Combine(folder, "settings.json");
            const string original = """{ "model": "opus", "env": { "A": "b<c>" }, "statusLine": { "type": "command", "command": "other" } }""";
            File.WriteAllText(settings, original);
            const string command = "node \"C:/NeonMon/tools/neonmon-statusline.js\"";
            var claude = StatusLineConfig.Claude.At(settings);
            var connected = claude.Connect(command) is null;
            using var written = JsonDocument.Parse(File.ReadAllText(settings));
            var root = written.RootElement;
            var kept = root.GetProperty("model").GetString() == "opus" && root.GetProperty("env").GetProperty("A").GetString() == "b<c>"
                && File.ReadAllText(settings).Contains("b<c>");
            var replaced = root.GetProperty("statusLine").GetProperty("command").GetString() == command
                && claude.Read(command).State == StatusLineState.NeonMon;
            var backedUp = File.ReadAllText(settings + StatusLineConfig.BackupSuffix) == original;

            var commented = Path.Combine(folder, "commented.json");
            const string withComment = "{ // mine\n \"model\": \"opus\" }";
            File.WriteAllText(commented, withComment);
            var refused = StatusLineConfig.Claude.At(commented).Connect(command) is not null && File.ReadAllText(commented) == withComment;
            return connected && kept && replaced && backedUp && refused;
        }
        catch
        {
            return false;
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch
            {
            }
        }
    }

    // --setup none: no CLI found; claude: Claude CLI missing; statusline: Claude CLI found but its status line not connected;
    // agy, agyline, agynew: the same steps for Antigravity, then connected without limits yet; untouched: no prompt sent yet;
    // account: Claude signed in to another account; low: every limit running low; stale: old Antigravity limits.
    private static void PrepareSetupPreview(NeonMonContext context, string? setup)
    {
        var sample = QuotaSnapshot.Sample(TelemetrySnapshot.Sample.CapturedAt);
        var all = QuotaProviders.All.ToHashSet();
        var noClaude = new ProviderQuota { Provider = QuotaProvider.Claude };
        var noAntigravity = new QuotaSnapshot([.. sample.Providers.Where(quota => !quota.Provider.IsAntigravity())]);
        ProviderQuota Used(QuotaProvider provider, double fiveHour, double weekly) => sample[provider] with
        {
            FiveHour = sample[provider].FiveHour! with { UsedPercent = fiveHour },
            Weekly = sample[provider].Weekly! with { UsedPercent = weekly }
        };
        switch (setup?.ToLowerInvariant())
        {
            case "none":
                context.QuotaForm.SetCliAvailability(new HashSet<QuotaProvider>());
                context.QuotaForm.SetSnapshot(QuotaSnapshot.Empty);
                break;
            case "claude":
                context.QuotaForm.SetCliAvailability(all.Where(provider => provider != QuotaProvider.Claude).ToHashSet());
                context.QuotaForm.SetSnapshot(sample.With(noClaude));
                break;
            case "statusline":
                context.QuotaForm.SetCliAvailability(all, claudeStatusLine: false);
                context.QuotaForm.SetSnapshot(sample.With(noClaude));
                break;
            case "agy":
                context.QuotaForm.SetCliAvailability(all.Where(provider => !provider.IsAntigravity()).ToHashSet());
                context.QuotaForm.SetSnapshot(noAntigravity);
                break;
            case "agyline":
                context.QuotaForm.SetCliAvailability(all, antigravityStatusLine: false);
                context.QuotaForm.SetSnapshot(noAntigravity);
                break;
            case "agynew":
                context.QuotaForm.SetSnapshot(noAntigravity);
                break;
            case "untouched":
                foreach (var provider in all.Where(provider => provider.IsAntigravity()))
                {
                    sample = sample.With(sample[provider] with
                    {
                        FiveHour = new QuotaWindow(0, null, 300) { NotStarted = true },
                        Weekly = new QuotaWindow(0, null, 10080) { NotStarted = true }
                    });
                }

                context.QuotaForm.SetSnapshot(sample);
                break;
            case "account":
                context.QuotaForm.SetSnapshot(sample.With(noClaude with { Account = "sample", SwitchedAccount = true }));
                break;
            case "low":
                context.QuotaForm.SetSnapshot(sample.With(Used(QuotaProvider.Claude, 92, 69)).With(Used(QuotaProvider.Codex, 100, 56))
                    .With(Used(QuotaProvider.Gemini, 48, 82)).With(Used(QuotaProvider.ClaudeGpt, 78, 39)));
                break;
            case "stale":
                foreach (var provider in all.Where(provider => provider.IsAntigravity()))
                {
                    sample = sample.With(sample[provider] with { CapturedAt = TelemetrySnapshot.Sample.CapturedAt.AddHours(-3) });
                }

                context.QuotaForm.SetSnapshot(sample);
                break;
        }
    }

    private static bool SelfTestBridgeOrigins(HttpClient client, int port)
    {
        string? AllowedOrigin(string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/quota");
            request.Headers.TryAddWithoutValidation("Origin", origin);
            using var response = client.Send(request);
            return response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) ? values.FirstOrDefault() : null;
        }

        return AllowedOrigin("https://example.com") is null
            && AllowedOrigin("null") is null
            && AllowedOrigin("http://localhost:5173") == "http://localhost:5173";
    }

    private static bool SelfTestClaudeEndpoint(AppSettings settings, QuotaService quota)
    {
        const string sample = """
            {"five_hour":{"utilization":19.0,"resets_at":"2026-10-05T02:19:59.543Z"},
             "seven_day":{"utilization":27.0,"resets_at":"2026-10-09T15:59:59.543Z"}}
            """;
        using var document = JsonDocument.Parse(sample);
        var parsed = ClaudeUsageEndpoint.Parse(document.RootElement, "Pro", DateTimeOffset.Now);
        var parsedCorrectly = parsed is { FiveHour.UsedPercent: 19, Weekly.UsedPercent: 27 }
            && parsed.FiveHour.ResetsAt == new DateTimeOffset(2026, 10, 5, 2, 19, 59, 543, TimeSpan.Zero);

        if (settings.Quota is not null)
        {
            settings.Quota.ClaudeEndpointFallback = false;
        }

        var snapshot = quota.RefreshAllAsync().GetAwaiter().GetResult();
        return parsedCorrectly && snapshot.ClaudeEndpointRequests == 0;
    }

    // Limits as agy 1.6.1 reported them, with made-up numbers and none of the account fields.
    private static bool SelfTestAntigravity()
    {
        IReadOnlyList<ProviderQuota> Parse(string quota)
        {
            using var document = JsonDocument.Parse($$"""{"savedAt":"2026-12-25T15:35:39Z","version":"1.6.1","plan":"Google AI Pro","quota":{{quota}}}""");
            return AntigravityStatuslineReader.Parse(document.RootElement);
        }

        var inUse = Parse("""
            {"gemini-weekly":{"remaining_fraction":0.88,"reset_time":"2026-12-28T12:35:39Z"},
             "gemini-5h":{"remaining_fraction":0.64,"reset_time":"2026-12-25T17:45:39Z"},
             "3p-weekly":{"remaining_fraction":0.52,"reset_time":"2026-12-29T13:35:39Z"},
             "3p-5h":{"remaining_fraction":0,"reset_time":"2026-12-25T17:10:39Z"}}
            """);
        var readsBoth = inUse is [{ Provider: QuotaProvider.Gemini } gemini, { Provider: QuotaProvider.ClaudeGpt } others]
            && Math.Abs(gemini.FiveHour!.UsedPercent - 36) < 0.001 && Math.Abs(gemini.Weekly!.UsedPercent - 12) < 0.001
            && gemini.FiveHour.ResetsAt == new DateTimeOffset(2026, 12, 25, 17, 45, 39, TimeSpan.Zero) && !gemini.FiveHour.NotStarted
            && gemini.Plan == "Pro" && others.Plan == "Pro"
            && others.FiveHour is { UsedPercent: 100, WindowMinutes: 300 } && others.Weekly is { WindowMinutes: 10080 };

        // The 5-hour window is untouched, so its reset time only moves along; the weekly one is running at 100% left.
        var untouched = Parse("""
            {"gemini-weekly":{"remaining_fraction":1,"reset_time":"2026-12-25T20:47:39Z"},
             "gemini-5h":{"remaining_fraction":1,"reset_time":"2026-12-25T20:35:39Z"},
             "3p-weekly":{"remaining_fraction":1},"3p-5h":{"remaining_fraction":1}}
            """);
        var knowsUntouched = untouched is [var idle, var never]
            && idle.FiveHour is { NotStarted: true, ResetsAt: null } && idle.Weekly is { NotStarted: false, ResetsAt: not null }
            && never.FiveHour is { NotStarted: true } && never.Weekly is { NotStarted: true };

        // An untouched week must never be filed as a finished one.
        var history = new QuotaHistory();
        var now = new DateTimeOffset(2026, 12, 25, 15, 40, 0, TimeSpan.Zero);
        history.Observe(new QuotaSnapshot(inUse), now, TimeZoneInfo.Utc);
        for (var day = 5; day < 9; day++)
        {
            history.Observe(new QuotaSnapshot(untouched.Select(quota => quota with
            {
                CapturedAt = now.AddDays(day), Weekly = new QuotaWindow(0, null, 10080) { NotStarted = true }
            }).ToList()), now.AddDays(day), TimeZoneInfo.Utc);
        }

        var noFalseWeeks = history.Gemini.Weeks.Count == 0 && !history.ResultsUnseen && history.Gemini.WeekUsed is > 11.9 and < 12.1;
        var ignoresUnknown = Parse("""{"other-5h":{"remaining_fraction":0.5}}""").Count == 0
            && Parse("""{"gemini-5h":{"remaining_amount":12}}""").Count == 0 && Parse("null").Count == 0;

        var folder = Path.Combine(Path.GetTempPath(), $"neonmon-selftest-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            var config = StatusLineConfig.Antigravity.At(Path.Combine(folder, "settings.json"));
            File.WriteAllText(config.SettingsPath, """{ "trustedWorkspaces": ["C:/work"] }""");
            var connected = config.Connect("node \"C:/NeonMon/tools/neonmon-agy-statusline.js\"") is null;
            using var written = JsonDocument.Parse(File.ReadAllText(config.SettingsPath));
            var keepsBuiltIn = written.RootElement.GetProperty("statusLine").GetProperty("stack_with_default").GetBoolean()
                && written.RootElement.GetProperty("trustedWorkspaces").GetArrayLength() == 1;
            var savedAt = inUse[0].CapturedAt!.Value;
            var quiet = !inUse[0].IsStale(savedAt.AddHours(3)) && inUse[0].IsOld(savedAt.AddHours(3))
                && (inUse[0] with { Provider = QuotaProvider.Codex }).IsStale(savedAt.AddHours(3))
                && new ProviderQuota { Provider = QuotaProvider.Gemini }.IsStale(savedAt);
            return quiet && readsBoth && knowsUntouched && noFalseWeeks && ignoresUnknown && connected && keepsBuiltIn;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // Each Claude account keeps its own weeks, history from before accounts were told apart is kept, and old files load.
    private static bool SelfTestClaudeAccounts()
    {
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        QuotaSnapshot Claude(string? account, double used, DateTimeOffset at, double daysLeft) => new([new ProviderQuota
        {
            Provider = QuotaProvider.Claude,
            Account = account,
            Weekly = new QuotaWindow(used, now.AddDays(daysLeft), 10080),
            CapturedAt = at
        }]);

        var history = JsonSerializer.Deserialize<QuotaHistory>(
            """{"Claude":{"Weeks":[{"EndedAt":"2026-12-20T12:00:00+00:00","Used":88}]},"Codex":{"Backfilled":true},"ResultsUnseen":false}""")!;
        history.Observe(Claude(null, 10, now, 2), now, TimeZoneInfo.Utc);
        history.Observe(Claude("first", 20, now, 2), now, TimeZoneInfo.Utc);
        var adopted = history is { ClaudeAccount: "first", Claude.Weeks.Count: 1, Codex.Backfilled: true, OtherClaudeAccounts.Count: 0 };

        // The second account's week ends later, which used to look like the first account's week had finished.
        history.Observe(Claude("second", 55, now, 5), now, TimeZoneInfo.Utc);
        var separate = history is { ClaudeAccount: "second", Claude.Weeks.Count: 0, ResultsUnseen: false } && history.Claude.WeekUsed == 55;

        var reloaded = JsonSerializer.Deserialize<QuotaHistory>(JsonSerializer.Serialize(history))!;
        reloaded.Observe(Claude("first", 30, now, 2), now, TimeZoneInfo.Utc);
        var returned = reloaded is { ClaudeAccount: "first", Claude.Weeks.Count: 1, OtherClaudeAccounts.Count: 1, ResultsUnseen: false }
            && reloaded.Claude.WeekUsed == 30 && reloaded.OtherClaudeAccounts["second"].WeekUsed == 55;

        return adopted && separate && returned && ClaudeAccount.Hash("11111111-2222-3333-4444-555555555555") is { Length: 16 } hash
            && !hash.Contains("1111", StringComparison.Ordinal);
    }

    private static bool SelfTestCodexMerge()
    {
        var now = new DateTimeOffset(2026, 10, 8, 17, 36, 0, TimeSpan.Zero);
        var reset = now.AddHours(2);
        ProviderQuota Session(double used, int secondsAgo, DateTimeOffset resetsAt) => new()
        {
            Provider = QuotaProvider.Codex,
            FiveHour = new QuotaWindow(used, resetsAt, 300),
            Source = "session log",
            CapturedAt = now.AddSeconds(-secondsAgo)
        };

        var staleLater = QuotaService.MergeCodex([Session(99, 60, reset), Session(95, 10, reset.AddSeconds(40))], null);
        var afterReset = QuotaService.MergeCodex([Session(28, 900, reset), Session(1, 10, reset)], null);
        var newWindow = QuotaService.MergeCodex([Session(99, 120, reset), Session(3, 10, reset.AddHours(5))], null);
        var exhausted = QuotaService.MergeCodex([Session(99, 600, reset)], Session(100, 0, reset) with { Source = "app-server" });

        return staleLater.FiveHour?.UsedPercent == 99
            && afterReset.FiveHour?.UsedPercent == 1
            && newWindow.FiveHour?.UsedPercent == 3
            && exhausted.FiveHour?.UsedPercent == 100 && exhausted.Source == "app-server";
    }

    // The GPU load is the busiest engine of the card over the time between two readings. Hidden averages arrive once per
    // interval, the first one at once, and closing does not wait for the next one.
    private static bool SelfTestHiddenMetrics()
    {
        if (LoadSampler.BusiestEngine([100, 0, 50], [2_000_100, 6_000_000, 50], TimeSpan.FromSeconds(1)) is not 60
            || LoadSampler.BusiestEngine([], [5], TimeSpan.FromSeconds(1)) is not null)
        {
            return false;
        }

        var arrivals = new List<(long At, IReadOnlyList<double> Values)>();
        using var arrived = new SemaphoreSlim(0);
        var telemetry = new TelemetryService();
        telemetry.HiddenMetricsUpdated += values =>
        {
            arrivals.Add((Environment.TickCount64, values));
            arrived.Release();
        };
        telemetry.SetHiddenMetrics([HiddenMetric.Cpu, HiddenMetric.Gpu], 1);
        var received = arrived.Wait(3000) && arrived.Wait(3000);
        var closing = Environment.TickCount64;
        telemetry.Dispose();
        return received && Environment.TickCount64 - closing < 900
            && arrivals[1].At - arrivals[0].At is > 700 and < 2500
            && arrivals.All(arrival => arrival.Values.Count == 2 && arrival.Values.All(value => value is >= 0 and <= 100));
    }

    private static bool SelfTestRefreshPolicy()
    {
        var now = new DateTimeOffset(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);
        var reset = now.AddHours(2);
        ProviderQuota Used(double used, DateTimeOffset resetsAt) => new()
        {
            Provider = QuotaProvider.Codex,
            FiveHour = new QuotaWindow(used, resetsAt, 300)
        };

        var active = TimeSpan.FromMinutes(5);
        var settings = new QuotaSettings { CodexActiveRefreshMinutes = 7 };
        return QuotaService.AppServerInterval(false, now.AddMinutes(-3), now, active) == active
            && QuotaService.AppServerInterval(false, now.AddMinutes(-11), now, active) == TimeSpan.FromMinutes(45)
            && QuotaService.AppServerInterval(true, now.AddMinutes(-11), now, active) == TimeSpan.FromMinutes(5)
            && QuotaService.EndpointMaxAge(true, DateTimeOffset.MinValue, now, active) == TimeSpan.FromMinutes(2)
            && QuotaService.EndpointMaxAge(false, now.AddMinutes(-3), now, active) == active
            && QuotaService.EndpointMaxAge(false, DateTimeOffset.MinValue, now, active) == TimeSpan.FromMinutes(45)
            && settings.ActiveRefresh(QuotaProvider.Codex) == TimeSpan.FromMinutes(10)
            && settings.ActiveRefresh(QuotaProvider.Claude) == TimeSpan.FromMinutes(5)
            && QuotaService.NextResetRead(Used(100, reset), now) == reset.AddSeconds(5)
            && QuotaService.NextResetRead(Used(100, reset), reset) == DateTimeOffset.MaxValue
            && QuotaService.Consumed(Used(40, reset), Used(41, reset.AddSeconds(30)))
            && !QuotaService.Consumed(Used(41, reset), Used(41, reset))
            && !QuotaService.Consumed(Used(90, reset), Used(5, reset.AddHours(5)));
    }

    private static bool SelfTestUpdateParsing()
    {
        const string releases = """
            [
              { "tag_name": "v9.0.0", "draft": true, "html_url": "https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/releases/tag/v9.0.0" },
              { "tag_name": "v0.4.9", "prerelease": true, "html_url": "https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/releases/tag/v0.4.9" },
              { "tag_name": "v0.4.10-beta", "prerelease": true, "html_url": "https://example.com/elsewhere" },
              { "tag_name": "nightly" },
              { "tag_name": "v0.4.2", "html_url": "https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/releases/tag/v0.4.2" }
            ]
            """;
        var latest = UpdateChecker.FindLatest(releases);
        return latest is not null
            && latest.Version == new Version(0, 4, 10)
            && latest.PageUrl == UpdateChecker.ReleasesPage
            && UpdateChecker.ParseVersion("0.5") == new Version(0, 5, 0)
            && UpdateChecker.ParseVersion("0.4.2+abc123") == new Version(0, 4, 2)
            && UpdateChecker.ParseVersion("latest") is null
            && UpdateChecker.FindLatest("[]") is null
            && UpdateChecker.FindLatest("{\"message\":\"rate limited\"}") is null;
    }

    private static bool SelfTestDailyQuest()
    {
        var zone = TimeZoneInfo.Utc;
        var reset = new DateTimeOffset(2026, 10, 17, 5, 0, 0, TimeSpan.Zero);
        ProviderQuota Weekly(double used, DateTimeOffset resetsAt, DateTimeOffset at) => new()
        {
            Provider = QuotaProvider.Claude,
            Weekly = new QuotaWindow(used, resetsAt, 10080),
            CapturedAt = at
        };

        var history = new ProviderHistory();
        var morning = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        var started = history.Observe(Weekly(25, reset, morning), morning, zone, out _);
        var quest = history.Quest(Weekly(25, reset, morning), morning, zone);

        var noon = morning.AddHours(3);
        history.Observe(Weekly(32, reset, noon), noon, zone, out _);
        var halfway = history.Quest(Weekly(32, reset, noon), noon, zone);

        var evening = morning.AddHours(9);
        history.Observe(Weekly(41, reset, evening), evening, zone, out _);
        var done = history.QuestDoneToday(evening, zone);
        var week = history.WeekDays(evening, zone);

        var nextWeek = reset.AddHours(2);
        history.Observe(Weekly(3, reset.AddDays(7), nextWeek), nextWeek, zone, out var weekEnded);

        // Monday 09:00 to Saturday 05:00 touches five days, so 75% left makes a 15% quest.
        return started
            && quest is { Target: 15, Progress: 0, Done: false }
            && halfway is { Progress: 7, Done: false }
            && done
            && week is [QuestDayState.Unknown, QuestDayState.Unknown, QuestDayState.Done, QuestDayState.Ahead, _, _, _, QuestDayState.Ahead]
            && weekEnded && history.Weeks is [{ Used: 41 }] && history.Days.Count == 1
            && history.Quest(Weekly(3, reset.AddDays(7), nextWeek), nextWeek, zone) is { Target: > 13.8 and < 13.9 }
            && new ProviderHistory { Weeks = [new(reset, 80), new(reset, 96), new(reset, 99)] }.Streak(95) == 2
            && SelfTestBackfill(reset)
            && SelfTestQuestAfterReset()
            && SelfTestHiddenRedraw()
            && Weekly(30, reset, morning).ProjectedWeeklyUsed(reset.AddDays(-3.5)) is > 59.9 and < 60.1
            && Weekly(40, reset, morning).WeeklyEndsSoon(reset.AddHours(-20))
            && !Weekly(80, reset, morning).WeeklyEndsSoon(reset.AddHours(-20));
    }

    // A limit reset before its time keeps today's quest; the usual weekly reset starts a new one.
    private static bool SelfTestQuestAfterReset()
    {
        var zone = TimeZoneInfo.Utc;
        var morning = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        var end = morning.AddDays(4).AddHours(20);
        ProviderQuota Codex(double used, DateTimeOffset resetsAt, DateTimeOffset at) => new()
        {
            Provider = QuotaProvider.Codex, Weekly = new QuotaWindow(used, resetsAt, 10080), CapturedAt = at
        };

        DailyQuest? See(ProviderHistory history, double used, DateTimeOffset resetsAt, DateTimeOffset at)
        {
            history.Observe(Codex(used, resetsAt, at), at, zone, out _);
            return history.Quest(Codex(used, resetsAt, at), at, zone);
        }

        // 80% left over five days makes a 16% quest.
        ProviderHistory Used(double points)
        {
            var history = new ProviderHistory();
            See(history, 20, end, morning);
            See(history, 20 + points, end, morning.AddHours(1));
            return history;
        }

        var resetAt = morning.AddHours(2);
        var nextEnd = resetAt.AddDays(7);

        var finished = Used(20);
        var finishedKept = See(finished, 0, nextEnd, resetAt) is { Progress: 20, Target: 16, Done: true }
            && See(finished, 5, nextEnd, resetAt.AddHours(1)) is { Progress: 25, Target: 16, Done: true }
            && finished.Weeks is [{ Used: 40 }] && finished.WeekUsed == 5
            && finished.WeekDays(resetAt, zone)[0] == QuestDayState.Done;

        var half = Used(8);
        var halfKept = See(half, 0, nextEnd, resetAt) is { Progress: 8, Target: 16, Done: false }
            && See(half, 9, nextEnd, resetAt.AddHours(1)) is { Progress: 17, Done: true }
            && See(half, 9, nextEnd, resetAt.AddDays(1)) is { Progress: 0, Done: false };

        // The first reading after a reset can already hold new use, and a second reset the same day adds up.
        var twice = Used(8);
        var twiceKept = See(twice, 3, nextEnd, resetAt) is { Progress: 11 }
            && See(twice, 0, nextEnd.AddHours(2), resetAt.AddHours(2)) is { Progress: 11 } && twice.Weeks.Count == 2;

        // An old session log read after a restart must not count as use in the new week.
        var restarted = Used(8);
        See(restarted, 0, nextEnd, resetAt);
        restarted.Observe(Codex(28, end, morning.AddHours(1)), resetAt.AddMinutes(30), zone, out _);
        var restartIgnored = restarted.WeekUsed == 0 && See(restarted, 0, nextEnd, resetAt.AddMinutes(31)) is { Progress: 8 };

        // Nor may an older reading from the same week look like a reset, also after a save and a reload.
        var behind = JsonSerializer.Deserialize<ProviderHistory>(JsonSerializer.Serialize(Used(20)))!;
        behind.Observe(Codex(3, end, morning.AddHours(-1)), resetAt, zone, out _);
        var olderIgnored = See(behind, 40, end, resetAt.AddMinutes(1)) is { Progress: 20, Done: true } && behind.WeekUsed == 40;

        // A capture time ahead of the clock, from before the clock was set back, must not block new readings.
        var clockSetBack = Used(8);
        clockSetBack.LastReadAt = resetAt.AddDays(30);
        var clockIgnored = See(clockSetBack, 32, end, resetAt) is { Progress: 12 };

        // An unused limit's reset time moves along with the clock.
        var unused = Used(8);
        See(unused, 0, nextEnd, resetAt);
        var unusedKept = See(unused, 0, nextEnd.AddHours(3), resetAt.AddHours(3)) is { Progress: 8 } && unused.Weeks.Count == 1;

        // Reset without a new reset time; two sources a few points apart are not one.
        var sameWeek = Used(8);
        var sameWeekKept = See(sameWeek, 25, end, resetAt) is { Progress: 8 } && See(sameWeek, 0, end, resetAt.AddMinutes(5)) is { Progress: 8 }
            && See(sameWeek, 4, end, resetAt.AddHours(1)) is { Progress: 12, Done: false };

        var usual = Used(20);
        var lastDay = end.AddHours(-1);
        See(usual, 60, end, lastDay);
        var usualStartsOver = See(usual, 2, end.AddDays(7), end.AddHours(1)) is { Progress: 0, Done: false } && usual.Weeks is [{ Used: 60 }];

        var reloaded = JsonSerializer.Deserialize<ProviderHistory>(JsonSerializer.Serialize(half))!;
        var survivesRestart = reloaded.DayCarried == half.DayCarried && reloaded.DayLowest == half.DayLowest;

        // Another Claude account keeps its own day, and coming back finds the carried progress.
        QuotaSnapshot Claude(string account, double used, DateTimeOffset resetsAt, DateTimeOffset at) =>
            new([Codex(used, resetsAt, at) with { Provider = QuotaProvider.Claude, Account = account }]);
        var accounts = new QuotaHistory();
        accounts.Observe(Claude("first", 20, end, morning), morning, zone);
        accounts.Observe(Claude("first", 40, end, morning.AddHours(1)), morning.AddHours(1), zone);
        accounts.Observe(Claude("first", 0, nextEnd, resetAt), resetAt, zone);
        var later = resetAt.AddHours(1);
        accounts.Observe(Claude("second", 50, end, later), later, zone);
        var separate = accounts.Claude.Quest(Codex(50, end, later), later, zone) is { Progress: 0, Done: false };
        accounts.Observe(Claude("first", 1, nextEnd, later), later, zone);
        var returned = accounts.Claude.Quest(Codex(1, nextEnd, later), later, zone) is { Progress: 21, Done: true };

        return finishedKept && halfKept && twiceKept && restartIgnored && olderIgnored && clockIgnored && unusedKept && sameWeekKept && usualStartsOver && survivesRestart
            && separate && returned;
    }

    // The hidden tab redraws when a limit expires or its reading goes stale, and stays still when nothing it shows changed.
    private static bool SelfTestHiddenRedraw()
    {
        var start = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        var clock = start;
        using var form = new QuotaPulseForm(new QuotaSettings(), () => { }) { Clock = () => clock };
        _ = form.Handle;
        var redraws = 0;
        form.Invalidated += (_, _) => redraws++;
        var snapshot = new QuotaSnapshot([new ProviderQuota
        {
            Provider = QuotaProvider.Codex, FiveHour = new QuotaWindow(90, start.AddMinutes(10), 300),
            Weekly = new QuotaWindow(40, start.AddDays(3), 10080), CapturedAt = start
        }]);

        bool Redraws(int minute)
        {
            clock = start.AddMinutes(minute);
            redraws = 0;
            form.SetSnapshot(snapshot);
            return redraws > 0;
        }

        return Redraws(0) && !Redraws(1) && Redraws(11) && !Redraws(12) && Redraws(50) && !Redraws(51);
    }

    // Only full paths and links become targets; names come from the target.
    // Launcher entries saved before profiles move into Always and a first profile; the sets survive a save and load,
    // and broken sets (shared colours, cyan, an entry in Always and a profile, unknown or unlisted ids) are repaired.
    private static bool SelfTestLauncherProfiles()
    {
        var options = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var old = System.Text.Json.JsonSerializer.Deserialize<LauncherSettings>(
            "{ \"Entries\": [" + string.Join(",", Enumerable.Range(1, 10).Select(i => $"{{ \"Name\": \"e{i}\", \"Target\": \"C:\\\\e{i}\" }}")) + "] }", options)!;
        var migrated = old.Normalize() && old.Always.Count == LauncherSettings.MaxAlways && old.Profiles is [{ Name: LauncherSettings.FirstProfileName, Color: NoteColor.Amber, Entries.Count: 2 }]
            && old.ActiveProfile == old.Profiles[0].Id && old.Entries.Select(entry => entry.Id).Distinct().Count() == 10
            && old.Always[0] == old.Entries[0].Id && old.Profiles[0].Entries[1] == old.Entries[9].Id;

        var again = System.Text.Json.JsonSerializer.Deserialize<LauncherSettings>(System.Text.Json.JsonSerializer.Serialize(old, options), options)!;
        var roundTrip = !again.Normalize() && again.Always.SequenceEqual(old.Always) && again.Profiles[0].Entries.SequenceEqual(old.Profiles[0].Entries)
            && again.ActiveProfile == old.ActiveProfile;

        string[] ids = ["a", "b", "c", "d", "e"];
        var broken = new LauncherSettings
        {
            Entries = [.. ids.Select(id => new LauncherEntry { Id = id, Name = id, Target = id })],
            Always = ["a", "gone"],
            Profiles =
            [
                new() { Id = "w", Name = "Work", Color = NoteColor.Violet, Entries = ["a", "b", "gone"], PeekPicks = ["a", "b", "c", "gone"] },
                new() { Id = "g", Name = "Gaming", Color = NoteColor.Violet, Entries = ["c"] },
                new() { Id = "h", Name = "Home", Color = NoteColor.Cyan }
            ],
            ActiveProfile = "g"
        };
        var repaired = !broken.Normalize() && broken.Always.SequenceEqual(["a"])
            && broken.Profiles[0].Entries.SequenceEqual(["b"]) && broken.Profiles[0].PeekPicks.SequenceEqual(["a", "b"])
            && broken.Profiles[1].Color == NoteColor.Amber && broken.Profiles[2].Color == NoteColor.Blue
            && broken.Profiles[1].Entries.SequenceEqual(["c", "d", "e"]) && broken.NextFreeColor() == NoteColor.Pink;

        // Adding a known target lists it again; Always and profiles exclude each other; a fourth Peek pick replaces the
        // oldest; removal and profile deletion both come back with their undo.
        var sets = new LauncherSettings { Entries = [new() { Id = "x", Name = "x", Target = "x" }], Always = [], Profiles = [new() { Id = "w", Name = "Work", Entries = ["x"] }, new() { Id = "g", Name = "Gaming", Color = NoteColor.Violet }], ActiveProfile = "g" };
        var listedAgain = sets.Add("X", "x", false, 0) == LauncherAdd.Added && sets.Entries.Count == 1 && sets.Profiles[1].Entries.SequenceEqual(["x"])
            && sets.Add("x", "x", false, 0) == LauncherAdd.AlreadyShown;
        var exclusive = sets.ShowIn("x", null, true) && sets.Always.SequenceEqual(["x"]) && sets.Profiles.All(profile => profile.Entries.Count == 0)
            && sets.ShowIn("x", "w", true) && sets.Always.Count == 0 && sets.Profiles[0].Entries.SequenceEqual(["x"]);
        foreach (var id in new[] { "a", "b", "c", "d" })
        {
            sets.Add(id, id, false, int.MaxValue);
        }

        // Peek starts as the first three; a fourth is refused until it replaces one; taking a tile out leaves a gap.
        string Id(string target) => sets.Entries.First(entry => entry.Target == target).Id;
        string Peek() => string.Join(",", sets.PeekEntries().Select(entry => entry.Target));
        var peek = Peek() == "a,b,c" && !sets.TogglePeek(Id("d")) && sets.Profiles[1].PeekChosen && Peek() == "a,b,c";
        sets.ReplacePeek(Id("b"), Id("d"));
        peek &= Peek() == "a,c,d" && sets.TogglePeek(Id("a")) && Peek() == "c,d";
        // Undoing an add into Always puts the entry back where it was in its profiles; undoing a new one drops it.
        var moved = sets.Add("x", "x", true, int.MaxValue, out var undoMove) == LauncherAdd.Added && sets.Always.SequenceEqual([Id("x")])
            && sets.Profiles.All(profile => !profile.Entries.Contains(Id("x")));
        undoMove?.Invoke();
        moved &= sets.Always.Count == 0 && sets.Profiles[0].Entries.SequenceEqual([Id("x")]);
        moved &= sets.Add("y", "y", false, int.MaxValue, out var undoNew) == LauncherAdd.Added && sets.Profiles[1].Entries.Contains(Id("y"));
        undoNew?.Invoke();
        moved &= sets.Entries.All(entry => entry.Target != "y") && Peek() == "c,d";
        var gone = sets.Entries.First(entry => entry.Target == "d");
        var removal = sets.Remove(gone.Id);
        var removed = removal is { Dropped: true } && sets.Find(gone.Id) is null;
        sets.Restore(removal!);
        var restored = sets.Find(gone.Id) is not null && sets.Profiles[1].Entries[^1] == gone.Id && sets.Profiles[1].PeekPicks.Contains(gone.Id);
        var undoDelete = sets.DeleteProfile("g");
        var deleted = undoDelete is not null && sets.Profiles.Count == 1 && sets.Entries.Count == 1 && sets.ActiveProfile == "w";
        undoDelete?.Invoke();
        var back = sets.Profiles.Count == 2 && sets.Entries.Count == 5 && sets.ActiveProfile == "g";

        return migrated && roundTrip && repaired && listedAgain && exclusive && peek && moved && removed && restored && deleted && back;
    }

    private static bool SelfTestLauncherTargets()
    {
        static string? Normalized(string text) => LauncherTargets.TryNormalize(text, out var target) ? target : null;

        return Normalized(@"  ""C:\Tools\app.exe"" ") == @"C:\Tools\app.exe"
            && Normalized(@"\\nas\share") == @"\\nas\share"
            && Normalized("https://example.com/a") == "https://example.com/a"
            && Normalized("ms-settings:display") == "ms-settings:display"
            && Normalized("shell:Downloads") == "shell:Downloads"
            && Normalized("notes.txt") is null
            && Normalized(@"D:relative") is null
            && Normalized("cmd /c del x") is null
            && Normalized("a\nb") is null
            && LauncherTargets.IsWebLink("https://example.com")
            && !LauncherTargets.IsLink(@"C:\Tools\app.exe", out _)
            && !LauncherTargets.IsLink("shell:Downloads", out _)
            && LauncherTargets.DefaultName("https://www.example.com/x") == "example.com"
            && LauncherTargets.DefaultName("steam://run/1") == "steam"
            && LauncherTargets.DefaultName(@"C:\Users\you\Desktop\Game.lnk") == "Game"
            && LauncherTargets.DefaultName(@"D:\Notes.txt") == "Notes.txt"
            && LauncherTargets.DefaultName(@"D:\Projects\") == "Projects"
            && LauncherTargets.DefaultName("shell:Downloads") == "Downloads"
            && new LauncherSettings().Enabled && new NotesSettings().Enabled
            && LauncherSettings.Capacity(WidgetSize.Small) == 12 && LauncherSettings.Capacity(WidgetSize.Large) == 24
            && LauncherSettings.MaxEntries == 24
            && LauncherSettings.OverflowNotice(WidgetSize.Small, 12) is null
            && LauncherSettings.OverflowNotice(WidgetSize.Small, 13) == "Added. Small shows 12; switch to Medium to see it."
            && LauncherSettings.OverflowNotice(WidgetSize.Small, 20) == "Added. Small shows 12; switch to Large to see it."
            && LauncherSettings.OverflowNotice(WidgetSize.Large, 24) is null;
    }

    // A 100 px pulse on a 1000 px edge; offset 0..1 maps to x 0..900.
    private static bool SelfTestPulseSpacing()
    {
        static Rectangle At(double offset) => new((int)Math.Round(offset * 900), 0, 100, 10);
        static Rectangle Span(int start, int end) => new(start, 0, end - start, 10);
        static int? X(double current, params Rectangle[] obstacles) =>
            PulseSpacing.FreeOffset(At, current, true, obstacles) is { } offset ? At(offset).X : null;

        return X(0.1, Span(400, 500)) == 90
            && X(0.4, Span(400, 500)) is >= 299 and <= 300
            && X(0.55, Span(400, 500)) is >= 500 and <= 501
            && X(0.5, Span(400, 500), Span(520, 620)) is >= 299 and <= 300
            && X(250 / 900.0, Span(200, 300), Span(420, 520)) is >= 300 and <= 301
            && X(0.5, Span(0, 450), Span(450, 1000)) is null
            && SelfTestFreeEdges();
    }

    // Every menu row has the same height at each scaling, ticked or not, also in submenus and after a tick changes.
    private static bool SelfTestMenuLayout()
    {
        using var layout = new MenuLayout();
        using var menu = new ContextMenuStrip();
        using var parent = new ToolStripMenuItem("Parent");
        var ticked = new ToolStripMenuItem("Ticked");
        var submenu = parent.DropDown;
        layout.Attach(menu);
        layout.Attach(submenu);
        menu.Items.AddRange([layout.Title(menu, "Title"), new ToolStripSeparator(), parent]);
        submenu.Items.AddRange([ticked, new ToolStripMenuItem("Plain")]);
        return new[] { 96, 120, 144, 96 }.All(dpi =>
        {
            MenuLayout.MatchDpi(menu, dpi);
            ticked.Checked = !ticked.Checked;
            layout.Settle(menu);
            layout.Settle(submenu);
            return menu.DeviceDpi == dpi && submenu.DeviceDpi == dpi && Math.Abs(submenu.Font.Size - 9.75f * dpi / 72f) < 0.01f
                && menu.Items.OfType<ToolStripMenuItem>().Concat(submenu.Items.OfType<ToolStripMenuItem>())
                    .All(item => item.Height == (int)Math.Round(28 * dpi / 96f));
        });
    }

    // Mutes end on time and survive a restart, a muted pulse is not watched for hovering, and labels stay on screen and apart.
    private static bool SelfTestMute(NeonMonContext context)
    {
        DateTimeOffset now = new(new DateTime(2026, 3, 14, 23, 40, 0, DateTimeKind.Local));
        var night = now.LocalDateTime;
        var hour = StripSettings.MuteEnd(MuteLength.Hour, now);
        var day = StripSettings.MuteEnd(MuteLength.Day, now);
        var forever = StripSettings.MuteEnd(MuteLength.UntilOff, now);
        var lengths = hour - now == TimeSpan.FromHours(1) && day - now == TimeSpan.FromHours(24) && forever == StripSettings.MuteForever
            && NeonMonContext.MuteEndText(null, night) == "" && NeonMonContext.MuteEndText(forever, night) == ""
            && NeonMonContext.MuteEndText(hour, night) == "until 00:40"
            && NeonMonContext.MuteEndText(day, night) == "until tomorrow, 23:40";

        var waits = NeonMonContext.MuteWait([null, forever], now) is null && NeonMonContext.MuteWait([], now) is null
            && NeonMonContext.MuteWait([null, day, hour, forever], now) == 3_600_001
            && NeonMonContext.MuteWait([now.AddMinutes(-5)], now) == 1;

        // The first test build saved one shared length; that value, known or not, must not cost anyone their settings.
        var older = new[] { "UntilOff", "Tomorrow", "Hour", "Nonsense" }.All(length =>
            SettingsStore.Read($$"""{ "MuteLength": "{{length}}", "MuteHotkeyEnabled": true, "DockEdge": "Left", "MutedUntil": "9999-12-31T23:59:59.9999999+00:00", "Notes": { "DockOffset": 0.25 } }""")
                is { MuteHotkeyEnabled: true, DockEdge: DockEdge.Left, Notes.DockOffset: 0.25 } read && read.MutedUntil == forever);

        var saved = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(
            new AppSettings { MutedUntil = forever, Notes = new NotesSettings { MutedUntil = hour } }));
        var kept = saved?.MutedUntil == StripSettings.MuteForever && saved.Notes?.MutedUntil == hour
            && new AppSettings() is { MutedUntil: null, MuteHotkeyEnabled: false };

        var watched = WidgetForm.NeedsHoverCheck(true, RevealState.Hidden, muted: false, followsMouse: false)
            && !WidgetForm.NeedsHoverCheck(true, RevealState.Hidden, muted: true, followsMouse: false)
            && WidgetForm.NeedsHoverCheck(true, RevealState.Hidden, muted: true, followsMouse: true)
            && !WidgetForm.NeedsHoverCheck(false, RevealState.Hidden, muted: false, followsMouse: true)
            && !WidgetForm.NeedsHoverCheck(true, RevealState.Open, muted: false, followsMouse: true);

        Rectangle area = new(-1920, 0, 1920, 1040);
        Size label = new(240, 28);
        var placed = Enum.GetValues<DockEdge>().All(edge => new[] { 0.0, 0.5, 1.0 }.All(at =>
        {
            var tab = edge is DockEdge.Top or DockEdge.Bottom
                ? new Rectangle(area.Left + (int)((area.Width - 132) * at), edge == DockEdge.Top ? 1 : area.Bottom - 16, 132, 15)
                : new Rectangle(edge == DockEdge.Left ? area.Left + 1 : area.Right - 16, (int)((area.Height - 132) * at), 15, 132);
            var first = TabNotice.Place(label, tab, edge, area, [], 8);
            var second = TabNotice.Place(label, tab, edge, area, [first], 8);
            return area.Contains(first) && area.Contains(second) && !first.IntersectsWith(tab) && !first.IntersectsWith(second);
        }));

        var form = context.NotesForm;
        var before = form.Settings.MutedUntil;
        form.SetMuted(forever);
        var muted = form.HoverMuted && form.State == RevealState.Hidden;
        form.SetMuted(null);
        var unmuted = !form.HoverMuted;
        form.SetMuted(before);
        return lengths && waits && older && kept && watched && placed && muted && unmuted;
    }

    // A portrait monitor left of a 4K primary, with monitors beside both: their touching edges are not free.
    private static bool SelfTestFreeEdges()
    {
        Rectangle portrait = new(-1200, 62, 1200, 1920), primary = new(0, 0, 3840, 2160), right = new(3840, 766, 1920, 1200), left = new(-3120, 609, 1920, 1200);
        Rectangle Work(Rectangle bounds) => bounds with { Height = bounds.Height - 30 };
        return WidgetForm.FreeEdge(portrait, Work(portrait), DockEdge.Right, 0.5, [primary, right, left]) == DockEdge.Top
            && WidgetForm.FreeEdge(primary, Work(primary), DockEdge.Right, 0.5, [portrait, right, left]) == DockEdge.Top
            && WidgetForm.FreeEdge(right, Work(right), DockEdge.Right, 0.5, [portrait, primary, left]) == DockEdge.Right
            && WidgetForm.FreeEdge(primary, Work(primary), DockEdge.Bottom, 0.5, [portrait, right, left]) == DockEdge.Bottom
            && WidgetForm.FreeEdge(primary, Work(primary), DockEdge.Left, 0.5, []) == DockEdge.Left
            && WidgetForm.EdgeShared(portrait, Work(portrait), DockEdge.Right, 0.5, [primary]);
    }

    // Every cue has an embedded 48 kHz mono clip that stays short, and only hover and click play by default.
    private static bool SelfTestSounds()
    {
        var defaults = new AudioSettings();
        return Enum.GetValues<SoundCue>().All(cue => InteractionSounds.Load(cue).Length is > 0 and < 48000)
            && defaults.Plays(SoundCue.Hover) && defaults.Plays(SoundCue.Click)
            && !defaults.Plays(SoundCue.Peek) && !defaults.Plays(SoundCue.Open) && !defaults.Plays(SoundCue.Failure)
            && defaults.EffectiveVolume == 80
            && new AudioSettings { Volume = 33 }.EffectiveVolume == 80
            && !new AudioSettings { Enabled = false }.Plays(SoundCue.Click);
    }

    private static bool SelfTestBackfill(DateTimeOffset reset)
    {
        (DateTimeOffset, QuotaWindow) Reading(double used, DateTimeOffset resetsAt, double daysBefore) =>
            (resetsAt.AddDays(-daysBefore), new QuotaWindow(used, resetsAt, 10080));

        var history = new ProviderHistory { WeekResetsAt = reset.AddDays(14), WeekUsed = 5 };
        history.Backfill(
        [
            Reading(20, reset, 5), Reading(45, reset, 1),
            Reading(60, reset.AddDays(7).AddSeconds(30), 4), Reading(90, reset.AddDays(7), 0.5),
            Reading(12, reset.AddDays(14), 2),
            Reading(70, reset.AddDays(7), -1)
        ], reset.AddDays(12));

        return history.Backfilled
            && history.Weeks is [{ Used: 45 }, { Used: 90 }]
            && history.WeekUsed == 12;
    }

    private static bool SelfTestMonitorIdentity()
    {
        var edid = new byte[128];
        byte[] header = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x10, 0xAC, 0xB9, 0xA0, 0x4C, 0x30, 0x31, 0x32];
        header.CopyTo(edid, 0);
        edid[54] = 0x01;
        void Descriptor(int offset, byte tag, string text)
        {
            edid[offset + 3] = tag;
            Encoding.Latin1.GetBytes((text + "\n").PadRight(13)).CopyTo(edid, offset + 5);
        }

        Descriptor(72, 0xFF, "7MT0164L11EL");
        Descriptor(90, 0xFC, "DELL U2415");
        var parsed = MonitorIdentity.EdidKey(edid) == "DELA0B9:7MT0164L11EL" && MonitorIdentity.EdidName(edid) == "DELL U2415";
        edid[75] = 0x10;
        var numericSerial = MonitorIdentity.EdidKey(edid) == "DELA0B9:842084428";
        edid[12] = edid[13] = edid[14] = edid[15] = 0;
        var noSerial = MonitorIdentity.EdidKey(edid) is null && MonitorIdentity.EdidKey(null) is null && MonitorIdentity.EdidKey(new byte[64]) is null;

        (string, MonitorKey)[] console =
        [
            ("left", new MonitorKey("DELA07A:1", @"\\?\DISPLAY#DELA07A#4&1&UID1#{x}", "1920x1200@-1920,0")),
            ("right", new MonitorKey("DELA07A:2", @"\\?\DISPLAY#DELA07A#4&1&UID2#{x}", "1920x1200@3840,0")),
            ("plain", new MonitorKey(null, @"\\?\DISPLAY#GSM7750#4&1&UID3#{x}", "3840x2160@0,0"))
        ];
        (string, MonitorKey)[] remote =
        [
            ("primary", new MonitorKey(null, @"\\?\DISPLAY#Default_Monitor#1&1&UID256#{x}", "3840x2160@0,0")),
            ("side", new MonitorKey(null, @"\\?\DISPLAY#Default_Monitor#1&1&UID257#{x}", "1920x1200@3840,766"))
        ];
        (string, MonitorKey)[] twins =
        [
            ("twinLeft", new MonitorKey("DELA07A:16843009", @"\\?\DISPLAY#DELA07A#4&1&UID1#{x}", "1920x1200@-1920,0")),
            ("twinRight", new MonitorKey("DELA07A:16843009", @"\\?\DISPLAY#DELA07A#4&1&UID2#{x}", "1920x1200@3840,0")),
            ("plain", new MonitorKey(null, @"\\?\DISPLAY#GSM7750#4&1&UID3#{x}", "3840x2160@0,0"))
        ];
        var matched = MonitorIdentity.Match(new MonitorKey("DELA07A:2", @"\\?\DISPLAY#DELA07A#4&1&UID1#{x}", "1920x1200@-1920,0"), console, false) == "right"
            && MonitorIdentity.Match(new MonitorKey("DELA07A:9", @"\\?\DISPLAY#GSM7750#4&1&UID3#{x}", "1920x1200@-1920,0"), console, false) == "plain"
            && MonitorIdentity.Match(new MonitorKey("DELA07A:9", "gone", "1920x1200@-1920,0"), console, false) == "left"
            && MonitorIdentity.Match(new MonitorKey(null, null, "800x600@0,0"), console, false) is null
            && MonitorIdentity.Match(null, console, false) is null
            && MonitorIdentity.Match(new MonitorKey(null, @"\\?\DISPLAY#Default_Monitor#1&1&UID999#{x}", "1920x1200@3840,766"), remote, true) == "side"
            && MonitorIdentity.Match(twins[1].Item2, twins, false) == "twinRight"
            && MonitorIdentity.Match(new MonitorKey("DELA07A:16843009", "gone", "1920x1200@-1920,0"), twins, false) == "twinLeft"
            && MonitorIdentity.Match(new MonitorKey(null, remote[0].Item2.DevicePath, remote[1].Item2.Layout), remote, true) == "side"
            && MonitorIdentity.Match(new MonitorKey(null, remote[0].Item2.DevicePath, remote[1].Item2.Layout), remote, false) == "primary";

        var saved = JsonSerializer.Deserialize<StripSettings>(JsonSerializer.Serialize(new StripSettings { RemoteMonitor = remote[1].Item2 }));
        var legacy = JsonSerializer.Deserialize<StripSettings>("""{"Monitor":"\\\\.\\DISPLAY2"}""");
        var stored = saved is { ConsoleMonitor: null } && saved.RemoteMonitor == remote[1].Item2
            && legacy is { Monitor: @"\\.\DISPLAY2", ConsoleMonitor: null, RemoteMonitor: null };

        var other = new StripSettings { Monitor = @"\\.\DISPLAY2" };
        var migrated = WidgetForm.MigrateLegacyMonitor(legacy!, @"\\.\DISPLAY2", false, () => console[1].Item2)
            && legacy is { Monitor: @"\\.\DISPLAY2", RemoteMonitor: null } && legacy.ConsoleMonitor == console[1].Item2
            && WidgetForm.MigrateLegacyMonitor(legacy, @"\\.\DISPLAY2", true, () => remote[1].Item2)
            && legacy is { Monitor: null } && legacy.RemoteMonitor == remote[1].Item2
            && !WidgetForm.MigrateLegacyMonitor(other, @"\\.\DISPLAY1", false, () => console[0].Item2)
            && other is { Monitor: @"\\.\DISPLAY2", ConsoleMonitor: null, RemoteMonitor: null };

        return parsed && numericSerial && noSerial && matched && stored && migrated;
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.FindIndex(args, argument => argument.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
