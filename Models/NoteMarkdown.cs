using System.Text.RegularExpressions;

namespace NeonMon.Models;

// Notes are plain Markdown, and only headings and list items are read from it. A plain line that would read as one is
// stored the way Markdown escapes it: "\## x", "\- x", "1\. x".
internal static partial class NoteMarkdown
{
    [GeneratedRegex(@"^([ \t]*)(?:([-*+•])|([0-9]{1,8})([.)]))([ \t]+)")]
    private static partial Regex ListMarker();

    // A list marker with any backslashes in front of its bullet, or of the dot or bracket after its number.
    [GeneratedRegex(@"^([ \t]*[0-9]{0,8})(\\*)((?<![0-9])[-*+•]|(?<=[0-9]\\*)[.)])(?=[ \t])", RegexOptions.Multiline)]
    private static partial Regex EscapableMarker();

    internal static bool IsEscapedItem(string line) => EscapableMarker().Match(line) is { Success: true } match && match.Groups[2].Length > 0;

    // For text leaving NeonMon, where the backslashes would only be noise.
    internal static string WithoutItemEscapes(string text) =>
        EscapableMarker().Replace(text, match => match.Groups[1].Value + (match.Groups[2].Length > 0 ? match.Groups[2].Value[1..] : "") + match.Groups[3].Value);

    private static string EscapeItem(string line, bool item) =>
        EscapableMarker().Replace(line, match => match.Groups[2].Length == 0 && item
            ? match.Value
            : match.Groups[1].Value + "\\" + match.Groups[2].Value + match.Groups[3].Value);

    // The marker that opens a list line and the one for the line after it; null when the line is not a list item.
    internal static (string Marker, string Next)? ListItem(string line)
    {
        var match = ListMarker().Match(line);
        if (!match.Success)
        {
            return null;
        }

        var bullet = match.Groups[2].Success
            ? match.Groups[2].Value
            : $"{int.Parse(match.Groups[3].Value) + 1}{match.Groups[4].Value}";
        return (match.Value, match.Groups[1].Value + bullet + match.Groups[5].Value);
    }

    // A tag is '#' and a word that starts with a letter, so headings ("# x"), issue numbers ("#3"), escapes ("\#x")
    // and link anchors ("page#part") never count.
    [GeneratedRegex(@"(?<![\p{L}\p{N}_#&/\\])#(\p{L}[\p{L}\p{N}_-]{0,31})(?![\p{L}\p{N}_])")]
    private static partial Regex TagPattern();

    // Each tag once, in the order it first appears, spelled as it first appears.
    internal static List<string> Tags(string text) =>
        [.. TagPattern().Matches(text).Select(match => match.Groups[1].Value.TrimEnd('-', '_'))
            .Where(tag => tag.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    // Where each tag sits in the text, '#' included, for drawing it as a chip.
    internal static IEnumerable<(int Start, int Length)> TagRanges(string text) =>
        TagPattern().Matches(text).Select(match => (match.Index, 1 + match.Groups[1].Value.TrimEnd('-', '_').Length)).Where(range => range.Item2 > 1);

    // A line that holds tags and nothing else; previews leave it out, since the card shows its tags as chips.
    internal static bool IsTagLine(string line) =>
        TagPattern().IsMatch(line) && TagPattern().Replace(line, "").Trim().Length == 0;

    // The most a note saves, counting each line break as one character.
    internal const int MaxLength = 4000;

    internal static int Length(string text) => text.Replace("\r\n", "\n").Length;

    // The text up to the limit. Never ends inside a line break or a two-part character such as an emoji.
    internal static string Limit(string text, int max)
    {
        var count = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (count == max)
            {
                return char.IsLowSurrogate(text[i]) && i > 0 ? text[..(i - 1)] : text[..i];
            }

            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                i++;
            }

            count++;
        }

        return text;
    }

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

        return (0, line.Length > 1 && line[0] == '\\' && Marks(line[1..]) > 0 ? line[1..] : WithoutItemEscapes(line));
    }

    internal static List<(int Level, string Text)> Parse(string text) =>
        [.. text.Split('\n').Select(line => ParseLine(line.TrimEnd('\r')))];

    // item says whether a line that reads as a list item is one.
    internal static string Line(int level, string text, bool item) =>
        level > 0 ? new string('#', level) + " " + text : Marks(text) > 0 ? "\\" + text : EscapeItem(text, item);
}
