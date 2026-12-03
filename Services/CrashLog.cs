using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NeonMon.Services;

// The last crash: what kind of error and which methods it went through. Never the message, which can hold paths or
// text, and never file names.
internal sealed record CrashRecord
{
    private const int MaxFrames = 20;
    private const int MaxInner = 3;

    public DateTime At { get; init; }
    public string Version { get; init; } = "";
    public string Type { get; init; } = "";
    public int Code { get; init; }
    public List<string> Frames { get; init; } = [];
    public int Count { get; init; } = 1;
    public bool Offered { get; init; }

    public static CrashRecord From(Exception exception, string version)
    {
        var frames = new List<string>();
        var current = exception;
        for (var depth = 0; current is not null && depth <= MaxInner; depth++, current = current.InnerException)
        {
            if (depth > 0)
            {
                frames.Add($"caused by {current.GetType().FullName} (0x{current.HResult:X8})");
            }

            frames.AddRange(new StackTrace(current, false).GetFrames()
                .Select(frame => frame.GetMethod())
                .OfType<System.Reflection.MethodBase>()
                .Select(method => $"{method.DeclaringType?.FullName}.{method.Name}")
                .Take(MaxFrames));
        }

        return new CrashRecord
        {
            At = DateTime.Now,
            Version = version,
            Type = exception.GetType().FullName ?? exception.GetType().Name,
            Code = exception.HResult,
            Frames = frames
        };
    }

    public bool SameAs(CrashRecord other) => Version == other.Version && Type == other.Type && Frames.SequenceEqual(other.Frames);

    // Where it broke, in NeonMon's own code when the record shows it.
    [System.Text.Json.Serialization.JsonIgnore]
    public string Title
    {
        get
        {
            var frame = Frames.FirstOrDefault(frame => frame.StartsWith("NeonMon.", StringComparison.Ordinal));
            var place = frame is null ? Type : string.Join('.', frame.Split('.').TakeLast(2));
            return $"Crash in {place}";
        }
    }

    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine($"{Type} (0x{Code:X8})");
        text.AppendLine($"last {At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}, {Count} time{(Count == 1 ? "" : "s")}, NeonMon {Version}");
        foreach (var frame in Frames)
        {
            text.AppendLine($"  {frame}");
        }

        return text.ToString().TrimEnd();
    }
}

// How the previous run ended and which version came before this one.
internal sealed record RunInfo
{
    public string Version { get; init; } = "";
    public bool Clean { get; init; }
    public string? UpdatedFrom { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

// Keeps the crash record and the run marker beside the settings. Only a real crash leaves a record; a power loss or a
// forced close only leaves the marker, so neither makes NeonMon ask about it.
internal sealed class CrashLog
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _crashPath;
    private readonly string _runPath;
    private readonly string _version;
    private readonly object _gate = new();
    private RunInfo _run;

    public CrashLog(string directory, string version)
    {
        _crashPath = Path.Combine(directory, "crash.json");
        _runPath = Path.Combine(directory, "run.json");
        _version = version;
        _run = new RunInfo { Version = version };
    }

    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon");

    // Null when there was no previous run to know about.
    public bool? PreviousEndedCleanly { get; private set; }

    public string? UpdatedFrom => _run.UpdatedFrom;

    public DateTime? UpdatedAt => _run.UpdatedAt;

    public void Start()
    {
        lock (_gate)
        {
            var previous = Read<RunInfo>(_runPath);
            PreviousEndedCleanly = previous?.Clean;
            _run = previous is null ? new RunInfo { Version = _version }
                : previous.Version == _version ? previous with { Clean = false }
                : new RunInfo { Version = _version, UpdatedFrom = previous.Version, UpdatedAt = DateTime.Now };
            Write(_runPath, _run);
        }
    }

    public void MarkClean()
    {
        lock (_gate)
        {
            Write(_runPath, _run = _run with { Clean = true });
        }
    }

    public CrashRecord? Load()
    {
        lock (_gate)
        {
            return Read<CrashRecord>(_crashPath) is { } record && DateTime.Now - record.At < Lifetime ? record : null;
        }
    }

    // The same crash again is counted, and keeps the answer already given to its offer. Returns what was there before.
    public CrashRecord? Record(Exception exception)
    {
        lock (_gate)
        {
            var before = Load();
            var record = CrashRecord.From(exception, _version);
            Write(_crashPath, before is not null && before.SameAs(record) ? record with { Count = before.Count + 1, Offered = before.Offered } : record);
            return before;
        }
    }

    // For an error the person chose to continue from, which is then no crash.
    public void Withdraw(CrashRecord? before)
    {
        lock (_gate)
        {
            if (before is not null)
            {
                Write(_crashPath, before);
                return;
            }

            try
            {
                File.Delete(_crashPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public void MarkOffered(CrashRecord record)
    {
        lock (_gate)
        {
            Write(_crashPath, record with { Offered = true });
        }
    }

    private static T? Read<T>(string path)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Runs while the app may be going down, so it never throws.
    private static void Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(value, JsonOptions));
            File.Move(temporaryPath, path, true);
        }
        catch
        {
        }
    }
}
