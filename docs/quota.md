# Quota pulse: setup and data sources

Quota pulse shows the 5-hour and weekly limits of Claude Code, Codex and, if you turn it on, Google Antigravity.

[Back to the README](../README.md)

## Set it up

Quota pulse needs the Claude Code CLI, the Codex CLI, or both, and each needs a paid plan: Claude Pro, Max, Team, Enterprise, or a Console account; ChatGPT Plus, Pro, Business, Edu, or Enterprise. When neither CLI is found, Quota pulse shows **Set up** instead of empty rows, and it links to **Settings → Quota → Setup**:

- **Install CLI** opens a terminal you can watch, with `winget install Anthropic.ClaudeCode` or `winget install OpenAI.Codex`. **Update** later runs the matching update command for how the CLI was installed (winget, npm, or Anthropic's installer). While Settings is open, the step shows the installed version and, when **Check for updates** is on, the latest one from the same channel (winget's catalog or the npm registry), and the button disappears once you're up to date. The terminal ends with a one-line result and closes when you press Enter. Tools run by their full path (`npm.cmd`, not `npm`), so PowerShell's default execution policy doesn't block them, and a button only appears when its tool is on this PC. NeonMon never downloads or installs anything in the background.
- **Sign in** opens the CLI so you can sign in with your browser. It shows as done once that provider's limits arrive; NeonMon never opens either CLI's sign-in files.
- **Node.js** and **Connect status line** (Claude only) install Node.js with winget and, after you confirm, add NeonMon's status line to `~/.claude/settings.json`. A copy of the file is saved as `settings.json.neonmon-backup` first, and any status line it replaces is shown before you confirm.
- **Antigravity** has the same steps once you turn on **Show Gemini limit** or **Show Claude and GPT limit** in **Settings → Quota → Providers**. Both are off by default. Its status line goes into `~/.gemini/antigravity-cli/settings.json` and shows below Antigravity's own.
- **Other ways to install** lists Anthropic's, OpenAI's and Google's own installers, and npm commands when npm is installed, to copy. It opens by itself when winget isn't available.

NeonMon finds each CLI on PATH (including PATH changes made after it started) and in the folders winget, npm, and the official installers use.

## Where the numbers come from

Quota pulse never calls a model and never uses API keys. Its sources are local:

- **Claude Code:** the plan limits Claude Code passes to its status line. This needs [Node.js](https://nodejs.org). The script ships as `tools\neonmon-statusline.js` next to `NeonMon.exe`, and **Connect status line** in **Settings → Quota → Setup** adds it for you. To do it by hand, **Copy setting** in **Settings → Quota → Providers** copies the line below with the right path. Paste it into `~/.claude/settings.json`; it replaces any status line you already have:

  ```json
  "statusLine": { "type": "command", "command": "node \"<path-to-NeonMon>/tools/neonmon-statusline.js\"" }
  ```

  The script writes `%LOCALAPPDATA%\NeonMon\claude-statusline.json` whenever a CLI session renders its status line. The Claude desktop app does not run status lines, so Claude values refresh only when you use the `claude` CLI; older values are marked stale. **Open Claude CLI** in the Quota pulse menu opens a terminal and starts `claude` in the CLI folder set in **Settings → Quota → Providers** (your user folder by default). **Open Codex CLI** works the same way for Codex.

  When several people or plans share the CLI, each Claude account keeps its own weeks and quests. The script tells accounts apart by a one-way hash of the account id in `~/.claude.json`; it never saves the id or the email.
- **Antigravity (off by default):** the plan limits Google's Antigravity CLI passes to its status line, through `tools\neonmon-agy-statusline.js`. This needs [Node.js](https://nodejs.org) too. The script writes only the limits, their reset times, the plan name and the CLI version to `%LOCALAPPDATA%\NeonMon\antigravity-statusline.json`, and drops everything else Antigravity passes, such as your email and folder names. Values refresh only while you use `agy` in a terminal. NeonMon never starts `agy` in the background, because Google doesn't support that on personal plans.
- **Codex:** the recent session logs under `~/.codex/sessions`, plus a read-only `codex app-server` call (`account/rateLimits/read`) for fresh limits and reset credits: every 10 minutes while Codex is in use (2 or 5 in **Settings → Quota → Providers**), every 45 minutes otherwise, once just after a planned reset, and when you reveal the Quota pulse if the last read is over a minute old. The read does not consume quota.
- **Claude live endpoint fallback (off by default):** when enabled in **Settings → Quota → Providers** and the statusline data is older than 2 minutes while the Quota pulse is revealed, 5 minutes while Claude is in use (2 or 10 in settings), or 45 minutes otherwise, NeonMon reads plan usage from `api.anthropic.com/api/oauth/usage` with the existing Claude CLI sign-in in `~/.claude/.credentials.json`. Claude counts as in use while the statusline, the endpoint's usage, or a Claude Code transcript under `~/.claude/projects` changes; NeonMon only receives change notifications for transcripts and never reads them. It only reads that file, never refreshes or stores tokens, waits at least two minutes between requests, backs off on errors, and skips the call when the sign-in has expired. The endpoint is undocumented and may change.

Values show remaining quota by default; switch to used quota with **Show quota as** in the Quota pulse menu or Settings. Run `NeonMon.exe --dump-quota quota.json` to write the current quota data to a file.

## Show or hide a provider

**Settings → Quota → Providers** turns each limit on or off. Claude and Codex are on from the start. With every limit off, the Quota pulse turns itself off.

With three or four limits, the hidden tab changes its look. **Settings → Quota → Display → Tab lines → Beads** shows them as beads instead.
