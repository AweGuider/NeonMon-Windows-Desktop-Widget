using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NeonMon.Models;

namespace NeonMon.Services;

// Notes in and out of NeonMon: a folder of Markdown files with YAML front matter, or one backup file in the format of
// notes.json. Exports always create something new, and merging only ever adds notes.
internal static partial class NotesTransfer
{
    private const string Name = "NeonMon notes";
    private const string DateFormat = "yyyy-MM-ddTHH:mm:ss";

    // Far past the 4,000 characters NeonMon saves; a file this long is a document, not a note.
    internal const int MaxImportLength = 100_000;

    [GeneratedRegex(@"^([\w-]+)[ \t]*:[ \t]*(.*?)[ \t]*$")]
    private static partial Regex Property();

    internal static string ExportMarkdown(IReadOnlyList<Note> notes, string parent, DateTime today)
    {
        var folder = FreePath(parent, $"{Name} {today:yyyy-MM-dd}", "");
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var note in notes)
            {
                File.WriteAllText(FreePath(folder, FileName(note), ".md"), ToMarkdown(note));
            }
        }
        catch
        {
            Directory.Delete(folder, true);
            throw;
        }

        return folder;
    }

    internal static string? ExportBackup(IReadOnlyList<Note> notes, string parent, DateTime today)
    {
        var path = FreePath(parent, $"{Name} {today:yyyy-MM-dd}", ".json");
        return NotesStore.Save(new NotesData { Notes = [.. notes] }, path) ? path : null;
    }

    // Null when the file is not a backup.
    internal static List<Note>? ReadBackup(string path) =>
        NotesStore.Read(path) is { Notes: { Count: > 0 } notes } ? [.. notes.Where(note => !string.IsNullOrWhiteSpace(note?.Text))] : null;

    internal static List<Note> ReadMarkdown(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*.md").Order(StringComparer.CurrentCultureIgnoreCase).Select(FromMarkdown)
            .Where(note => note.Text.Trim().Length > 0).OrderByDescending(note => note.Edited)];

    // The incoming notes whose text no existing note has. A note whose Id is taken gets a new one.
    internal static List<Note> Missing(IReadOnlyList<Note> existing, IReadOnlyList<Note> incoming)
    {
        var texts = existing.Select(note => Comparable(note.Text)).ToHashSet(StringComparer.Ordinal);
        var ids = existing.Select(note => note.Id).ToHashSet();
        var missing = incoming.Where(note => !texts.Contains(Comparable(note.Text))).ToList();
        foreach (var note in missing.Where(note => !ids.Add(note.Id)))
        {
            note.Id = Guid.NewGuid();
        }

        return missing;
    }

    private static string Comparable(string text) => text.ReplaceLineEndings("\n").Trim();

    // Dates are local without a zone, the only form Obsidian documents for its date properties.
    private static string ToMarkdown(Note note)
    {
        var text = new StringBuilder("---\n")
            .Append($"color: {note.Color.ToString().ToLowerInvariant()}\n")
            .Append($"pinned: {(note.Pinned ? "true" : "false")}\n")
            .Append($"archived: {(note.Archived ? "true" : "false")}\n");
        if (note.ArchivedAt is { } archivedAt)
        {
            text.Append($"archived-at: {LocalText(archivedAt)}\n");
        }

        return text.Append($"created: {LocalText(note.Created)}\nupdated: {LocalText(note.Edited)}\n---\n\n").Append(note.Text).Append('\n').ToString();
    }

    private static string LocalText(DateTime time) => time.ToLocalTime().ToString(DateFormat, CultureInfo.InvariantCulture);

    private static Note FromMarkdown(string path)
    {
        var (properties, text) = Split(File.ReadAllText(path));
        var written = File.GetLastWriteTimeUtc(path);
        var created = File.GetCreationTimeUtc(path);
        var note = new Note
        {
            Text = text,
            Color = Enum.TryParse<NoteColor>(properties.GetValueOrDefault("color"), true, out var color) && Enum.IsDefined(color) ? color : NoteColor.None,
            Pinned = IsTrue("pinned"),
            Archived = IsTrue("archived"),
            Created = Date("created") ?? (created < written ? created : written),
            Edited = Date("updated") ?? written
        };
        note.ArchivedAt = note.Archived ? Date("archived-at") : null;

        // In other apps the file name is the title; in a NeonMon export it only repeats the text.
        if (!(properties.ContainsKey("color") && properties.ContainsKey("pinned")) && text.Trim().Length > 0)
        {
            note.Text = note.Title is null ? $"# {Path.GetFileNameWithoutExtension(path)}\n{text.Trim()}" : text.Trim();
        }

        return note;

        bool IsTrue(string name) => string.Equals(properties.GetValueOrDefault(name), "true", StringComparison.OrdinalIgnoreCase);

        DateTime? Date(string name) => DateTime.TryParse(properties.GetValueOrDefault(name), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
    }

    // A file that merely starts with a "---" rule has no front matter, so its text must stay whole.
    private static (Dictionary<string, string> Properties, string Text) Split(string content)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = content.Split('\n');
        var end = lines[0].TrimEnd() == "---" ? Array.FindIndex(lines, 1, line => line.TrimEnd() == "---") : -1;
        if (end < 0 || (end > 1 && !Property().IsMatch(lines[1].TrimEnd('\r'))))
        {
            return (properties, WithoutLastBreak(content));
        }

        foreach (var line in lines[1..end])
        {
            if (Property().Match(line.TrimEnd('\r')) is { Success: true } match)
            {
                properties[match.Groups[1].Value] = match.Groups[2].Value.Trim('"', '\'');
            }
        }

        var start = end + 1 < lines.Length && lines[end + 1].Trim().Length == 0 ? end + 2 : end + 1;
        return (properties, WithoutLastBreak(string.Join('\n', lines.Skip(start))));
    }

    private static string WithoutLastBreak(string text) => text.EndsWith('\n') ? text[..^1] : text;

    // Also without the characters Obsidian cannot link to: # ^ [ ] |.
    private static string FileName(Note note)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(note.Headline.Select(character => invalid.Contains(character) || "#^[]".Contains(character) ? ' ' : character));
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        name = NoteMarkdown.Limit(name, 60).Trim(' ', '.');
        return name.Length == 0 ? "Note" : ReservedName().IsMatch(name) ? $"{name} note" : name;
    }

    // Windows device names cannot be file names, with or without an extension.
    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedName();

    private static string FreePath(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, name + extension);
        for (var number = 2; Path.Exists(path); number++)
        {
            path = Path.Combine(folder, $"{name} {number}{extension}");
        }

        return path;
    }
}
