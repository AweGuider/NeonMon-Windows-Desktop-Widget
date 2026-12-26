# Focus pulse (beta)

Focus shows your tasks on the edge of your screen, sorted into four boxes, so the next thing to do is always in sight. It is off by default. Turn it on in **Settings → General → Pulses**.

[Back to the README](../README.md)

## What you need to know first

**Focus is not a to-do app.** You can't add tasks in it. It shows tasks from one file, and something else has to write that file: a small script or tool that reads your tasks from wherever you keep them. NeonMon doesn't come with one, but an AI agent such as Claude Code or Codex can write it for you.

NeonMon only reads the file. It never changes, moves or deletes your tasks.

To see how it looks first, choose **Try the example** in the empty Focus pulse. It shows sample tasks, not yours.

## Set it up

**With an AI agent**

1. Open **Settings → Focus → Board** and press **Copy** next to **AI prompt**.
2. Paste it into Claude Code or Codex. It asks where your tasks are, then writes the tool that makes the file. This uses your own plan with that agent; NeonMon itself never calls one.
3. The agent gives you one command that runs the tool again. Copy it, then press **Paste** next to **Refresh command**.

**By yourself**

Write a file named `focus-board.json` into `%LOCALAPPDATA%\NeonMon`. **Open folder** on the same Settings page takes you there. Focus updates as soon as the file changes.

## The four boxes

| Box | Meaning |
| --- | --- |
| **Do** | Urgent and important |
| **Plan** | Important, not urgent |
| **Hand off** | Urgent, but someone else or an AI agent can do it |
| **Drop** | Neither |

This way of sorting is known as the Eisenhower matrix. Below the boxes are **Favourites**, for things you want to do anyway, and **Unsorted**, for tasks with nothing to sort by yet.

## Use it

- Hover over a card to see the whole task: its first step, note and subtasks.
- Click a card to open the task where it lives, if the file has a link for it.
- Drag a card to another box, or right-click it and choose **Move to**. NeonMon remembers the move in its own file, `focus-overrides.json`. **Back to auto** undoes it.
- The refresh button runs your refresh command. Focus also runs it when you open the board and the file is older than 15 minutes.

## The file

```json
{
  "version": 1,
  "generated_at": "2026-12-26T09:00:00+01:00",
  "cards": [
    {
      "id": "water-plants",
      "title": "Water the balcony plants",
      "auto": "do",
      "step": "fill the watering can",
      "date": "2026-12-27",
      "goal": "home",
      "note": "Balcony",
      "subtasks": [
        { "text": "Tomatoes", "depth": 0, "done": true },
        { "text": "Herbs", "depth": 0, "done": false }
      ]
    },
    { "id": "plan-trip", "title": "Plan the spring trip", "auto": "plan" }
  ]
}
```

| Field | What it does |
| --- | --- |
| `id`, `title` | Required. Keep each `id` the same every time, or a card you moved loses its place. |
| `auto` | The box: `do`, `plan`, `handoff`, `drop` or `unsorted`. |
| `step` | A first action that takes under a minute. |
| `date` | The due date, as `YYYY-MM-DD`. |
| `late` | `true` shows "late" instead of "overdue", for tasks long past their date. |
| `goal` | A short word for what the task is for. |
| `fav` | `true` puts the card in Favourites. |
| `link` | Opens the task. Only `https://` and `obsidian://` links work. |
| `note` | The note or list the task comes from. |
| `subtasks` | Smaller steps, in order. `depth` from 0 to 3 indents them. |

Let your tool write a temporary file first and then replace the real one, so Focus never reads half a file.

## If something is wrong

- **"No board file yet"**: the file isn't there, or it isn't valid JSON.
- **A task is missing**: a card without an `id` or a `title` is left out.
- **Refreshing does nothing**: run your refresh command in a terminal and look at its message. It gets one minute to finish.

Focus is in beta, so its file and look may still change. Tell us what you think with **Ctrl+Alt+Shift+D** or **Report a problem** in any menu.
