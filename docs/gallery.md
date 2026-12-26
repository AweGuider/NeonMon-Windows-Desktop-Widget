# Gallery

All screenshots are rendered by NeonMon itself (`NeonMon.exe --render-preview <file> <size> --strip <system|quota|launcher|notes> --state <Hidden|Peek|Open> --sample --scale 125`, with `--setup <none|claude|statusline>` for the Quota pulse set-up states, and `--render-settings <file> <General|System|Quota|Launcher|Notes|Audio|Support>[/<sub-page>] --sample --scale 125` for the Settings window, e.g. `Quota/Min-max`) at 125% scaling with fixed sample data, so they are reproducible and contain no live system data. `--scale` renders at that scaling on any monitor.

[Back to the README](../README.md)

## System pulse

**Large**

![System pulse, large layout](images/system-large.png)

**Medium**

![System pulse, medium layout](images/system-medium.png)

**Small**

![System pulse, small layout](images/system-small.png)

## Quota pulse

Claude Code is listed first and Codex second. Values count down from 100% remaining. The tick on each bar marks where usage would be at an even pace through the window, the amber ▲ line is a "use it or lose it" hint (at least half the 5-hour quota is left but it resets within an hour), and the chip under Codex shows available reset credits and the earliest expiry.

The Daily quest column is min-max mode: what's left of the weekly limit, divided by the days to the reset, with how far today has got. Small and Medium show today's quest as a lighter slice of the weekly bar.

**Large**

![Quota pulse, large layout](images/quota-large.png)

**Medium**

![Quota pulse, medium layout](images/quota-medium.png)

**Small**

![Quota pulse, small layout](images/quota-small.png)

**Results**

**Results** in the header shows quests this week (filled for done, amber for missed, dashed for today), last week's result and streak, and the last 8 weeks, with the current week as an open bar.

![Quota pulse Results view, large layout](images/quota-results.png)

## Launcher pulse

Tiles for apps, shortcuts, files, folders, web links and app links. The **Always** row stays the same in every profile; below it, the profile pills switch the rest. Up to five profiles each have their own color and tiles, and one tile can be in several profiles. Small, Medium and Large show 4, 6 or 8 tiles per row: one row of Always and up to two of the profile, and the pulse fits each profile's height. Click a pill or press **Ctrl+Alt+L** to switch, **+** to add a profile, and right-click a pill to rename, recolor, move or delete it; with the Launcher clicked, **Ctrl+Left** and **Ctrl+Right** move the selected profile. Drop files or links onto the Always row or the profile area to add them there, or right-click to add them, and drag tiles to reorder or between the two. Right-click a tile for **Show in** (Always or which profiles) and **Show in Peek**, or Ctrl+click it to put it in Peek or take it out. A tile whose target is gone is outlined in red and marked, and tiles in Peek carry a lit corner in their row's color.

**Large**

![Launcher pulse, large layout](images/launcher-large.png)

**Medium**

![Launcher pulse, medium layout](images/launcher-medium.png)

**Small**

![Launcher pulse, small layout](images/launcher-small.png)

## Notes pulse

Quick notes on the screen edge. Click a note to read it, pin notes to the top, drag to reorder or pick a sort, mark with nine colors and filter by several at once, search, and archive with undo. A `#` and a word, such as `#work`, is a tag: the card shows it as a chip, and searching for `#work` finds every note with it. A line starting with `#`, `##` or `###` becomes a heading as you type, and the first heading is the note's title on its card. Space after a marker such as `-` or `1.` starts a list. Cards show up to three lines; **Ctrl+wheel** scrolls a longer one in place. **Ctrl+Alt+N** starts a new note from anywhere. Small and Large are fixed sizes; Custom is dragged from the grip and keeps the same share of each monitor.

**Large**

![Notes pulse, large layout](images/notes-large.png)

**Small**

![Notes pulse, small layout](images/notes-small.png)

**Reading a note**

A click opens the note over the whole panel. Its text can be selected and copied; **Edit** or **E** starts typing, and **Back** or **Esc** returns to the list.

![Notes pulse reading a note over the whole panel](images/notes-read.png)

**Typing a note**

Headings show their size while you type. The dots under the note set its color, and **Alt+0…9** does the same from the keyboard. The number next to "saved" counts the characters.

![Notes pulse, typing a note with headings and the color dots](images/notes-edit.png)

**Selecting notes**

Ctrl+click, Shift+click or Ctrl+A selects notes. The bar at the bottom colors, pins, archives or deletes them together, with undo.

![Notes pulse with four notes selected and the bulk bar](images/notes-select.png)

**Archive**

Archived notes keep their color and can be restored or deleted for good.

![Notes pulse Archive view](images/notes-archive.png)

## Peek

Hovering over a tab shows the headline numbers without opening the panel. Quota pulse shows each provider's 5-hour value, plus the weekly value on an amber chip when the weekly quota is the lower of the two. System pulse shows CPU and GPU load, free space on the system drive, and uptime by default; a drive turns amber when it is nearly full. **Settings → System pulse → Peek** picks the values, including temperatures, memory, and other drives.

![Quota pulse peek](images/quota-peek.png) &nbsp; ![System pulse peek](images/system-peek.png)

The Launcher's peek shows the profile's Peek tiles, the first three until you pick your own, and opens the full grid from its last button; after **Ctrl+Alt+L** it briefly shows the new profile's name; the Notes peek shows the first notes, pinned ones first.

![Launcher pulse peek](images/launcher-peek.png) &nbsp; ![Notes pulse peek](images/notes-peek.png)

**Set up**

Without the Claude Code or Codex CLI, Quota pulse shows a Set up prompt instead of empty rows. It opens **Settings → Quota pulse → Setup**.

![Quota pulse Set up prompt when no CLI is installed](images/quota-setup.png)

## Hidden tabs

The hidden state is a small tab hanging off the screen edge: a dark body with bright bars, inside a light outer ring. The system tab shows CPU load on the inner line and GPU load on the line nearest the screen edge, averaged over 15 seconds; **Settings → System pulse → Hidden tab** picks up to two metrics, or none for a plain bar. The quota tab shows two lines, split into a Claude half and a Codex half with brand-colored circles at the ends: the weekly limit on the line nearest the screen edge, outlined in amber, and the 5-hour limit inside it. **Hidden tab → One line** in the Quota pulse menu switches back to a single line showing whichever limit is tighter. The Launcher tab shows a cyan square per Always tile, a tick, then a square per tile of the active profile in its color, and the Notes tab one block per note in its color, longer for longer notes, with pinned notes first.

![System, Quota, Launcher and Notes hidden tabs, docked to the bottom edge](images/hidden-tabs.png)

![Hidden tabs before and after the redesign, on four backgrounds](images/hidden-strips-before-after.png)

## Settings

**Report a problem**

**Ctrl+Alt+Shift+D** or **Report a problem** in any menu opens a short form. NeonMon saves a report file or opens a filled-in GitHub issue; nothing is sent by itself.

![The report window](images/report.png)

**Settings…** in any menu opens a window with general options, interaction sounds, support links, and a page for each pulse, split into sub-pages such as Strip, Peek, Min-max, and one per quota provider. The right-click menus can also switch to a dark style there.

![Settings window, Quota pulse Min-max page](images/settings.png)

The General page holds the options that apply to every pulse, including which pulses are on, the tooltip size, the hold-to-peek hotkey, and the daily update check.

![Settings window, General page](images/settings-general.png)

The Audio page turns interaction sounds on or off, sets their volume, and picks which interactions play one.

![Settings window, Audio page](images/settings-audio.png)

The Setup page walks through installing, signing in to, and updating the Claude Code and Codex CLIs, and connecting Claude's status line. Each step opens a terminal you can watch or asks before it changes anything.

![Settings window, Quota pulse Setup page](images/settings-setup.png)

Each pulse's Strip page picks its monitor on a map of your displays. Hovering a monitor shows its number on that screen.

![Settings window, System pulse Strip page with the monitor map](images/settings-monitor.png)

The Launcher's Entries page shows one set at a time, picked by the Always and profile pills at the top, in that set's own order. It lists each tile with its target, takes drops from Explorer, adds files, folders and links by browsing, and offers **Show in…** on each row. A missing target shows in red. The switch-profile hotkey is set at the bottom of the page.

![Settings window, Launcher pulse Entries page](images/settings-launcher.png)

The Notes page sets the hotkey that starts a new note from any app, and lets Claude Code and Codex read your notes if you turn that on.

![Settings window, Notes pulse page](images/settings-notes.png)
