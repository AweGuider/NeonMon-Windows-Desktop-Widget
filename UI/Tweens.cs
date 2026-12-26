using System.Diagnostics;

namespace NeonMon.UI;

// Values that glide to a new target instead of jumping, for controls drawn by their form. Each paint asks for the value by
// key; when its target changed since the last paint, the value moves there and its area repaints until it arrives. A key
// seen for the first time starts at its target. Values ease in and out; settle starts fast and slows down. The timer runs only while something moves.
internal sealed class Tweens : IDisposable
{
    private sealed class Tween
    {
        public float From;
        public float To;
        public long Started;
        public int Milliseconds;
        public bool Moving;
        public bool Settle;
        public Rectangle Area;
    }

    private readonly Control _owner;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 10 };
    private readonly Dictionary<object, Tween> _tweens = [];

    public Tweens(Control owner)
    {
        _owner = owner;
        _timer.Tick += (_, _) => Step();
    }

    public bool Active => _timer.Enabled;

    public bool Knows(object key) => _tweens.ContainsKey(key);

    public float Follow(object key, float target, int milliseconds, RectangleF area, bool settle = false)
    {
        if (!_tweens.TryGetValue(key, out var tween))
        {
            _tweens[key] = tween = new Tween { From = target, To = target };
        }

        tween.Area = Rectangle.Inflate(Rectangle.Round(area), 3, 3);
        if (tween.To != target)
        {
            tween.From = Value(tween);
            tween.To = target;
            tween.Milliseconds = milliseconds;
            tween.Settle = settle;
            tween.Started = Stopwatch.GetTimestamp();
            tween.Moving = Motion.Enabled && _owner.IsHandleCreated;
            if (tween.Moving)
            {
                _timer.Start();
            }
        }

        return Value(tween);
    }

    // Starts a key over, so its next Follow glides from this value.
    public void Set(object key, float value) => _tweens[key] = new Tween { From = value, To = value };

    public void Forget(object key) => _tweens.Remove(key);

    public void Clear()
    {
        _tweens.Clear();
        _timer.Stop();
    }

    public void Dispose() => _timer.Dispose();

    private static float Value(Tween tween)
    {
        if (!tween.Moving)
        {
            return tween.To;
        }

        var progress = Math.Min(1, (float)Stopwatch.GetElapsedTime(tween.Started).TotalMilliseconds / tween.Milliseconds);
        return tween.From + (tween.To - tween.From) * (tween.Settle ? Motion.Glide(progress) : progress * progress * (3 - 2 * progress));
    }

    private void Step()
    {
        var moving = false;
        foreach (var tween in _tweens.Values.Where(tween => tween.Moving).ToList())
        {
            tween.Moving = Stopwatch.GetElapsedTime(tween.Started).TotalMilliseconds < tween.Milliseconds;
            moving |= tween.Moving;
            _owner.Invalidate(tween.Area);
        }

        if (!moving)
        {
            _timer.Stop();
        }
    }
}
