using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace NeonMon.Services;

internal enum FlightSource
{
    App,
    Display,
    Pulse,
    Layout,
    Codex,
    CodexLog,
    ClaudeStatusline,
    ClaudeEndpoint,
    Antigravity,
    Quota,
    Telemetry
}

internal enum FlightCode
{
    Started,
    TaskFailed,
    Hotkey,
    Suspended,
    Resumed,
    DisplayChanged,
    FullscreenOn,
    FullscreenOff,
    RedrawFailed,
    Ok,
    NotFound,
    StartFailed,
    TimedOut,
    ExitedEarly,
    BadReply,
    ErrorReply,
    NotSignedIn,
    SignInExpired,
    SignInUnreadable,
    NoRateLimits,
    Unreadable,
    Unreachable,
    HttpError,
    FormatChanged,
    Failed,
    SampleFailed,
    SensorFailed,
    EventLogFailed,
    TurnedOn,
    TurnedOff,
    EdgeChosen,
    MovedToFreeEdge
}

// The last few hundred events, in memory only, for a diagnostics snapshot. An entry is a code and a number, never
// text, so no path, message or account detail can get in. It has no timer: entries come from work already happening.
internal static class FlightRecorder
{
    private const int MaxEntries = 200;
    private const int MaxMemoryEntries = 48;
    private const long MemoryInterval = 15 * 60 * 1000;

    private static readonly object Gate = new();
    private static readonly List<Entry> Entries = new(MaxEntries);
    private static readonly Queue<(DateTime At, long PrivateMb)> Memory = new();
    private static long _nextMemory;

    // Layout events carry the pulse's place in this list instead of its name.
    internal static string[] PulseNames { get; set; } = [];

    // A source that keeps reporting the same thing extends its last entry, so polling never pushes other events out.
    public static void Add(FlightSource source, FlightCode code, int? number = null)
    {
        lock (Gate)
        {
            var last = Entries.FindLast(entry => entry.Source == source);
            if (last is not null && last.Code == code && last.Number == number)
            {
                last.Last = DateTime.Now;
                last.Count++;
                return;
            }

            if (Entries.Count == MaxEntries)
            {
                Entries.RemoveAt(0);
            }

            Entries.Add(new Entry(source, code, number));
        }
    }

    public static void NoteMemory()
    {
        if (Environment.TickCount64 < Volatile.Read(ref _nextMemory))
        {
            return;
        }

        lock (Gate)
        {
            if (Environment.TickCount64 < _nextMemory)
            {
                return;
            }

            _nextMemory = Environment.TickCount64 + MemoryInterval;
            var counters = new MemoryCounters { Size = (uint)Marshal.SizeOf<MemoryCounters>() };
            if (!GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size))
            {
                return;
            }

            if (Memory.Count == MaxMemoryEntries)
            {
                Memory.Dequeue();
            }

            Memory.Enqueue((DateTime.Now, (long)(counters.PrivateUsage / 1048576)));
        }
    }

    public static string Events(FlightSource? only = null)
    {
        lock (Gate)
        {
            var text = new StringBuilder();
            foreach (var entry in Entries.Where(entry => only is null || entry.Source == only))
            {
                text.Append(Time(entry.First));
                if (entry.Count > 1)
                {
                    text.Append($" to {Time(entry.Last)} x{entry.Count}");
                }

                text.Append($" {entry.Source} {entry.Code}");
                text.AppendLine(entry.Number is not { } number ? ""
                    : entry.Source == FlightSource.Layout && number >= 0 && number < PulseNames.Length ? $" {PulseNames[number]}"
                    : $" {number}");
            }

            return text.Length == 0 ? "none" : text.ToString().TrimEnd();
        }
    }

    public static string MemoryTrend()
    {
        lock (Gate)
        {
            return Memory.Count == 0 ? "none" : string.Join(", ", Memory.Select(note => $"{Time(note.At)} {note.PrivateMb} MB"));
        }
    }

    internal static FlightCode? Latest(FlightSource source)
    {
        lock (Gate)
        {
            return Entries.FindLast(entry => entry.Source == source)?.Code;
        }
    }

    internal static int Count
    {
        get
        {
            lock (Gate)
            {
                return Entries.Count;
            }
        }
    }

    internal static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
        }
    }

    private static string Time(DateTime time) => time.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private sealed class Entry(FlightSource source, FlightCode code, int? number)
    {
        public FlightSource Source { get; } = source;
        public FlightCode Code { get; } = code;
        public int? Number { get; } = number;
        public DateTime First { get; } = DateTime.Now;
        public DateTime Last { get; set; } = DateTime.Now;
        public int Count { get; set; } = 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryCounters
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSet;
        public nuint WorkingSet;
        public nuint QuotaPeakPagedPool;
        public nuint QuotaPagedPool;
        public nuint QuotaPeakNonPagedPool;
        public nuint QuotaNonPagedPool;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessMemoryInfo(nint process, ref MemoryCounters counters, uint size);
}
