# Changelog

Release notes for each version. When a version tag is pushed, the Release workflow copies the matching section into the GitHub release. The [devlog](docs/devlog.md) has the longer story with screenshots.

## v0.18.0

### What's new

- **Focus pulse (beta).** A board on the edge of your screen that sorts your tasks into Do, Plan, Hand off and Drop, with a first small step on every card. Hover over a card for the whole task, and drag it to another box. Focus is off by default, and it isn't a to-do app: it reads a file that another tool of yours writes. [How Focus works](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/blob/main/docs/focus.md) shows how to get one, for example from an AI agent.
- **Google Antigravity limits.** Quota pulse can show up to four limits. Turn on Gemini, or the limit Antigravity's Claude and GPT models share, in **Settings → Quota → Providers**. NeonMon never starts Antigravity itself, so these rows update while you use it.
- **Notes export and import.** Save all notes as Markdown files, which Obsidian reads, or as one backup file. Importing only adds notes you don't have, saves a backup first, and can be undone. It is in **Settings → Notes → Notes** and the Notes menu.
- **New Settings window.** Icons, tabs for each pulse, and every option in clear groups. Hotkeys and quota providers have their own pages, and scrolling is smooth. Your settings stay as they are; some moved: **Strip** is now **Layout**, and System's **Hidden tab** and **Peek** are now **Display**.
- **A new README** with guides for [quota setup](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/blob/main/docs/quota.md), [installing](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/blob/main/docs/install.md) and [Focus](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/blob/main/docs/focus.md).

### Improvements

- **System pulse:** CPU and GPU load now match Task Manager. GPU load should also work on AMD and Intel graphics, but that has not been tested yet.
- **Lighter:** NeonMon uses about a quarter less CPU while its pulses are hidden.
- **Quota pulse:** each Claude account keeps its own weeks and quests.
- **Quota pulse:** the Codex resets pill shows its whole expiry date.

### Fixes

- **Quota and System pulses:** numbers are no longer cut off at high display scaling.
- **Launcher settings:** dragging an entry in a scrolled list drops it where you let go.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.17.0...v0.18.0
## v0.17.0

### What's new

- **Tags in Notes.** Type `#` and a word anywhere in a note, such as `#work`. Tags show as small chips on the note's card and get an outline while you read or type. Search for `#work` to find every note with that tag.
- **Let Claude Code and Codex read your notes.** Turn on **Settings → Notes pulse → Notes → Let them read my notes**, then say "check my notes" in any project. It is off until you turn it on. It adds a small instruction file that tells them to read your notes and never change them, and turning it off removes that file.
- **Every pulse is on from the start.** New installs now show the Launcher and Notes too, not only System and Quota. If you already use NeonMon, your choice stays as it is. Turn any pulse on or off in **Settings → General → Pulses**.

### Fixes

- **Quota pulse:** Claude values should no longer stay at an old, higher number after Anthropic resets a limit early ([#8](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/issues/8)). NeonMon now keeps each Claude Code session's numbers apart and shows the most recent answer. This was tested with simulated sessions, not yet with a real early reset, so please report it if yours still looks wrong.
- **Quota pulse:** limits from two Claude accounts are now kept apart. Switching accounts with `/login` has not been tested yet.
- **Hidden pulses are easier to find** ([#9](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/issues/9)). A pulse peeks for a moment when you turn it on, so you see where it went. A pulse on an edge between two monitors moves to a free edge, because the pointer slips past a tab there.
- **Notes:** closing a note you were reading could sometimes crash NeonMon. It no longer does.
- **Building from source:** `build.bat` works on a fresh copy of the code. Before, it stopped because it skipped downloading a package.
- **Problem reports:** the area, how bad it is and how often it happens now reach the GitHub form, and you can leave the area open if you are not sure.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.16.0...v0.17.0
## v0.16.0

### What's new

- **Report a problem.** **Ctrl+Alt+Shift+D**, any pulse's right-click menu, the tray menu or **Settings → Support** opens a short form: what went wrong, how bad it is, and pictures if you like. NeonMon then saves a report file, or opens a filled-in GitHub issue for you to finish. Nothing leaves your PC by itself, you can read every section before sharing, and notes, Launcher items, accounts and your user name are never included.
- The report replaces **Save diagnostics snapshot** and `diagnostics.log`. It also covers Codex and Claude reads, memory and recent events, so setup problems are easier to solve.
- **Crash offers.** If NeonMon crashes, it keeps a small record on your PC and offers once, at the next start, to report it. **Settings → Support → Offer to report crashes** turns that off.
- The **Support** page is grouped into Help, Support NeonMon and Project.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.15.0...v0.16.0
## v0.15.0

### What's new

- **Read notes before editing.** A click opens a note over the whole Notes panel to read and scroll. Drag to select text, double-click for a word, triple-click for the whole note. **Edit** or **E** starts typing in the same place; **Back** or **Esc** returns to the list. New notes still open ready to type.
- **Lists in Notes.** Press Space after `-`, `*`, `+`, `•`, `1.` or `1)` and the line becomes a list item; **Shift+Enter** starts the next one, and an empty item ends the list. **Ctrl+Z** right after keeps it plain text.
- **Character count.** The number next to "saved" turns amber near the 4,000-character limit and red at it. You can type past it; only the first 4,000 characters are saved, and a message with **Undo** gives the rest back.
- **Add to the Launcher from its menu.** Right-click the pulse, a tile or a profile pill to add a file, folder or link right there, with undo.

### Improvements

- **Notes:** the color filter fades and locks while notes are selected, so it can't be mistaken for the colors that recolor them. Notes you recolor stay in the list until the selection ends.
- **Notes:** undo messages no longer let clicks through to the notes under them.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.14.1...v0.15.0
## v0.14.1

### Fixes

- **Codex CLI:** **Open Codex CLI** works with Codex installed through winget. Before, it could stop with "this CLI has no complete local package".
- **Menus:** Switching **Menu style** to Windows and back to NeonMon dark takes effect right away instead of after a restart.
- **Memory:** The standalone build uses about 40 MB less memory. The download is about the same size, but it takes about 60 MB more disk space once installed.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.14.0...v0.14.1
## v0.14.0

### What's new

- **Launcher profiles.** Up to five profiles, such as Work and Gaming, each with its own color and tiles, under an **Always** row that stays in every profile. Switch with the pills in the Launcher, add one with **+**, and right-click a pill to rename, recolor, move or delete it (with undo). One tile can be in several profiles. Your existing tiles move into Always (the first 8) and a profile named Main, and `settings.json` is backed up first.
- **Ctrl+Alt+L** switches to the next profile from any app and briefly peeks the Launcher with its name. It can be changed in **Settings → Launcher pulse → Entries**.
- **Choose your Peek tiles.** Right-click a tile for **Show in Peek** or **Remove from Peek**, or Ctrl+click it. With Peek full, the menu asks which tile the new one replaces.
- **Show in.** A tile's menu puts it in Always or in any profiles, and dragging a tile between the Always row and the profile does the same.
- **Ctrl+Left / Ctrl+Right** move the selected profile once you've clicked a pill.
- The hidden tab shows Always tiles in cyan and the profile's tiles in its color, and the Settings Entries page shows one set at a time.
- Menu items show their keys, such as **F2** for Rename and **Del** for Remove.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.13.0...v0.14.0
## v0.13.0

### What's new

- **Titles in Notes.** Type `#`, `##` or `###` at the start of a line and it turns into a heading as you type, the way Notion does it. A note's first heading becomes its title on the card and in the peek. Notes are still saved as plain Markdown.
- **Select several notes.** Ctrl+click, Shift+click or Ctrl+A selects notes, and a bar at the bottom colors, pins, archives or deletes them all at once, with undo.
- **Nine note colors.** Blue, pink, yellow and white join the others. Pick a color while typing with the dots under the note or **Alt+0…9**, and filter by several colors at once. Notes that were "pink" before keep their red.
- **Longer previews.** Cards show up to three lines, wrapped at words, and **Ctrl+wheel** scrolls a long note in place. The list and the editor scroll smoothly.
- **A new Notes tab.** The hidden tab shows one block per note in its color, longer for longer notes.
- **Tooltip size.** **Settings → General → Tooltip size** makes tooltips bigger; Medium is the new default. Tooltips now sit above the pointer and stay on screen.
- **The ✕ turns a pulse off.** The red ✕ in a pulse's header now turns off that pulse instead of closing NeonMon. **Exit** stays in the tray menu.
- **Codex resets.** The reset pill's tooltip in Quota pulse shows when the next reset credit expires.

### Fixes

- A pulse that Windows dropped behind another window comes back on top after every app switch, also with **Over fullscreen apps → Hide**.
- Small text no longer runs its letters together.
- **Notes:** a long note opens within the editor and scrolls; clicking a note puts the cursor at the end instead of selecting everything; and a click outside an open note only closes it instead of opening the note under the pointer.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.12.1...v0.13.0
## v0.12.1

### Fixes

- **Notes:** Esc while typing closes only the note; the pulse stays open, and a second Esc hides it.
- **Notes:** Opening the pulse with a click gives it the keyboard at once, so **N** starts a note without a second click. Opening it by hover still never takes focus.
- **Notes:** A new note no longer says "saving" before anything is typed.
- **Notes:** The key hints under a note you are typing fit narrow strips, and the pointer no longer flickers over the text.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.12.0...v0.12.1
## v0.12.0

### What's new

- **Launcher pulse.** A grid of tiles for apps, shortcuts, files, folders, web links and app links, on its own edge tab. Drop files or links onto it to add them, drag tiles to reorder, right-click a tile to rename or remove it (with undo), and manage the list in **Settings → Launcher pulse → Entries**. Missing targets are marked instead of failing silently, and everything opens through Windows, never as a command line.
- **Notes pulse.** Quick notes on the screen edge: type straight into the strip, pin, drag to reorder, sort, tag with colors, search, and archive with undo. **Ctrl+Alt+N** starts a new note from anywhere, and a resizable Custom size keeps the same share of each monitor.
- **Both are optional.** Turn them on in **Settings → General → Pulses** or the tray menu's **Pulses**. Any number of pulses can share an edge without overlapping.

### Improvements

- The Settings page list scrolls with the mouse wheel when it no longer fits.
- A pulse that is turned off no longer runs its hover check, and Launcher and Notes create their windows only once they are turned on.
- The Launcher draws its highlights and icons once instead of every animation frame, and uses sharper icons above 200% scaling.
- **Diagnostics snapshot.** If a pulse ever goes missing, **Ctrl+Alt+Shift+D** or **Save diagnostics snapshot** in the tray menu writes what Windows reports about each pulse to `%LOCALAPPDATA%\NeonMon\diagnostics.log`, so the problem can be traced.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.11.0...v0.12.0
## v0.11.0

### What's new

- **Set up Claude Code or Codex from NeonMon.** Without either CLI, Quota pulse shows **Set up** instead of empty rows. **Settings → Quota pulse → Setup** installs, signs in to, and updates each CLI in a terminal you can watch, shows the installed and latest versions, and connects Claude's status line after you confirm, keeping a backup of `settings.json`. NeonMon never installs anything in the background.
- **Monitor map.** Each pulse's Strip page shows your monitors as a map to pick from; hovering one shows its number on that screen.

### Fixes

- A hidden tab now opens its peek only when the pointer rests on the tab itself for a moment, not when it passes near it, so browser and terminal tabs underneath stay clickable ([#4](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/issues/4)).
- Strips stay on their monitor when Windows reorders displays, including between a physical login and Remote Desktop, with a separate saved monitor for each. Thanks to @BugBuster for the fix ([#5](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/issues/5), [#6](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/pull/6)).

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.10.0...v0.11.0
## v0.10.0

### What's new

- **Installer.** Each release now also has two setup files, small and standalone. They install for your user only, without an admin prompt, can turn on Start with Windows, close NeonMon before updating, and ask on uninstall whether to keep your settings and quota history. **Settings → Support → Uninstall** opens the uninstaller for installed copies. The zips are still there.
- **Interaction sounds.** A faint tick when the pointer reaches a new button and a soft wood-block click, played on one continuous audio stream so nothing gets cut off. Peek, open and hide, and success and failure sounds are there too, off by default. **Settings → Audio** has the master switch, volume, and each category. Sounds follow the Windows volume and never replace what a pulse shows.
- **Easier Settings.** Each pulse page is split into sub-pages (Strip, Hidden tab, Peek; Strip, Display, Min-max, Claude, Codex), rows are grouped into sections, duplicate labels are renamed, and the window scrolls with the keyboard. Ctrl+Tab moves between pages.

### Improvements

- Release notes now come from `CHANGELOG.md`.
- The downloads are still not code-signed, so Windows SmartScreen may ask for confirmation the first time.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.9.0...v0.10.0
## v0.9.0

### What's new

- **Min-max mode, on by default.** A daily quest splits what's left of the weekly limit across the days to the reset. The Large layout shows today's progress and whether you're on track to max out or how much will go unused; Small and Medium show today's slice on the weekly bar. Finishing it lights the provider's dot on the hidden tab for the rest of the day.
- **Results view.** A Quota / Results switch in the header shows quests this week, last week's result with a streak of maxed weeks, and the last 8 weeks. Past Codex weeks are rebuilt from local session logs; Claude history starts on first run.
- **Weekly ends soon.** The last 24 hours of a week are flagged while 25% or more is left.
- **Settings → Quota pulse → Min-max** turns each part on or off, sets what counts as maxed (90/95/100%), and has a Reward option that shows low quota in ice instead of amber and red.

### Improvements

- The ahead/behind pace line is gone; with min-max off, the Large layout shows the daily budget on its own.
- Small and Medium rows have faint outlines and a divider between providers.
- History stays on your machine in `quota-history.json`.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.8.0...v0.9.0

## v0.8.0

### What's new

- **Update notice.** Once a day NeonMon asks GitHub whether a newer release exists and tells you once per version; the tray menu and Settings → Support keep showing it until you update. Nothing is downloaded or installed. Turn it off with Settings → General → Check for updates.
- **Downloads.** Each release now has two zips for 64-bit Windows: a small one that needs the .NET 9 Desktop Runtime, and a standalone one with .NET included.

### Improvements

- The exe's details show AweDev as company and copyright.

**Full Changelog**: https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/compare/v0.7.1...v0.8.0
