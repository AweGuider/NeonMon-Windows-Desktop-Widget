using System.Diagnostics;
using NeonMon.Models;

namespace NeonMon.Services;

internal sealed class TelemetryService : IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly SystemCpuSampler _cpu = new();
    private readonly SystemCpuSampler _hiddenCpu = new();
    private readonly NvmlReader _nvml = new();
    private readonly MsiEcReader _msi = new();
    private readonly Dictionary<int, ProcessSample> _processSamples = [];
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _loop;
    private volatile bool _active;
    private volatile bool _background;
    private volatile bool _peeking;
    private volatile bool _peekTemperatures;
    private int _topProcessCountdown;
    private int _eventCountdown;
    private string _topProcess = "Sampling";
    private double _topProcessCpu;
    private DateTimeOffset? _lastGpuTimeout;
    private string? _gpuTimeoutCode;
    private volatile HiddenMetric[] _hiddenMetrics = [];
    private volatile int _hiddenSeconds = 15;
    private volatile bool _hiddenRestart = true;
    private double[] _hiddenSums = [];
    private int _hiddenCount;
    private double _hiddenDriveUsed;

    public TelemetryService()
    {
        _cpu.Read();
        _hiddenCpu.Read();
        // Its own thread: a short job every second would keep thread pool workers spinning for about 2 ms each time.
        _loop = new Thread(SampleLoop) { IsBackground = true, Name = "NeonMon telemetry" };
        _loop.Start();
    }

    public TelemetrySnapshot Latest { get; private set; } = TelemetrySnapshot.Empty;

    public event Action<TelemetrySnapshot>? SnapshotUpdated;

    // Averages of the chosen hidden-tab metrics, in the order they were chosen.
    public event Action<IReadOnlyList<double>>? HiddenMetricsUpdated;

    public void SetActive(bool active)
    {
        var activated = active && !_active;
        _active = active;
        if (activated)
        {
            _topProcessCountdown = 0;
            Wake();
        }
        else if (!active)
        {
            RestartHiddenMetrics();
        }
    }

    public void SetPeeking(bool peeking)
    {
        var started = peeking && !_peeking;
        _peeking = peeking;
        if (started)
        {
            Wake();
        }
        else if (!peeking)
        {
            RestartHiddenMetrics();
        }
    }

    // While the strip is hidden only these metrics are sampled, as rarely as the average over the interval allows.
    public void SetHiddenMetrics(IReadOnlyList<HiddenMetric> metrics, int seconds)
    {
        _hiddenMetrics = [.. metrics.Take(2)];
        _hiddenSeconds = Math.Max(1, seconds);
        RestartHiddenMetrics();
    }

    private void RestartHiddenMetrics()
    {
        _hiddenRestart = true;
        if (_hiddenMetrics.Length > 0)
        {
            Wake();
        }
    }

    public void SetPeekTemperatures(bool enabled) => _peekTemperatures = enabled;

    // Keeps sampling every five seconds while collapsed, for consumers such as the HTML bridge.
    public void SetBackgroundSampling(bool enabled)
    {
        _background = enabled;
        if (enabled)
        {
            Wake();
        }
    }

    private void Wake() => _wake.Set();

    // The CPU counters add up by themselves and the GPU driver keeps recent samples, so one read covers a whole step.
    // Some drivers keep only about 20 seconds, hence the cap. A driver that keeps none is read every second.
    internal static int HiddenStepMs(int seconds, bool pollGpu)
    {
        const int longest = 15;
        return pollGpu ? 1000 : seconds * 1000 / ((seconds + longest - 1) / longest);
    }

    // LastWakeTime uses the same interrupt-time clock as TickCount64; Fast Startup "boots" count as wakes.
    internal static TimeSpan SinceLastWake(TimeSpan sinceBoot)
    {
        const int LastWakeTime = 14;
        return NativeMethods.CallNtPowerInformation(LastWakeTime, 0, 0, out var wake, sizeof(ulong)) == 0
            && wake > 0 && (long)wake < sinceBoot.Ticks
                ? sinceBoot - TimeSpan.FromTicks((long)wake)
                : sinceBoot;
    }

    private void SampleLoop()
    {
        long nextBackgroundCapture = 0;
        long nextHiddenSample = 0;
        while (!_cancellation.IsCancellationRequested)
        {
            var hidden = !_active && !_peeking && _hiddenMetrics.Length > 0;
            if (_active || _peeking || (_background && Environment.TickCount64 >= nextBackgroundCapture))
            {
                try
                {
                    var snapshot = Capture();
                    Latest = snapshot;
                    SnapshotUpdated?.Invoke(snapshot);
                    FlightRecorder.NoteMemory();
                }
                catch (Exception exception)
                {
                    FlightRecorder.Add(FlightSource.Telemetry, FlightCode.SampleFailed, exception.HResult);
                }

                nextBackgroundCapture = Environment.TickCount64 + 5000;
            }

            if (hidden && (_hiddenRestart || Environment.TickCount64 >= nextHiddenSample))
            {
                // Cleared before the settings are read, so a change that lands now starts another round at once.
                var restarted = _hiddenRestart;
                _hiddenRestart = false;
                var metrics = _hiddenMetrics;
                var seconds = _hiddenSeconds;
                var step = HiddenStepMs(seconds, !_nvml.KeepsHistory && metrics.Contains(HiddenMetric.Gpu));
                nextHiddenSample = Environment.TickCount64 + step;
                try
                {
                    SampleHiddenMetrics(metrics, seconds * 1000 / step, restarted);
                    FlightRecorder.NoteMemory();
                }
                catch (Exception exception)
                {
                    FlightRecorder.Add(FlightSource.Telemetry, FlightCode.SampleFailed, exception.HResult);
                }
            }

            var due = Math.Min(hidden ? nextHiddenSample : long.MaxValue, _background ? nextBackgroundCapture : long.MaxValue);
            _wake.WaitOne(_active || _peeking ? 1000
                : due == long.MaxValue ? Timeout.Infinite
                : (int)Math.Max(1, due - Environment.TickCount64));
        }
    }

    private TelemetrySnapshot Capture()
    {
        // Clocks show only in the open Large layout and in the bridge's full snapshot.
        var gpu = _nvml.Read(clocks: _active || _background);
        var msi = _active || _background || _peekTemperatures ? _msi.Read() : MsiTemperatureMetrics.Unavailable;

        if (_active && _topProcessCountdown-- <= 0)
        {
            (_topProcess, _topProcessCpu) = ReadTopProcess();
            _topProcessCountdown = 4;
        }

        if (_eventCountdown-- <= 0)
        {
            (_lastGpuTimeout, _gpuTimeoutCode) = GpuTimeoutReader.ReadLatest();
            _eventCountdown = _active ? 59 : 11;
        }

        var memory = new NativeMethods.MemoryStatusEx();
        NativeMethods.GlobalMemoryStatusEx(memory);
        var usedBytes = memory.TotalPhysical - memory.AvailablePhysical;
        var drives = ReadDrives();
        // And the other way round: the first hidden value after a Peek does not average the Peek.
        if (_active || _peeking)
        {
            _hiddenCpu.Read();
        }

        return new TelemetrySnapshot
        {
            CapturedAt = DateTimeOffset.Now,
            Uptime = SinceLastWake(TimeSpan.FromMilliseconds(Environment.TickCount64)),
            WindowsUptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
            CpuPercent = _cpu.Read(),
            CpuTemperatureC = msi.CpuTemperatureC,
            GpuPercent = gpu.Utilization,
            GpuTemperatureC = gpu.TemperatureC ?? msi.GpuTemperatureC,
            GpuClockMhz = gpu.GraphicsClockMhz,
            GpuMemoryClockMhz = gpu.MemoryClockMhz,
            MemoryPercent = memory.TotalPhysical == 0 ? 0 : 100d * usedBytes / memory.TotalPhysical,
            MemoryUsedGb = usedBytes / 1024d / 1024d / 1024d,
            MemoryTotalGb = memory.TotalPhysical / 1024d / 1024d / 1024d,
            NvidiaDriver = gpu.Driver,
            TopProcess = _topProcess,
            TopProcessCpuPercent = _topProcessCpu,
            Drives = drives,
            LastGpuTimeout = _lastGpuTimeout,
            GpuTimeoutCode = _gpuTimeoutCode
        };
    }

    // The first sample after a restart is published at once so the tab never waits a whole interval.
    private void SampleHiddenMetrics(HiddenMetric[] metrics, int samples, bool restarted)
    {
        if (restarted)
        {
            _hiddenSums = new double[metrics.Length];
            _hiddenCount = 0;
        }

        for (var index = 0; index < metrics.Length; index++)
        {
            _hiddenSums[index] += ReadHiddenMetric(metrics[index], restarted);
        }

        _hiddenCount++;
        if (!restarted && _hiddenCount < samples)
        {
            return;
        }

        var averages = _hiddenSums.Select(sum => sum / _hiddenCount).ToList();
        _hiddenSums = new double[metrics.Length];
        _hiddenCount = 0;
        HiddenMetricsUpdated?.Invoke(averages);
    }

    private double ReadHiddenMetric(HiddenMetric metric, bool restarted)
    {
        switch (metric)
        {
            case HiddenMetric.Cpu:
                // Moves the full snapshot's starting point along, so the first Peek does not average the whole hidden time.
                if (!_background)
                {
                    _cpu.Read();
                }

                return _hiddenCpu.Read();
            case HiddenMetric.Gpu:
                if (restarted)
                {
                    _nvml.RestartHistory();
                    return _nvml.ReadUtilization();
                }

                return _nvml.ReadAverageUtilization();
            case HiddenMetric.Memory:
                var memory = new NativeMethods.MemoryStatusEx();
                NativeMethods.GlobalMemoryStatusEx(memory);
                return memory.TotalPhysical == 0 ? 0 : 100d * (memory.TotalPhysical - memory.AvailablePhysical) / memory.TotalPhysical;
            default:
                // Disk fullness changes slowly, so it is read once per interval.
                if (_hiddenCount == 0)
                {
                    var drive = new DriveInfo(SystemDrive);
                    _hiddenDriveUsed = drive.TotalSize == 0 ? 0 : 100d * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize;
                }

                return _hiddenDriveUsed;
        }
    }

    public static string SystemDrive => (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');

    public static List<string> DriveNames()
    {
        try
        {
            return ReadyDrives().Select(drive => drive.Name.TrimEnd('\\')).ToList();
        }
        catch
        {
            return [];
        }
    }

    // Fixed drives come first so the open panel's main drive slots stay the same when a USB stick is plugged in.
    private static IEnumerable<DriveInfo> ReadyDrives() => DriveInfo.GetDrives()
        .Where(drive => (drive.DriveType is DriveType.Fixed or DriveType.Removable) && drive.IsReady)
        .OrderBy(drive => drive.DriveType == DriveType.Fixed ? 0 : 1);

    private static IReadOnlyList<DriveMetric> ReadDrives()
    {
        var result = new List<DriveMetric>();
        try
        {
            foreach (var drive in ReadyDrives())
            {
                try
                {
                    result.Add(new DriveMetric(
                        drive.Name.TrimEnd('\\'),
                        drive.AvailableFreeSpace / 1024d / 1024d / 1024d,
                        drive.TotalSize == 0 ? 0 : 100d * drive.AvailableFreeSpace / drive.TotalSize));
                }
                catch (IOException)
                {
                }
            }
        }
        catch
        {
        }

        return result;
    }

    private (string Name, double CpuPercent) ReadTopProcess()
    {
        var now = DateTimeOffset.UtcNow;
        var next = new Dictionary<int, ProcessSample>();
        var bestName = _topProcess;
        var bestCpu = 0d;

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var sample = new ProcessSample(process.ProcessName, process.TotalProcessorTime, now);
                    next[process.Id] = sample;
                    if (!_processSamples.TryGetValue(process.Id, out var previous))
                    {
                        continue;
                    }

                    var elapsed = (sample.CapturedAt - previous.CapturedAt).TotalSeconds;
                    var cpuDelta = (sample.CpuTime - previous.CpuTime).TotalSeconds;
                    if (elapsed <= 0 || cpuDelta < 0)
                    {
                        continue;
                    }

                    var cpu = Math.Clamp(100d * cpuDelta / elapsed / Environment.ProcessorCount, 0, 100);
                    if (cpu > bestCpu)
                    {
                        bestCpu = cpu;
                        bestName = sample.Name;
                    }
                }
                catch
                {
                }
            }
        }

        _processSamples.Clear();
        foreach (var pair in next)
        {
            _processSamples[pair.Key] = pair.Value;
        }

        return (bestName, bestCpu);
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        _wake.Set();
        _loop.Join(TimeSpan.FromSeconds(2));

        _msi.Dispose();
        _nvml.Dispose();
        _cancellation.Dispose();
        _wake.Dispose();
    }

    private sealed record ProcessSample(string Name, TimeSpan CpuTime, DateTimeOffset CapturedAt);
}
