namespace NeonMon.Models;

// Notes are plain Markdown, and only headings are read from it: one to three '#' and a space at the start of a line.
// A plain line that would read as a heading is stored with a backslash in front ("\## x"), the way Markdown escapes it.
internal static class NoteMarkdown
{
    // Heading sizes as a share of body text: 17, 14.5 and 13 px against the editor's 12.5 px.
    internal static float Scale(int level) => level switch
    {
        1 => 17f / 12.5f,
        2 => 14.5f / 12.5f,
        3 => 13f / 12.5f,
        _ => 1f
    };

    // How many '#' open the line when a space follows them; 0 when the line is not a heading.
    internal static int Marks(string line)
    {
        var marks = 0;
        while (marks < line.Length && line[marks] == '#')
        {
            marks++;
        }

        return marks is >= 1 and <= 3 && marks < line.Length && line[marks] == ' ' ? marks : 0;
    }

    internal static (int Level, string Text) ParseLine(string line)
    {
        var marks = Marks(line);
        if (marks > 0)
        {
            return (marks, line[(marks + 1)..]);
        }

        return line.Length > 1 && line[0] == '\\' && Marks(line[1..]) > 0 ? (0, line[1..]) : (0, line);
    }

    internal static List<(int Level, string Text)> Parse(string text) =>
        [.. text.Split('\n').Select(line => ParseLine(line.TrimEnd('\r')))];

    internal static string Line(int level, string text) =>
        level > 0 ? new string('#', level) + " " + text : Marks(text) > 0 ? "\\" + text : text;
}
