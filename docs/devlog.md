# Devlog

How NeonMon grew from a single system-monitor strip into a desktop widget with five pulses. Every screenshot below is rendered by the build from that point in history. Newest changes come first.

[Back to the README](../README.md)

## December 2026: Focus, four limits and a new face (v0.18.0)

**Focus** started from a simple problem: a long task list doesn't tell you what to do next. The fifth pulse sorts tasks into the four boxes of the Eisenhower matrix and shows a first step that takes under a minute on every card. The main decision was what it should not be. NeonMon has no business owning anyone's tasks, so Focus only reads a file that another tool writes, and keeps the cards you moved in a file of its own. That makes it harder to start with, so the empty pulse offers an example board and a prompt that lets an AI agent write the missing tool. It ships as a beta, switched off.

![Focus pulse with sample tasks in four boxes](images/focus-large.png)

**Quota pulse** was built for two providers. Google Antigravity brought two more limits, and with them a question: how do you fit four rows into a tab a few pixels high? With three rows, each provider keeps its dot and two short lines; with four, the dots become small caps. The first plan was to ask Antigravity's command-line tool for the numbers in the background, but Google doesn't support that on personal plans. So Antigravity hands NeonMon its limits through its status line while you use it, as Claude Code does, and the rows say when that last happened.

![Quota pulse with four limits](images/quota-four-large.png)

**Settings** had grown page by page until options were hard to find. The window got icons, tabs for each pulse and one kind of card for everything. Every option was checked against the old window, so nothing went missing. Because the window draws itself, smooth scrolling needed its own solution: a page is drawn once and then only moved.

![The new Settings window with tabs and cards](images/settings-providers.png)

**The README** still described a usage tool, though NeonMon had long become more than that. It went through seven rounds of pictures, from a busy desktop to one line of text and a heartbeat. The long setup text moved to pages of its own.

## December 26, 2026: tags, and notes your agent can read (v0.17.0)

Notes had colors, but a color only says one thing, and nine of them run out. Tags needed no new button: a `#` and a word anywhere in the text is a tag, so a note stays plain Markdown. The cards show tags as tinted chips on a row of their own. Drawing the same outline in the editor was the harder part. It is painted over the text after the text box has drawn itself, because changing the text's own formatting would have confused the code that styles headings and lists.

![Notes pulse with tags shown as chips on the cards](images/history-notes-tags.png)

Many of those notes are about a project that Claude Code or Codex is working on, so there is now a switch that lets them read the notes. It installs a small skill, a text file that says where the notes are and that they are read-only. The Codex app runs in a sandbox that points to a different app data folder, so the installed file names the real path.

Two problems came in as GitHub issues, and the new report window helped with one of them.

- **"No Note pulse anywhere."** Notes was on, but its tab most likely sat on the edge between two monitors, where the pointer slides on to the next screen and an empty tab is easy to miss. A pulse now peeks for a moment when it is turned on, and moves off such an edge to a free one. New installs also start with every pulse on, so nobody has to look for one first.
- **An early reset that never showed.** Every open Claude Code session keeps redrawing its status line with the last numbers it saw, so NeonMon kept the highest value to avoid jumping back. When Anthropic reset a limit early, the old high number won until the week was over. The report came with the cause and a suggested fix, and the fix follows its main idea: keep each session apart, and trust the one that heard from Claude most recently.

The first of the two arrived with an almost empty form, because GitHub ignores list answers that come from a link. NeonMon now writes them into text fields instead.

## December 5, 2026: reporting a problem (v0.16.0)

Problems on other PCs took a long time to solve: a Codex setup error, high memory and odd uptime all came in as screenshots and guesses. NeonMon can now report a problem itself. Ctrl+Alt+Shift+D, any pulse's menu, the tray or Settings opens a short form: what went wrong, how bad it is, and pictures if you like. The report then becomes a file to send, or a GitHub issue that opens filled in for you to finish.

![The report window with a title, details, severity and a picture](images/history-problem-report.png)

What a report holds is a list of allowed facts, not a dump: the app and its version, Windows, the monitors, the pulses' state, how the last Codex and Claude reads went, and a short in-memory record of recent events. Notes, Launcher items, accounts and your user name never get in, and a self-test checks that private text cannot. Nothing leaves the PC by itself; every section can be read before sharing. If NeonMon crashes, it keeps a small record without messages or paths and offers once, at the next start, to report it.

Because this runs alongside everything else, it was measured before release: three runs each of the old and new build, ten minutes each with the PC idle, showed no added cost while the pulses are hidden.

## December 3, 2026: reading notes (v0.15.0)

Opening a note used to mean editing it, and anything longer than the three lines on its card could only be read through the editor. A click now opens the note over the whole panel to read it: the text can be selected like any other, and Edit or E turns the same view into the editor without moving the text. Back and the note's actions sit in their own row under the header, because the header's tabs and buttons belong to the pulse, not to the note.

![Notes pulse reading a note over the whole panel](images/history-notes-reading.png)

Typing got lists. They start the moment you press Space after a marker, like headings do, with an indent and a cyan marker so you can see it happened; a line that only looks like a list stays as it is. Keeping one plain is a Ctrl+Z away, and NeonMon remembers that with the escape Markdown already has for it. The first version drew the caret in front of the marker, because the text box places it before the indent changes, and slowed typing in a long list to a crawl until a timing run caught it.

Notes also count their characters now. Going over the limit does not block typing or lose the whole edit: the number shows how far over you are, and only the part past the limit is left out, with an Undo that brings it back. While notes are selected, the color filter fades and locks, because it was too easy to click it instead of the colors that recolor them.

In the Launcher, links could only be added from Settings. Right-clicking the pulse, a tile or a profile pill now adds a file, folder or link to the place you clicked.

## December 2, 2026: fixes from another PC (v0.14.1)

Running NeonMon on another PC turned up three things. Codex from winget refused to start from Setup: newer winget versions add `codex.exe` as a second name for the program, and Codex only recognizes its own package under the original name. NeonMon now starts it by that name. The dark menu style did not come back after trying the Windows one, because WinForms ignored being given the same renderer twice. And the standalone build used far more memory than the one NeonMon is developed with: its files were compressed inside the exe, so they had to be unpacked into memory and stayed there. Leaving them uncompressed took one render from about 73 MB to about 32 MB, and barely changes the download, which is compressed anyway.

## December 2, 2026: Launcher profiles (v0.14.0)

The Launcher held one list of up to 24 tiles, and the tiles that matter at work are not the ones that matter for a game night. Rather than more room, it got profiles: an **Always** row that never changes, and up to five profiles below it, each with its own color and tiles. A tile can sit in several profiles without being copied, and the pills between the two rows switch profiles with one click. Ctrl+Alt+L does the same from any app and briefly peeks the Launcher with the new profile's name, so a switch never happens out of sight.

![Launcher pulse with the Always row and the Home profile selected](images/history-launcher-profiles.png)

The design went through several rounds in a mockup with a playground before any code: the pills first sat in the header, then moved into the body so the LAUNCHER title could stay; colors came in so profiles are told apart at a glance; and Peek became fully yours, showing exactly the tiles you pick, with the menu asking which tile a new one replaces instead of guessing. Testing found that a right-clicked pill's menu kept its keys after closing, so arrows moved the wrong profile, and that clicking a pill never gave the Launcher the keyboard. Both are fixed: menus let go of their keys when they close, and a click on a pill takes the keyboard until the pulse hides.

Underneath, every tile keeps living in one list, and Always and each profile only list tile ids in their own order. A version without profiles still reads the file and shows every tile.

## December 1, 2026: Notes grows up (v0.13.0)

A few days of using Notes turned into a long list, and most of it landed here. The biggest change is titles. Long notes were hard to tell apart from their first line, so a note can now have headings: type `#`, `##` or `###` at the start of a line and it becomes a heading while you type, with the marks hidden once you press space. The first heading is the note's title on its card and in the peek. Underneath, notes stay plain Markdown in `notes.json`, so nothing is locked into NeonMon's own format.

![Notes pulse, typing a note with two headings](images/history-notes-headings.png)

Recoloring notes one by one was slow, so notes can now be selected: Ctrl+click, Shift+click for a range, or Ctrl+A. A bar at the bottom then colors, pins, archives or deletes them together, and each action has one undo. There are nine colors now, picked while typing from the dots under the note or with Alt and a number, and the filter takes several colors at once. The old "pink" was always the same red NeonMon uses for warnings, so those notes stay red and a real pink was added.

![Notes pulse with four notes selected and the bulk bar](images/history-notes-select.png)

Cards show up to three lines, wrapped at words, and Ctrl+wheel scrolls a long note without opening it. The list and the editor scroll with a little momentum. The Notes tab on the screen edge became one colored block per note, longer for longer notes, so you can see what is there without opening it.

![System, Quota, Launcher and Notes hidden tabs, with the Notes tab showing one block per note](images/history-notes-tab.png)

Some changes reach every pulse. The red ✕ in a header now turns that pulse off instead of closing NeonMon; Exit stays in the tray menu. Tooltips sit above the pointer and have a size setting, because the old ones were hard to read. Small text no longer runs its letters together: it was laid out with spacing meant for unhinted letters, and at small sizes ClearType's hinted letters ran into each other. And a pulse that Windows had dropped below another window used to stay hidden until you hovered it; pulses now come back on top after every app switch.

## November 29, 2026: first Notes fixes (v0.12.1)

The first day of using Notes found a few rough edges in typing. Esc used to close the whole pulse along with the note; now it leaves only the note, and the pulse takes the keyboard back so **N** starts the next one. Opening the pulse with a click now gives it the keyboard right away, while opening it by hover still never takes focus from what you are doing. A new note no longer claims to be saving before anything is in it, and the key hints under the note fit a narrow strip. The pointer also stopped flickering over the text: the pulse underneath kept resetting it to an arrow several times a second.

## November 29, 2026: Launcher and Notes (v0.12.0)

NeonMon was built around exactly two strips, and much of its code said so: which pulse moves aside for which, which one reveals when the other hides. Before adding anything, that was generalized to any number of pulses. Each pulse still keeps its own spot along any edge, and a pulse that lands on another moves aside to the nearest free place.

The first new pulse is the Launcher, for the shortcuts that live on the desktop or deep in a folder and never earn a taskbar slot. It is a grid of tiles for apps, shortcuts, files, folders and links. Drop something on it to add it, drag tiles to reorder, and right-click to rename or remove. A target that no longer exists shows as missing instead of doing nothing when clicked. Tiles open through Windows the same way a double-click in Explorer does; NeonMon never runs typed command lines.

![Launcher pulse, large layout](images/history-launcher.png)

The second is Notes: quick notes on the screen edge, typed straight into the strip. The strips never take keyboard focus, so typing happens in a small text box laid over the note, which hands focus back when it closes. Notes can be pinned, reordered, sorted, color-tagged, searched and archived, and **Ctrl+Alt+N** starts one from anywhere.

![Notes pulse, small layout](images/history-notes.png)

Both are off until you turn them on in **Settings → General → Pulses**. With four pulses the hidden tabs line up along the edge:

![System, Quota, Launcher and Notes hidden tabs, docked to the bottom edge](images/history-four-tabs.png)

Two smaller things came with them. A pulse that is turned off now costs nothing while NeonMon runs. And because a pulse went missing a few times during testing, **Ctrl+Alt+Shift+D** now saves a diagnostics snapshot: where each pulse is, whether it is on a monitor, and which windows cover it.

## November 28, 2026: setup help, monitors, and fixes (v0.11.0)

Quota pulse only works with the Claude Code CLI, the Codex CLI, or both, and someone without either saw empty rows and no hint why. Now it shows **Set up** instead, which opens a Setup page in Settings. Each step opens a terminal you can watch: installing a CLI with winget, signing in with the browser, updating later with whichever tool installed it, and for Claude, installing Node.js and connecting NeonMon's status line. That last step asks first, shows any status line it would replace, and keeps a backup of `settings.json`. NeonMon never downloads or installs anything in the background.

![Quota pulse Set up prompt](images/history-quota-setup.png)

![Settings window, Quota pulse Setup page](images/history-setup-page.png)

Two fixes came from issues. A hidden tab used to open its peek as soon as the pointer came within a few pixels of it, which covered browser and terminal tabs right underneath ([#4](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/issues/4)). It now opens only when the pointer rests on the tab itself for 180 ms; the wider zone still keeps an open peek from flickering. And strips used to jump to the primary monitor when Windows renumbered displays, for example between a physical login and Remote Desktop ([#5](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/issues/5)). A contributor's pull request, [#6](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/pull/6), makes each strip remember its monitor by the monitor's own identity, with one saved choice for local sessions and one for Remote Desktop.

The monitor setting itself became a small map of your displays instead of numbered buttons. Hovering a monitor on the map shows its number on that screen.

![Settings window with the monitor map](images/history-monitor-map.png)
## November 28, 2026: installer, sounds, and easier Settings (v0.10.0)

Until now NeonMon came as a zip to unpack somewhere. Each release now also has a small and a standalone installer, built with Inno Setup in the same Release workflow as the zips. They install for your user only, so there is no admin prompt, into `%LOCALAPPDATA%\Programs\NeonMon`. Running a newer installer closes NeonMon and updates it in place, and uninstalling asks whether to keep your settings and quota history. The downloads are still unsigned; code signing is parked for now.

Settings had grown long enough that the Min-max rows started below the first screen. Each pulse page is now split into sub-pages, rows sit in titled sections with dividers, labels that appeared twice got distinct names, and the window scrolls with the keyboard as well as the mouse wheel. Ctrl+Tab moves between pages.

![Settings window with the Quota pulse sub-pages and the Min-max page](images/history-settings-subpages.png)

NeonMon also makes a sound now, quietly. The default set is a faint tick when the pointer reaches a new button and a soft wood-block click; peek hums, open and hide, and success and failure sounds can be switched on in **Settings → Audio**. All of them play on one audio stream that stays open while sounds are on, because audio layers such as Sonar or Nahimic swallow the first moments of every new stream, and short UI sounds would vanish into that. With sounds off, NeonMon does no audio work at all.

![Settings window, Audio page](images/history-audio-settings.png)
## October 16, 2026: min-max (v0.9.0)

The Quota pulse showed how much was left, but not whether you would use it before the reset. Min-max mode, on by default, turns the rest of the weekly limit into a daily quest. At midnight NeonMon divides what's left by the days to the reset. The Large layout shows today's progress with a plain verdict: on track to max out, how much will go unused at the current rate, or how much is left for today. Small and Medium mark today's slice on the weekly bar instead. Finishing the quest lights the provider's dot on the hidden tab for the rest of the day. The ahead and behind pace line is gone, because it was hard to read; with min-max off, the Large layout shows the daily budget on its own.

![Quota pulse large layout with the Daily quest column](images/history-daily-quest.png)

A Quota / Results switch in the header opens quests this week, last week's result with a streak of maxed weeks, and the last 8 weeks. Results keep the same provider cards as Quota, and until a week has finished they show the current week instead. History stays in `quota-history.json` on your machine. Past Codex weeks are rebuilt once from the local Codex session logs. Claude history starts on first run, because NeonMon never reads Claude transcripts.

![Quota pulse Results view with quests, last week, and the last 8 weeks](images/history-results.png)

The last 24 hours of a week are flagged while 25% or more is left, the same way the 5-hour use-it-or-lose-it hint works. **Low-quota colours → Reward** shows low quota in ice instead of amber and red. Everything is in **Settings → Quota pulse → Min-max**. Small and Medium rows also got faint outlines and a divider, so the two providers stay apart when the numbers are quiet.

## October 10, 2026: update notice and downloads (v0.8.0)

Until now the only way to learn about a new version was to look at GitHub, and the only way to get one was to build it. Once a day NeonMon now reads the public release list and tells you once when a newer version exists; the tray menu and **Settings → Support** keep showing it until you update. It sends no account or usage data, downloads nothing, and **Settings → General → Check for updates** turns it off.

Releases also carry something to download. Pushing a version tag builds two zips, runs the self-test on each, and attaches them: a small one that needs the .NET 9 Desktop Runtime, and a standalone one with .NET included. An installer is still on the list.

## October 10, 2026: new defaults and thinner tabs (v0.7.1)

A first start now looks the way the app is actually used: dark menus, medium pulses that follow the mouse, solid backgrounds, CPU and GPU bars on the System hidden tab, uptime in its peek, and slower in-use refresh (Claude 5 minutes, Codex 10). Existing settings are untouched.

The two-line hidden tabs lost one more pixel and are now 15 px, a suggestion from a user. The System lines are 3.5 px each. The Quota weekly line is 4 px and snaps to whole screen pixels, because at 125% scaling its amber outline otherwise smeared across two rows.

![System and Quota hidden tabs at 15 px, with CPU and GPU bars on the System tab](images/history-tabs-15px.png)

## October 10, 2026: hold to peek (v0.7.0)

**Settings → General → Hold to peek** adds an optional global hotkey: hold it and every pulse shows its peek at once, let go and they hide again. Pulses that were open or pinned stay as they were, nothing takes focus, and the keys are watched only while they are held. The recorder refuses a bare key, and Settings warns when another app already owns the combination. It is off by default.

![General settings with the Hold to peek section](images/history-hold-to-peek.png)

## October 10, 2026: live tabs and see-through panels (v0.6.0)

The System hidden tab was a plain bar. Following a feature request, it can now show up to two live lines, picked from CPU, GPU, memory, and system drive, averaged over 1 to 30 seconds. While hidden it samples only the chosen values; with a GPU line that costs about 0.25% of one core more than the plain tab.

The Quota peek shows when a limit resets once it is at 10% or less, and always when it is used up. A used-up limit is a dim red line on the hidden tab, because an empty line looked the same as missing data.

**Opacity** settings arrived for each pulse: the hidden tab fades as a whole, and the peek and open background can be see-through. The strips became per-pixel layered windows for this. Windows cannot draw ClearType text on see-through pixels, so text, bars, and a thin fading ring around them stay solid and only the empty background fades.

The two-line Quota tab went from 17 to 16 px, and the Settings window got a fixed height and a scroll bar.

![System pulse settings with the Opacity and Hidden tab sections](images/history-opacity-settings.png)

## October 9, 2026: system extras and quota control (v0.5.0)

Clicking the CPU, GPU, or memory card opens Task Manager, another user request. USB sticks and other removable drives appear after the fixed drives. **Show Claude** and **Show Codex** hide either provider; the tab, peek, and open layouts adapt to one provider, and a hidden provider is no longer read.

Provider limits used to be read on a fixed schedule. They are now read every 2, 5, or 10 minutes while that provider is in use, and every 45 minutes otherwise. In use means quota or session activity changed, not that an app is open.

![Quota pulse settings with Show Claude, Show Codex, and Refresh while in use](images/history-provider-settings.png)

Peek also stopped flickering near the ends of a hidden tab. Hidden and peek have different sizes, and the pointer could be inside one and outside the other; hover zones now come from fixed geometry instead of the animated window.

## October 9, 2026: fixes (v0.4.3)

Three fixes from daily use. Codex quota could sit near 5% while Codex itself reported 0 to 1%: several sessions wrote logs in parallel and an older log could win; the highest use within a window now wins. A click outside a strip menu closes it, and the menu no longer opens under the pulse. And **Open Claude CLI** inherited markers from a parent Claude session, which a user reported; they are now removed so the terminal starts a normal session.

## October 7, 2026: start with Windows (v0.4.2)

**Settings → General → Start with Windows** puts a shortcut to NeonMon in your Startup folder, the same place `shell:startup` opens, so it starts hidden at sign-in. There is no extra setting: the shortcut is the setting, and Task Manager's Startup apps can switch it off as usual. If the shortcut points to a copy in another folder, for example after moving NeonMon, Settings says so.

## October 7, 2026: your peek (v0.4.1)

The System pulse peek from v0.4.0 showed a fixed set of values. **Settings → System pulse → Peek** now picks what it shows: CPU and GPU load and temperature, memory, any fixed drive, and uptime, marked with a small stopwatch as suggested in the feature request. A temperature joins its load value (`CPU 12% 54°`), and the peek grows to fit whatever is chosen. Temperatures are read only while one is shown.

![Settings with the Peek section, and the peek it produces in both directions](images/history-peek-values.png)

Two smaller fixes came from daily use. The two-line Quota tab left almost no dark space between its bars and the light ring, so it grew from 13 to 17 px thick. And rendered screenshots now keep the rounded corners the app has on screen, instead of square ones, so the images in this repo match what you see.

## October 6, 2026: more at a glance (v0.4.0)

Two feature requests asked the same thing: say more before the strip is opened.

- **Hidden Quota tab:** it showed only the tighter of the 5-hour and weekly limits, so you could not tell which one you were looking at, and it switched between them. It now shows both on two lines: weekly on the line nearest the screen edge, outlined in amber like the weekly chip in the peek, and 5-hour inside it. The Claude and Codex circles grew to fill the taller tab, and both hidden tabs got a little longer to match. One line is still available.
- **System pulse peek:** hovering showed only a pulse icon. It now shows CPU, GPU, and memory load and free space on the system drive. Telemetry samples only while the peek is visible and skips the expensive process scan; it costs about 0.9% of one core for the few seconds a peek is open.

![Hidden tabs and the System pulse peek before (top) and after (bottom)](images/history-hidden-and-peek.png)

Settings also got a Support page with the Ko-fi, source, issue, and release links.

## October 6, 2026: settings and pulses (v0.3.0)

The right-click menu had grown into one long list where strip options, app-wide options, and Quota-only options sat side by side, with nothing saying which pulse an item affected. After a round of mockups, it split into two parts:

- **Short menus:** each strip's menu is headed by its name and holds only that strip's options. Quota pulse adds its CLI shortcuts. The tray icon got its own menu.
- **A Settings window:** General, System pulse, and Quota pulse pages, with every option labelled and short explanations where an option isn't obvious. It is drawn in the same dark style as the strips, and the menus can follow it with an optional dark style.

Every pulse can now be turned off. A pulse that is off is hidden and does no background work, and with both off NeonMon stays in the tray. The Claude and Codex CLI shortcuts open in a folder you pick.

![Settings window and the Quota pulse menu in the Windows and dark styles](images/history-settings-window.png)

## October 6, 2026: fixes and CLI buttons (v0.2.0)

The first outside pull request fixed three real problems: **Open Claude CLI** failed on the native Claude installer, the strip menu could crash on PCs with more than one keyboard layout, and several open Claude Code sessions made the quota values jump. A follow-up kept a reset window at 100% instead of showing "no data".

The Claude and Codex blocks in Quota pulse became visible buttons with a thin outline, Codex got its own **Open Codex CLI**, and a CLI that isn't installed now says so. The status line script ships with the build, with a menu item that copies its Claude setting. Uptime now counts from the last power-on or wake, because Windows Fast Startup kept the old counter running through shutdowns.

![Quota pulse with outlined CLI buttons](images/history-cli-buttons.png)

## October 5, 2026: owner notes round

Feedback from daily use became the next batch:

- **Fullscreen:** strips were disappearing behind fullscreen apps. Windows can drop always-on-top windows below a newly focused fullscreen window, so NeonMon now re-asserts on-top after every focus change. Staying visible is the default, and hiding is an option.
- **Multiple monitors:** each strip can be moved to any monitor and remembers it. **Follow mouse** moves a hidden strip to the monitor the pointer is on. Testing on two monitors with different scaling exposed text drawn 25% too large on the second one, so fonts are now sized for each monitor's DPI.
- **Visibility:** the old hidden strip, a dark sliver with a thin line, nearly vanished on white pages and on dark video. Three designs were mocked up on four backgrounds, and a combination won: a tab hanging off the screen edge (its flat side against the edge) with a dark body, a bright bar, and a light outer ring.

![Hidden strips before and after the redesign](images/hidden-strips-before-after.png)

## October 5, 2026: performance and robustness

A profiling pass cut idle cost. Sampling now pauses while strips are hidden, the expensive process scan only runs while the panel is open, and hidden strips repaint only when what they show actually changes.

| | Before | After |
| --- | --- | --- |
| CPU, strips hidden | 0.52–0.70% of one core | 0.09–0.16% of one core |
| Private memory | 39 MB | 33–34 MB |

Measured by alternating before and after builds on the same machine.

Robustness work followed: single instance (launching again opens the running copy), recovery from display and taskbar changes, fullscreen handling, and origin checks on the local JSON bridge.

Smaller additions: the app icon, a visible reason when Claude data is stale (such as an expired CLI sign-in), a one-click **Open Claude CLI** shortcut to refresh it, and an immediate refresh when you peek.

## October 5, 2026: Quota pulse

The goal: one glance at Claude Code and Codex usage limits, to get the most out of both subscriptions without opening either app.

Before writing code, the layout went through mockups. Decisions that came out of that review:

- One combined strip rather than a separate app, so it shares NeonMon's tray, settings, and edge behavior.
- Both providers count down from 100% remaining, the way Codex reports it, rather than Claude's 0-to-100% used.
- Claude first and Codex second, each marked with its own icon instead of text labels.
- Peek shows each provider's 5-hour value, plus the weekly value on an amber chip only when weekly is the tighter limit.
- Codex reset credits are shown with their earliest expiry.

**No paid API usage** was a hard rule. Claude limits come from the data Claude Code already passes to its status line, and Codex limits come from its local session logs plus a read-only app-server call. An optional fallback reads Claude's plan usage endpoint with the existing CLI sign-in. It is off by default, never refreshes tokens, and never calls a model.

![First Quota pulse panel](images/history-quota-first.png)

Rendering also gained a fixed sample-data mode, so every UI change could be checked as pixel-identical against a baseline before and after.

## October 1, 2026: first version

NeonMon started as one dockable strip: a thin line on the screen edge that expands into a system panel with uptime, CPU, GPU, memory, free disk space, the busiest process, and GPU-timeout diagnostics.

The first build had a DPI bug: at 125% scaling, the labels above each value were clipped at the top (look at UPTIME, CPU, and GPU).

![First version with clipped labels](images/history-v1-clipped-labels.png)

The same day, the clipping was fixed across all three layouts, and drive cards became shortcuts that open the drive in File Explorer.

![Labels fixed](images/history-v2-dpi-fix.png)
