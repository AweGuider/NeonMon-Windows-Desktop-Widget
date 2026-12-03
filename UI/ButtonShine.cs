using System.Drawing.Drawing2D;

namespace NeonMon.UI;

// The light on the Ko-fi button: it glides in, slips back a little, then leaves to the right, turning from cyan to
// amethyst on the way. It waits five seconds, then plays at random. It runs only while that button is on screen.
internal sealed class ButtonShine : IDisposable
{
    private const int FirstDelay = 5000;
    private const int Duration = 1900;
    private const float HalfWidth = 0.27f;
    private const float Strength = 0.42f;
    private const int Stops = 24;

    private static readonly Color[] Aurora = [Color.FromArgb(49, 247, 210), Color.FromArgb(117, 241, 255), Color.FromArgb(166, 120, 255)];

    private readonly Form _form;
    private readonly System.Windows.Forms.Timer _timer = new();
    private Rectangle _area;
    private long _started = -1;

    public ButtonShine(Form form)
    {
        _form = form;
        _timer.Tick += (_, _) => Tick();
        form.VisibleChanged += (_, _) => Stop();
        form.Resize += (_, _) => Stop();
    }

    public void Stop()
    {
        _timer.Stop();
        _started = -1;
    }

    public void Draw(Graphics graphics, RectangleF button, GraphicsPath path, float scale)
    {
        _area = Rectangle.Inflate(Rectangle.Round(button), 2, 2);
        if (!_timer.Enabled && _form.Visible && _form.WindowState != FormWindowState.Minimized && SmoothScroll.AnimationsEnabled())
        {
            Wait(FirstDelay);
        }

        if (_started < 0)
        {
            return;
        }

        var center = Center((Environment.TickCount64 - _started) / (float)Duration);
        using var inside = Band(button, center, Strength);
        graphics.FillPath(inside, path);
        using var edge = Band(button, center, 1);
        using var pen = new Pen(edge, 1.5f * scale);
        graphics.DrawPath(pen, path);
    }

    private static LinearGradientBrush Band(RectangleF button, float center, float strength)
    {
        var blend = new ColorBlend(Stops + 1);
        for (var index = 0; index <= Stops; index++)
        {
            var at = index / (float)Stops;
            blend.Positions[index] = at;
            blend.Colors[index] = Color.FromArgb((int)(255 * strength * Math.Max(0, 1 - Math.Abs(at - center) / HalfWidth)), Mix(at));
        }

        return new LinearGradientBrush(RectangleF.Inflate(button, 2, 2), Color.Transparent, Color.Transparent, 8f) { InterpolationColors = blend };
    }

    private static Color Mix(float at)
    {
        var (from, to, part) = at < 0.5f ? (Aurora[0], Aurora[1], at * 2) : (Aurora[1], Aurora[2], at * 2 - 1);
        return Color.FromArgb((int)(from.R + (to.R - from.R) * part), (int)(from.G + (to.G - from.G) * part), (int)(from.B + (to.B - from.B) * part));
    }

    internal static float Center(float progress) => progress switch
    {
        < 0.4f => Between(-0.3f, 0.7f, 1 - MathF.Pow(1 - progress / 0.4f, 3)),
        < 0.64f => Between(0.7f, 0.42f, Smooth((progress - 0.4f) / 0.24f)),
        _ => Between(0.42f, 1.35f, MathF.Pow(Math.Min(1, (progress - 0.64f) / 0.36f), 1.6f))
    };

    private static float Between(float from, float to, float part) => from + (to - from) * part;

    private static float Smooth(float part) => part * part * (3 - 2 * part);

    private void Wait(int milliseconds)
    {
        _started = -1;
        _timer.Interval = milliseconds;
        _timer.Start();
    }

    private void Tick()
    {
        if (_started < 0)
        {
            _started = Environment.TickCount64;
            _timer.Interval = 15;
        }
        else if (Environment.TickCount64 - _started >= Duration)
        {
            Wait(Random.Shared.Next(6000, 14000));
        }

        _form.Invalidate(_area);
    }

    public void Dispose() => _timer.Dispose();
}
