using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NeonMon.UI;

// Wheel scrolling that glides instead of jumping, with a little give at the ends. Each notch moves a target that the view
// eases toward, and notches that come quickly reach further still (momentum). Past an end the target meets growing
// resistance, never more than Stretch pixels, and springs back softly once the wheel rests. The values were tuned by the
// owner in the Scroll Feel Lab page. The timer runs only while the view moves. With Windows animations turned off, a
// notch scrolls at once and stops hard at the ends.
internal sealed class SmoothScroll : IDisposable
{
    // Time constant of the ease-out: the view covers 95 % of the way in about three of these.
    private const float GlideMs = 70f;

    // How long the wheel must rest before an overshoot springs back, and the slower time constant of that return.
    private const int RestMs = 100;
    private const float ReturnMs = 200f;

    // A notch within this long of the previous one goes Boost times as far.
    private const int QuickMs = 100;
    private const float Boost = 1.5f;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly Func<float> _current;
    private readonly Func<float> _max;
    private readonly Action<float> _apply;
    private float _position;
    private float _raw;
    private float _written;
    private double _lastWheel;
    private double _lastTick;
    private double _lastNotch;

    // current: where the view is now; max: the furthest it rests; apply: moves the view, past the ends included.
    public SmoothScroll(Func<float> current, Func<float> max, Action<float> apply)
    {
        _current = current;
        _max = max;
        _apply = apply;
        _timer.Tick += (_, _) => Step();
    }

    // Pixels the view may be pulled past an end.
    public float Stretch { get; set; } = 18;

    // How often the view moves. Windows ticks about every 15.6 ms, so an interval just under that can skip every other tick
    // when a step takes a few milliseconds; a shorter one catches each.
    public int FrameMs
    {
        set => _timer.Interval = value;
    }

    public bool Active => _timer.Enabled;

    public void Wheel(float pixels)
    {
        var max = Math.Max(0, _max());
        if (!_timer.Enabled)
        {
            _position = _raw = _written = _current();
        }

        if (!AnimationsEnabled())
        {
            Stop();
            Write(Math.Clamp(_current() + pixels, 0, max));
            return;
        }

        var now = Now();
        if (now - _lastNotch < QuickMs)
        {
            pixels *= Boost;
        }

        _lastNotch = now;
        _raw = Math.Clamp(_raw + pixels, -3 * Stretch, max + 3 * Stretch);
        _lastWheel = now;
        if (!_timer.Enabled)
        {
            _lastTick = _lastWheel;
            _timer.Start();
        }
    }

    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Dispose();

    private void Step()
    {
        // Someone else moved the view (typing, a jump to a note): let it be.
        if (Math.Abs(_current() - _written) > 1)
        {
            Stop();
            return;
        }

        var now = Now();
        var max = Math.Max(0, _max());
        var rested = now - _lastWheel >= RestMs;
        if (rested)
        {
            _raw = Math.Clamp(_raw, 0, max);
        }

        var target = _raw < 0 ? -Resist(-_raw) : _raw > max ? max + Resist(_raw - max) : _raw;
        var elapsed = (float)Math.Max(1, now - _lastTick);
        _lastTick = now;
        var returning = rested && (_position < 0 || _position > max);
        _position += (target - _position) * (1 - MathF.Exp(-elapsed / (returning ? ReturnMs : GlideMs)));
        if (rested && Math.Abs(target - _position) < 0.5f)
        {
            _position = target;
            Stop();
        }

        Write(_position);
    }

    // Each pixel past the end moves the view less, approaching Stretch but never reaching it.
    private float Resist(float over) => Stretch * (1 - 1 / (1 + over / Stretch));

    // Milliseconds. Environment.TickCount64 only moves every 15.6 ms or so, about one frame, which made some frames stand still
    // and the next one jump.
    private static double Now() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    private void Write(float value)
    {
        _written = value;
        _apply(value);
    }

    internal static bool AnimationsEnabled()
    {
        const int getClientAreaAnimation = 0x1042;
        return !SystemParametersInfo(getClientAreaAnimation, 0, out var enabled, 0) || enabled;
    }

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(int action, int param, out bool value, int winIni);
}
