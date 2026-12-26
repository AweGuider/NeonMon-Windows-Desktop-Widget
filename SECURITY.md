# Security policy

## Supported versions

Only the latest commit on `main` and the most recent release receive fixes.

## Reporting a vulnerability

Please do not open a public issue for security problems. Report them privately through GitHub instead: open the repository's **Security** tab and choose **Report a vulnerability**. You will get a reply within a week, and a fix or a decision within 30 days.

Include what you found, the steps to reproduce it, and the NeonMon version or commit.

## What NeonMon touches

These are the parts most relevant to a security review:

- **Local JSON bridge:** off by default. When enabled it listens only on `127.0.0.1`, serves read-only data, accepts no commands, and answers browser requests only from loopback origins or origins you add to `HtmlBridgeAllowedOrigins`.
- **Claude CLI sign-in:** the optional Claude endpoint fallback (off by default) reads `~/.claude/.credentials.json` to call Anthropic's plan-usage endpoint. NeonMon never writes, refreshes, logs, or sends that token anywhere else.
- **Codex:** NeonMon runs the local `codex app-server` and calls only `account/rateLimits/read`. It never calls methods that consume quota or reset credits.
- **Antigravity:** off by default. Its status line script saves only the limits, their reset times, the plan name and the CLI version, and drops everything else it is given, such as your email. NeonMon never starts `agy` in the background.
- **Focus refresh command:** off until you paste one. NeonMon runs exactly that command, with your own rights, when you press refresh or open a board older than 15 minutes. Only paste a command you trust. The board file itself can't start programs: only `https://` and `obsidian://` links open.
- **No model calls and no API keys:** NeonMon never sends prompts to any AI service.
- **Notes for AI agents:** off by default. **Let them read my notes** writes one instruction file, `neonmon-notes\SKILL.md`, to `~/.claude/skills` and `~/.agents/skills`; turning it off removes it. The file tells Claude Code and Codex where `notes.json` is and to only read it. Your notes then reach that AI service whenever you ask an agent to check them.
- **Problem reports:** a report is built only when you ask for one and stays on your PC until you share the file or press Create on GitHub. It lists fixed technical values, never note text, Launcher items, tokens, account details or paths, and you can read and leave out each section. A crash leaves a local record of the error type and method names, never its message; it is ignored after 30 days. Opening a GitHub issue puts your title, details, area, version and Windows build in the link. The last five report files made for GitHub are kept in `%LOCALAPPDATA%\NeonMon\reports`.
- **Hardware sensors:** NVIDIA and MSI sensor access is read-only. NeonMon never writes embedded-controller registers.
