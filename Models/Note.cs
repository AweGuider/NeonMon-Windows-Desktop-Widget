using System.Text.Json.Serialization;

namespace NeonMon.Models;

// Declared in chip order, around the color wheel. Notes store the name, not the number, so the order can change.
// The first red was called Pink in notes.json, so it keeps that stored name; the real pink is stored as Rose.
internal enum NoteColor
{
    None,
    Cyan,
    Ice,
    Blue,
    Violet,
    [JsonStringEnumMemberName("Rose")]
    Pink,
    [JsonStringEnumMemberName("Pink")]
    Red,
    Amber,
    Yellow,
    White
}

internal enum NoteSort
{
    Manual,
    LastEdited,
    Created,
    Alphabetical,
    Color
}

internal sealed class Note
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = string.Empty;
    public NoteColor Color { get; set; }
    public bool Pinned { get; set; }
    public bool Archived { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Edited { get; set; } = DateTime.UtcNow;
    public DateTime? ArchivedAt { get; set; }

    // The text of the note's first heading, without its marks; null when it has none.
    [JsonIgnore]
    public string? Title => NoteMarkdown.Parse(Text).FirstOrDefault(line => line.Level > 0 && line.Text.Trim().Length > 0).Text?.Trim();

    // Tags live in the text as #words; nothing else stores them.
    [JsonIgnore]
    public List<string> Tags => NoteMarkdown.Tags(Text);

    // What names the note in one line: its title, or else its first line that is not only tags.
    [JsonIgnore]
    public string Headline
    {
        get
        {
            if (Title is { } title)
            {
                return title;
            }

            var lines = Text.TrimStart().Split('\n').Select(line => line.TrimEnd('\r'));
            var first = lines.FirstOrDefault(line => line.Trim().Length > 0 && !NoteMarkdown.IsTagLine(line)) ?? lines.First();
            return NoteMarkdown.ParseLine(first).Text;
        }
    }

    public Note Copy() => (Note)MemberwiseClone();

    public void RestoreFrom(Note other)
    {
        Text = other.Text;
        Color = other.Color;
        Pinned = other.Pinned;
        Archived = other.Archived;
        Created = other.Created;
        Edited = other.Edited;
        ArchivedAt = other.ArchivedAt;
    }
}

// The list order is the manual order; every other sort is computed when drawn.
internal sealed class NotesData
{
    public int Version { get; set; } = 1;
    public List<Note> Notes { get; set; } = [];

    public static NotesData Sample(DateTime now) => new()
    {
        Notes =
        [
            new() { Text = "Call dentist before Fri", Color = NoteColor.Amber, Pinned = true, Created = now.AddDays(-3), Edited = now.AddHours(-2) },
            new() { Text = "# Release checklist\ndotnet build -c Release -o C:\\tmp\\nm\nthen run --self-test and check exit 0\n## Renders\nrender before and after\ncompare every view\n#work #release", Color = NoteColor.Cyan, Created = now.AddDays(-2), Edited = now.AddDays(-1) },
            new() { Text = "Milk, eggs, coffee beans #home", Created = now.AddDays(-1), Edited = now.AddDays(-1) },
            new() { Text = "Idea: weekly quota recap in Results, with the best week and the longest streak #ideas", Color = NoteColor.Violet, Created = now.AddDays(-5), Edited = now.AddDays(-3) },
            new() { Text = "Renew domain (expires 3 Dec)", Color = NoteColor.Red, Created = now.AddDays(-6), Edited = now.AddDays(-4) },
            new() { Text = "Gift ideas for the holidays", Created = now.AddDays(-8), Edited = now.AddDays(-6) },
            new() { Text = "Wi-Fi guest: ask at the front desk", Color = NoteColor.Ice, Created = now.AddDays(-20), Edited = now.AddDays(-14) },
            new() { Text = "Book list: Dune Messiah, Piranesi", Created = now.AddDays(-25), Edited = now.AddDays(-21) },
            new() { Text = "Return parcel to locker", Created = now.AddDays(-40), Edited = now.AddDays(-32) },
            new() { Text = "Plant watering: Tue / Sat", Created = now.AddDays(-45), Edited = now.AddDays(-35) },
            new() { Text = "Pay rent on the 1st", Color = NoteColor.Amber, Created = now.AddDays(-50), Edited = now.AddDays(-40) },
            new() { Text = "Backup photos to the NAS", Created = now.AddDays(-60), Edited = now.AddDays(-50) },
            new() { Text = "Old Wi-Fi password note", Archived = true, Created = now.AddDays(-90), Edited = now.AddDays(-80), ArchivedAt = now.AddDays(-2) },
            new() { Text = "Submit tax form", Color = NoteColor.Red, Archived = true, Created = now.AddDays(-70), Edited = now.AddDays(-60), ArchivedAt = now.AddDays(-5) }
        ]
    };
}
