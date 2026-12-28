using Microsoft.Win32;
using NeonMon.Models;
using NeonMon.Services;

namespace NeonMon.UI;

internal sealed class NeonMonContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly QuotaSettings _quotaSettings;
    private readonly NotesSettings _notesSettings;
    private readonly FocusSettings _focusSettings;
    private readonly SettingsStore _settingsStore;
    private readonly TelemetryService _telemetry;
    private readonly QuotaService _quota;
    private readonly MetricsBridge _bridge;
    private readonly UpdateChecker _updates;
    private readonly CliVersions _versions = new(Application.ProductVersion);
    private readonly InteractionSounds _sounds;
    private bool _quietReveals;
    private bool _soundsHeld;
    private string? _noticeUrl;
    private readonly Icon _trayIcon;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _systemMenu;
    private readonly ContextMenuStrip _quotaMenu;
    private readonly ContextMenuStrip _launcherMenu;
    private readonly ContextMenuStrip _launcherTileMenu;
    private readonly ContextMenuStrip _launcherPillMenu;
    private readonly LauncherSettings _launcherSettings;
    private readonly bool _launcherSettingsCreated;
    private readonly bool _notesSettingsCreated;
    private readonly ContextMenuStrip _notesMenu;
    private readonly ContextMenuStrip _focusMenu;
    private readonly ContextMenuStrip _trayMenu;
    private readonly DarkMenuRenderer _darkMenuRenderer = new();
    private readonly MenuRenderer _windowsMenuRenderer = new();
    private readonly MenuLayout _menuLayout = new();
    private readonly GroupReveal _groupReveal;
    private HotkeyWindow? _hotkeyWindow;
    private HotkeyWindow? _notesHotkeyWindow;
    private HotkeyWindow? _launcherHotkeyWindow;
    private HotkeyWindow? _muteHotkeyWindow;
    private HotkeyWindow? _diagnosticsHotkeyWindow;
    private DiagnosticInputs? _menuInputs;
    private DateTime _menuCapturedAt;
    private ReportForm? _reportForm;
    private readonly CrashLog? _crashes;
    private CrashOfferForm? _crashOffer;
    private CrashRecord? _pendingCrash;
    private (IReadOnlyList<DiagnosticSection> Sections, DateTime At)? _pendingReport;
    private bool _kofiThanked;
    private float _kofiOpacity = 1;
    // Read when Settings opens or gets focus, since the switch is drawn on every paint and the files can change outside NeonMon.
    private bool _notesSkillInstalled;
    private System.Windows.Forms.Timer? _kofiTimer;
    private bool _recordingHotkey;
    private HotkeyTarget _recordingTarget;
    private bool _hotkeyTaken;
    private bool _notesHotkeyTaken;
    private bool _launcherHotkeyTaken;
    private bool _muteHotkeyTaken;
    private readonly System.Windows.Forms.Timer _muteTimer = new();
    private readonly List<TabNotice> _tabNotices = [];

    private enum HotkeyTarget
    {
        Peek,
        Notes,
        Launcher,
        Mute
    }
    private string? _hotkeyRecordingHint;
    private SettingsForm? _settingsForm;
    private string? _sampleStatusLine;
    private CliSetupStatus _setup = CliSetupStatus.Unknown;
    private bool _showInstallCommands;
    private List<string> _settingsDrives = [];
    private List<MonitorTile> _settingsMonitors = [];

    private static readonly MonitorTile[] SampleMonitors =
    [
        new(new Rectangle(-1200, -300, 1200, 1920), "Portrait monitor", false),
        new(new Rectangle(0, 0, 3840, 2160), "4K monitor", true),
        new(new Rectangle(3840, 480, 2560, 1440), "QHD monitor", false)
    ];
    private bool _startWithWindows;
    private bool _startupOtherCopy;
    private readonly bool _quotaSettingsCreated;
    private FullscreenWatcher? _fullscreenWatcher;
    private ForegroundWatcher? _foregroundWatcher;
    private bool _fullscreen;
    private bool _started;
    private bool _exiting;

    public NeonMonContext(AppSettings settings, SettingsStore settingsStore, TelemetryService telemetry, QuotaService quota, MetricsBridge bridge,
        UpdateChecker updates, CrashLog? crashes = null)
    {
        _updates = updates;
        _crashes = crashes;
        _versions.Changed += OnVersionsChanged;
        _settings = settings;
        _settingsStore = settingsStore;
        _telemetry = telemetry;
        _quota = quota;
        _bridge = bridge;
        _quotaSettingsCreated = settings.Quota is null;
        _quotaSettings = settings.Quota ??= CreateDefaultQuotaSettings(settings);
        _launcherSettingsCreated = settings.Launcher is null;
        _launcherSettings = settings.Launcher ??= new LauncherSettings { DockEdge = settings.DockEdge, DockOffset = 0.2 };
        _launcherSettings.Normalize();
        _notesSettingsCreated = settings.Notes is null;
        _notesSettings = settings.Notes ??= new NotesSettings();
        _focusSettings = settings.Focus ??= new FocusSettings();
        _sounds = new InteractionSounds(() => Audio);
        WidgetForm.TooltipSize = settings.TooltipSize;

        SystemForm = new SystemPulseForm(settings, SaveSettings, telemetry);
        QuotaForm = new QuotaPulseForm(_quotaSettings, SaveSettings) { History = QuotaHistoryStore.Load() };
        QuotaForm.HistoryChanged = () => QuotaHistoryStore.Save(QuotaForm.History);
        LauncherForm = new LauncherPulseForm(_launcherSettings, SaveSettings);
        LauncherForm.EntriesChanged += () =>
        {
            ArrangePulses();
            ApplyLauncherHotkey();
            _settingsForm?.Invalidate();
        };
        NotesForm = new NotesPulseForm(_notesSettings, SaveSettings) { Data = NotesStore.Load(), Store = NotesStore.Save, Backup = NotesStore.Backup, StyleMenu = ApplyMenuStyle, ExportMenuItem = NotesExportItem };
        NotesForm.ImportChanged += OnNotesImportChanged;
        FocusForm = new FocusPulseForm(_focusSettings, SaveSettings) { StyleMenu = ApplyMenuStyle };
        _pulses = [(SystemForm, "System pulse"), (QuotaForm, "Quota pulse"), (LauncherForm, "Launcher pulse"), (NotesForm, "Notes pulse"),
            (FocusForm, "Focus pulse")];
        FocusForm.SettingsRequested += () =>
        {
            ShowSettings();
            _settingsForm?.ShowPage("Focus/Board");
        };
        FlightRecorder.PulseNames = [.. _pulses.Select(pulse => pulse.Name)];
        _forms = [.. _pulses.Select(pulse => pulse.Form)];
        UpdateNotesHotkeyText();
        _groupReveal = new GroupReveal(() => Forms);
        _muteTimer.Tick += (_, _) => RefreshMutes();
        foreach (var form in Forms)
        {
            form.CanReveal = CanReveal;
            form.RevealStateChanged += OnRevealStateChanged;
            form.LayoutCommitted += ResolveSpacing;
            form.PulseName = Pulses.First(pulse => ReferenceEquals(pulse.Form, form)).Name;
            form.PulseIndex = Array.FindIndex(Pulses, pulse => ReferenceEquals(pulse.Form, form));
            form.TurnOffRequested += () => SetPulseEnabled(form, false);
            form.NoticeRequested += ShowNotice;
            form.SoundRequested += PlaySound;
        }

        _quota.SnapshotUpdated += QuotaForm.PostSnapshot;
        QuotaForm.CliRequested += OpenCli;
        QuotaForm.SetupRequested += ShowSetup;
        RefreshCliAvailability(readCliSettings: false);

        _systemMenu = CreateMenu(SystemForm);
        _quotaMenu = CreateMenu(QuotaForm);
        _notesMenu = CreateMenu(NotesForm);
        _focusMenu = CreateMenu(FocusForm);
        SystemForm.ContextMenuStrip = _systemMenu;
        QuotaForm.ContextMenuStrip = _quotaMenu;
        _launcherMenu = CreateMenu(LauncherForm);
        _launcherTileMenu = CreateTileMenu(LauncherForm);
        _launcherPillMenu = CreatePillMenu(LauncherForm);
        LauncherForm.ContextMenuStrip = _launcherMenu;
        LauncherForm.PulseMenu = _launcherMenu;
        LauncherForm.TileMenu = _launcherTileMenu;
        LauncherForm.PillMenu = _launcherPillMenu;
        NotesForm.ContextMenuStrip = _notesMenu;
        FocusForm.ContextMenuStrip = _focusMenu;
        _trayMenu = CreateTrayMenu();

        _trayIcon = TrayIcon.Create();
        _tray = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "NeonMon",
            Visible = false,
            ContextMenuStrip = _trayMenu
        };
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_noticeUrl is { } url)
            {
                _noticeUrl = null;
                OpenUrl(url);
            }
        };
        _tray.BalloonTipClosed += (_, _) => _noticeUrl = null;
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                FirstEnabledForm?.ToggleOpen();
            }
        };
    }

    public SystemPulseForm SystemForm { get; }
    public QuotaPulseForm QuotaForm { get; }
    public LauncherPulseForm LauncherForm { get; }
    public NotesPulseForm NotesForm { get; }
    public FocusPulseForm FocusForm { get; }

    // Built once: the hidden hover check of every pulse reads these several times a second.
    private readonly (WidgetForm Form, string Name)[] _pulses;
    private readonly WidgetForm[] _forms;

    private WidgetForm[] Forms => _forms;

    private AudioSettings Audio => _settings.Audio ??= new AudioSettings();

    // Only a running instance plays sounds, so renders and the self-test stay silent.
    private void PlaySound(SoundCue cue)
    {
        var reveal = cue is SoundCue.Peek or SoundCue.Unpeek or SoundCue.Open or SoundCue.Hide;
        if (_started && !_exiting && !(reveal && _quietReveals))
        {
            _sounds.Play(cue);
        }
    }

    // Keeps the audio device warm only while something that can make a sound is on screen.
    private void UpdateSoundHold()
    {
        var held = _started && !_exiting && Audio.Enabled
            && (_settingsForm is { IsDisposed: false, Visible: true }
                || Forms.Any(form => form.Visible && (form.State == RevealState.Open || (form.State == RevealState.Peek && Audio.Peek))));
        if (held != _soundsHeld)
        {
            _soundsHeld = held;
            _sounds.Hold(held);
        }
    }

    private WidgetForm? FirstEnabledForm => Forms.FirstOrDefault(form => form.Settings.Enabled);

    public void Start()
    {
        _ = SystemForm.Handle;
        _ = QuotaForm.Handle;
        QuotaForm.SetSnapshot(_quota.RefreshLocal());
        if (!QuotaForm.History[QuotaProvider.Codex].Backfilled)
        {
            Task.Run(CodexSessionReader.ReadWeeklyHistory).ContinueWith(task => QuotaForm.ApplyCodexBackfill(task.Result),
                TaskContinuationOptions.OnlyOnRanToCompletion);
        }

        _quota.Start();
        foreach (var (form, created) in new (WidgetForm, bool)[] { (QuotaForm, _quotaSettingsCreated), (LauncherForm, _launcherSettingsCreated), (NotesForm, _notesSettingsCreated) })
        {
            if (created)
            {
                form.DockToFreeEdge();
            }
        }

        RefreshMutes();
        ShowStrips();

        if (_quotaSettingsCreated || _launcherSettingsCreated || _notesSettingsCreated)
        {
            SaveSettings();
        }

        _tray.Visible = true;
        if (_settings.HtmlBridgeEnabled && !_bridge.Start(_settings.HtmlBridgePort))
        {
            _settings.HtmlBridgeEnabled = false;
        }

        _telemetry.SetBackgroundSampling(_bridge.IsRunning);
        UpdateQuotaWork();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.PowerModeChanged += OnMuteClockChanged;
        SystemEvents.TimeChanged += OnMuteClockChanged;
        try
        {
            _fullscreenWatcher = new FullscreenWatcher();
            _fullscreenWatcher.FullscreenChanged += OnFullscreenChanged;
        }
        catch
        {
            _fullscreenWatcher = null;
        }

        _foregroundWatcher = new ForegroundWatcher();
        _foregroundWatcher.Settled += BringStripsToTop;
        _hotkeyWindow = new HotkeyWindow();
        _hotkeyWindow.Pressed += OnPeekHotkey;
        ApplyPeekHotkey();
        _notesHotkeyWindow = new HotkeyWindow();
        _notesHotkeyWindow.Pressed += OnNotesHotkey;
        ApplyNotesHotkey();
        _launcherHotkeyWindow = new HotkeyWindow();
        _launcherHotkeyWindow.Pressed += OnLauncherHotkey;
        ApplyLauncherHotkey();
        _muteHotkeyWindow = new HotkeyWindow();
        _muteHotkeyWindow.Pressed += OnMuteHotkey;
        ApplyMuteHotkey();
        _diagnosticsHotkeyWindow = new HotkeyWindow();
        _diagnosticsHotkeyWindow.Pressed += () =>
        {
            FlightRecorder.Add(FlightSource.App, FlightCode.Hotkey);
            OnReportHotkey();
        };
        _diagnosticsHotkeyWindow.Register(DiagnosticsHotkeyModifiers, DiagnosticsHotkeyKey);
        _updates.Checked += OnUpdateChecked;
        _updates.Start();
        ShowUpdateMarker();
        _started = true;
        FlightRecorder.Add(FlightSource.App, FlightCode.Started);
        OfferCrashReport();
    }

    public void ExitFromSignal()
    {
        if (SystemForm.IsHandleCreated && !SystemForm.IsDisposed)
        {
            SystemForm.BeginInvoke(new Action(Exit));
        }
    }

    public void ActivateFromSecondInstance()
    {
        if (!SystemForm.IsHandleCreated || SystemForm.IsDisposed)
        {
            return;
        }

        SystemForm.BeginInvoke(new Action(() =>
        {
            if (!HideForFullscreen)
            {
                FirstEnabledForm?.SetRevealState(RevealState.Open);
            }
        }));
    }

    private void ShowStrips(bool reopenPinned = false)
    {
        foreach (var form in Forms.Where(form => form.Settings.Enabled))
        {
            form.Show();
        }

        ArrangePulses();

        if (!reopenPinned)
        {
            return;
        }

        foreach (var form in Forms.Where(form => form.Visible && form.Settings.KeepOpen))
        {
            form.SetRevealState(RevealState.Open);
        }
    }

    private void OnFullscreenChanged(bool fullscreen)
    {
        FlightRecorder.Add(FlightSource.Display, fullscreen ? FlightCode.FullscreenOn : FlightCode.FullscreenOff);
        if (_fullscreen == fullscreen)
        {
            return;
        }

        _fullscreen = fullscreen;
        ApplyFullscreen();
        OpenPendingReport();
    }

    private bool HideForFullscreen => _fullscreen && _settings.Fullscreen == FullscreenBehavior.Hide;

    // Fullscreen hides and restores the pulses on its own, which is not an interaction to hear.
    private void ApplyFullscreen()
    {
        _quietReveals = true;
        try
        {
            ApplyFullscreenQuietly();
        }
        finally
        {
            _quietReveals = false;
        }
    }

    private void ApplyFullscreenQuietly()
    {
        if (!HideForFullscreen)
        {
            if (!Forms.Any(form => form.Visible))
            {
                ShowStrips(reopenPinned: true);
            }

            BringStripsToTop();
            return;
        }

        _groupReveal.End();
        foreach (var form in Forms)
        {
            form.SetRevealState(RevealState.Hidden);
            form.Hide();
        }
    }

    private void SetFullscreenBehavior(FullscreenBehavior behavior)
    {
        _settings.Fullscreen = behavior;
        SaveSettings();
        ApplyFullscreen();
    }

    private void BringStripsToTop()
    {
        foreach (var form in Forms.Where(form => form.Visible))
        {
            form.BringToTop();
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs args)
    {
        FlightRecorder.Add(FlightSource.Display, FlightCode.DisplayChanged, Screen.AllScreens.Length);
        ReattachStrips();
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs args)
    {
        if (args.Category == UserPreferenceCategory.Desktop)
        {
            ReattachStrips();
        }
    }

    private void ReattachStrips()
    {
        foreach (var form in Forms)
        {
            form.ReattachToScreen();
        }

        if (_settingsForm is { IsDisposed: false })
        {
            _settingsMonitors = MonitorTiles();
            _settingsForm.Invalidate();
        }

        ArrangePulses();
    }

    private static QuotaSettings CreateDefaultQuotaSettings(AppSettings settings) => new()
    {
        DockEdge = settings.DockEdge,
        DockOffset = settings.DockOffset > 0.5 ? settings.DockOffset - 0.3 : settings.DockOffset + 0.3
    };

    private ContextMenuStrip CreateMenu(WidgetForm target)
    {
        KeyMenu menu = null!;
        menu = new KeyMenu(key => ToggleMuteFromKey(menu, target, key));
        PopulateMenu(menu, target);
        menu.Opening += (_, _) =>
        {
            CaptureForMenu("pulse menu");
            PopulateMenu(menu, target);
        };
        menu.Opened += (_, _) => target.MenuOpened(menu);
        menu.Closed += (_, args) => target.MenuClosed(args.CloseReason);
        return menu;
    }

    // The tile menu holds only what acts on that one tile; the pulse menu stays on everything else.
    private ContextMenuStrip CreateTileMenu(LauncherPulseForm launcher)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        menu.Opening += (_, args) =>
        {
            // Windows Forms cancels a menu that was empty before this filled it, so the first right-click did nothing.
            args.Cancel = false;
            BeginMenu(menu);
            var link = launcher.MenuTileIsLink;
            // Rename runs once the menu has closed, so closing it cannot take the focus from the text box it opens.
            menu.Items.Add(new ToolStripMenuItem("&Rename", null, (_, _) => launcher.BeginInvoke(launcher.RenameMenuTile)) { ShortcutKeys = Keys.F2, ShortcutKeyDisplayString = "F2" });
            if (!link)
            {
                menu.Items.Add(new ToolStripMenuItem("Open file &location", null, (_, _) => launcher.ShowMenuTileLocation())
                {
                    ShortcutKeys = Keys.Shift | Keys.Alt | Keys.R,
                    ShortcutKeyDisplayString = "Shift+Alt+R"
                });
            }

            menu.Items.Add(new ToolStripMenuItem(link ? "&Copy link" : "&Copy path", null, (_, _) => launcher.CopyMenuTile())
            {
                ShortcutKeys = Keys.Control | Keys.C,
                ShortcutKeyDisplayString = "Ctrl+C"
            });
            menu.Items.Add(new ToolStripSeparator());
            var showIn = new ToolStripMenuItem("&Show in");
            if (showIn.DropDown is ToolStripDropDownMenu sets)
            {
                sets.ShowCheckMargin = true;
                sets.ShowImageMargin = true;
            }

            foreach (var (name, color, profile, shown) in launcher.MenuTileSets)
            {
                showIn.DropDownItems.Add(MenuLayout.WithDot(new ToolStripMenuItem(name, null, (_, _) => launcher.ShowMenuTileIn(profile, !shown)) { Checked = shown }, color));
                if (profile is null)
                {
                    showIn.DropDownItems.Add(new ToolStripSeparator());
                }
            }

            menu.Items.Add(showIn);
            if (launcher.MenuTilePeekReplacements is { Count: > 0 } replacements)
            {
                var peek = new ToolStripMenuItem("Show in &Peek");
                foreach (var (name, id) in replacements)
                {
                    peek.DropDownItems.Add(new ToolStripMenuItem($"Replace {name}", null, (_, _) => launcher.ReplaceMenuTilePeek(id)));
                }

                menu.Items.Add(peek);
            }
            else
            {
                // The tile menu has no check column, so the label itself says which way it goes.
                menu.Items.Add(new ToolStripMenuItem(launcher.MenuTileInPeek ? "Remove from &Peek" : "Show in &Peek", null, (_, _) => launcher.ToggleMenuTilePeek()));
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.AddRange([.. LauncherAddItems(launcher)]);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Re&move" + launcher.MenuTileRemoveText["Remove".Length..], null, (_, _) => launcher.RemoveMenuTile())
            {
                ShortcutKeys = Keys.Delete,
                ShortcutKeyDisplayString = "Del",
                Tag = DarkMenuRenderer.DangerTag,
                ForeColor = Color.FromArgb(255, 92, 122)
            });
            EndMenu(menu);
        };
        menu.Opened += (_, _) => launcher.MenuOpened(menu);
        menu.Closed += (_, args) =>
        {
            launcher.MenuClosed(args.CloseReason);
            launcher.RestorePulseMenu();
        };
        return menu;
    }

    // Right-click on a profile pill: rename, colour, order, a new profile, or delete this one.
    private ContextMenuStrip CreatePillMenu(LauncherPulseForm launcher)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        menu.Opening += (_, args) =>
        {
            // Windows Forms cancels a menu that was empty before this filled it, so the first right-click did nothing.
            args.Cancel = false;
            BeginMenu(menu);
            menu.Items.Add(_menuLayout.Title(menu, launcher.MenuPillName));
            menu.Items.Add(new ToolStripMenuItem("&Rename", null, (_, _) => launcher.BeginInvoke(launcher.RenameMenuPill)) { ShortcutKeys = Keys.F2, ShortcutKeyDisplayString = "F2" });
            var colour = new ToolStripMenuItem("C&olour");
            if (colour.DropDown is ToolStripDropDownMenu colours)
            {
                colours.ShowCheckMargin = true;
                colours.ShowImageMargin = true;
            }

            foreach (var (color, shade, current, usedBy) in launcher.MenuPillColors)
            {
                var picked = color;
                colour.DropDownItems.Add(MenuLayout.WithDot(new ToolStripMenuItem(usedBy is null ? color.ToString() : $"{color} · {usedBy}", null,
                    (_, _) => launcher.SetMenuPillColor(picked)) { Checked = current, Enabled = current || usedBy is null }, shade));
            }

            menu.Items.Add(colour);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.AddRange([.. LauncherAddItems(launcher)]);
            menu.Items.Add(new ToolStripSeparator());
            var left = new ToolStripMenuItem("Move &left") { Tag = MoveTag, ShortcutKeys = Keys.Control | Keys.Left, ShortcutKeyDisplayString = "Ctrl+Left" };
            var right = new ToolStripMenuItem("Move r&ight") { Tag = MoveTag, ShortcutKeys = Keys.Control | Keys.Right, ShortcutKeyDisplayString = "Ctrl+Right" };
            void Move(int delta)
            {
                launcher.MoveMenuPill(delta);
                left.Enabled = launcher.CanMovePill(-1);
                right.Enabled = launcher.CanMovePill(1);
            }

            left.Click += (_, _) => Move(-1);
            right.Click += (_, _) => Move(1);
            left.Enabled = launcher.CanMovePill(-1);
            right.Enabled = launcher.CanMovePill(1);
            menu.Items.Add(left);
            menu.Items.Add(right);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("&New profile", null, (_, _) => launcher.AddProfileFromMenu())
            {
                Enabled = launcher.CanAddProfile,
                ShortcutKeys = Keys.Control | Keys.N,
                ShortcutKeyDisplayString = "Ctrl+N"
            });
            menu.Items.Add(new ToolStripMenuItem("&Delete profile", null, (_, _) => launcher.DeleteMenuPill())
            {
                ShortcutKeys = Keys.Delete,
                ShortcutKeyDisplayString = "Del",
                Enabled = launcher.CanDeletePill,
                Tag = DarkMenuRenderer.DangerTag,
                ForeColor = Color.FromArgb(255, 92, 122)
            });
            EndMenu(menu);
        };

        // Moving keeps the menu open, so Ctrl+Left or Ctrl+Right can be pressed again for the same profile.
        var keepOpen = false;
        menu.ItemClicked += (_, args) => keepOpen = Equals(args.ClickedItem?.Tag, MoveTag);
        menu.Closing += (_, args) =>
        {
            if (keepOpen && args.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
            {
                args.Cancel = true;
            }

            keepOpen = false;
        };
        menu.Opened += (_, _) => launcher.MenuOpened(menu);
        menu.Closed += (_, args) =>
        {
            launcher.MenuClosed(args.CloseReason);
            launcher.RestorePulseMenu();
        };
        return menu;
    }

    private IEnumerable<ToolStripItem> LauncherAddItems(LauncherPulseForm launcher)
    {
        foreach (var place in launcher.MenuPlaces)
        {
            var name = place.Name.Replace("&", "&&");
            if (place.Full)
            {
                yield return new ToolStripMenuItem($"{name} is full ({place.Capacity})") { Enabled = false };
                continue;
            }

            // Posted twice so it runs after the closing menu has handed the focus back, which would take it from the picker.
            void Add(Func<(string Target, string Name)?> pick) =>
                launcher.BeginInvoke(() => launcher.BeginInvoke(() => launcher.AddFromMenu(place, pick)));

            var add = new ToolStripMenuItem($"&Add to {name}");
            if (add.DropDown is ToolStripDropDownMenu kinds)
            {
                kinds.ShowImageMargin = false;
            }

            add.DropDownItems.Add("&File or app…", null, (_, _) => Add(() => PickLauncherFile(launcher, $"Add a file or app to {place.Name}")));
            add.DropDownItems.Add("F&older…", null, (_, _) => Add(() => PickLauncherFolder(launcher, $"Add a folder to {place.Name}")));
            add.DropDownItems.Add("&Web or app link…", null, (_, _) => Add(() => PickLauncherLink(launcher, $"Add a link to {place.Name}")));
            yield return add;
        }
    }

    private const string MoveTag = "move";

    // Windows 11 rounds a popup when asked; Windows 10 ignores the request and keeps square corners.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripDropDown, object> StyledMenus = [];

    private void StyleDropDown(ToolStripDropDown dropDown)
    {
        if (!StyledMenus.TryAdd(dropDown, true))
        {
            return;
        }

        _menuLayout.Attach(dropDown);

        static void Apply(ToolStripDropDown target)
        {
            const int cornerPreference = 33;
            const int borderColor = 34;
            var round = 2;
            var cyan = 0x00D2F731;
            _ = DwmSetWindowAttribute(target.Handle, cornerPreference, ref round, sizeof(int));
            _ = DwmSetWindowAttribute(target.Handle, borderColor, ref cyan, sizeof(int));
        }

        if (dropDown.IsHandleCreated)
        {
            Apply(dropDown);
        }
        else
        {
            dropDown.HandleCreated += (_, _) => Apply(dropDown);
        }

        void StyleSubmenu(ToolStripItem? item)
        {
            // Only when it opens: most submenus never do, and styling one creates a window for it.
            if (item is ToolStripDropDownItem parent)
            {
                parent.DropDownOpening += (_, _) =>
                {
                    if (parent.HasDropDownItems)
                    {
                        StyleDropDown(parent.DropDown);
                        if (parent.DropDown is ContextMenuStrip)
                        {
                            // The others take the style of the menu they belong to.
                            parent.DropDown.Renderer = dropDown.Renderer;
                        }

                        MenuLayout.MatchDpi(parent.DropDown, dropDown.DeviceDpi);
                        _menuLayout.Settle(parent.DropDown);
                    }
                };
            }
        }

        foreach (ToolStripItem item in dropDown.Items)
        {
            StyleSubmenu(item);
        }

        dropDown.ItemAdded += (_, args) => StyleSubmenu(args.Item);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private ContextMenuStrip CreateTrayMenu()
    {
        var menu = new ContextMenuStrip();
        PopulateTrayMenu(menu);
        menu.Opening += (_, _) =>
        {
            CaptureForMenu("tray menu");
            PopulateTrayMenu(menu);
        };
        return menu;
    }

    private const HotkeyModifiers DiagnosticsHotkeyModifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift;
    private const Keys DiagnosticsHotkeyKey = Keys.D;

    private static string ReportHotkeyText => HotkeyWindow.Describe(DiagnosticsHotkeyModifiers, DiagnosticsHotkeyKey);

    internal DiagnosticInputs DiagnosticInputs(string trigger)
    {
        var context = $"fullscreen {_fullscreen} mode {_settings.Fullscreen} foreground-watcher {_foregroundWatcher is not null}{Environment.NewLine}";
        return new DiagnosticInputs(trigger, context + VisibilityDiagnostics.Pulses(Pulses, names: false),
            context + VisibilityDiagnostics.Pulses(Pulses, names: true), _settings, NotesForm.Data.Notes.Count, _setup, _versions, _quota.Latest,
            _crashes?.PreviousEndedCleanly, _crashes?.UpdatedFrom, _crashes?.UpdatedAt, _crashes?.Load());
    }

    // The windows are captured before the menu takes the foreground, which re-raises the pulses and could hide the
    // problem. The rest is read only when a report is opened.
    private void CaptureForMenu(string trigger)
    {
        _menuInputs = DiagnosticInputs(trigger);
        _menuCapturedAt = DateTime.Now;
    }

    private void OnReportHotkey()
    {
        var sections = DiagnosticReport.Build(DiagnosticInputs("hotkey"));
        // Heard even with result sounds off: in a fullscreen app nothing else confirms the press.
        _sounds.Play(SoundCue.Success, preview: true);
        if (_fullscreen && _reportForm is not { Visible: true })
        {
            _pendingReport = (sections, DateTime.Now);
            return;
        }

        OpenReport(sections, -1, DateTime.Now);
    }

    // Once for each crash, and never over a fullscreen app.
    private void OfferCrashReport()
    {
        if (!_settings.OfferCrashReports || _crashes?.Load() is not { Offered: false } crash)
        {
            return;
        }

        if (_fullscreen)
        {
            _pendingCrash = crash;
            return;
        }

        _pendingCrash = null;
        _crashes.MarkOffered(crash);
        _crashOffer = CreateCrashOffer(crash.At);
        _crashOffer.FormClosed += (sender, _) =>
        {
            var choice = ((CrashOfferForm)sender!).Choice;
            _crashOffer = null;
            if (_exiting)
            {
                return;
            }

            if (choice == CrashOfferChoice.Report)
            {
                OpenReport(DiagnosticReport.Build(DiagnosticInputs("crash offer")), 0, DateTime.Now, crash);
            }
            else if (choice == CrashOfferChoice.NeverAgain)
            {
                SetOfferCrashReports(false);
            }
        };
        _crashOffer.Show();
    }

    private static CrashOfferForm CreateCrashOffer(DateTime at) => new(at, ThinkingIcon);

    private void SetOfferCrashReports(bool on)
    {
        _settings.OfferCrashReports = on;
        SaveSettings();
        _settingsForm?.Invalidate();
    }

    internal static void SaveCrashOfferPreview(string path)
    {
        using var form = CreateCrashOffer(new DateTime(2026, 12, 2, 22, 14, 0));
        form.SavePreview(path);
    }

    private void OpenPendingReport()
    {
        if (!_fullscreen && _pendingCrash is not null)
        {
            OfferCrashReport();
        }

        if (_fullscreen || _pendingReport is not { } pending)
        {
            return;
        }

        _pendingReport = null;
        OpenReport(pending.Sections, -1, pending.At);
    }

    private void OpenReportFromMenu()
    {
        var inputs = _menuInputs ?? DiagnosticInputs("menu");
        OpenReport(DiagnosticReport.Build(inputs), -1, _menuInputs is null ? DateTime.Now : _menuCapturedAt);
    }

    private void OpenReport(IReadOnlyList<DiagnosticSection> sections, int area, DateTime capturedAt, CrashRecord? crash = null)
    {
        if (_reportForm is null or { IsDisposed: true })
        {
            _reportForm = CreateReportForm();
            _reportForm.SoundRequested += PlaySound;
            _reportForm.VisibleChanged += (_, _) => UpdateSoundHold();
        }

        _reportForm.Open(sections, area, capturedAt, crash);
    }

    private ReportForm CreateReportForm() =>
        new(() => DiagnosticReport.Build(DiagnosticInputs("report window")), Application.ProductVersion.Split('+')[0], UpsideDownIcon);

    internal void SaveReportPreview(string path, string state)
    {
        using var form = CreateReportForm();
        form.SavePreview(path, state);
    }

    // Fill a menu between these two. Without them it is laid out again for every item added.
    private void BeginMenu(ContextMenuStrip menu)
    {
        menu.SuspendLayout();
        ClearMenu(menu);
        ApplyMenuStyle(menu);
    }

    private void EndMenu(ContextMenuStrip menu)
    {
        menu.ResumeLayout(false);
        _menuLayout.Settle(menu);
    }

    private static void ClearMenu(ContextMenuStrip menu)
    {
        var previous = menu.Items.Cast<ToolStripItem>().ToList();
        menu.Items.Clear();
        foreach (var item in previous)
        {
            item.Dispose();
        }
    }

    private void PopulateMenu(ContextMenuStrip menu, WidgetForm target)
    {
        BeginMenu(menu);
        menu.Items.Add(MenuLayout.WithIcon(_menuLayout.Title(menu, Pulses.First(pulse => ReferenceEquals(pulse.Form, target)).Name), PulseIcon(target)));

        var stripItems = new List<ToolStripItem>();
        if (ReferenceEquals(target, LauncherForm) && LauncherForm.MenuPlaces.Count > 0)
        {
            stripItems.AddRange(LauncherAddItems(LauncherForm));
            stripItems.Add(new ToolStripSeparator());
        }

        if (ReferenceEquals(target, NotesForm))
        {
            stripItems.AddRange([NotesExportItem(), NotesImportItem(), new ToolStripSeparator()]);
        }

        stripItems.AddRange(
        [
            new ToolStripMenuItem("Open", null, (_, _) => target.SetRevealState(RevealState.Open)),
            new ToolStripMenuItem("Hide", null, (_, _) => target.SetRevealState(RevealState.Hidden)),
            new ToolStripSeparator()
        ]);

        var sizeMenu = new ToolStripMenuItem("Size");
        foreach (var size in target.SizeChoices)
        {
            var item = new ToolStripMenuItem(target.SizeName(size)) { Checked = target.Settings.Size == size };
            item.Click += (_, _) => target.SetWidgetSize(size);
            sizeMenu.DropDownItems.Add(item);
        }
        stripItems.Add(sizeMenu);

        var dockMenu = new ToolStripMenuItem("Dock edge");
        foreach (var edge in Enum.GetValues<DockEdge>())
        {
            var item = new ToolStripMenuItem(edge.ToString()) { Checked = target.Settings.DockEdge == edge };
            item.Click += (_, _) => target.SetDockEdge(edge);
            dockMenu.DropDownItems.Add(item);
        }
        stripItems.Add(dockMenu);

        var monitorMenu = MenuLayout.WithIcon(new ToolStripMenuItem("Monitor"), SettingsIcon.Monitor);
        var screens = MonitorIdentity.Ordered();
        var remote = MonitorIdentity.IsRemoteSession;
        for (var i = 0; i < screens.Length; i++)
        {
            var screen = screens[i];
            var item = new ToolStripMenuItem($"{i + 1} · {MonitorName(screen, remote)} · {screen.Bounds.Width}×{screen.Bounds.Height}{(screen.Primary ? " (primary)" : "")}")
            {
                Checked = !target.Settings.FollowMouse && target.DockScreen.DeviceName == screen.DeviceName
            };
            item.Click += (_, _) => target.SetMonitor(screen);
            monitorMenu.DropDownItems.Add(item);
        }
        monitorMenu.DropDownItems.Add(new ToolStripSeparator());
        var followMouse = new ToolStripMenuItem("Follow mouse")
        {
            Checked = target.Settings.FollowMouse,
            ToolTipText = "While hidden, the strip moves to whichever monitor the pointer is on"
        };
        followMouse.Click += (_, _) => target.SetFollowMouse(!target.Settings.FollowMouse);
        monitorMenu.DropDownItems.Add(followMouse);
        stripItems.Add(monitorMenu);

        var keepOpen = new ToolStripMenuItem("Keep open") { Checked = target.Settings.KeepOpen };
        keepOpen.Click += (_, _) => target.SetKeepOpen(!target.Settings.KeepOpen);
        stripItems.Add(keepOpen);
        stripItems.Add(MenuLayout.WithIcon(MuteItem(menu, target), SettingsIcon.Mute));

        if (ReferenceEquals(target, QuotaForm))
        {
            stripItems.Add(new ToolStripSeparator());
            if (_quotaSettings.Shows(QuotaProvider.Claude))
            {
                stripItems.Add(CliItem(QuotaProvider.Claude, "Open Claude CLI"));
            }

            if (_quotaSettings.Shows(QuotaProvider.Codex))
            {
                stripItems.Add(CliItem(QuotaProvider.Codex, "Open Codex CLI"));
            }

            if (ShowsAntigravity)
            {
                stripItems.Add(CliItem(QuotaProvider.Gemini, "Open Antigravity CLI"));
            }

            var displayMenu = MenuLayout.WithIcon(new ToolStripMenuItem("Show quota as"), SettingsIcon.Values);
            foreach (var display in Enum.GetValues<QuotaDisplay>())
            {
                var label = display == QuotaDisplay.Remaining ? "Remaining (100 → 0)" : "Used (0 → 100)";
                var item = new ToolStripMenuItem(label) { Checked = _quotaSettings.Display == display };
                item.Click += (_, _) => SetQuotaDisplay(display);
                displayMenu.DropDownItems.Add(item);
            }
            stripItems.Add(displayMenu);

            var hiddenTabMenu = MenuLayout.WithIcon(new ToolStripMenuItem("Hidden tab"), SettingsIcon.HiddenTab);
            foreach (var style in Enum.GetValues<HiddenTabStyle>())
            {
                var label = style switch
                {
                    HiddenTabStyle.TwoLines => "Two lines (weekly + 5-hour)",
                    HiddenTabStyle.OneLine => "One line (worst limit)",
                    _ => "Beads (from three rows)"
                };
                var item = new ToolStripMenuItem(label) { Checked = _quotaSettings.HiddenTab == style };
                item.Click += (_, _) => SetHiddenTab(style);
                hiddenTabMenu.DropDownItems.Add(item);
            }
            stripItems.Add(hiddenTabMenu);
        }

        foreach (var item in stripItems)
        {
            item.Enabled &= target.Settings.Enabled;
            menu.Items.Add(item);
        }

        AddCommonItems(menu, target);
        EndMenu(menu);
    }

    // Opens every pulse's menu and the tray menu for real, but transparent, with each submenu at each scaling. Drawing a
    // menu without opening it missed menus that were too short and submenus with their own row height.
    internal bool SelfTestOpenedMenus()
    {
        var corner = Screen.PrimaryScreen!.WorkingArea;
        bool Fits(ToolStripDropDown menu)
        {
            int Px(int logical) => (int)Math.Round(logical * menu.DeviceDpi / 96f);
            var last = menu.Items[^1];
            var content = last.Bounds.Bottom + last.Margin.Bottom;
            return menu.Visible && menu.DeviceDpi == (MenuLayout.TestDpi ?? menu.DeviceDpi)
                && (menu.PreferredSize.Height > corner.Height || menu.Items[0].Bounds.Top <= Px(5) + 4 && content <= menu.Height && menu.Height - content <= 4)
                && menu.Items.OfType<ToolStripMenuItem>().All(item => item.Height == Px(28)
                    && (!item.Checked || item.Image is null || menu is ToolStripDropDownMenu { ShowCheckMargin: true }));
        }

        bool OpensSubmenus(ToolStripDropDown menu)
        {
            foreach (var item in menu.Items.OfType<ToolStripMenuItem>().Where(item => item.HasDropDownItems && item.Enabled))
            {
                item.DropDown.AllowTransparency = true;
                item.DropDown.Opacity = 0;
                item.ShowDropDown();
                if (item.DropDown.Renderer != menu.Renderer || !Fits(item.DropDown) || !OpensSubmenus(item.DropDown))
                {
                    return false;
                }

                item.HideDropDown();
            }

            return true;
        }

        try
        {
            // First at the monitor's own scaling.
            foreach (var dpi in new int?[] { null, 96, 120, 144 })
            {
                MenuLayout.TestDpi = dpi;
                foreach (var form in Forms.Append(null))
                {
                    using var menu = new ContextMenuStrip { AllowTransparency = true, Opacity = 0 };
                    void Fill()
                    {
                        if (form is null)
                        {
                            PopulateTrayMenu(menu);
                        }
                        else
                        {
                            PopulateMenu(menu, form);
                        }
                    }

                    Fill();
                    menu.Opening += (_, _) => Fill();
                    var layouts = 0;
                    menu.Layout += (_, _) => layouts++;
                    for (var opened = 0; opened < 2; opened++)
                    {
                        // Slow menus came from a layout for every row and a window for every submenu, so count those
                        // instead of time, which a busy PC would fail.
                        layouts = 0;
                        menu.Show(new Point(corner.Right - 4, corner.Bottom - 160));
                        var quick = dpi is not null || layouts <= 6 && !menu.Items.OfType<ToolStripMenuItem>().Any(item => item.HasDropDownItems && item.DropDown.IsHandleCreated);
                        if (!quick || !Fits(menu) || !OpensSubmenus(menu))
                        {
                            return false;
                        }

                        menu.Close();
                    }
                }
            }

            return true;
        }
        finally
        {
            MenuLayout.TestDpi = null;
        }
    }

    private void PopulateTrayMenu(ContextMenuStrip menu)
    {
        BeginMenu(menu);
        if (_updates.Available is { } update)
        {
            menu.Items.Add(new ToolStripMenuItem($"Update available: {update.Version}", null, (_, _) => OpenUrl(update.PageUrl)));
            menu.Items.Add(new ToolStripSeparator());
        }

        foreach (var (form, name) in Pulses)
        {
            menu.Items.Add(MenuLayout.WithIcon(new ToolStripMenuItem($"Open {name}", null, (_, _) => form.SetRevealState(RevealState.Open))
            {
                Enabled = form.Settings.Enabled
            }, PulseIcon(form)));
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuLayout.WithIcon(MuteListItem(), SettingsIcon.Mute));
        AddCommonItems(menu, null);
        EndMenu(menu);
    }

    private void AddCommonItems(ContextMenuStrip menu, WidgetForm? pulse)
    {
        menu.Items.Add(new ToolStripSeparator());
        var pulses = new ToolStripMenuItem("Pulses");
        ((ToolStripDropDownMenu)pulses.DropDown).ShowCheckMargin = true;
        foreach (var (form, name) in Pulses)
        {
            var item = MenuLayout.WithIcon(new ToolStripMenuItem(name) { Checked = form.Settings.Enabled }, PulseIcon(form));
            item.Click += (_, _) => SetPulseEnabled(form, !form.Settings.Enabled);
            pulses.DropDownItems.Add(item);
        }
        menu.Items.Add(pulses);
        menu.Items.Add(MenuLayout.WithIcon(new ToolStripMenuItem("Settings…", null, (_, _) => ShowSettings()), SettingsIcon.General));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new BugMenuItem(ReportHotkeyText, (_, _) => OpenReportFromMenu()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuLayout.WithIcon(new ToolStripMenuItem("Exit", null, (_, _) => Exit()), SettingsIcon.Power));
    }

    private static readonly MuteLength[] MuteLengths = Enum.GetValues<MuteLength>();

    private static string MuteLengthName(MuteLength length) => length switch
    {
        MuteLength.Hour => "1 hour",
        MuteLength.Day => "1 day",
        _ => "Until turned off"
    };

    // "until 14:20", or nothing for a mute that lasts until it is turned off.
    internal static string MuteEndText(DateTimeOffset? until, DateTime now) =>
        until is not { } end || end == StripSettings.MuteForever ? ""
        : end.LocalDateTime.Date == now.Date || end.LocalDateTime - now < TimeSpan.FromHours(12) ? $"until {end.LocalDateTime:HH:mm}"
        : end.LocalDateTime.Date == now.Date.AddDays(1) ? $"until tomorrow, {end.LocalDateTime:HH:mm}"
        : $"until {end.LocalDateTime:d MMM HH:mm}";

    private static string MuteStatus(WidgetForm form) =>
        MuteEndText(form.Settings.MutedUntil, DateTime.Now) is { Length: > 0 } end ? end : "until turned off";

    // One by one: ToolStripItemCollection.AddRange lays the menu out in full, which took longer than the rest of it.
    private static void AddItems(ToolStrip menu, IEnumerable<ToolStripItem> items)
    {
        foreach (var item in items)
        {
            menu.Items.Add(item);
        }
    }

    private ToolStripItem[] MuteLengthItems(Action<MuteLength> mute) =>
        [.. MuteLengths.Select(length => new ToolStripMenuItem(MuteLengthName(length), null, (_, _) => mute(length)))];

    // One pulse's own menu: how long to mute it, or a way back. M does either from the menu and from its list of lengths.
    private ToolStripMenuItem MuteItem(ContextMenuStrip menu, WidgetForm form)
    {
        if (form.HoverMuted)
        {
            var end = MuteEndText(form.Settings.MutedUntil, DateTime.Now);
            return new ToolStripMenuItem(end.Length == 0 ? "Unmute hover" : $"Unmute hover ({end})", null, (_, _) => SetMuted([form], null))
            {
                ShortcutKeyDisplayString = MuteKey.ToString()
            };
        }

        var lengths = new KeyMenu(key => ToggleMuteFromKey(menu, form, key));
        AddItems(lengths, MuteLengthItems(length => SetMuted([form], length)));
        ((ToolStripMenuItem)lengths.Items[^1]).ShortcutKeyDisplayString = MuteKey.ToString();
        var item = new ToolStripMenuItem("Mute hover") { DropDown = lengths };
        item.Disposed += (_, _) => lengths.Dispose();
        return item;
    }

    private const Keys MuteKey = Keys.M;

    private bool ToggleMuteFromKey(ContextMenuStrip menu, WidgetForm form, Keys key)
    {
        if ((key & ~Keys.Shift) != MuteKey || !form.Settings.Enabled)
        {
            return false;
        }

        menu.Close(ToolStripDropDownCloseReason.Keyboard);
        SetMuted([form], form.HoverMuted ? null : MuteLength.UntilOff);
        return true;
    }

    // The tray's list stays open, so one pulse after another can get its own length. A ticked pulse is muted, and a click
    // on it unmutes it.
    private ToolStripMenuItem MuteListItem()
    {
        var mute = new ToolStripMenuItem("Mute hover") { Enabled = EnabledPulses.Any() };
        var list = mute.DropDown;
        ((ToolStripDropDownMenu)list).ShowCheckMargin = true;
        var unmuteAll = new ToolStripMenuItem("Unmute all", null, (_, _) => SetMuted([.. EnabledPulses], null));
        var all = new ToolStripMenuItem("All pulses");
        AddItems(all.DropDown, MuteLengthItems(length => SetMuted([.. EnabledPulses], length)));
        all.DropDownItems.Add(new ToolStripSeparator());
        all.DropDownItems.Add(unmuteAll);
        list.Items.Add(all);
        list.Items.Add(new ToolStripSeparator());
        var pulses = new List<(WidgetForm Form, ToolStripMenuItem Item)>();
        foreach (var (form, name) in Pulses.Where(pulse => pulse.Form.Settings.Enabled))
        {
            var item = MenuLayout.WithIcon(new ToolStripMenuItem(name), PulseIcon(form));
            item.Click += (_, _) =>
            {
                if (form.HoverMuted)
                {
                    SetMuted([form], null);
                    list.BeginInvoke(Refresh);
                }
            };
            KeepListOpen(item);
            pulses.Add((form, item));
            list.Items.Add(item);
        }

        void Refresh()
        {
            if (list.IsDisposed)
            {
                return;
            }

            all.HideDropDown();
            all.Checked = AllMuted;
            unmuteAll.Enabled = EnabledPulses.Any(form => form.HoverMuted);
            foreach (var (form, item) in pulses)
            {
                item.Checked = form.HoverMuted;
                item.ShortcutKeyDisplayString = form.HoverMuted ? MuteStatus(form) : "";
                item.HideDropDown();
                if (form.HoverMuted)
                {
                    item.DropDownItems.Clear();
                }
                else if (item.DropDownItems.Count == 0)
                {
                    AddItems(item.DropDown, MuteLengthItems(length => SetMuted([form], length)));
                }
            }

            _menuLayout.Settle(list);
        }

        // A click closes every open menu unless the one it lands in refuses; Refresh then closes just the lengths.
        void KeepListOpen(ToolStripMenuItem item)
        {
            item.DropDown.Closing += (_, args) => args.Cancel = args.CloseReason == ToolStripDropDownCloseReason.ItemClicked;
            item.DropDownItemClicked += (_, _) => list.BeginInvoke(Refresh);
        }

        KeepListOpen(all);
        list.Closing += (_, args) => args.Cancel = args.CloseReason == ToolStripDropDownCloseReason.ItemClicked;
        Refresh();
        return mute;
    }

    private IEnumerable<WidgetForm> EnabledPulses => Forms.Where(form => form.Settings.Enabled);

    private bool AllMuted => EnabledPulses.Any() && EnabledPulses.All(form => form.HoverMuted);

    // Mutes only what is not muted yet, so a pulse muted for an hour keeps its own end.
    private void ToggleAllMuted()
    {
        if (AllMuted)
        {
            SetMuted([.. EnabledPulses], null);
        }
        else
        {
            SetMuted([.. EnabledPulses.Where(form => !form.HoverMuted)], MuteLength.UntilOff);
        }
    }

    private void SetMuted(IReadOnlyList<WidgetForm> forms, MuteLength? length)
    {
        DateTimeOffset? until = length is { } chosen ? StripSettings.MuteEnd(chosen, DateTimeOffset.Now) : null;
        foreach (var form in forms)
        {
            form.SetMuted(until);
        }

        SaveSettings();
        RefreshMutes();
        ShowTabNotices(forms);
        _settingsForm?.Invalidate();
    }

    // Ends the mutes that ran out and waits for the next one; nothing runs while no mute has an end.
    private void RefreshMutes()
    {
        _muteTimer.Stop();
        var now = DateTimeOffset.Now;
        var ended = Forms.Where(form => form.Settings.MutedUntil <= now).ToList();
        foreach (var form in ended)
        {
            form.SetMuted(null);
        }

        if (ended.Count > 0)
        {
            SaveSettings();
            _settingsForm?.Invalidate();
        }

        if (MuteWait(Forms.Select(form => form.Settings.MutedUntil), now) is { } wait)
        {
            _muteTimer.Interval = wait;
            _muteTimer.Start();
        }
    }

    // Milliseconds until the first mute ends, or null when none has an end.
    internal static int? MuteWait(IEnumerable<DateTimeOffset?> ends, DateTimeOffset now) =>
        ends.Min() is { } next && next != StripSettings.MuteForever
            ? (int)Math.Clamp((next - now).TotalMilliseconds + 1, 1, int.MaxValue)
            : null;

    // A timer does not count the time the PC slept, and the clock itself can be moved.
    private void OnMuteClockChanged(object? sender, EventArgs args) => RefreshMutes();

    private void ShowTabNotices(IReadOnlyList<WidgetForm> forms)
    {
        CloseTabNotices();
        foreach (var form in forms.Where(form => form.Visible))
        {
            var end = MuteEndText(form.Settings.MutedUntil, DateTime.Now);
            var text = !form.HoverMuted ? "Hover on" : end.Length == 0 ? "Hover muted" : $"Hover muted {end}";
            var notice = new TabNotice(text, form.HoverMuted, form.ExpectedBounds, form.Settings.DockEdge, form.DockScreen.WorkingArea,
                [.. _tabNotices.Select(other => other.Bounds)], form.DeviceDpi);
            _tabNotices.Add(notice);
            notice.FormClosed += (_, _) => _tabNotices.Remove(notice);
            notice.Show();
        }
    }

    private void CloseTabNotices()
    {
        foreach (var notice in _tabNotices.ToArray())
        {
            notice.Close();
        }
    }

    private List<SettingsRow> MuteRows() =>
    [
        new SectionRow("Mute hover", SettingsIcon.Mute, "Pointing at a muted tab does nothing. Clicks, hotkeys and hold to peek still work."),
        .. Pulses.Where(pulse => pulse.Form.Settings.Enabled).Select(pulse =>
            new MuteRow(pulse.Name, pulse.Form.HoverMuted ? MuteStatus(pulse.Form) : null, [.. MuteLengths.Select(MuteLengthName)],
                index => SetMuted([pulse.Form], MuteLengths[index]), () => SetMuted([pulse.Form], null)))
    ];

    // The order is also placement priority: a later pulse moves aside for an earlier one.
    private (WidgetForm Form, string Name)[] Pulses => _pulses;

    private void ApplyMenuStyle(ContextMenuStrip menu)
    {
        StyleDropDown(menu);
        MenuLayout.MatchMonitor(menu, Cursor.Position);
        // Setting RenderMode instead keeps the old renderer stored, and WinForms then ignores setting that same renderer
        // again.
        menu.Renderer = _settings.MenuStyle == MenuStyle.Dark ? _darkMenuRenderer : _windowsMenuRenderer;
    }

    private void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }

        _settingsDrives = TelemetryService.DriveNames();
        _settingsMonitors = MonitorTiles();
        if (_launcherSettings.Enabled)
        {
            LauncherForm.RefreshEntries();
        }

        _kofiThanked = false;
        _kofiOpacity = 1;
        RefreshStartupState();
        RefreshCliAvailability();
        _notesSkillInstalled = NotesAgentSkill.IsInstalled();
        _settingsForm = new SettingsForm(BuildSettingsPages, _trayIcon)
        {
            LauncherDrop = (targets, at) => AddLauncherEntries([.. targets.Select(target => (target, LauncherTargets.DefaultName(target)))], at)
        };
        _settingsForm.Activated += (_, _) =>
        {
            _notesSkillInstalled = NotesAgentSkill.IsInstalled();
            RefreshCliAvailability();
            RefreshVersions();
        };
        _settingsForm.Deactivate += (_, _) => StopHotkeyRecording();
        _settingsForm.FormClosed += (_, _) => StopHotkeyRecording();
        _settingsForm.SoundRequested += PlaySound;
        _settingsForm.VisibleChanged += (_, _) => UpdateSoundHold();
        _settingsForm.FormClosed += (_, _) => UpdateSoundHold();
        _settingsForm.FormClosed += (_, _) => StopKofiTimer();
        _settingsForm.Show();
        _settingsForm.Activate();
        RefreshVersions();
    }

    internal void SaveSettingsPreview(string path, string page, string? sampleStatusLine)
    {
        _sampleStatusLine = sampleStatusLine;
        if (sampleStatusLine is not null)
        {
            _setup = CliSetupStatus.Sample;
            _versions.SetPreview(QuotaProvider.Claude, _setup.Claude!, "2.1.310", "2.1.323");
        }
        _settingsDrives = sampleStatusLine is null
            ? TelemetryService.DriveNames()
            : TelemetrySnapshot.Sample.Drives.Select(drive => drive.Name).ToList();
        _settingsMonitors = sampleStatusLine is null ? MonitorTiles() : [.. SampleMonitors];
        if (sampleStatusLine is null)
        {
            RefreshStartupState();
            _notesSkillInstalled = NotesAgentSkill.IsInstalled();
        }
        using var form = new SettingsForm(BuildSettingsPages, _trayIcon);
        form.SavePreview(path, page);
    }

    private IReadOnlyList<SettingsPage> BuildSettingsPages()
    {
        List<SettingsRow> general =
        [
            new SectionRow("Pulses", SettingsIcon.HiddenTab),
            .. Pulses.Select(pulse => PulseSwitch(pulse.Form, pulse.Name)),
            .. EnabledPulses.Any() ? MuteRows() : [],
            new SectionRow("Startup and updates", SettingsIcon.Power),
            new ToggleRow("Start with Windows", () => _startWithWindows, SetStartWithWindows,
                _startupOtherCopy ? "Starts a copy in another folder. Turn off and on to use this one." : "Adds NeonMon to your Startup folder."),
            new ToggleRow("Check for updates", () => _settings.CheckForUpdates, SetCheckForUpdates,
                "Asks GitHub once a day. Nothing is downloaded."),
            new SectionRow("Behaviour", SettingsIcon.Window),
            new ChoiceRow("Over fullscreen apps", ["Stay on top", "Hide"], () => (int)_settings.Fullscreen,
                index => SetFullscreenBehavior((FullscreenBehavior)index)),
            new ChoiceRow("Menu style", ["Windows", "NeonMon dark"], () => (int)_settings.MenuStyle, SetMenuStyle, "Right-click and tray menus."),
            new ChoiceRow("Tooltip size", ["Small", "Medium", "Large"], () => (int)_settings.TooltipSize, index =>
            {
                _settings.TooltipSize = (TooltipSize)index;
                WidgetForm.TooltipSize = _settings.TooltipSize;
                SaveSettings();
            }, "Text shown when you point at a pulse's buttons and values."),
            new SectionRow("Advanced", SettingsIcon.Code),
            new ToggleRow("HTML bridge", () => _settings.HtmlBridgeEnabled, _ => ToggleBridge(), "Local JSON for your own dashboards.")
            {
                Value = $"127.0.0.1:{_settings.HtmlBridgePort}"
            }
        ];

        return
        [
            new SettingsPage("General", general) { Icon = SettingsIcon.General },
            new SettingsPage("Hotkeys", HotkeyRows()) { Icon = SettingsIcon.Hotkeys },
            new SettingsPage("Audio", AudioRows()) { Icon = SettingsIcon.Audio },
            .. PulsePages(SystemForm,
                new SettingsPage("Display", SystemDisplayRows())),
            .. PulsePages(QuotaForm,
                new SettingsPage("Providers", ProviderRows()),
                new SettingsPage("Display", QuotaDisplayRows()),
                new SettingsPage("Min-max", MinMaxRows()),
                new SettingsPage("Setup", SetupRows()) { Intro = "NeonMon opens a terminal you can watch. Nothing installs in the background." }),
            .. PulsePages(LauncherForm, new SettingsPage("Entries", LauncherRows())),
            .. PulsePages(NotesForm, new SettingsPage("Notes", NotesRows())),
            .. PulsePages(FocusForm, new SettingsPage("Board", FocusRows())),
            new SettingsPage(SettingsForm.SupportTitle, SupportRows()) { Icon = SettingsIcon.Support }
        ];
    }

    // The pages code and the render command open by name.
    internal bool SelfTestSettingsPages()
    {
        var pages = BuildSettingsPages();
        bool Has(string group, string title) => pages.Any(page => page.Group == group && page.Title == title);
        return Has("Quota pulse", "Setup") == QuotaForm.Settings.Enabled
            && Has("Focus pulse", "Board") == FocusForm.Settings.Enabled
            && Pulses.All(pulse => Has(pulse.Name, "Layout"))
            && pages.All(page => page.Icon != SettingsIcon.None)
            && pages.Select(page => (page.Group, page.Title)).Distinct().Count() == pages.Count;
    }

    // The set the Entries page lists: Always, or a profile's id. Until one is picked it follows the active profile.
    private string? _launcherSettingsSet;
    private bool _launcherSettingsSetChosen;

    private bool LauncherSetIsAlways => _launcherSettingsSetChosen && _launcherSettingsSet is null;

    private LauncherProfile? LauncherSetProfile => LauncherSetIsAlways ? null
        : _launcherSettings.Profiles.FirstOrDefault(profile => profile.Id == _launcherSettingsSet) ?? _launcherSettings.CurrentProfile;

    private string LauncherSetName => LauncherSetIsAlways ? "Always" : LauncherSetProfile?.Name ?? "";

    private List<LauncherEntry> LauncherSetEntries => LauncherSetIsAlways ? _launcherSettings.AlwaysEntries() : _launcherSettings.ProfileEntries(LauncherSetProfile);

    private List<string> LauncherSetIds => LauncherSetIsAlways ? _launcherSettings.Always : LauncherSetProfile?.Entries ?? [];

    private void SelectLauncherSet(string? profile)
    {
        _launcherSettingsSet = profile;
        _launcherSettingsSetChosen = true;
        _settingsForm?.Invalidate();
    }

    private List<SettingsRow> LauncherRows()
    {
        var size = _launcherSettings.Size;
        var always = LauncherSetIsAlways;
        var entries = LauncherSetEntries;
        var shown = LauncherSettings.ShownCapacity(size, always);
        var capacity = LauncherSettings.SetCapacity(always);
        var peek = _launcherSettings.PeekEntries(LauncherSetProfile);
        var sets = new List<LauncherSetPill> { new("Always", LauncherProfileColor(null), _launcherSettings.Always.Count, always, () => SelectLauncherSet(null)) };
        sets.AddRange(_launcherSettings.Profiles.Select(profile => new LauncherSetPill(profile.Name, LauncherProfileColor(profile), profile.Entries.Count,
            !always && profile == LauncherSetProfile, () => SelectLauncherSet(profile.Id))));
        var rows = new List<SettingsRow>
        {
            new LauncherSetsRow(sets, _launcherSettings.Profiles.Count < LauncherSettings.MaxProfiles ? AddLauncherProfile : null),
            new LauncherHeaderRow(LauncherSetName, $"{entries.Count}/{capacity}", entries.Count > shown ? $"{size} shows {shown}" : null)
        };
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            rows.Add(new LauncherEntryRow(entry.Name, entry.Target, LauncherForm.IconOf(entry), peek.Contains(entry), LauncherForm.IsMissing(entry),
                i >= shown ? $"Not shown on {size}" : null, () => RenameLauncherEntry(entry), () => RemoveLauncherEntry(entry),
                to => MoveLauncherEntry(entry, to), i == shown ? $"{size} shows {shown}, switch to {LauncherSizeToShow(entries.Count, always)} to see all" : null,
                () => ShowLauncherEntryIn(entry)));
        }

        rows.AddRange(
        [
            new LauncherAddRow("Add a file or app", "Browse…", () => BrowseLauncherEntry(folder: false), TopGap: true),
            new LauncherAddRow("Add a folder", "Browse…", () => BrowseLauncherEntry(folder: true)),
            new LauncherAddRow("Add a web or app link", "Add link…", AddLauncherLink)
        ]);
        return rows;
    }

    private static Color LauncherProfileColor(LauncherProfile? profile) => profile is null ? Color.FromArgb(49, 247, 210) : NotesPulseForm.TagColor(profile.Color);

    private static WidgetSize LauncherSizeToShow(int count, bool always) =>
        new[] { WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large }.First(size => LauncherSettings.ShownCapacity(size, always) >= count || size == WidgetSize.Large);

    private void AddLauncherProfile()
    {
        if (_launcherSettings.AddProfile() is { } added)
        {
            UpdateLauncher(() => SelectLauncherSet(added.Id));
        }
    }

    // Settings, the pulse and the hotkey change the same sets, so every change saves and redraws the pulse and the page.
    private void UpdateLauncher(Action change)
    {
        change();
        _launcherSettings.Normalize();
        SaveSettings();
        LauncherForm.RefreshEntries();
        LauncherForm.AnimateToLayout();
        ArrangePulses();
        ApplyLauncherHotkey();
        LauncherForm.Invalidate();
        _settingsForm?.Invalidate();
    }

    private int LauncherRoom => LauncherSettings.SetCapacity(LauncherSetIsAlways) - LauncherSetIds.Count;

    private bool LauncherHasRoom()
    {
        if (LauncherRoom > 0)
        {
            return true;
        }

        ShowNotice($"{LauncherSetName} is full: {LauncherSettings.SetCapacity(LauncherSetIsAlways)} entries. Remove some to add more.");
        return false;
    }

    private void AddLauncherEntry(string target, string name) => AddLauncherEntries([(target, name)], int.MaxValue);

    // Adds to the set the page shows. A target the launcher already has elsewhere is listed again rather than copied.
    // Add works on the active profile, so the page's profile stands in for it during the call.
    private void AddLauncherEntries(IReadOnlyList<(string Target, string Name)> items, int at)
    {
        var always = LauncherSetIsAlways;
        var setProfile = LauncherSetProfile;
        var active = _launcherSettings.ActiveProfile;
        var outcomes = new List<LauncherAdd>();
        UpdateLauncher(() =>
        {
            if (!always && setProfile is not null)
            {
                _launcherSettings.ActiveProfile = setProfile.Id;
            }

            foreach (var (path, name) in items)
            {
                outcomes.Add(_launcherSettings.Add(path, name, always, at == int.MaxValue ? int.MaxValue : at++));
            }

            _launcherSettings.ActiveProfile = active;
        });
        var added = outcomes.Count(outcome => outcome == LauncherAdd.Added);
        var full = outcomes.Count(outcome => outcome == LauncherAdd.Full);
        if (added == 0)
        {
            ShowNotice(full > 0 ? $"{LauncherSetName} is full: {LauncherSettings.SetCapacity(always)} entries. Remove some to add more."
                : items.Count == 1 ? $"{items[0].Name} is already here." : "These are already here.");
        }
        else if (full > 0)
        {
            ShowNotice($"Added {added} of {items.Count}; {LauncherSetName} holds {LauncherSettings.SetCapacity(always)} at most.");
        }
        else if (added < items.Count)
        {
            ShowNotice($"Added {added}; {items.Count - added} already here.");
        }
    }

    private void BrowseLauncherEntry(bool folder)
    {
        if (!LauncherHasRoom())
        {
            return;
        }

        var picked = folder ? PickLauncherFolder(_settingsForm, "Add a folder to the launcher") : PickLauncherFile(_settingsForm, "Add to the launcher");
        if (picked is var (target, name))
        {
            AddLauncherEntry(target, name);
        }
    }

    private static (string Target, string Name)? PickLauncherFolder(IWin32Window? owner, string title)
    {
        using var picker = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
        return picker.ShowDialog(owner) == DialogResult.OK && LauncherTargets.TryNormalize(picker.SelectedPath, out var target)
            ? (target, LauncherTargets.DefaultName(target)) : null;
    }

    private static (string Target, string Name)? PickLauncherFile(IWin32Window? owner, string title)
    {
        using var dialog = new OpenFileDialog { Title = title, DereferenceLinks = false, Filter = "All files|*.*" };
        return dialog.ShowDialog(owner) == DialogResult.OK && LauncherTargets.TryNormalize(dialog.FileName, out var file)
            ? (file, LauncherTargets.DefaultName(file)) : null;
    }

    private (string Target, string Name)? PickLauncherLink(IWin32Window? owner, string title)
    {
        // WinForms sets the owner after creating the window, so a dialog over a topmost pulse would open below it.
        using var dialog = new LauncherLinkDialog(title, "", "", _trayIcon) { TopMost = owner is WidgetForm };
        return dialog.ShowDialog(owner) == DialogResult.OK ? (dialog.Target, dialog.EntryName) : null;
    }

    private void AddLauncherLink()
    {
        if (!LauncherHasRoom())
        {
            return;
        }

        if (PickLauncherLink(_settingsForm, "Add a link") is var (target, name))
        {
            AddLauncherEntry(target, name);
        }
    }

    private void RenameLauncherEntry(LauncherEntry entry)
    {
        using var dialog = new LauncherLinkDialog("Rename", null, entry.Name, _trayIcon);
        if (dialog.ShowDialog(_settingsForm) == DialogResult.OK)
        {
            UpdateLauncher(() => entry.Name = dialog.EntryName);
        }
    }

    // Takes the entry out of the page's set; it leaves the launcher only when no other set lists it.
    private void RemoveLauncherEntry(LauncherEntry entry) => UpdateLauncher(() =>
    {
        var last = _launcherSettings.Memberships(entry.Id) <= 1;
        _launcherSettings.ShowIn(entry.Id, LauncherSetIsAlways ? null : LauncherSetProfile?.Id, false);
        if (last)
        {
            _launcherSettings.Entries.Remove(entry);
        }
    });

    private void MoveLauncherEntry(LauncherEntry entry, int to)
    {
        var ids = LauncherSetIds;
        var from = ids.IndexOf(entry.Id);
        if (from < 0 || from == to)
        {
            return;
        }

        UpdateLauncher(() =>
        {
            ids.RemoveAt(from);
            ids.Insert(Math.Clamp(to, 0, ids.Count), entry.Id);
        });
    }

    // Show in… on a row: the same checklist as the tile menu, at the pointer.
    private void ShowLauncherEntryIn(LauncherEntry entry)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = true, ShowCheckMargin = true };
        ApplyMenuStyle(menu);
        var sets = new List<(string Name, Color Color, string? Profile, bool Shown)> { ("Always", LauncherProfileColor(null), null, _launcherSettings.Always.Contains(entry.Id)) };
        sets.AddRange(_launcherSettings.Profiles.Select(profile => (profile.Name, LauncherProfileColor(profile), (string?)profile.Id, profile.Entries.Contains(entry.Id))));
        foreach (var (name, color, profile, shown) in sets)
        {
            menu.Items.Add(MenuLayout.WithDot(new ToolStripMenuItem(name, null, (_, _) => SetLauncherEntryShownIn(entry, profile, !shown)) { Checked = shown }, color));
            if (profile is null)
            {
                menu.Items.Add(new ToolStripSeparator());
            }
        }

        menu.Closed += (_, _) => _settingsForm?.BeginInvoke(menu.Dispose);
        menu.Show(Cursor.Position);
    }

    private void SetLauncherEntryShownIn(LauncherEntry entry, string? profile, bool show)
    {
        if (!show && _launcherSettings.Memberships(entry.Id) <= 1)
        {
            RemoveLauncherEntry(entry);
            return;
        }

        var ok = true;
        UpdateLauncher(() => ok = _launcherSettings.ShowIn(entry.Id, profile, show));
        if (!ok)
        {
            var name = profile is null ? "Always" : _launcherSettings.Profiles.First(other => other.Id == profile).Name;
            ShowNotice($"{name} is full: {LauncherSettings.SetCapacity(profile is null)} entries. Remove some to add more.");
        }
    }

    // count repeats the sample tiles under new targets, so renders can show an empty, short or overflowing launcher.
    // The ten default tiles become four Always entries and the Work, Gaming, Home and Travel profiles of the mockup;
    // other counts put four in Always and the rest in Work.
    internal void UseLauncherSample(int count = 10, string? profile = null)
    {
        _launcherSettings.Enabled = true;
        var sample = LauncherTile.Sample();
        LauncherForm.UseSample([.. Enumerable.Range(0, count).Select(i => i < sample.Count ? sample[i]
            : sample[i % sample.Count] with { Target = $"{sample[i % sample.Count].Target}#{i}" })]);
        var ids = _launcherSettings.Entries.Select(entry => entry.Id).ToList();
        List<string> Pick(params int[] indexes) => [.. indexes.Where(index => index < ids.Count).Select(index => ids[index])];
        var tenTiles = count == sample.Count;
        _launcherSettings.Always = tenTiles ? Pick(0, 1, 5, 4) : [.. ids.Take(4)];
        _launcherSettings.Profiles =
        [
            new() { Name = "Work", Color = NoteColor.Amber, Entries = tenTiles ? Pick(2, 3, 8, 9, 6) : [.. ids.Skip(4)] },
            new() { Name = "Gaming", Color = NoteColor.Violet, Entries = tenTiles ? Pick(7) : [] },
            new() { Name = "Home", Color = NoteColor.Blue, Entries = tenTiles ? Pick(7, 9) : [] },
            new() { Name = "Travel", Color = NoteColor.Yellow }
        ];
        _launcherSettings.ActiveProfile = (_launcherSettings.Profiles.FirstOrDefault(p => p.Name.Equals(profile, StringComparison.OrdinalIgnoreCase))
            ?? _launcherSettings.Profiles[0]).Id;
        LauncherForm.RefreshEntries();
    }

    private List<SettingsRow> AudioRows() =>
    [
        new SectionRow("Sound", SettingsIcon.Audio),
        new ToggleRow("Interaction sounds", () => Audio.Enabled, SetSoundsEnabled,
            "Short sounds that echo what you see. Off means no audio work at all."),
        .. Audio.Enabled
            ? (SettingsRow[])
            [
                new ChoiceRow("Volume", [.. AudioSettings.VolumeChoices.Select(volume => $"{volume}%")],
                    () => Array.IndexOf(AudioSettings.VolumeChoices, Audio.EffectiveVolume),
                    index => UpdateAudio(() => Audio.Volume = AudioSettings.VolumeChoices[index]),
                    "Follows the Windows volume and NeonMon's slider in the volume mixer."),
                new SectionRow("Play a sound for", SettingsIcon.Bell),
                new ToggleRow("Hovering a button", () => Audio.Hover, on => UpdateAudio(() => Audio.Hover = on),
                    "Once per new button, with a short cooldown."),
                new ToggleRow("Clicking", () => Audio.Click, on => UpdateAudio(() => Audio.Click = on)),
                new ToggleRow("Peeking", () => Audio.Peek, on => UpdateAudio(() => Audio.Peek = on, on ? SoundCue.Peek : null),
                    "When a pulse peeks out and tucks back in."),
                new ToggleRow("Opening and hiding a pulse", () => Audio.Reveal, on => UpdateAudio(() => Audio.Reveal = on, on ? SoundCue.Open : null)),
                new ToggleRow("Success and failure", () => Audio.Results, on => UpdateAudio(() => Audio.Results = on, on ? SoundCue.Success : null),
                    "CLI launched, or an action that could not run.")
            ]
            : []
    ];

    private void SetSoundsEnabled(bool enabled)
    {
        UpdateAudio(() => Audio.Enabled = enabled);
        if (!enabled)
        {
            _sounds.Release();
        }
    }

    private void UpdateAudio(Action change, SoundCue? preview = null)
    {
        change();
        SaveSettings();
        UpdateSoundHold();
        if (preview is { } cue)
        {
            _sounds.Play(cue, preview: true);
        }
    }

    // Focus is labelled beta in Settings until its guide and docs are out.
    private ToggleRow PulseSwitch(WidgetForm form, string label) =>
        new(label, () => form.Settings.Enabled, on => SetPulseEnabled(form, on)) { Beta = ReferenceEquals(form, FocusForm) };

    // Every pulse starts with Layout; a turned-off pulse keeps only its switch.
    private SettingsIcon PulseIcon(WidgetForm form) =>
        ReferenceEquals(form, SystemForm) ? SettingsIcon.System
        : ReferenceEquals(form, QuotaForm) ? SettingsIcon.Quota
        : ReferenceEquals(form, LauncherForm) ? SettingsIcon.Launcher
        : ReferenceEquals(form, NotesForm) ? SettingsIcon.Notes
        : SettingsIcon.Focus;

    private IEnumerable<SettingsPage> PulsePages(WidgetForm form, params SettingsPage[] pages)
    {
        var icon = PulseIcon(form);
        var name = Pulses.First(pulse => pulse.Form == form).Name;
        var on = form.Settings.Enabled;
        var toggle = PulseSwitch(form, "Show this pulse");
        SettingsPage[] shown = on ? [new SettingsPage("Layout", LayoutRows(form)), .. pages] : [new SettingsPage("Layout", [])];
        return shown.Select(page => page with { Group = name, Icon = icon, Switch = toggle, Beta = toggle.Beta });
    }

    private List<SettingsRow> QuotaDisplayRows() =>
    [
        new SectionRow("Values", SettingsIcon.Values),
        new ChoiceRow("Show quota as", ["Remaining", "Used"], () => (int)_quotaSettings.Display, index => SetQuotaDisplay((QuotaDisplay)index)),
        new SectionRow("Hidden tab", SettingsIcon.HiddenTab),
        new ChoiceRow("Tab lines", ["Two lines", "One line", "Beads"], () => (int)_quotaSettings.HiddenTab, index => SetHiddenTab((HiddenTabStyle)index),
            _quotaSettings.HiddenTab == HiddenTabStyle.Beads
                ? "Ring: 5-hour. Line below: weekly. From three rows; fewer keep two lines."
                : "Two: weekly outside, 5-hour inside. One: the tighter limit."),
        new SectionRow("Peek", SettingsIcon.Peek),
        new ToggleRow("Reset time when low", () => _quotaSettings.PeekResetWhenLow, SetPeekResetWhenLow,
            "Adds the reset time at 10% or less, and always at 0%.")
    ];

    private List<SettingsRow> MinMaxRows() =>
    [
        new SectionRow("Goal", SettingsIcon.Goal, "Treat unused quota as the thing to avoid."),
        new ChoiceRow("Goal", ["Max out", "Off"], () => (int)_quotaSettings.Goal, index => UpdateQuota(() => _quotaSettings.Goal = (MinMaxGoal)index),
            "Off keeps the plain view and leaves Results as history."),
        new ChoiceRow("Maxed means", [.. QuotaSettings.MaxedPercentChoices.Select(percent => $"{percent}%")],
            () => Array.IndexOf(QuotaSettings.MaxedPercentChoices, (int)_quotaSettings.MaxedAt),
            index => UpdateQuota(() => _quotaSettings.MaxedPercent = QuotaSettings.MaxedPercentChoices[index]), "Weekly use that counts as a win."),
        new ChoiceRow("Low-quota colours", ["Warn", "Reward"], () => (int)_quotaSettings.LowQuotaColors,
            index => UpdateQuota(() => _quotaSettings.LowQuotaColors = (LowQuotaColors)index), "Reward turns low quota ice instead of amber and red."),
        new SectionRow("Extras", SettingsIcon.Extras),
        new ToggleRow("Daily quest", () => _quotaSettings.DailyQuest, on => UpdateQuota(() => _quotaSettings.DailyQuest = on),
            "Weekly left ÷ days to reset, set at midnight."),
        new ToggleRow("Quest-done ring", () => _quotaSettings.QuestDoneRing, on => UpdateQuota(() => _quotaSettings.QuestDoneRing = on),
            "Lights the provider dot on the hidden tab for the rest of the day, with up to three rows."),
        new ToggleRow("Results tab", () => _quotaSettings.ResultsTab, on => UpdateQuota(() => _quotaSettings.ResultsTab = on),
            "Quota / Results switch in the header."),
        new ToggleRow("Last-day alert", () => _quotaSettings.WeeklyEndsSoonAlert, on => UpdateQuota(() => _quotaSettings.WeeklyEndsSoonAlert = on),
            "Highlights the last 24 hours of the week while 25% or more is left.")
    ];

    private List<SettingsRow> ProviderRows() =>
    [
        new SectionRow("Claude", SettingsIcon.Claude),
        new ToggleRow("Show Claude", () => _quotaSettings.ShowClaude, on => SetProviderShown(QuotaProvider.Claude, on)),
        StatusLineRow(StatusLineConfig.Claude, ClaudeStatuslineReader.FilePath, "Claude Code sends limits through its status line. Needs Node.js."),
        new ToggleRow("Live endpoint fallback", () => _quotaSettings.ClaudeEndpointFallback, SetClaudeEndpointFallback,
            "Uses your CLI sign-in when status line data is stale. Never calls a model."),
        ActiveRefreshRow(QuotaProvider.Claude, "Endpoint reads while Claude is in use. Idle: every 45 min."),
        new ActionRow("CLI folder", () => _quotaSettings.ClaudeCliDirectory, "Browse", () => ChooseCliFolder(QuotaProvider.Claude)),
        new SectionRow("Codex", SettingsIcon.Codex),
        new ToggleRow("Show Codex", () => _quotaSettings.ShowCodex, on => SetProviderShown(QuotaProvider.Codex, on)),
        ActiveRefreshRow(QuotaProvider.Codex, "Limit reads while Codex is in use. Idle: every 45 min."),
        new ActionRow("CLI folder", () => _quotaSettings.CodexCliDirectory, "Browse", () => ChooseCliFolder(QuotaProvider.Codex)),
        new SectionRow("Antigravity", SettingsIcon.Antigravity),
        new ToggleRow("Show Gemini limit", () => _quotaSettings.ShowGemini, on => SetProviderShown(QuotaProvider.Gemini, on)),
        new ToggleRow("Show Claude and GPT limit", () => _quotaSettings.ShowClaudeGpt, on => SetProviderShown(QuotaProvider.ClaudeGpt, on),
            "Antigravity's own second limit, shared by its Claude and GPT models."),
        StatusLineRow(StatusLineConfig.Antigravity, AntigravityStatuslineReader.FilePath,
            "The agy CLI sends limits while you use it. NeonMon never starts agy itself."),
        new ActionRow("CLI folder", () => _quotaSettings.AntigravityCliDirectory, "Browse", () => ChooseCliFolder(QuotaProvider.Gemini))
    ];

    private ActionRow StatusLineRow(StatusLineConfig config, string dataPath, string hint) =>
        new("Status line data", () => StatusLineAge(dataPath), "Copy setting", () => CopyStatusLineSetting(config), hint) { Copied = _copied == config.Name };

    private bool ShowsAntigravity => _quotaSettings.ShowGemini || _quotaSettings.ShowClaudeGpt;

    // What was copied last, shown on its own button for a moment.
    private string? _copied;
    private System.Windows.Forms.Timer? _copiedTimer;

    private void ShowCopied(string what)
    {
        _copied = what;
        _copiedTimer?.Dispose();
        _copiedTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        _copiedTimer.Tick += (_, _) =>
        {
            _copiedTimer?.Dispose();
            _copiedTimer = null;
            _copied = null;
            _settingsForm?.Invalidate();
        };
        _copiedTimer.Start();
        _settingsForm?.Invalidate();
    }

    private static readonly Image CoffeeIcon = LoadAsset("coffee.png");
    private static readonly Image RelievedIcon = LoadAsset("emoji-relieved.png");
    private static readonly Image ThinkingIcon = LoadAsset("emoji-thinking.png");
    private static readonly Image UpsideDownIcon = LoadAsset("emoji-upside-down.png");

    private static Image LoadAsset(string name)
    {
        using var stream = typeof(NeonMonContext).Assembly.GetManifestResourceStream($"NeonMon.Assets.{name}")!;
        return Image.FromStream(new MemoryStream(ReadAll(stream)));
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private const string RepositoryUrl = UpdateChecker.RepositoryUrl;

    // Runs on the checker's thread. The tray notice shows once per version; the menu entry, tooltip and Version
    // row stay until the user updates.
    private void OnUpdateChecked(AvailableUpdate? update, bool announce)
    {
        if (!SystemForm.IsHandleCreated || SystemForm.IsDisposed)
        {
            return;
        }

        SystemForm.BeginInvoke(() =>
        {
            ShowUpdateMarker();
            _settingsForm?.Invalidate();
            if (update is not null && announce && _settings.CheckForUpdates)
            {
                _noticeUrl = update.PageUrl;
                _tray.ShowBalloonTip(8000, "NeonMon", $"Version {update.Version} is available. Click to open the release page.", ToolTipIcon.Info);
            }
        });
    }

    private void ShowUpdateMarker() => _tray.Text = _updates.Available is null ? "NeonMon" : "NeonMon · update available";

    private void SetCheckForUpdates(bool on)
    {
        _settings.CheckForUpdates = on;
        SaveSettings();
        _updates.Wake();
        ShowUpdateMarker();
    }

    private List<SettingsRow> SupportRows()
    {
        var version = Application.ProductVersion.Split('+')[0];
        var update = _updates.Available;
        return
        [
            new CardRow("Help", SettingsIcon.Help,
            [
                new CardLine("Report a problem", $"Opens a short form. {ReportHotkeyText} works anywhere.", "Report", OpenReportFromSettings)
                {
                    Bug = true,
                    Primary = true
                },
                new CardLine("Offer to report crashes", "Asks at the next start. Nothing is sent by itself.", "", () => SetOfferCrashReports(!_settings.OfferCrashReports))
                {
                    On = _settings.OfferCrashReports
                }
            ]),
            new CardRow("Support NeonMon", SettingsIcon.Support,
            [
                (_kofiThanked
                    ? new CardLine("Thanks for stopping by", "Every cappuccino goes into the next release.", "ko-fi.com/awedev", OpenKofi) { TitleIcon = CoffeeIcon }
                    : new CardLine("Buy me a cappuccino", "Heyy, NeonMon stays free. If it saved you time, a coffee would help the next release", "ko-fi.com/awedev", OpenKofi)
                    {
                        HintIcon = RelievedIcon
                    }) with { Icon = CoffeeIcon, Bold = true, Shine = true, HintLines = 2, Opacity = _kofiOpacity }
            ]),
            new CardRow("Project", SettingsIcon.Project,
            [
                new CardLine("Version", update is null ? version : $"{version}, {update.Version} available", update is null ? "Release notes" : "Get update",
                    () => OpenUrl(update?.PageUrl ?? UpdateChecker.ReleasesPage)),
                new CardLine("Source code", "GitHub", "Open", () => OpenUrl(RepositoryUrl)),
                // Only the installer puts an uninstaller next to NeonMon.exe; zip copies have none.
                .. File.Exists(UninstallerPath)
                    ? [new CardLine("Uninstall", "Opens the Windows uninstaller. It asks whether to keep your settings.", "Uninstall", StartUninstaller)]
                    : Array.Empty<CardLine>()
            ])
        ];
    }

    private void OpenKofi()
    {
        OpenUrl("https://ko-fi.com/awedev");
        _kofiTimer?.Dispose();
        _kofiTimer = new System.Windows.Forms.Timer { Interval = KofiThanksMs };
        _kofiTimer.Tick += (_, _) =>
        {
            StopKofiTimer();
            ShowKofi(thanked: false);
        };
        _kofiTimer.Start();
        ShowKofi(thanked: true);
    }

    private const int KofiThanksMs = 60_000;

    private void StopKofiTimer()
    {
        _kofiTimer?.Dispose();
        _kofiTimer = null;
    }

    // The old text fades out, then the new one fades in.
    private void ShowKofi(bool thanked)
    {
        if (_kofiThanked == thanked || _settingsForm is not { IsDisposed: false } settings)
        {
            return;
        }

        Motion.Run(settings, 400, progress =>
        {
            if (progress >= 0.5f)
            {
                _kofiThanked = thanked;
            }

            _kofiOpacity = Math.Abs(2 * progress - 1);
            settings.Invalidate();
        });
    }

    private void OpenReportFromSettings() => OpenReport(DiagnosticReport.Build(DiagnosticInputs("settings")), -1, DateTime.Now);

    private static string UninstallerPath => Path.Combine(AppContext.BaseDirectory, "unins000.exe");

    // The uninstaller asks for confirmation and closes NeonMon itself.
    private void StartUninstaller()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(UninstallerPath) { UseShellExecute = true });
        }
        catch
        {
            ShowNotice("Could not start the uninstaller.");
        }
    }

    private void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            ShowNotice("Could not open the browser.");
        }
    }

    private static List<MonitorTile> MonitorTiles()
    {
        var remote = MonitorIdentity.IsRemoteSession;
        return [.. MonitorIdentity.Ordered().Select(screen => new MonitorTile(screen.Bounds, MonitorName(screen, remote), screen.Primary, screen))];
    }

    private static string MonitorName(Screen screen, bool remote) => MonitorIdentity.FriendlyName(screen) ?? (remote ? "Remote" : "Monitor");

    private List<SettingsRow> LayoutRows(WidgetForm form)
    {
        var monitors = _settingsMonitors;
        return
        [
            new SectionRow("Placement", SettingsIcon.Monitor),
            new ChoiceRow("Size", [.. form.SizeChoices.Select(form.SizeLabel)], () => Math.Max(0, IndexOf(form.SizeChoices, form.Settings.Size)),
                index => form.SetWidgetSize(form.SizeChoices[index])),
            new ChoiceRow("Dock edge", ["Top", "Bottom", "Left", "Right"], () => (int)form.Settings.DockEdge,
                index => form.SetDockEdge((DockEdge)index)),
            new MonitorMapRow("Monitor", monitors, () => form.Settings.FollowMouse,
                () => monitors.FindIndex(tile => tile.Screen?.DeviceName == form.DockScreen.DeviceName) is var index and >= 0
                    ? index
                    : monitors.FindIndex(tile => tile.Primary),
                () => form.Settings.DockEdge, () => form.Settings.DockOffset, form.SetFollowMouse,
                index =>
                {
                    if (monitors[index].Screen is { } screen)
                    {
                        form.SetMonitor(screen);
                    }
                }),
            new ToggleRow("Keep open", () => form.Settings.KeepOpen, form.SetKeepOpen),
            new SectionRow("Look", SettingsIcon.Look),
            OpacityRow(form, "Tab opacity", StripSettings.HiddenOpacityChoices, settings => settings.HiddenOpacity,
                (settings, value) => settings.HiddenOpacity = value, "The whole hidden tab."),
            OpacityRow(form, "Background opacity", StripSettings.BackgroundOpacityChoices, settings => settings.BackgroundOpacity,
                (settings, value) => settings.BackgroundOpacity = value, "Peek and open. Text and bars stay solid."),
            .. ReferenceEquals(form, LauncherForm)
                ? [new ChoiceRow("Tile labels", ["Always", "Tooltip only"], () => _launcherSettings.TileLabels ? 0 : 1,
                    index => UpdateLauncher(() => _launcherSettings.TileLabels = index == 0), "Tooltip only uses smaller tiles.")]
                : Array.Empty<SettingsRow>()
        ];
    }

    private ChoiceRow OpacityRow(WidgetForm form, string label, int[] choices, Func<StripSettings, int> get,
        Action<StripSettings, int> set, string hint) =>
        new(label, [.. choices.Select(percent => $"{percent}%")],
            () => Array.IndexOf(choices, choices.MinBy(choice => Math.Abs(choice - get(form.Settings)))),
            index =>
            {
                set(form.Settings, choices[index]);
                SaveSettings();
                form.Invalidate();
            },
            hint);

    private List<SettingsRow> SystemDisplayRows()
    {
        var chosen = _settings.PeekDrives ?? [TelemetryService.SystemDrive];
        var drives = _settingsDrives.Union(chosen, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        return
        [
            new SectionRow("Hidden tab", SettingsIcon.HiddenTab, "Up to two. The first one you pick is the inner line."),
            HiddenMetricRow("CPU load", HiddenMetric.Cpu),
            HiddenMetricRow("GPU load", HiddenMetric.Gpu),
            HiddenMetricRow("Memory", HiddenMetric.Memory),
            HiddenMetricRow($"Drive {TelemetryService.SystemDrive} used", HiddenMetric.Drive),
            new ChoiceRow("Average over", [.. AppSettings.HiddenMetricSecondsChoices.Select(seconds => $"{seconds} s")],
                () => Math.Max(0, Array.IndexOf(AppSettings.HiddenMetricSecondsChoices, _settings.HiddenMetricSeconds)),
                index => SetHiddenMetricSeconds(AppSettings.HiddenMetricSecondsChoices[index]),
                "Samples once a second while the tab is hidden."),
            new SectionRow("Peek", SettingsIcon.Peek),
            PeekValueRow("CPU load", PeekValues.Cpu),
            PeekValueRow("CPU temperature", PeekValues.CpuTemperature, "Needs a supported sensor (MSI today)."),
            PeekValueRow("GPU load", PeekValues.Gpu),
            PeekValueRow("GPU temperature", PeekValues.GpuTemperature),
            PeekValueRow("Memory", PeekValues.Memory),
            .. drives.Select(drive => new ToggleRow($"Drive {drive}", () => chosen.Contains(drive, StringComparer.OrdinalIgnoreCase),
                on => SetPeekDrive(drive, on), _settingsDrives.Contains(drive, StringComparer.OrdinalIgnoreCase) ? null : "Not found.")),
            PeekValueRow("Uptime", PeekValues.Uptime, "Since the last power-on or wake.")
        ];
    }

    private List<SettingsRow> HotkeyRows() =>
    [
        new SectionRow("Hold to peek", SettingsIcon.Peek, "Hold the keys to show every pulse in Peek. Let go to hide them again."),
        new ToggleRow("Use the hotkey", () => _settings.PeekHotkeyEnabled, SetPeekHotkeyEnabled),
        new ActionRow("Hotkey", () => RecordingPeekHotkey ? "Press the keys…" : PeekHotkeyText, RecordingPeekHotkey ? "Cancel" : "Change",
            () => ToggleHotkeyRecording(HotkeyTarget.Peek), PeekHotkeyHint()),
        .. IsDefaultPeekHotkey
            ? Array.Empty<SettingsRow>()
            : [new ActionRow("Default", () => HotkeyWindow.Describe(AppSettings.DefaultPeekHotkeyModifiers, AppSettings.DefaultPeekHotkeyKey),
                "Reset", ResetPeekHotkey)],
        PulseHotkeySection(NotesForm, "New note", SettingsIcon.NewNote, "Opens the Notes pulse with a new note, from any app."),
        new ToggleRow("Use the hotkey", () => _notesSettings.HotkeyEnabled, SetNotesHotkeyEnabled),
        new ActionRow("Hotkey", () => RecordingNotesHotkey ? "Press the keys…" : NotesHotkeyText, RecordingNotesHotkey ? "Cancel" : "Change",
            () => ToggleHotkeyRecording(HotkeyTarget.Notes), NotesHotkeyHint()),
        .. IsDefaultNotesHotkey
            ? Array.Empty<SettingsRow>()
            : [new ActionRow("Default", () => HotkeyWindow.Describe(NotesSettings.DefaultHotkeyModifiers, NotesSettings.DefaultHotkeyKey),
                "Reset", ResetNotesHotkey)],
        PulseHotkeySection(LauncherForm, "Switch profile", SettingsIcon.Switch, "Next profile from any app, with a short peek. Needs two profiles or more."),
        new ToggleRow("Use the hotkey", () => _launcherSettings.HotkeyEnabled, SetLauncherHotkeyEnabled),
        new ActionRow("Hotkey", () => RecordingLauncherHotkey ? "Press the keys…" : LauncherHotkeyText, RecordingLauncherHotkey ? "Cancel" : "Change",
            () => ToggleHotkeyRecording(HotkeyTarget.Launcher), LauncherHotkeyHint()),
        .. IsDefaultLauncherHotkey
            ? Array.Empty<SettingsRow>()
            : [new ActionRow("Default", () => HotkeyWindow.Describe(LauncherSettings.DefaultHotkeyModifiers, LauncherSettings.DefaultHotkeyKey),
                "Reset", ResetLauncherHotkey)],
        new SectionRow("Mute hover", SettingsIcon.Mute, "Mutes every pulse until turned off, or unmutes them when all are muted."),
        new ToggleRow("Use the hotkey", () => _settings.MuteHotkeyEnabled, SetMuteHotkeyEnabled),
        new ActionRow("Hotkey", () => RecordingMuteHotkey ? "Press the keys…" : MuteHotkeyText, RecordingMuteHotkey ? "Cancel" : "Change",
            () => ToggleHotkeyRecording(HotkeyTarget.Mute), MuteHotkeyHint()),
        .. IsDefaultMuteHotkey
            ? Array.Empty<SettingsRow>()
            : [new ActionRow("Default", () => HotkeyWindow.Describe(AppSettings.DefaultMuteHotkeyModifiers, AppSettings.DefaultMuteHotkeyKey),
                "Reset", ResetMuteHotkey)]
    ];

    // A turned-off pulse never holds its keys, so its section is faded and says what to turn on.
    private SectionRow PulseHotkeySection(WidgetForm form, string label, SettingsIcon icon, string hint) => form.Settings.Enabled
        ? new SectionRow(label, icon, hint)
        : new SectionRow(label, icon, $"Turn on {Pulses.First(pulse => pulse.Form == form).Name} to use it.", Dim: true);

    private string PeekHotkeyText => HotkeyWindow.Describe(_settings.PeekHotkeyModifiers, _settings.PeekHotkeyKey);

    private bool IsDefaultPeekHotkey => _settings.PeekHotkeyModifiers == AppSettings.DefaultPeekHotkeyModifiers
        && _settings.PeekHotkeyKey == AppSettings.DefaultPeekHotkeyKey;

    private bool RecordingPeekHotkey => _recordingHotkey && _recordingTarget == HotkeyTarget.Peek;

    private bool RecordingNotesHotkey => _recordingHotkey && _recordingTarget == HotkeyTarget.Notes;

    private bool RecordingLauncherHotkey => _recordingHotkey && _recordingTarget == HotkeyTarget.Launcher;

    private bool RecordingMuteHotkey => _recordingHotkey && _recordingTarget == HotkeyTarget.Mute;

    private string MuteHotkeyText => HotkeyWindow.Describe(_settings.MuteHotkeyModifiers, _settings.MuteHotkeyKey);

    private bool IsDefaultMuteHotkey => _settings.MuteHotkeyModifiers == AppSettings.DefaultMuteHotkeyModifiers
        && _settings.MuteHotkeyKey == AppSettings.DefaultMuteHotkeyKey;

    private string? MuteHotkeyHint() => RecordingMuteHotkey
        ? _hotkeyRecordingHint ?? "Hold Ctrl, Alt, Shift or Win and press a key. Esc cancels."
        : _muteHotkeyTaken ? "Another app already uses these keys. Pick others." : null;

    private void ApplyMuteHotkey()
    {
        _muteHotkeyWindow?.Unregister();
        _muteHotkeyTaken = _muteHotkeyWindow is not null && _settings.MuteHotkeyEnabled && !_recordingHotkey
            && !_muteHotkeyWindow.Register(_settings.MuteHotkeyModifiers, _settings.MuteHotkeyKey);
    }

    private void OnMuteHotkey()
    {
        if (!HideForFullscreen)
        {
            ToggleAllMuted();
        }
    }

    private void SetMuteHotkeyEnabled(bool on)
    {
        _settings.MuteHotkeyEnabled = on;
        SaveSettings();
        ApplyMuteHotkey();
        if (_muteHotkeyTaken)
        {
            ShowNotice($"{MuteHotkeyText} is already used by another app.");
        }
    }

    private void ResetMuteHotkey()
    {
        _settings.MuteHotkeyModifiers = AppSettings.DefaultMuteHotkeyModifiers;
        _settings.MuteHotkeyKey = AppSettings.DefaultMuteHotkeyKey;
        SaveSettings();
        ApplyMuteHotkey();
    }

    private static int IndexOf(IReadOnlyList<WidgetSize> sizes, WidgetSize size)
    {
        for (var i = 0; i < sizes.Count; i++)
        {
            if (sizes[i] == size)
            {
                return i;
            }
        }

        return -1;
    }

    private string? PeekHotkeyHint() => RecordingPeekHotkey
        ? _hotkeyRecordingHint ?? "Hold Ctrl, Alt, Shift or Win and press a key. Esc cancels."
        : _hotkeyTaken ? "Another app already uses these keys. Pick others." : null;

    private void ApplyPeekHotkey()
    {
        _groupReveal.End();
        _hotkeyWindow?.Unregister();
        _hotkeyTaken = false;
        if (_hotkeyWindow is null || !_settings.PeekHotkeyEnabled || _recordingHotkey)
        {
            return;
        }

        _hotkeyTaken = !_hotkeyWindow.Register(_settings.PeekHotkeyModifiers, _settings.PeekHotkeyKey);
    }

    private void OnPeekHotkey()
    {
        if (HideForFullscreen)
        {
            return;
        }

        var modifiers = _settings.PeekHotkeyModifiers;
        var key = _settings.PeekHotkeyKey;
        _groupReveal.Begin(() => HotkeyWindow.IsHeld(modifiers, key));
    }

    private void SetPeekHotkeyEnabled(bool on)
    {
        _settings.PeekHotkeyEnabled = on;
        SaveSettings();
        ApplyPeekHotkey();
        if (_hotkeyTaken)
        {
            ShowNotice($"{PeekHotkeyText} is already used by another app.");
        }
    }

    private void ToggleHotkeyRecording(HotkeyTarget target)
    {
        if (_recordingHotkey)
        {
            var same = _recordingTarget == target;
            StopHotkeyRecording();
            if (same)
            {
                return;
            }
        }

        _recordingHotkey = true;
        _recordingTarget = target;
        _hotkeyRecordingHint = null;
        ApplyPeekHotkey();
        ApplyNotesHotkey();
        ApplyLauncherHotkey();
        ApplyMuteHotkey();
        if (_settingsForm is not null)
        {
            _settingsForm.KeyCapture = CaptureHotkey;
        }
    }

    private void StopHotkeyRecording()
    {
        if (!_recordingHotkey)
        {
            return;
        }

        _recordingHotkey = false;
        if (_settingsForm is not null)
        {
            _settingsForm.KeyCapture = null;
        }

        ApplyPeekHotkey();
        ApplyNotesHotkey();
        ApplyLauncherHotkey();
        ApplyMuteHotkey();
        _settingsForm?.Invalidate();
    }

    // A combination needs a modifier and one other key, so a bare key never stops working in other apps.
    private bool CaptureHotkey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (HotkeyWindow.IsModifierKey(key))
        {
            return true;
        }

        var modifiers = HotkeyModifiers.None;
        if (keyData.HasFlag(Keys.Control)) modifiers |= HotkeyModifiers.Control;
        if (keyData.HasFlag(Keys.Alt)) modifiers |= HotkeyModifiers.Alt;
        if (keyData.HasFlag(Keys.Shift)) modifiers |= HotkeyModifiers.Shift;
        if (HotkeyWindow.WinKeyDown()) modifiers |= HotkeyModifiers.Win;

        if (modifiers == HotkeyModifiers.None)
        {
            if (key == Keys.Escape)
            {
                StopHotkeyRecording();
            }
            else
            {
                _hotkeyRecordingHint = $"{HotkeyWindow.Describe(modifiers, key)} alone would block that key everywhere. Add Ctrl, Alt, Shift or Win.";
            }

            return true;
        }

        switch (_recordingTarget)
        {
            case HotkeyTarget.Notes:
                _notesSettings.HotkeyModifiers = modifiers;
                _notesSettings.HotkeyKey = key;
                break;
            case HotkeyTarget.Launcher:
                _launcherSettings.HotkeyModifiers = modifiers;
                _launcherSettings.HotkeyKey = key;
                break;
            case HotkeyTarget.Mute:
                _settings.MuteHotkeyModifiers = modifiers;
                _settings.MuteHotkeyKey = key;
                break;
            default:
                _settings.PeekHotkeyModifiers = modifiers;
                _settings.PeekHotkeyKey = key;
                break;
        }

        SaveSettings();
        StopHotkeyRecording();
        return true;
    }

    private string NotesHotkeyText => HotkeyWindow.Describe(_notesSettings.HotkeyModifiers, _notesSettings.HotkeyKey);

    private bool IsDefaultNotesHotkey => _notesSettings.HotkeyModifiers == NotesSettings.DefaultHotkeyModifiers
        && _notesSettings.HotkeyKey == NotesSettings.DefaultHotkeyKey;

    private List<SettingsRow> FocusRows() =>
    [
        new SectionRow("Set up", SettingsIcon.SetUp, "No exporter yet? An AI agent can write one for wherever you keep tasks."),
        new ActionRow("AI prompt", () => _copied == FocusPromptCopy ? "Copied. Paste it into your agent." : "For Claude Code or Codex", "Copy", CopyFocusPrompt)
        {
            Copied = _copied == FocusPromptCopy
        },
        new ActionRow("Example", () => FocusForm.Example ? "Showing in the pulse" : "See Focus with sample tasks",
            FocusForm.Example ? "Leave" : "Show", ToggleFocusExample),
        new ActionRow("Guide", () => "How Focus works", "Open", () => OpenUrl(FocusPulseForm.GuideUrl)),
        new SectionRow("Board file", SettingsIcon.File, "Another tool writes focus-board.json in the NeonMon folder; the pulse only reads it."),
        new ActionRow("File", () => File.Exists(FocusForm.BoardPath) ? $"Updated {File.GetLastWriteTime(FocusForm.BoardPath):d MMM HH:mm}" : "Not found yet",
            "Open folder", () => OpenFocusFolder()),
        new SectionRow("Refresh command", SettingsIcon.Refresh, "Runs on the refresh button, and when the board opens on a file older than 15 min."),
        new ActionRow("Command", () => string.IsNullOrWhiteSpace(_focusSettings.RefreshCommand) ? "Not set" : _focusSettings.RefreshCommand!,
            string.IsNullOrWhiteSpace(_focusSettings.RefreshCommand) ? "Paste" : "Clear", SetFocusCommandFromClipboard,
            string.IsNullOrWhiteSpace(_focusSettings.RefreshCommand) ? "Copy the command, then press Paste." : null)
    ];

    private const string FocusPromptCopy = "Focus prompt";

    private void CopyFocusPrompt()
    {
        try
        {
            Clipboard.SetText(FocusSetupPrompt.Text(FocusForm.BoardPath));
            ShowCopied(FocusPromptCopy);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
        }
    }

    private void ToggleFocusExample()
    {
        if (FocusForm.Example)
        {
            FocusForm.LeaveExample();
        }
        else
        {
            FocusForm.ShowExample();
            if (FocusForm.Visible)
            {
                FocusForm.SetRevealState(RevealState.Open);
            }
        }

        _settingsForm?.Invalidate();
    }

    private static void OpenFocusFolder()
    {
        try
        {
            Directory.CreateDirectory(FocusBoardStore.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{FocusBoardStore.Folder}\"") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void SetFocusCommandFromClipboard()
    {
        if (!string.IsNullOrWhiteSpace(_focusSettings.RefreshCommand))
        {
            _focusSettings.RefreshCommand = null;
        }
        else
        {
            string text;
            try
            {
                text = Clipboard.GetText().Trim();
            }
            catch
            {
                text = "";
            }

            if (text.Length == 0 || text.Contains('\n'))
            {
                ShowNotice("Copy a one-line command first.");
                return;
            }

            _focusSettings.RefreshCommand = text;
        }

        SaveSettings();
        _settingsForm?.Invalidate();
    }

    private List<SettingsRow> NotesRows() =>
    [
        new SectionRow("Text", SettingsIcon.Values),
        new ChoiceRow("Text size", ["Small", "Medium", "Large"], () => (int)_notesSettings.TextSize, index =>
        {
            NotesForm.SetTextSize((NoteTextSize)index);
            SaveSettings();
        }, "Your notes in the list, the peek, reading and editing."),
        new SectionRow("Claude Code and Codex", SettingsIcon.Terminal, "Say \"check my notes\" in any project. They only read, never change notes."),
        new ToggleRow("Let them read my notes", () => _notesSkillInstalled, SetNotesSkill,
            "Adds a neonmon-notes skill to .claude\\skills and .agents\\skills."),
        new SectionRow("Export and import", SettingsIcon.Transfer, "Import only adds notes you don't have. It never changes existing ones."),
        new ChoiceRow("Format", ["Markdown folder", "Backup file"], () => _notesAsMarkdown ? 0 : 1, index => _notesAsMarkdown = index == 0,
            _notesAsMarkdown ? "One .md file per note, for Obsidian. Leaves out your manual order." : "One file with everything, for NeonMon only."),
        new ActionRow("Export all notes", () => "", "Export…", () => ExportNotes(_settingsForm, NotesForm.AllNotes(), _notesAsMarkdown), _notesExportText),
        new ActionRow("Import notes", () => "", "Import…", () => ImportNotes(_settingsForm, _notesAsMarkdown), _notesImportText),
        .. NotesForm.CanUndoImport
            ? [new ActionRow("Take out the imported notes", () => "", "Undo", () => _notesImportText = NotesForm.UndoImport())]
            : Array.Empty<SettingsRow>()
    ];

    private bool _notesAsMarkdown = true;
    private string? _notesExportText;
    private string? _notesImportText;

    private ToolStripItem NotesExportItem()
    {
        var notes = NotesForm.NotesToExport();
        var count = NotesForm.SelectedCount;
        var item = NotesTransferItem(count == 0 ? "&Export all notes" : $"&Export {count} selected {(count == 1 ? "note" : "notes")}",
            markdown => ExportNotes(NotesForm, notes, markdown));
        item.Enabled = notes.Count > 0;
        return item;
    }

    private ToolStripItem NotesImportItem() => NotesTransferItem("&Import notes", markdown => ImportNotes(NotesForm, markdown));

    private ToolStripMenuItem NotesTransferItem(string text, Action<bool> run)
    {
        var item = MenuLayout.WithIcon(new ToolStripMenuItem(text), SettingsIcon.Transfer);
        if (item.DropDown is ToolStripDropDownMenu formats)
        {
            formats.ShowImageMargin = false;
        }

        // Posted twice so it runs after the closing menu has handed the focus back, which would take it from the dialog.
        void Run(bool markdown) => NotesForm.BeginInvoke(() => NotesForm.BeginInvoke(() => NotesForm.RunWithDialog(() => run(markdown))));
        item.DropDownItems.Add("&Markdown folder…", null, (_, _) => Run(true));
        item.DropDownItems.Add("&Backup file…", null, (_, _) => Run(false));
        return item;
    }

    private void ExportNotes(IWin32Window? owner, List<Note> notes, bool markdown)
    {
        if (notes.Count == 0)
        {
            _notesExportText = "No notes to export";
            FinishNotesTransfer(false);
            return;
        }

        using var picker = new FolderBrowserDialog
        {
            Description = markdown ? "Where to put the new folder of notes" : "Where to put the backup file",
            UseDescriptionForTitle = true
        };
        if (picker.ShowDialog(owner) != DialogResult.OK)
        {
            return;
        }

        string? path;
        try
        {
            path = markdown ? NotesTransfer.ExportMarkdown(notes, picker.SelectedPath, DateTime.Now)
                : NotesTransfer.ExportBackup(notes, picker.SelectedPath, DateTime.Now);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            path = null;
        }

        _notesExportText = path is null ? "Could not save there" : $"Exported {notes.Count} {(notes.Count == 1 ? "note" : "notes")}";
        NotesForm.ShowResult(_notesExportText);
        FinishNotesTransfer(path is not null);
    }

    private void ImportNotes(IWin32Window? owner, bool markdown)
    {
        List<Note>? notes;
        try
        {
            if (markdown)
            {
                using var picker = new FolderBrowserDialog { Description = "Import the .md files in a folder", UseDescriptionForTitle = true };
                if (picker.ShowDialog(owner) != DialogResult.OK)
                {
                    return;
                }

                notes = NotesTransfer.ReadMarkdown(picker.SelectedPath);
            }
            else
            {
                using var dialog = new OpenFileDialog { Title = "Import a NeonMon notes backup", Filter = "NeonMon notes backup|*.json" };
                if (dialog.ShowDialog(owner) != DialogResult.OK)
                {
                    return;
                }

                notes = NotesTransfer.ReadBackup(dialog.FileName);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            notes = null;
        }

        var ok = false;
        if (notes is null)
        {
            _notesImportText = markdown ? "Could not read that folder" : "That file is not a NeonMon backup";
            NotesForm.ShowResult(_notesImportText);
        }
        else
        {
            (ok, _notesImportText) = NotesForm.Import(notes);
        }

        FinishNotesTransfer(ok);
    }

    private void FinishNotesTransfer(bool ok)
    {
        PlaySound(ok ? SoundCue.Success : SoundCue.Failure);
        _settingsForm?.Invalidate();
    }

    // The pulse's own Undo must also change what Settings shows.
    private void OnNotesImportChanged()
    {
        if (!NotesForm.CanUndoImport)
        {
            _notesImportText = "Import undone";
        }

        _settingsForm?.Invalidate();
    }

    private void SetNotesSkill(bool on)
    {
        var error = !on ? NotesAgentSkill.Remove()
            : NotesAgentSkill.SourcePath() is { } source ? NotesAgentSkill.Install(source)
            : "The notes skill is missing next to NeonMon.exe.";
        _notesSkillInstalled = NotesAgentSkill.IsInstalled();
        if (error is not null)
        {
            ShowNotice(error);
        }
        else
        {
            PlaySound(SoundCue.Success);
        }

        _settingsForm?.Invalidate();
    }

    private string? NotesHotkeyHint() => RecordingNotesHotkey
        ? _hotkeyRecordingHint ?? "Hold Ctrl, Alt, Shift or Win and press a key. Esc cancels."
        : _notesHotkeyTaken ? "Another app already uses these keys. Pick others." : null;

    // Registered only while the Notes pulse is on, so a turned-off pulse never holds the keys.
    private void ApplyNotesHotkey()
    {
        _notesHotkeyWindow?.Unregister();
        _notesHotkeyTaken = false;
        if (_notesHotkeyWindow is not null && _notesSettings.Enabled && _notesSettings.HotkeyEnabled && !_recordingHotkey)
        {
            _notesHotkeyTaken = !_notesHotkeyWindow.Register(_notesSettings.HotkeyModifiers, _notesSettings.HotkeyKey);
        }

        UpdateNotesHotkeyText();
    }

    private void UpdateNotesHotkeyText() =>
        NotesForm.HotkeyText = _notesSettings.HotkeyEnabled && !_notesHotkeyTaken ? NotesHotkeyText : null;

    private void OnNotesHotkey()
    {
        if (!HideForFullscreen)
        {
            NotesForm.NewNoteFromHotkey();
        }
    }

    private void SetNotesHotkeyEnabled(bool on)
    {
        _notesSettings.HotkeyEnabled = on;
        SaveSettings();
        ApplyNotesHotkey();
        if (_notesHotkeyTaken)
        {
            ShowNotice($"{NotesHotkeyText} is already used by another app.");
        }
    }

    private void ResetNotesHotkey()
    {
        _notesSettings.HotkeyModifiers = NotesSettings.DefaultHotkeyModifiers;
        _notesSettings.HotkeyKey = NotesSettings.DefaultHotkeyKey;
        SaveSettings();
        ApplyNotesHotkey();
    }

    private string LauncherHotkeyText => HotkeyWindow.Describe(_launcherSettings.HotkeyModifiers, _launcherSettings.HotkeyKey);

    private bool IsDefaultLauncherHotkey => _launcherSettings.HotkeyModifiers == LauncherSettings.DefaultHotkeyModifiers
        && _launcherSettings.HotkeyKey == LauncherSettings.DefaultHotkeyKey;

    private string? LauncherHotkeyHint() => RecordingLauncherHotkey
        ? _hotkeyRecordingHint ?? "Hold Ctrl, Alt, Shift or Win and press a key. Esc cancels."
        : _launcherHotkeyTaken ? "Another app already uses these keys. Pick others." : null;

    // Registered only while the Launcher is on and has a profile to switch to, so the keys stay free otherwise.
    private void ApplyLauncherHotkey()
    {
        _launcherHotkeyWindow?.Unregister();
        _launcherHotkeyTaken = false;
        if (_launcherHotkeyWindow is not null && _launcherSettings.Enabled && _launcherSettings.HotkeyEnabled
            && _launcherSettings.Profiles.Count > 1 && !_recordingHotkey)
        {
            _launcherHotkeyTaken = !_launcherHotkeyWindow.Register(_launcherSettings.HotkeyModifiers, _launcherSettings.HotkeyKey);
        }
    }

    private void OnLauncherHotkey()
    {
        if (!HideForFullscreen)
        {
            LauncherForm.NextProfileFromHotkey();
        }
    }

    private void SetLauncherHotkeyEnabled(bool on)
    {
        _launcherSettings.HotkeyEnabled = on;
        SaveSettings();
        ApplyLauncherHotkey();
        if (_launcherHotkeyTaken)
        {
            ShowNotice($"{LauncherHotkeyText} is already used by another app.");
        }
    }

    private void ResetLauncherHotkey()
    {
        _launcherSettings.HotkeyModifiers = LauncherSettings.DefaultHotkeyModifiers;
        _launcherSettings.HotkeyKey = LauncherSettings.DefaultHotkeyKey;
        SaveSettings();
        ApplyLauncherHotkey();
    }

    private void ResetPeekHotkey()
    {
        _settings.PeekHotkeyModifiers = AppSettings.DefaultPeekHotkeyModifiers;
        _settings.PeekHotkeyKey = AppSettings.DefaultPeekHotkeyKey;
        SaveSettings();
        ApplyPeekHotkey();
    }

    private ToggleRow HiddenMetricRow(string label, HiddenMetric metric, string? hint = null) =>
        new(label, () => _settings.HiddenMetrics.Contains(metric), on => SetHiddenMetric(metric, on), hint);

    private void SetHiddenMetric(HiddenMetric metric, bool on)
    {
        if (on && !_settings.HiddenMetrics.Contains(metric) && _settings.HiddenMetrics.Count >= 2)
        {
            ShowNotice("The hidden tab shows up to two metrics.");
            return;
        }

        _settings.HiddenMetrics.Remove(metric);
        if (on)
        {
            _settings.HiddenMetrics.Add(metric);
        }

        SaveSettings();
        SystemForm.HiddenMetricsChanged();
    }

    private void SetHiddenMetricSeconds(int seconds)
    {
        _settings.HiddenMetricSeconds = seconds;
        SaveSettings();
        SystemForm.HiddenMetricsChanged();
    }

    private ToggleRow PeekValueRow(string label, PeekValues value, string? hint = null) =>
        new(label, () => _settings.Peek.HasFlag(value), on => SetPeekValue(value, on), hint);

    private bool IsLastPeekValue()
    {
        var count = Enum.GetValues<PeekValues>().Count(value => value != PeekValues.None && _settings.Peek.HasFlag(value))
            + (_settings.PeekDrives?.Count ?? 1);
        if (count > 1)
        {
            return false;
        }

        ShowNotice("The peek needs at least one value.");
        return true;
    }

    private void SetPeekValue(PeekValues value, bool on)
    {
        if (!on && IsLastPeekValue())
        {
            return;
        }

        _settings.Peek = on ? _settings.Peek | value : _settings.Peek & ~value;
        SaveSettings();
        SystemForm.PeekValuesChanged();
    }

    private void SetPeekDrive(string drive, bool on)
    {
        if (!on && IsLastPeekValue())
        {
            return;
        }

        var drives = (_settings.PeekDrives ?? [TelemetryService.SystemDrive]).Where(name => !name.Equals(drive, StringComparison.OrdinalIgnoreCase)).ToList();
        if (on)
        {
            drives.Add(drive);
        }

        _settings.PeekDrives = [.. drives.Order(StringComparer.OrdinalIgnoreCase)];
        SaveSettings();
        SystemForm.PeekValuesChanged();
    }

    private string StatusLineAge(string dataPath)
    {
        if (_sampleStatusLine is not null)
        {
            return _sampleStatusLine;
        }

        var file = new FileInfo(dataPath);
        if (!file.Exists)
        {
            return "no data yet";
        }

        var age = DateTime.UtcNow - file.LastWriteTimeUtc;
        return age.TotalMinutes < 1 ? "updated just now"
            : age.TotalHours < 1 ? $"updated {(int)age.TotalMinutes} min ago"
            : age.TotalDays < 2 ? $"updated {(int)age.TotalHours}h ago"
            : $"updated {(int)age.TotalDays}d ago";
    }

    private void RefreshStartupState()
    {
        _startWithWindows = StartupShortcut.IsEnabled;
        _startupOtherCopy = _startWithWindows && !StartupShortcut.PointsToThisCopy();
    }

    private void SetStartWithWindows(bool on)
    {
        try
        {
            if (on)
            {
                StartupShortcut.Enable();
            }
            else
            {
                StartupShortcut.Disable();
            }
        }
        catch
        {
            ShowNotice("Could not change the Startup folder shortcut.");
        }

        RefreshStartupState();
    }

    private void SetMenuStyle(int index)
    {
        _settings.MenuStyle = (MenuStyle)index;
        SaveSettings();
    }

    private void ToggleBridge()
    {
        if (!_settings.HtmlBridgeEnabled && !_bridge.Start(_settings.HtmlBridgePort))
        {
            ShowNotice("The HTML bridge port is unavailable.");
            return;
        }

        if (_settings.HtmlBridgeEnabled)
        {
            _bridge.Stop();
        }

        _settings.HtmlBridgeEnabled = !_settings.HtmlBridgeEnabled;
        _telemetry.SetBackgroundSampling(_bridge.IsRunning);
        UpdateQuotaWork();
        SaveSettings();
    }

    private void SetPulseEnabled(WidgetForm form, bool enabled)
    {
        if (ReferenceEquals(form, QuotaForm) && enabled && _quotaSettings.ShowsNone)
        {
            _quotaSettings.ShowClaude = true;
            _quotaSettings.ShowCodex = true;
            _quota.RequestRefresh();
        }

        form.Settings.Enabled = enabled;
        FlightRecorder.Add(FlightSource.Layout, enabled ? FlightCode.TurnedOn : FlightCode.TurnedOff, form.PulseIndex);
        if (enabled)
        {
            form.DockToFreeEdge();
        }

        SaveSettings();
        UpdateQuotaWork();
        ApplyNotesHotkey();
        ApplyLauncherHotkey();
        if (!enabled)
        {
            form.SetRevealState(RevealState.Hidden);
            form.Hide();
        }
        else if (!HideForFullscreen)
        {
            form.Show();
            ArrangePulses();
            form.BeginInvoke(form.PeekBriefly);
        }
    }

    // Hiding every provider turns the Quota pulse off; showing one again turns it back on.
    private void SetProviderShown(QuotaProvider provider, bool shown)
    {
        _quotaSettings.SetShown(provider, shown);
        _quota.RequestRefresh();
        if (_quotaSettings.ShowsNone)
        {
            SetPulseEnabled(QuotaForm, false);
            return;
        }

        if (shown && !_quotaSettings.Enabled)
        {
            SetPulseEnabled(QuotaForm, true);
        }
        else
        {
            SaveSettings();
        }

        ArrangePulses();
        QuotaForm.Invalidate();
    }

    private void UpdateQuotaWork() => _quota.SetPaused(!_quotaSettings.Enabled && !_bridge.IsRunning);

    private ToolStripMenuItem CliItem(QuotaProvider provider, string text)
    {
        var item = new ToolStripMenuItem(text, null, (_, _) => OpenCli(provider));
        void Show(bool installed)
        {
            item.Text = installed ? text : $"{text} (not installed)";
            item.Enabled = installed && QuotaForm.Settings.Enabled;
        }

        if (_cliInstalled.TryGetValue(provider, out var known))
        {
            Show(known);
            RecheckCli(provider, item, Show);
        }
        else
        {
            Show(_cliInstalled[provider] = CliCommand(provider) is not null);
        }

        return MenuLayout.WithIcon(item, provider switch
        {
            QuotaProvider.Claude => SettingsIcon.Claude,
            QuotaProvider.Codex => SettingsIcon.Codex,
            _ => SettingsIcon.Antigravity
        });
    }

    private readonly Dictionary<QuotaProvider, bool> _cliInstalled = [];

    // Searching PATH on disk is slow, so the menu opens with the last answer and corrects its row if that has changed.
    private async void RecheckCli(QuotaProvider provider, ToolStripMenuItem item, Action<bool> show)
    {
        bool installed;
        try
        {
            installed = await Task.Run(() => CliCommand(provider) is not null);
        }
        catch
        {
            return;
        }

        if (_exiting || _cliInstalled[provider] == installed)
        {
            return;
        }

        _cliInstalled[provider] = installed;
        if (!item.IsDisposed)
        {
            show(installed);
        }
    }

    private static string? CliCommand(QuotaProvider provider) => provider switch
    {
        QuotaProvider.Claude => CliLauncher.ClaudeCommand(),
        QuotaProvider.Codex => CliLauncher.CodexCommand(),
        _ => CliLauncher.AntigravityCommand()
    };

    // File-exists and registry reads only. The CLIs' settings.json files are read when the Quota pulse reveals or Settings
    // opens or regains focus, not at startup.
    private void RefreshCliAvailability() => RefreshCliAvailability(readCliSettings: true);

    private void RefreshCliAvailability(bool readCliSettings)
    {
        if (_sampleStatusLine is null)
        {
            StatusLineSetting Line(StatusLineConfig config, StatusLineSetting last) => readCliSettings ? config.Read(config.Command()) : last;
            _setup = CliSetupStatus.Detect(_quota.Latest, Line(StatusLineConfig.Claude, _setup.StatusLine),
                Line(StatusLineConfig.Antigravity, _setup.AntigravityStatusLine));
        }

        QuotaForm.SetCliAvailability(_setup.Installed, _setup.StatusLine.Connected, _setup.AntigravityStatusLine.Connected);
        _settingsForm?.Invalidate();
    }

    private void ShowSetup()
    {
        ShowSettings();
        _settingsForm?.ShowPage("Quota/Setup");
    }

    private const string NoWinget = "winget isn't available on this PC. Use Other ways to install below.";

    private List<SettingsRow> SetupRows()
    {
        var rows = new List<SettingsRow>
        {
            new SectionRow("Claude Code", SettingsIcon.Claude),
            new StepRow("Plan", StepState.Pending, "Pro, Max, Team, Enterprise or Console. The free plan can't use Claude Code."),
            InstallStep(QuotaProvider.Claude, _setup.Claude)
        };

        var statusLineDone = _setup.StatusLine.State == StatusLineState.NeonMon;
        rows.AddRange(StatusLineSteps(statusLineDone, ClaudeStatuslineReader.FilePath, "Claude Code", () => ConnectStatusLine(StatusLineConfig.Claude)));
        rows.Add(SignInStep(QuotaProvider.Claude, _setup.Claude, _setup.ClaudeSignedIn && statusLineDone,
            "Run claude and sign in with your browser. Done once Claude limits arrive."));

        rows.Add(new SectionRow("Codex", SettingsIcon.Codex));
        rows.Add(new StepRow("Plan", StepState.Pending, "ChatGPT Plus, Pro, Business, Edu or Enterprise."));
        rows.Add(InstallStep(QuotaProvider.Codex, _setup.Codex));
        rows.Add(SignInStep(QuotaProvider.Codex, _setup.Codex, _setup.CodexSignedIn,
            "Run codex and choose Sign in with ChatGPT. Done once Codex limits arrive."));

        if (ShowsAntigravity)
        {
            var connected = _setup.AntigravityStatusLine.State == StatusLineState.NeonMon;
            rows.Add(new SectionRow("Antigravity", SettingsIcon.Antigravity));
            rows.Add(InstallStep(QuotaProvider.Gemini, _setup.Antigravity));
            rows.AddRange(StatusLineSteps(connected, AntigravityStatuslineReader.FilePath, "Antigravity", () => ConnectStatusLine(StatusLineConfig.Antigravity)));
            rows.Add(SignInStep(QuotaProvider.Gemini, _setup.Antigravity, _setup.AntigravitySignedIn && connected,
                "Run agy and sign in with Google. Done once Antigravity limits arrive."));
        }

        var showCommands = _showInstallCommands || _setup.Winget is null;
        rows.Add(new SectionRow("Other ways to install", SettingsIcon.Install));
        rows.Add(new ActionRow("Official installers and npm", () => "", showCommands ? "Hide" : "Show",
            () => _showInstallCommands = !showCommands,
            _setup.Npm is null ? "Commands to copy and run yourself. npm comes with Node.js." : "Commands to copy and run yourself."));
        if (showCommands)
        {
            rows.AddRange(CliSetup.OtherInstallCommands.Where(item => !item.NeedsNpm || _setup.Npm is not null).Select(item =>
                new ActionRow(item.Label, () => "", "Copy", () => CopyCommand(item.Command), item.Command) { Copied = _copied == item.Command }));
        }

        return rows;
    }

    // Both status line scripts run on Node.js.
    private IEnumerable<StepRow> StatusLineSteps(bool connected, string dataPath, string owner, Action connect)
    {
        var nodeDone = _setup.Node is not null;
        var installNode = CliSetup.InstallCommand(_setup, CliSetup.NodeWingetId);
        yield return nodeDone || connected
            ? new StepRow("Node.js", StepState.Done, "Runs NeonMon's status line script.")
            : installNode is null
                ? new StepRow("Node.js", StepState.Current, "Runs NeonMon's status line script. winget isn't available; install Node.js LTS yourself.")
                : new StepRow("Node.js", StepState.Current, "Runs NeonMon's status line script. Opens a terminal with winget.", "Install Node.js",
                    () => RunSetupCommand(CliSetup.FinishedScript(installNode, "Node.js installed. Next in Setup: connect the status line.", null)));
        yield return connected
            ? new StepRow("Connect status line", StepState.Done, $"Connected, {StatusLineAge(dataPath)}")
            : new StepRow("Connect status line", nodeDone ? StepState.Current : StepState.Pending,
                $"Adds NeonMon's status line to {owner}'s settings, after you confirm.", "Connect", connect);
    }

    private StepRow InstallStep(QuotaProvider provider, CliInstall? install)
    {
        var name = provider.CliName();
        if (install is null)
        {
            var wingetId = CliSetup.WingetId(provider);
            return CliSetup.InstallCommand(_setup, wingetId) is { } command
                ? new StepRow("Install CLI", StepState.Current, $"Opens a terminal with winget install {wingetId}.", "Install",
                    () => RunSetupCommand(CliSetup.FinishedScript(command, $"{name} CLI installed. Next in Setup: sign in.", null)))
                : new StepRow("Install CLI", StepState.Current, NoWinget);
        }

        var update = CliSetup.UpdateCommand(provider, install, _setup);
        var installed = _versions.Installed(provider, install);
        if (update is null)
        {
            var text = CliSetup.SourceText(provider, install, canUpdate: false);
            return new StepRow("Install CLI", StepState.Done, installed is null ? text : $"{installed}, {char.ToLowerInvariant(text[0])}{text[1..]}");
        }

        var latest = _versions.Latest(provider, install);
        var source = CliSetup.SourceShort(provider, install);
        if (installed is not null && latest is not null && !CliVersions.IsNewer(latest, installed))
        {
            return new StepRow("Install CLI", StepState.Done, $"{installed}, up to date, installed with {source}");
        }

        var hint = installed is not null && latest is not null
            ? $"Update available: {installed} → {latest}, installed with {source}"
            : installed is null
                ? CliSetup.SourceText(provider, install, canUpdate: true)
                : _versions.Checking(provider, install)
                    ? $"{installed}, checking for a newer version…"
                    : $"{installed}, installed with {source}";
        var available = installed is not null && latest is not null;
        return new StepRow("Install CLI", available ? StepState.Current : StepState.Done, hint, "Update",
            () => RunSetupCommand(CliSetup.FinishedScript(update, $"{name} CLI update finished.", install.Path)));
    }

    // Versions are looked up only while Settings is open; the latest one only with Check for updates on.
    private void RefreshVersions()
    {
        if (_sampleStatusLine is not null)
        {
            return;
        }

        _versions.Refresh(QuotaProvider.Claude, _setup.Claude, _setup.Winget, _settings.CheckForUpdates);
        _versions.Refresh(QuotaProvider.Codex, _setup.Codex, _setup.Winget, _settings.CheckForUpdates);
    }

    private void OnVersionsChanged()
    {
        try
        {
            if (_settingsForm is { IsHandleCreated: true, IsDisposed: false } form)
            {
                form.BeginInvoke(form.Invalidate);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private StepRow SignInStep(QuotaProvider provider, CliInstall? install, bool done, string hint)
    {
        var name = provider.CliName();
        return done ? new StepRow("Sign in", StepState.Done, "Signed in.")
            : install is null ? new StepRow("Sign in", StepState.Pending, hint)
            : new StepRow("Sign in", StepState.Current, hint, $"Open {name} CLI", () => OpenCli(provider));
    }

    private void RunSetupCommand(string command)
    {
        if (CliLauncher.Launch(command, null))
        {
            PlaySound(SoundCue.Success);
        }
        else
        {
            ShowNotice("Could not open a terminal.");
        }
    }

    private void CopyCommand(string command)
    {
        Clipboard.SetText(command);
        ShowCopied(command);
        _noticeUrl = null;
        _tray.ShowBalloonTip(2500, "NeonMon", "Copied. Paste it into PowerShell.", ToolTipIcon.Info);
    }

    private void ConnectStatusLine(StatusLineConfig config)
    {
        RefreshCliAvailability();
        if (config.Command() is not { } command)
        {
            ShowNotice("The status line script is missing next to NeonMon.exe.");
            return;
        }

        if (_setup.Node is null)
        {
            ShowNotice("Install Node.js first. The status line script runs on it.");
            return;
        }

        var current = config.Read(command);
        using var dialog = new StatusLineConfirmForm(config.Name, config.SettingsPath,
            current.State == StatusLineState.Other ? current.Command : null, _trayIcon);
        dialog.ShowDialog(_settingsForm);
        switch (dialog.Choice)
        {
            case StatusLineChoice.CopyInstead:
                CopyStatusLineSetting(config);
                break;
            case StatusLineChoice.Connect when config.Connect(command) is { } error:
                ShowNotice(error);
                break;
            case StatusLineChoice.Connect:
                PlaySound(SoundCue.Success);
                _noticeUrl = null;
                _tray.ShowBalloonTip(4000, "NeonMon", $"Connected. {config.Name} limits arrive the next time you use the {(config == StatusLineConfig.Claude ? "claude" : "agy")} CLI.", ToolTipIcon.Info);
                break;
        }

        RefreshCliAvailability();
    }

    internal void SaveLauncherDialogPreview(string path, bool rename, bool error)
    {
        using var dialog = rename
            ? new LauncherLinkDialog("Rename", null, "Docs site", _trayIcon)
            : new LauncherLinkDialog("Add a link", "https://github.com/notifications", "GitHub inbox", _trayIcon);
        dialog.SavePreview(path, error ? "Enter a full link, like https://example.com or ms-settings:." : null);
    }

    internal void SaveStatusLinePreview(string path, bool replacing)
    {
        using var dialog = new StatusLineConfirmForm("Claude", @"C:\Users\you\.claude\settings.json", replacing ? "npx ccstatusline@latest" : null, _trayIcon);
        dialog.SavePreview(path);
    }

    private string CliDirectory(QuotaProvider provider) => provider switch
    {
        QuotaProvider.Claude => _quotaSettings.ClaudeCliDirectory,
        QuotaProvider.Codex => _quotaSettings.CodexCliDirectory,
        _ => _quotaSettings.AntigravityCliDirectory
    };

    private void ChooseCliFolder(QuotaProvider provider)
    {
        var name = provider.CliName();
        using var dialog = new FolderBrowserDialog
        {
            Description = $"Folder the {name} CLI opens in",
            UseDescriptionForTitle = true,
            SelectedPath = CliDirectory(provider)
        };
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        switch (provider)
        {
            case QuotaProvider.Claude: _quotaSettings.ClaudeCliDirectory = dialog.SelectedPath; break;
            case QuotaProvider.Codex: _quotaSettings.CodexCliDirectory = dialog.SelectedPath; break;
            default: _quotaSettings.AntigravityCliDirectory = dialog.SelectedPath; break;
        }

        SaveSettings();
    }

    private void OpenCli(QuotaProvider provider)
    {
        var name = provider.CliName();
        if (CliCommand(provider) is not { } command)
        {
            ShowNotice($"The {name} CLI is not installed.");
        }
        else if (!CliLauncher.Launch(command, CliDirectory(provider)))
        {
            ShowNotice($"Could not open a terminal for the {name} CLI.");
        }
        else
        {
            PlaySound(SoundCue.Success);
        }
    }

    private void SetClaudeEndpointFallback(bool enabled)
    {
        _quotaSettings.ClaudeEndpointFallback = enabled;
        SaveSettings();
        _quota.RequestRefresh();
    }

    private ChoiceRow ActiveRefreshRow(QuotaProvider provider, string hint) => new(
        "Refresh while in use",
        [.. QuotaSettings.ActiveRefreshChoices.Select(minutes => $"{minutes} min")],
        () => Array.IndexOf(QuotaSettings.ActiveRefreshChoices, (int)_quotaSettings.ActiveRefresh(provider).TotalMinutes),
        index => SetActiveRefresh(provider, QuotaSettings.ActiveRefreshChoices[index]),
        hint);

    private void SetActiveRefresh(QuotaProvider provider, int minutes)
    {
        if (provider == QuotaProvider.Claude)
        {
            _quotaSettings.ClaudeActiveRefreshMinutes = minutes;
        }
        else
        {
            _quotaSettings.CodexActiveRefreshMinutes = minutes;
        }

        SaveSettings();
        _quota.RequestRefresh();
    }

    private void SetPeekResetWhenLow(bool enabled)
    {
        _quotaSettings.PeekResetWhenLow = enabled;
        SaveSettings();
        QuotaForm.RefreshDisplay();
    }

    private void SetHiddenTab(HiddenTabStyle style)
    {
        _quotaSettings.HiddenTab = style;
        SaveSettings();
        QuotaForm.RefreshDisplay();
    }

    private void SetQuotaDisplay(QuotaDisplay display)
    {
        _quotaSettings.Display = display;
        SaveSettings();
        QuotaForm.RefreshDisplay();
    }

    private void UpdateQuota(Action change)
    {
        change();
        SaveSettings();
        QuotaForm.RefreshDisplay();
    }

    private IEnumerable<WidgetForm> Others(WidgetForm form) => Forms.Where(other => !ReferenceEquals(other, form));

    private bool CanReveal(WidgetForm form)
    {
        var pointer = Cursor.Position;
        return !Others(form).Any(other => other.Visible && other.HoldsPointer(pointer));
    }

    private void OnRevealStateChanged(WidgetForm form, RevealState state)
    {
        UpdateSoundHold();
        if (ReferenceEquals(form, QuotaForm))
        {
            _quota.SetActive(state != RevealState.Hidden);
            if (state != RevealState.Hidden)
            {
                RefreshCliAvailability();
            }
        }

        // A group reveal shows pulses together, so one revealing must not hide the others.
        if (state == RevealState.Hidden || _groupReveal.Active)
        {
            return;
        }

        foreach (var other in Others(form).Where(other => other.Visible && other.State != RevealState.Hidden && !other.Settings.KeepOpen && !other.Glimpsing))
        {
            other.SetRevealState(RevealState.Hidden);
        }
    }

    private void ArrangePulses()
    {
        var forms = Forms;
        for (var i = 1; i < forms.Length; i++)
        {
            ResolveSpacing(forms[i], forms[..i]);
            forms[i].AnimateToLayout();
        }
    }

    private void ResolveSpacing(WidgetForm moved) => ResolveSpacing(moved, Others(moved));

    private void ResolveSpacing(WidgetForm moved, IEnumerable<WidgetForm> others)
    {
        if (!moved.Visible)
        {
            return;
        }

        var obstacles = others
            .Where(other => other.Visible && other.Settings.DockEdge == moved.Settings.DockEdge
                && other.DockScreen.DeviceName == moved.DockScreen.DeviceName)
            .Select(other => other.GetReservedHoverBounds(other.Settings.DockOffset))
            .ToList();
        var current = moved.Settings.DockOffset;
        var offset = PulseSpacing.FreeOffset(moved.GetReservedHoverBounds, current, moved.Settings.DockEdge is DockEdge.Top or DockEdge.Bottom,
            obstacles);
        if (offset is { } free && free != current)
        {
            moved.Settings.DockOffset = free;
            SaveSettings();
        }
    }

    private void CopyStatusLineSetting(StatusLineConfig config)
    {
        if (config.Command() is not { } command)
        {
            ShowNotice("The status line script is missing next to NeonMon.exe.");
            return;
        }

        Clipboard.SetText(config.CopyText(command));
        ShowCopied(config.Name);
        _noticeUrl = null;
        _tray.ShowBalloonTip(4000, "NeonMon", $"Copied. Paste it into {config.ShortPath}. Needs Node.js.", ToolTipIcon.Info);
    }

    private void ShowNotice(string text)
    {
        _noticeUrl = null;
        _tray.ShowBalloonTip(2500, "NeonMon", text, ToolTipIcon.Warning);
        PlaySound(SoundCue.Failure);
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch
        {
        }

        _settingsForm?.Invalidate();
    }

    private void Exit()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _settingsForm?.Close();
        _reportForm?.CloseForExit();
        _crashOffer?.Close();
        foreach (var form in Forms)
        {
            form.PrepareExit();
            form.Close();
        }

        _tray.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_started)
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                SystemEvents.PowerModeChanged -= OnMuteClockChanged;
                SystemEvents.TimeChanged -= OnMuteClockChanged;
            }

            _fullscreenWatcher?.Dispose();
            _foregroundWatcher?.Dispose();
            _hotkeyWindow?.Dispose();
            _notesHotkeyWindow?.Dispose();
            _launcherHotkeyWindow?.Dispose();
            _muteHotkeyWindow?.Dispose();
            _muteTimer.Dispose();
            CloseTabNotices();
            _diagnosticsHotkeyWindow?.Dispose();
            _groupReveal.Dispose();
            _updates.Checked -= OnUpdateChecked;
            _quota.SnapshotUpdated -= QuotaForm.PostSnapshot;
            _tray.Visible = false;
            _tray.Dispose();
            _trayIcon.Dispose();
            SystemForm.Dispose();
            QuotaForm.Dispose();
            NotesForm.Dispose();
            FocusForm.Dispose();
            _systemMenu.Dispose();
            _quotaMenu.Dispose();
            LauncherForm.Dispose();
            _launcherMenu.Dispose();
            _launcherTileMenu.Dispose();
            _launcherPillMenu.Dispose();
            _notesMenu.Dispose();
            _focusMenu.Dispose();
            _trayMenu.Dispose();
            _menuLayout.Dispose();
            _sounds.Dispose();
            _versions.Changed -= OnVersionsChanged;
            _versions.Dispose();
        }

        base.Dispose(disposing);
    }
}
