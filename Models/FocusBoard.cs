using System.Text.Json.Serialization;

namespace NeonMon.Models;

// The four Eisenhower boxes, then tasks that carry nothing to sort by.
internal enum FocusBox
{
    Do,
    Plan,
    Handoff,
    Drop,
    Unsorted
}

// A board file written by an outside tool. NeonMon only reads it; manual moves go to a separate overrides file.
internal sealed class FocusBoard
{
    public int Version { get; set; }
    public DateTimeOffset? GeneratedAt { get; set; }
    public List<FocusCard> Cards { get; set; } = [];

    public static FocusBoard Sample(DateTime now)
    {
        var day = DateOnly.FromDateTime(now);
        string In(int days) => day.AddDays(days).ToString("yyyy-MM-dd");
        FocusCard Card(string title, FocusBox box, string? step, string? date = null, string? goal = null, bool fav = false, bool late = false) =>
            new() { Id = title, Title = title, Auto = box, Step = step, Date = date, Goal = goal, Fav = fav, Late = late };
        return new FocusBoard
        {
            Version = 1,
            GeneratedAt = new DateTimeOffset(now.AddMinutes(-12)),
            Cards =
            [
                Card("Apply: gameplay programmer role", FocusBox.Do, "open the job post, read the first line", In(1), "job"),
                Card("Portfolio: record demo walkthrough", FocusBox.Do, "start OBS and press record", In(3), "job"),
                Card("Fix exporter warning", FocusBox.Handoff, "paste the brief into Codex", In(2)),
                Card("Reply to recruiter message", FocusBox.Do, "open the thread", In(5), "job"),
                Card("Rerun the backup check", FocusBox.Handoff, "start the runner job", In(4)),
                Card("Plugin docs: quick-start page", FocusBox.Plan, "open README, write one heading", In(20), "vr-plugin"),
                Card("Portfolio media: hero image", FocusBox.Plan, null, In(24), "job"),
                Card("Plugin: grab pose presets", FocusBox.Plan, "open the pose asset", In(30), "vr-plugin"),
                Card("CV: add plugin bullet", FocusBox.Plan, "open the CV source note", In(40), "job"),
                Card("Tidy dashboard links", FocusBox.Drop, "ask Claude for a link check", goal: "system"),
                Card("Weekly recap video idea", FocusBox.Drop, "decide: keep or archive", In(-40), "linkedin", late: true),
                Card("Rename old screenshots", FocusBox.Drop, "open the folder"),
                Card("Pixel art sketch", FocusBox.Drop, "open Aseprite", fav: true),
                Card("Synth patch", FocusBox.Drop, "load a preset", fav: true),
                Card("Shader toy", FocusBox.Plan, "open last file", In(28), "vr-plugin", fav: true),
                .. Enumerable.Range(1, 6).Select(i => Card($"Loose idea {i}", FocusBox.Unsorted, null))
            ]
        };
    }
}

internal sealed class FocusCard
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public FocusBox Auto { get; set; } = FocusBox.Unsorted;
    public string? Step { get; set; }
    public string? Date { get; set; }
    public bool Late { get; set; }
    public string? Goal { get; set; }
    public bool Fav { get; set; }
    public string? Link { get; set; }

    [JsonIgnore]
    public DateOnly? Day => DateOnly.TryParseExact(Date, "yyyy-MM-dd", out var day) ? day : null;
}

internal sealed class FocusOverrides
{
    public int Version { get; set; } = 1;
    public Dictionary<string, FocusBox> Overrides { get; set; } = [];
}
