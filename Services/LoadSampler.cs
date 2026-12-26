using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NeonMon.Services;

// CPU and GPU load as Task Manager shows them. CPU is Processor Utility, which counts turbo speed; GPU is the busiest engine
// of one graphics card. Each reading averages the time since the one before it.
internal sealed class LoadSampler(bool nvidia) : IDisposable
{
    internal readonly record struct Load(double Cpu, double? Gpu, double Seconds);

    private const uint FormatDouble = 0x200;
    private const int NvidiaVendor = 0x10DE;
    private const int MicrosoftVendor = 0x1414;
    private const int ShortestGap = 250;
    private const int StaleAfter = 30_000;

    private readonly SystemCpuSampler _busyTime = new();
    private nint _query;
    private nint _cpu;
    private long? _card;
    private long[] _engineTimes = [];
    private double? _gpu;
    private bool _opened;
    private long _lastRead;
    private Load _latest;

    // Fresh asks for the load right now, not an average over a long time without readings.
    public Load Read(bool fresh)
    {
        var elapsed = Stopwatch.GetElapsedTime(_lastRead);
        if (_opened && elapsed.TotalMilliseconds < ShortestGap)
        {
            return _latest with { Seconds = 0 };
        }

        if (!_opened || (fresh && elapsed.TotalMilliseconds > StaleAfter))
        {
            Open();
            Collect();
            Thread.Sleep(ShortestGap);
        }

        elapsed = Stopwatch.GetElapsedTime(_lastRead);
        var busyTime = Collect();
        return _latest = new Load(ReadCpu() ?? busyTime, _gpu, elapsed.TotalSeconds);
    }

    private void Open()
    {
        if (_opened)
        {
            return;
        }

        _opened = true;
        if (PdhOpenQuery(0, 0, out _query) != 0)
        {
            _query = 0;
            return;
        }

        if (PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Utility", 0, out _cpu) != 0)
        {
            _cpu = 0;
        }
    }

    private double Collect()
    {
        var previous = _lastRead;
        _lastRead = Stopwatch.GetTimestamp();
        // The card's id changes when its driver restarts, so it is looked up again once it stops answering.
        var times = ReadEngineTimes(_card ??= FindCard(nvidia));
        _gpu = BusiestEngine(_engineTimes, times, Stopwatch.GetElapsedTime(previous, _lastRead));
        _engineTimes = times;
        if (times.Length == 0)
        {
            _card = null;
        }

        if (_query != 0)
        {
            PdhCollectQueryData(_query);
        }

        return _busyTime.Read();
    }

    private double? ReadCpu() =>
        _cpu != 0 && PdhGetFormattedCounterValue(_cpu, FormatDouble, 0, out var value) == 0 && value.Status <= 1
            ? Math.Clamp(value.Number, 0, 100)
            : null;

    // Null until two readings of the same card exist.
    internal static double? BusiestEngine(long[] before, long[] after, TimeSpan elapsed) =>
        after.Length == 0 || before.Length != after.Length || elapsed <= TimeSpan.Zero
            ? null
            : Math.Clamp(after.Zip(before, (now, then) => 100d * (now - then) / elapsed.Ticks).Max(), 0, 100);

    // How long each engine has run since the card started, in 100 ns, straight from the graphics kernel. The public GPU
    // Engine counters report the same numbers but keep 5 to 11 MB for the entries of every process.
    private static long[] ReadEngineTimes(long? card)
    {
        const int adapter = 0;
        const int node = 5;
        if (card is not { } id)
        {
            return [];
        }

        var query = new Statistics { Type = adapter, CardLow = (uint)id, CardHigh = (int)(id >> 32) };
        if (D3DKMTQueryStatistics(ref query) != 0)
        {
            return [];
        }

        var times = new long[Math.Clamp((int)(query.Result >> 32), 0, 64)];
        for (var index = 0; index < times.Length; index++)
        {
            query = new Statistics { Type = node, CardLow = (uint)id, CardHigh = (int)(id >> 32), Node = index };
            if (D3DKMTQueryStatistics(ref query) != 0)
            {
                return [];
            }

            times[index] = query.Result;
        }

        return times;
    }

    // The NVIDIA card when its temperature and clocks are shown too, otherwise the card with the most memory of its own.
    // Windows lists cards from earlier starts as well; only the present ones carry the list's latest time.
    private static long? FindCard(bool nvidia)
    {
        try
        {
            using var list = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
            var latest = list?.GetValue("LastSeen");
            var cards = new List<(long Id, int Vendor, long Memory)>();
            foreach (var name in list?.GetSubKeyNames() ?? [])
            {
                using var card = list!.OpenSubKey(name);
                if (card?.GetValue("AdapterLuid") is long id && card.GetValue("VendorId") is int vendor && vendor != MicrosoftVendor
                    && Equals(card.GetValue("LastSeen"), latest))
                {
                    cards.Add((id, vendor, card.GetValue("DedicatedVideoMemory") as long? ?? 0));
                }
            }

            return cards.Count == 0 ? null
                : cards.OrderByDescending(card => nvidia && card.Vendor == NvidiaVendor).ThenByDescending(card => card.Memory).First().Id;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            PdhCloseQuery(_query);
            _query = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue
    {
        public uint Status;
        public double Number;
    }

    // D3DKMT_QUERYSTATISTICS on 64-bit Windows. Result is the first value of the answer: segment and engine counts for a
    // card, running time for an engine.
    [StructLayout(LayoutKind.Explicit, Size = 0x328)]
    private struct Statistics
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(4)] public uint CardLow;
        [FieldOffset(8)] public int CardHigh;
        [FieldOffset(24)] public long Result;
        [FieldOffset(0x320)] public int Node;
    }

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryStatistics(ref Statistics query);

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW")]
    private static extern int PdhOpenQuery(nint source, nint user, out nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    private static extern int PdhGetFormattedCounterValue(nint counter, uint format, nint type, out CounterValue value);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(nint query);
}
