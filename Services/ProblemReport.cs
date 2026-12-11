using System.Drawing.Imaging;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace NeonMon.Services;

internal sealed record DiagnosticSection(string Title, string Text, string? WithNames = null)
{
    public string TextFor(bool names) => names && WithNames is not null ? WithNames : Text;
}

// A picture or text file added to a report. Pictures are re-encoded, which drops their location and other hidden data,
// and no original file name is kept.
internal sealed class ReportFile
{
    public required byte[] Data { get; init; }
    public required string Extension { get; init; }
    public Bitmap? Thumbnail { get; init; }
    public string Caption { get; set; } = "";
}

// What a problem report holds until it is saved or opened on GitHub. It lives in memory only.
internal sealed class ProblemReport
{
    public const int MaxFiles = 5;
    public const int MaxFileBytes = 10 * 1024 * 1024;
    public const int MaxTitle = 80;
    private const long MaxPixels = 60_000_000;
    // GitHub fails somewhere between 6,000 and 7,000 characters, and its sign-in redirect encodes the link once more.
    internal const int MaxUrl = 3500;
    private const int KeptReports = 5;

    public static string[] Areas { get; } = ["Whole app", "System pulse", "Quota pulse", "Launcher pulse", "Notes pulse", "Focus pulse"];
    public static string[] Impacts { get; } = ["Crash or lost data", "Can't use it", "Annoying", "Cosmetic"];
    public static string[] Frequencies { get; } = ["Every time", "Sometimes", "Once"];

    public string Title { get; set; } = "";
    public string Details { get; set; } = "";
    public string Contact { get; set; } = "";
    public int Area { get; set; } = -1;
    public int Impact { get; set; } = -1;
    public int Frequency { get; set; } = -1;
    public bool AppNames { get; set; }
    public List<ReportFile> Files { get; } = [];
    public HashSet<string> LeftOut { get; } = [];
    public IReadOnlyList<DiagnosticSection> Sections { get; set; } = [];
    public DateTime CapturedAt { get; set; } = DateTime.Now;

    public bool Ready => Title.Trim().Length > 0 || Details.Trim().Length > 0 || Files.Count > 0;

    public bool Includes(string section) => !LeftOut.Contains(section);

    public string EffectiveTitle
    {
        get
        {
            var first = Title.Trim() is { Length: > 0 } title ? title : Details.Trim().Split('\n')[0].Trim();
            return first.Length == 0 ? $"{(Area < 0 ? "NeonMon" : Areas[Area])}: problem" : first.Length > MaxTitle ? Cut(first, MaxTitle) : first;
        }
    }

    // Returns why the file was not added, or null when it was.
    public string? Add(string name, byte[] data)
    {
        if (Files.Count >= MaxFiles)
        {
            return $"{name} was not added: a report holds {MaxFiles} files.";
        }

        if (data.Length > MaxFileBytes)
        {
            return $"{name} was not added: it is larger than 10 MB.";
        }

        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is ".txt" or ".log")
        {
            Files.Add(new ReportFile { Data = data, Extension = extension });
            return null;
        }

        if (extension is ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi")
        {
            return $"{name} was not added: videos are not supported yet.";
        }

        if (extension is ".gif" or ".webp")
        {
            return $"{name} was not added: its hidden data could not be removed. Save it as PNG first.";
        }

        if (extension is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
        {
            return $"{name} was not added: only PNG and JPG pictures, .txt and .log files.";
        }

        try
        {
            using var stream = new MemoryStream(data);
            using var header = Image.FromStream(stream, false, false);
            if ((long)header.Width * header.Height > MaxPixels)
            {
                return $"{name} was not added: the picture is too large.";
            }

            return Add(name, header, extension is ".jpg" or ".jpeg");
        }
        catch (Exception exception) when (exception is ArgumentException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException or IOException)
        {
            return $"{name} was not added: it could not be read as a picture.";
        }
    }

    public string? Add(string name, Image image, bool jpeg = false)
    {
        if (Files.Count >= MaxFiles)
        {
            return $"{name} was not added: a report holds {MaxFiles} files.";
        }

        using var clean = new Bitmap(image.Width, image.Height, jpeg ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(clean))
        {
            graphics.DrawImage(image, new Rectangle(Point.Empty, clean.Size));
        }

        clean.RotateFlip(Orientation(image));
        using var output = new MemoryStream();
        clean.Save(output, jpeg ? ImageFormat.Jpeg : ImageFormat.Png);
        if (output.Length > MaxFileBytes)
        {
            return $"{name} was not added: it is larger than 10 MB.";
        }

        Files.Add(new ReportFile { Data = output.ToArray(), Extension = jpeg ? ".jpg" : ".png", Thumbnail = Thumbnail(clean) });
        return null;
    }

    private static RotateFlipType Orientation(Image image)
    {
        const int orientation = 0x0112;
        if (!image.PropertyIdList.Contains(orientation) || image.GetPropertyItem(orientation)?.Value is not { Length: > 0 } value)
        {
            return RotateFlipType.RotateNoneFlipNone;
        }

        return value[0] switch
        {
            3 => RotateFlipType.Rotate180FlipNone,
            6 => RotateFlipType.Rotate90FlipNone,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone
        };
    }

    private static Bitmap Thumbnail(Image image)
    {
        const int width = 144, height = 96;
        var thumbnail = new Bitmap(width, height);
        using var graphics = Graphics.FromImage(thumbnail);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        var scale = Math.Max((float)width / image.Width, (float)height / image.Height);
        var size = new SizeF(image.Width * scale, image.Height * scale);
        graphics.DrawImage(image, (width - size.Width) / 2, (height - size.Height) / 2, size.Width, size.Height);
        return thumbnail;
    }

    public string FileName() => $"NeonMon-report-{CapturedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.zip";

    public string ToText(bool contact)
    {
        var text = new StringBuilder();
        text.AppendLine(EffectiveTitle);
        text.AppendLine();
        text.AppendLine($"Area: {(Area < 0 ? "not stated" : Areas[Area])}");
        text.AppendLine($"Impact: {(Impact < 0 ? "not stated" : Impacts[Impact])}");
        text.AppendLine($"How often: {(Frequency < 0 ? "not stated" : Frequencies[Frequency])}");
        if (contact && Contact.Trim().Length > 0)
        {
            text.AppendLine($"Contact: {Contact.Trim()}");
        }

        text.AppendLine($"Captured: {CapturedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
        if (Details.Trim().Length > 0)
        {
            text.AppendLine().AppendLine("What happened").AppendLine(Details.Trim());
        }

        for (var index = 0; index < Files.Count; index++)
        {
            text.AppendLine($"{(index == 0 ? Environment.NewLine : "")}{EntryName(index)}{(Files[index].Caption.Trim() is { Length: > 0 } caption ? $": {caption}" : "")}");
        }

        foreach (var section in Sections)
        {
            text.AppendLine().AppendLine($"[{section.Title}]").AppendLine(Includes(section.Title) ? section.TextFor(AppNames) : "left out");
        }

        return text.ToString();
    }

    private string EntryName(int index) => $"{(Files[index].Thumbnail is null ? "file" : "picture")}-{index + 1}{Files[index].Extension}";

    public void WriteZip(Stream stream, bool contact)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
        using (var writer = new StreamWriter(zip.CreateEntry("report.txt").Open(), new UTF8Encoding(false)))
        {
            writer.Write(ToText(contact));
        }

        for (var index = 0; index < Files.Count; index++)
        {
            using var entry = zip.CreateEntry(EntryName(index)).Open();
            entry.Write(Files[index].Data);
        }
    }

    public void SaveTo(string path, bool contact)
    {
        var temporary = path + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
            {
                WriteZip(stream, contact);
            }

            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // The public route: no contact, in a folder that keeps only the newest few reports.
    public string SaveForGitHub(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, FileName());
        SaveTo(path, contact: false);
        foreach (var old in Directory.GetFiles(folder, "NeonMon-report-*.zip").OrderByDescending(File.GetLastWriteTimeUtc).Skip(KeptReports))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return path;
    }

    // Prefills the issue form by its field ids. Long details are cut to fit the link; the report file has all of them.
    public string IssueUrl(string repositoryUrl, string version)
    {
        var url = new StringBuilder($"{repositoryUrl}/issues/new?template=bug_report.yml");
        void Field(string id, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                url.Append($"&{id}={Uri.EscapeDataString(value)}");
            }
        }

        Field("title", EffectiveTitle);
        // GitHub leaves dropdowns empty when they come from a link, so the answers go to their own text fields.
        Field("neonmon-area", Area < 0 ? null : Areas[Area]);
        Field("neonmon-impact", Impact < 0 ? null : Impacts[Impact]);
        Field("neonmon-frequency", Frequency < 0 ? null : Frequencies[Frequency]);
        Field("version", Includes("App") ? version : null);
        var build = Environment.OSVersion.Version.Build;
        Field("windows", Includes("Windows and PC") ? $"Windows {(build >= 22000 ? 11 : 10)}, build {build}" : null);
        var details = Details.Trim();
        const string more = "\n\n(Cut to fit. The full text is in the report file.)";
        var room = MaxUrl - url.Length - "&what=".Length;
        if (Uri.EscapeDataString(details).Length > room)
        {
            var length = details.Length;
            while (length > 0 && Uri.EscapeDataString(Cut(details, length) + more).Length > room)
            {
                length = length * 9 / 10;
            }

            details = Cut(details, length) + more;
        }

        Field("what", details);
        return url.ToString();
    }

    // Never ends between the two halves of a character.
    private static string Cut(string text, int length) =>
        length >= text.Length ? text : length > 0 && char.IsHighSurrogate(text[length - 1]) ? text[..(length - 1)] : text[..length];
}
