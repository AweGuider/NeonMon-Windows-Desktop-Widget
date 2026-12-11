namespace NeonMon.Services;

// What "Copy a prompt for your AI agent" puts on the clipboard: enough for Claude Code or Codex to build an exporter
// that writes the board file from wherever the user keeps tasks.
internal static class FocusSetupPrompt
{
    public static string Text(string boardPath) => $$"""
        Build me a small exporter for NeonMon's Focus pulse.

        Focus is an Eisenhower board on my desktop. It reads one JSON file and never writes it:
        {{boardPath}}

        Read my open tasks from where I keep them (ask me where: a notes folder, a task app export, a file), sort them, and write that file. Write it to a temporary file first, then replace the real one, so NeonMon never reads half a file. Then give me one command that reruns the exporter; I'll paste it into NeonMon as the refresh command.

        The file:
        {
          "version": 1,
          "generated_at": "2026-12-11T09:00:00+01:00",
          "cards": [
            {
              "id": "a stable id, the same on every run",
              "title": "Apply: gameplay programmer role",
              "auto": "do",
              "step": "open the job post, read the first line",
              "date": "2026-12-12",
              "late": false,
              "goal": "job",
              "fav": false,
              "link": "obsidian://open?vault=Notes&file=Job%20search",
              "note": "Job search",
              "subtasks": [ { "text": "Read the job post", "depth": 0, "done": true } ]
            }
          ]
        }

        Rules:
        - "auto" is the box: "do" (urgent and important), "plan" (important), "handoff" (urgent, can go to someone or an agent), "drop" (neither), or "unsorted" (nothing to sort by yet).
        - Urgent: due within 7 days. Important: matters to a goal I care about. Ask me how I mark importance.
        - "id" and "title" are required. Everything else is optional; leave out what my tasks don't have.
        - "step" is a first action that takes under a minute. Leave it out rather than invent one.
        - "date" is YYYY-MM-DD. Set "late" to true when the date is more than 7 days past: NeonMon then shows "late" instead of "overdue".
        - "link" opens the task where it lives; NeonMon opens only obsidian:// and https:// links.
        - "subtasks" keep their order; "depth" is 0 to 3.
        - Read my tasks only. Never change, move or delete them.
        """;
}
