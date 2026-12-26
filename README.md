<p align="center">
  <img src="docs/images/readme-hero.webp" width="100%" alt="NeonMon. The edge of your screen put to work. On the top edge of a screen, AI limits show their percentages, next to thin tabs for PC stats, apps and notes.">
</p>

<p align="center">
  <a href="https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/actions/workflows/build.yml"><img src="https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <a href="https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/releases"><img src="https://img.shields.io/github/v/release/AweGuider/NeonMon-Windows-Desktop-Widget?include_prereleases" alt="Release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/AweGuider/NeonMon-Windows-Desktop-Widget" alt="License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6?logo=windows&logoColor=white" alt="Platform: Windows 10 | 11">
  <a href="https://ko-fi.com/awedev"><img src="https://img.shields.io/badge/Ko--fi-Buy%20a%20cappuccino-794BC4?logo=ko-fi&logoColor=white" alt="Support on Ko-fi"></a>
</p>

# NeonMon: a Windows widget for AI usage limits, PC stats, apps and notes

NeonMon is a free, open-source Windows widget that lives on the edge of your screen. It shows your AI usage limits and PC stats, opens your apps and keeps your notes, one hover away. Use all of it, or only the parts you like.

It reads the limits of Claude Code, Codex and Google Antigravity. No API key, no paid API calls.

**[Download for Windows 10 and 11](#download)** &nbsp; [See the pulses](#the-pulses) &nbsp; [FAQ](#faq)

## How it works

Each part of NeonMon is a **pulse**: a small panel with its own tab. It never takes a taskbar slot and does not steal focus.

![Hidden: a thin tab on the edge. Peek: hover for the main numbers. Open: click for the full panel.](docs/images/readme-how.webp)

Put each pulse on any edge of any monitor, choose its size, and turn off the ones you don't need.

## The pulses

### Quota pulse: Claude Code, Codex and Antigravity limits

See a limit coming before it stops your work.

- 5-hour and weekly limits side by side, with reset times and a mark for an even pace.
- A daily quest splits what's left of the week, so less quota goes unused.
- Antigravity's limits are extra rows you can turn on.

![Quota pulse with Claude, Codex, Gemini and Claude + GPT limits, reset times and a daily quest](docs/images/readme-quota.webp)

### System pulse: CPU, GPU, memory and disks

Check your PC without opening another app.

- Load, free space, uptime, the busiest process and GPU timeouts. Temperatures where your hardware shares them.
- You choose what the tab and the peek show.

![System pulse with uptime, CPU, GPU, memory and free disk space](docs/images/readme-system.webp)

### Launcher pulse: your apps, files, folders and links

Profiles such as Work and Gaming keep each set of tiles apart.

- **Ctrl+Alt+L** switches the profile from any app.
- The **Always** row stays the same in every profile.

![Launcher pulse with an Always row and a Work profile](docs/images/readme-launcher.webp)

### Notes pulse: quick notes from any app

**Ctrl+Alt+N** starts a note wherever you are.

- Headings, lists, colors, #tags, pins and search.
- Export to Markdown files that Obsidian reads, and import back without changing the notes you have.
- If you turn it on, Claude Code and Codex can read your notes, so "check my notes" works in any project.

![Notes pulse with colored notes and tags](docs/images/readme-notes.webp)

### Focus pulse (beta)

A board that sorts your tasks into Do, Plan, Hand off and Drop. It is off by default and needs a tool of yours that writes its task file. [How Focus works](docs/focus.md)

More screenshots are in the [gallery](docs/gallery.md).

## Download

1. Download `NeonMon-<version>-standalone-setup.exe` from the newest [release](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/releases).
2. Run it. If Windows SmartScreen warns, choose **More info → Run anyway**. The downloads are not code-signed.
3. Want AI limits? Click **Set up** on the Quota pulse. It needs the command-line tool of Claude Code, Codex or Antigravity, and walks you through it.

[Smaller downloads, zip files, updating and uninstalling](docs/install.md)

## Light and private

- With its pulses hidden, NeonMon uses about 0.25% of one CPU core and about 50 MB of memory. That was measured on one PC with the small download and the four pulses that are on by default; the standalone download may use more memory.
- It never calls a model and never uses API keys. [Where each number comes from](docs/quota.md#where-the-numbers-come-from)
- Once a day it asks GitHub for a newer version. It sends no account or usage data, never installs anything by itself, and you can turn it off in **Settings → General → Check for updates**.

## FAQ

### How do I see my Claude Code usage limit on Windows?

Install NeonMon and click **Set up** on the Quota pulse. The steps install the Claude Code CLI if needed, let you sign in, and connect its status line. Your 5-hour and weekly limits then stay on the screen edge.

### When does my Claude Code 5-hour limit reset?

Quota pulse shows the reset time for both the 5-hour and the weekly limit, with a countdown, so you don't have to run `/usage`.

### Does it show Codex usage limits too?

Yes. Codex limits and reset credits show side by side with Claude, read from local session logs and a read-only call that does not consume quota.

### Can I use it without any AI tools?

Yes. Turn off the Quota pulse in **Settings → General → Pulses**. The other pulses don't need it.

### Does NeonMon use my API key or cost tokens?

No. It reads data that the command-line tools already have on your PC and never calls a model.

### Does it work with the Claude desktop app?

Not directly. The desktop app does not run status lines, so Claude values refresh when you use the `claude` CLI. An opt-in fallback can read the usage endpoint instead.

### Does it run on macOS or Linux?

Not yet. NeonMon is Windows 10/11 only for now, and a macOS version is planned. Watch the repo's releases to hear when it's ready.

## More

- [Gallery](docs/gallery.md): every pulse and size
- [Devlog](docs/devlog.md): how NeonMon grew, with screenshots
- [Changelog](CHANGELOG.md)
- [Local JSON for your own dashboards](docs/json-bridge.md)
- [Contributing and building from source](CONTRIBUTING.md)
- [Security](SECURITY.md)

Something wrong? Press **Ctrl+Alt+Shift+D** or choose **Report a problem** in any NeonMon menu.

## Support AweDev

If NeonMon saved you time, you can buy a cappuccino to support future releases and testing. Support is optional; NeonMon stays free.

[☕ Buy a Cappuccino on Ko-fi](https://ko-fi.com/awedev)

## License

[MIT](LICENSE) © 2026 AweDev

> Unofficial. NeonMon is not affiliated with, endorsed by, or sponsored by Anthropic, OpenAI or Google.
