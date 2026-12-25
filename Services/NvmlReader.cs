using System.Runtime.InteropServices;
using System.Text;

namespace NeonMon.Services;

internal sealed class NvmlReader : IDisposable
{
    private const int Success = 0;
    private const uint TemperatureGpu = 0;
    private const uint ClockGraphics = 0;
    private const uint ClockMemory = 2;
    private const int GpuUtilizationSamples = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization
    {
        public uint Gpu;
        public uint Memory;
    }

    // The value is a union; GPU utilization fills its low 32 bits.
    [StructLayout(LayoutKind.Sequential)]
    private struct Sample
    {
        public ulong Timestamp;
        public ulong Value;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ShutdownDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceHandleDelegate(uint index, out nint device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UtilizationDelegate(nint device, out Utilization utilization);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SamplesDelegate(nint device, int type, ulong after, out int valueType, ref uint count, [In, Out] Sample[]? samples);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TemperatureDelegate(nint device, uint sensorType, out uint temperature);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ClockDelegate(nint device, uint clockType, out uint clock);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DriverVersionDelegate([Out] byte[] version, uint length);

    private readonly nint _library;
    private readonly ShutdownDelegate? _shutdown;
    private readonly UtilizationDelegate? _getUtilization;
    private readonly TemperatureDelegate? _getTemperature;
    private readonly ClockDelegate? _getClock;
    private readonly DriverVersionDelegate? _getDriverVersion;
    private readonly SamplesDelegate? _getSamples;
    private readonly Sample[] _samples = [];
    private ulong _lastSample;
    private readonly nint _device;
    private bool _initialized;
    private string? _driver;

    public NvmlReader()
    {
        _library = LoadLibrary();
        if (_library == nint.Zero)
        {
            return;
        }

        try
        {
            var init = GetDelegate<InitDelegate>("nvmlInit_v2", "nvmlInit");
            _shutdown = GetDelegate<ShutdownDelegate>("nvmlShutdown");
            var getHandle = GetDelegate<DeviceHandleDelegate>("nvmlDeviceGetHandleByIndex_v2", "nvmlDeviceGetHandleByIndex");
            _getUtilization = GetDelegate<UtilizationDelegate>("nvmlDeviceGetUtilizationRates");
            _getTemperature = GetDelegate<TemperatureDelegate>("nvmlDeviceGetTemperature");
            _getClock = GetDelegate<ClockDelegate>("nvmlDeviceGetClockInfo");
            _getDriverVersion = GetDelegate<DriverVersionDelegate>("nvmlSystemGetDriverVersion");

            _initialized = init() == Success && getHandle(0, out _device) == Success;
            if (_initialized && NativeLibrary.TryGetExport(_library, "nvmlDeviceGetSamples", out var getSamples))
            {
                _getSamples = Marshal.GetDelegateForFunctionPointer<SamplesDelegate>(getSamples);
                uint capacity = 0;
                if (_getSamples(_device, GpuUtilizationSamples, 0, out _, ref capacity, null) == Success)
                {
                    _samples = new Sample[capacity];
                }
            }
        }
        catch
        {
            _initialized = false;
        }
    }

    // Clock queries cost about 2 ms of CPU each, against well under 1 ms for utilization, so callers skip them
    // unless the clocks are shown.
    public double ReadUtilization() =>
        _initialized && _getUtilization is not null && _getUtilization(_device, out var usage) == Success ? usage.Gpu : 0;

    // True without a GPU too: there is nothing to sample more often for.
    public bool KeepsHistory => !_initialized || _samples.Length > 0;

    public void RestartHistory() => ReadHistory();

    // The average over everything the driver recorded since the previous call, or the current value when it has nothing new.
    public double ReadAverageUtilization() => ReadHistory() ?? ReadUtilization();

    private double? ReadHistory()
    {
        var count = (uint)_samples.Length;
        if (count == 0 || _getSamples!(_device, GpuUtilizationSamples, _lastSample, out _, ref count, _samples) != Success)
        {
            return null;
        }

        var previous = _lastSample;
        var sum = 0d;
        var used = 0;
        foreach (var sample in _samples.AsSpan(0, (int)count))
        {
            if (sample.Timestamp > previous)
            {
                sum += (uint)sample.Value;
                used++;
                _lastSample = Math.Max(_lastSample, sample.Timestamp);
            }
        }

        return used == 0 ? null : sum / used;
    }

    public GpuMetrics Read(bool clocks)
    {
        if (!_initialized)
        {
            return GpuMetrics.Empty;
        }

        var utilization = 0d;
        double? temperature = null;
        uint? graphicsClock = null;
        uint? memoryClock = null;

        if (_getUtilization is not null && _getUtilization(_device, out var usage) == Success)
        {
            utilization = usage.Gpu;
        }

        if (_getTemperature is not null && _getTemperature(_device, TemperatureGpu, out var temp) == Success)
        {
            temperature = temp;
        }

        if (clocks && _getClock is not null && _getClock(_device, ClockGraphics, out var gpuClock) == Success)
        {
            graphicsClock = gpuClock;
        }

        if (clocks && _getClock is not null && _getClock(_device, ClockMemory, out var vramClock) == Success)
        {
            memoryClock = vramClock;
        }

        if (_driver is null && _getDriverVersion is not null)
        {
            var bytes = new byte[96];
            if (_getDriverVersion(bytes, (uint)bytes.Length) == Success)
            {
                _driver = Encoding.ASCII.GetString(bytes, 0, Array.IndexOf(bytes, (byte)0) is var end && end >= 0 ? end : bytes.Length);
            }
        }

        return new GpuMetrics(utilization, temperature, graphicsClock, memoryClock, _driver ?? "Unavailable");
    }

    private nint LoadLibrary()
    {
        var candidates = new[]
        {
            "nvml.dll",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll")
        };

        foreach (var candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, out var handle))
            {
                return handle;
            }
        }

        return nint.Zero;
    }

    private T GetDelegate<T>(params string[] names) where T : Delegate
    {
        foreach (var name in names)
        {
            if (NativeLibrary.TryGetExport(_library, name, out var export))
            {
                return Marshal.GetDelegateForFunctionPointer<T>(export);
            }
        }

        throw new EntryPointNotFoundException(string.Join(" or ", names));
    }

    public void Dispose()
    {
        if (_initialized)
        {
            _shutdown?.Invoke();
        }

        if (_library != nint.Zero)
        {
            NativeLibrary.Free(_library);
        }
    }
}

internal sealed record GpuMetrics(
    double Utilization,
    double? TemperatureC,
    uint? GraphicsClockMhz,
    uint? MemoryClockMhz,
    string Driver)
{
    public static GpuMetrics Empty { get; } = new(0, null, null, null, "Unavailable");
}
