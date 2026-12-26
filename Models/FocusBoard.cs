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
        static FocusCard Detailed(FocusCard card)
        {
            card.Note = "Spring trip";
            card.Subtasks =
            [
                .. new (string Text, int Depth)[]
                {
                    ("Choose the dates", 0), ("Ask for the days off", 1), ("Check the school calendar", 1),
                    ("Set a budget", 0), ("Add the hotel", 1), ("Compare two routes", 0), ("Pick a morning train", 0),
                    ("Check the time to change", 1), ("Reserve the seats", 0), ("Pay for the tickets", 0), ("Save them as PDF", 0),
                    ("Add the trip to the calendar", 0)
                }.Select((step, index) => new FocusSubtask { Text = step.Text, Depth = step.Depth, Done = index < 8 })
            ];
            return card;
        }

        return new FocusBoard
        {
            Version = 1,
            GeneratedAt = new DateTimeOffset(now.AddMinutes(-12)),
            Cards =
            [
                Detailed(Card("Book the train for the spring trip", FocusBox.Do, "open the timetable, pick a train", In(1), "trip")),
                Card("Renew the library card", FocusBox.Do, "find the card number", In(3), "home"),
                Card("Update the recipe page", FocusBox.Handoff, "paste the brief into Codex", In(2)),
                Card("Reply about the picnic", FocusBox.Do, "open the group chat", In(5), "friends"),
                Card("Rerun the backup check", FocusBox.Handoff, "start the runner job", In(4)),
                Card("Garden: plant the herbs", FocusBox.Plan, "fill one pot with soil", In(20), "garden"),
                Card("Photo book: pick a cover", FocusBox.Plan, null, In(24), "family"),
                Card("Garden: build a raised bed", FocusBox.Plan, "measure the corner", In(30), "garden"),
                Card("Learn ten travel phrases", FocusBox.Plan, "open lesson one", In(40), "trip"),
                Card("Tidy dashboard links", FocusBox.Drop, "ask Claude for a link check", goal: "system"),
                Card("Sort the old cables", FocusBox.Drop, "decide: keep or recycle", In(-40), "home", late: true),
                Card("Rename old screenshots", FocusBox.Drop, "open the folder"),
                Card("Pixel art sketch", FocusBox.Drop, "open Aseprite", fav: true),
                Card("Guitar riff", FocusBox.Drop, "tune one string", fav: true),
                Card("Paper model kit", FocusBox.Plan, "open the box", In(28), "hobby", fav: true),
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
    public string? Note { get; set; }
    public List<FocusSubtask> Subtasks { get; set; } = [];

    [JsonIgnore]
    public DateOnly? Day => DateOnly.TryParseExact(Date, "yyyy-MM-dd", out var day) ? day : null;
}

internal sealed class FocusOverrides
{
    public int Version { get; set; } = 1;
    public Dictionary<string, FocusBox> Overrides { get; set; } = [];
}

internal sealed class FocusSubtask
{
    public string Text { get; set; } = "";
    public int Depth { get; set; }
    public bool? Done { get; set; }

    [JsonIgnore]
    public bool IsDone => Done == true;
}

// Which subtasks a card's overlay lists: at most eight lines. The first three open ones always show; the other lines
// go to the done ones closest to them, dropping done ones from the top. A nested subtask only shows with its parent:
// an open one brings its parent along, a done one whose parent dropped out goes too.
internal static class FocusSubtaskView
{
    public const int Lines = 8;
    private const int OpenShown = 3;

    public static (List<int> Shown, int MoreOpen, int EarlierDone) Pick(IReadOnlyList<FocusSubtask> list)
    {
        var parent = new int[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            parent[i] = -1;
            for (var j = i - 1; j >= 0; j--)
            {
                if (list[j].Depth < list[i].Depth)
                {
                    parent[i] = j;
                    break;
                }
            }
        }

        var open = Enumerable.Range(0, list.Count).Where(i => !list[i].IsDone).ToList();
        var done = Enumerable.Range(0, list.Count).Where(i => list[i].IsDone).ToList();
        HashSet<int> shown;
        if (list.Count <= Lines)
        {
            shown = [.. Enumerable.Range(0, list.Count)];
        }
        else
        {
            var openPicked = open.Take(OpenShown).ToList();
            var donePicked = done.TakeLast(Math.Max(0, Lines - openPicked.Count)).ToList();
            if (openPicked.Count + donePicked.Count < Lines)
            {
                openPicked = [.. open.Take(Lines - donePicked.Count)];
            }

            shown = [.. openPicked, .. donePicked];
            foreach (var index in openPicked)
            {
                for (var up = parent[index]; up >= 0 && shown.Add(up); up = parent[up])
                {
                }
            }

            while (shown.Count > Lines
                && shown.Order().FirstOrDefault(i => list[i].IsDone && !shown.Any(child => parent[child] == i), -1) is var drop and >= 0)
            {
                shown.Remove(drop);
            }

            for (var changed = true; changed;)
            {
                changed = shown.RemoveWhere(i => list[i].IsDone && parent[i] >= 0 && !shown.Contains(parent[i])) > 0;
            }
        }

        return ([.. shown.Order()], open.Count(i => !shown.Contains(i)), done.Count(i => !shown.Contains(i)));
    }
}
