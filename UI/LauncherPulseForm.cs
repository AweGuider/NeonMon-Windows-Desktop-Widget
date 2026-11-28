using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using NeonMon.Models;

namespace NeonMon.UI;

// Draw-only mockup: tiles are handed in already resolved, and nothing here launches or scans targets.
internal sealed class LauncherPulseForm : WidgetForm
{
    private const int Tile = 72;
    private const int Gap = 8;
    private const int Inset = 14;
    private const int BodyTop = 42;
    private const int MaxRows = 3;
    private const int PeekTiles = 3;
    private const int PeekIcon = 24;
    private const int PeekThickness = 38;
    private const int PeekGap = 12;
    private const int MaxDots = 10;
    private const int CornerArm = 30;

    public LauncherPulseForm(StripSettings settings, Action saveSettings) : base(settings, saveSettings)
    {
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal IReadOnlyList<LauncherTile> Tiles { get; set; } = [];

    protected override string Title => "LAUNCHER";

    private static int Columns(WidgetSize size) => size switch
    {
        WidgetSize.Small => 4,
        WidgetSize.Medium => 6,
        _ => 8
    };

    private int Rows(WidgetSize size) => Math.Clamp((Tiles.Count + Columns(size) - 1) / Columns(size), 1, MaxRows);

    protected override Size GetLogicalOpenSize(WidgetSize size)
    {
        var columns = Columns(size);
        var rows = Rows(size);
        return new Size(2 * Inset + columns * Tile + (columns - 1) * Gap, BodyTop + rows * Tile + (rows - 1) * Gap + Inset);
    }

    protected override Size GetLogicalPeekSize(bool horizontal)
    {
        var count = Math.Clamp(Tiles.Count, 1, PeekTiles);
        var length = 2 * 10 + count * PeekIcon + (count - 1) * PeekGap;
        return horizontal ? new Size(length, PeekThickness) : new Size(PeekThickness, length);
    }

    protected override void DrawPeek(Graphics graphics)
    {
        DrawPeekOutline(graphics);
        var scale = DeviceDpi / 96f;
        var icon = PeekIcon * scale;
        for (var i = 0; i < Math.Min(PeekTiles, Tiles.Count); i++)
        {
            var along = (10 + i * (PeekIcon + PeekGap)) * scale;
            var across = (PeekThickness - PeekIcon) / 2f * scale;
            var bounds = IsHorizontal ? new RectangleF(along, across, icon, icon) : new RectangleF(across, along, icon, icon);
            DrawIcon(graphics, Tiles[i], bounds);
            if (i == 0)
            {
                continue;
            }

            var middle = along - PeekGap / 2f * scale;
            var inset = 8 * scale;
            var thickness = PeekThickness * scale;
            using var separator = new Pen(Color.FromArgb(77, Cyan), Math.Max(1f, scale));
            if (IsHorizontal)
            {
                graphics.DrawLine(separator, middle, inset, middle, thickness - inset);
            }
            else
            {
                graphics.DrawLine(separator, inset, middle, thickness - inset, middle);
            }
        }
    }

    // One dot per entry between the two bars; past the cap the last dot becomes an orange plus, so the tab never grows.
    protected override void DrawHidden(Graphics graphics)
    {
        var core = DrawHiddenTab(graphics);
        var scale = DeviceDpi / 96f;
        var count = Math.Min(Tiles.Count, MaxDots);
        if (count == 0)
        {
            FillPill(graphics, Cyan, core);
            return;
        }

        var dot = 3 * scale;
        var gap = 4 * scale;
        var length = IsHorizontal ? core.Width : core.Height;
        var dots = count * dot + (count - 1) * gap;
        var bar = Math.Max(dot, (length - dots - 2 * gap) / 2f);
        var start = (IsHorizontal ? core.Left : core.Top) + bar + gap;
        RectangleF Span(float from, float size) => IsHorizontal
            ? new RectangleF(from, core.Top, size, core.Height)
            : new RectangleF(core.Left, from, core.Width, size);

        FillPill(graphics, Cyan, Span(IsHorizontal ? core.Left : core.Top, bar));
        FillPill(graphics, Cyan, Span(start + dots + gap, bar));
        for (var i = 0; i < count; i++)
        {
            var at = start + i * (dot + gap);
            if (i == count - 1 && Tiles.Count > MaxDots)
            {
                var center = IsHorizontal ? new PointF(at + dot / 2f, core.Top + core.Height / 2f) : new PointF(core.Left + core.Width / 2f, at + dot / 2f);
                var half = 2.5f * scale;
                using var plus = new Pen(Warning, 1.6f * scale);
                graphics.DrawLine(plus, center.X - half, center.Y, center.X + half, center.Y);
                graphics.DrawLine(plus, center.X, center.Y - half, center.X, center.Y + half);
                continue;
            }

            using var brush = new SolidBrush(Cyan);
            graphics.FillEllipse(brush, IsHorizontal ? new RectangleF(at, core.Top + (core.Height - dot) / 2f, dot, dot)
                : new RectangleF(core.Left + (core.Width - dot) / 2f, at, dot, dot));
        }
    }

    protected override void DrawBody(Graphics graphics)
    {
        var scale = DeviceDpi / 96f;
        var columns = Columns(Settings.Size);
        var capacity = columns * Rows(Settings.Size);
        for (var i = 0; i < Math.Min(capacity, Tiles.Count); i++)
        {
            var x = (Inset + i % columns * (Tile + Gap)) * scale;
            var y = (BodyTop + i / columns * (Tile + Gap)) * scale;
            DrawTile(graphics, Tiles[i], new RectangleF(x, y, Tile * scale, Tile * scale), i < PeekTiles);
        }
    }

    private void DrawTile(Graphics graphics, LauncherTile tile, RectangleF bounds, bool inPeek)
    {
        var scale = DeviceDpi / 96f;
        using (var path = RoundedRectangle(bounds, 8 * scale))
        {
            using var fill = new SolidBrush(Color.FromArgb(tile.Available ? 26 : 14, 75, 226, 246));
            graphics.FillPath(fill, path);
            using var border = new Pen(tile.Available ? Color.FromArgb(70, Cyan) : Color.FromArgb(150, Critical), Math.Max(1f, scale))
            {
                DashStyle = tile.Available ? DashStyle.Solid : DashStyle.Dash
            };
            graphics.DrawPath(border, path);
        }

        if (inPeek)
        {
            DrawLitCorner(graphics, bounds, tile.Available ? Cyan : Critical);
        }

        var icon = 32 * scale;
        DrawIcon(graphics, tile, new RectangleF(bounds.Left + (bounds.Width - icon) / 2f, bounds.Top + 10 * scale, icon, icon));
        if (!tile.Available)
        {
            var badge = new RectangleF(bounds.Right - 18 * scale, bounds.Top + 5 * scale, 13 * scale, 13 * scale);
            using var badgeBrush = new SolidBrush(Critical);
            graphics.FillEllipse(badgeBrush, badge);
            DrawCenteredText(graphics, "!", HeaderFont, Color.FromArgb(7, 16, 21), Rectangle.Round(badge));
        }

        var label = new RectangleF(bounds.Left + 4 * scale, bounds.Top + 48 * scale, bounds.Width - 8 * scale, 16 * scale);
        using var brush = new SolidBrush(tile.Available ? Foreground : Muted);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        graphics.DrawString(tile.Name, DetailFont, brush, label, format);
    }

    // Marks a Peek tile: its top-left border lights up, brightest at the corner and fading out along both arms.
    private void DrawLitCorner(Graphics graphics, RectangleF bounds, Color color)
    {
        var scale = DeviceDpi / 96f;
        var radius = 8 * scale;
        var arm = CornerArm * scale;
        using var path = new GraphicsPath();
        path.AddLine(bounds.Left, bounds.Top + arm, bounds.Left, bounds.Top + radius);
        path.AddArc(bounds.Left, bounds.Top, 2 * radius, 2 * radius, 180, 90);
        path.AddLine(bounds.Left + radius, bounds.Top, bounds.Left + arm, bounds.Top);
        path.Flatten(null, 0.25f);
        var points = path.PathPoints;
        var corner = new PointF(bounds.Left + 5 * scale, bounds.Top + 5 * scale);
        var solid = 7 * scale;
        foreach (var (width, alpha) in new[] { (5f * scale, 60), (2f * scale, 255) })
        {
            for (var i = 1; i < points.Length; i++)
            {
                var steps = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(MathF.Pow(points[i].X - points[i - 1].X, 2) + MathF.Pow(points[i].Y - points[i - 1].Y, 2))));
                for (var step = 0; step < steps; step++)
                {
                    DrawFadedPiece(Lerp(points[i - 1], points[i], step / (float)steps), Lerp(points[i - 1], points[i], (step + 1) / (float)steps));
                }
            }

            void DrawFadedPiece(PointF a, PointF b)
            {
                var distance = MathF.Sqrt(MathF.Pow((a.X + b.X) / 2 - corner.X, 2) + MathF.Pow((a.Y + b.Y) / 2 - corner.Y, 2));
                var fade = Math.Clamp(1 - (distance - solid) / (arm - solid), 0, 1);
                if (fade <= 0)
                {
                    return;
                }

                using var pen = new Pen(Color.FromArgb((int)(alpha * fade), color), width);
                graphics.DrawLine(pen, a, b);
            }
        }
    }

    private static PointF Lerp(PointF from, PointF to, float t) => new(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);

    private static void DrawIcon(Graphics graphics, LauncherTile tile, RectangleF bounds)
    {
        if (tile.Icon is not { } icon)
        {
            return;
        }

        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (tile.Available)
        {
            graphics.DrawImage(icon, bounds);
            return;
        }

        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix
        {
            Matrix00 = 0.33f, Matrix01 = 0.33f, Matrix02 = 0.33f,
            Matrix10 = 0.33f, Matrix11 = 0.33f, Matrix12 = 0.33f,
            Matrix20 = 0.33f, Matrix21 = 0.33f, Matrix22 = 0.33f,
            Matrix33 = 0.4f
        });
        graphics.DrawImage(icon, Rectangle.Round(bounds), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, attributes);
    }
}

internal sealed record LauncherTile(string Name, Bitmap? Icon, bool Available)
{
    // Windows stock icons only, so mockups carry no personal or machine-specific data.
    public static IReadOnlyList<LauncherTile> Sample()
    {
        static Bitmap Stock(StockIconId id) => SystemIcons.GetStockIcon(id, 64).ToBitmap();
        return
        [
            new("Terminal", Stock(StockIconId.Application), true),
            new("Projects", Stock(StockIconId.Folder), true),
            new("Docs site", Stock(StockIconId.Internet), true),
            new("Notes.txt", Stock(StockIconId.DocumentWithAssociation), true),
            new("This PC", Stock(StockIconId.DesktopPC), true),
            new("Downloads", Stock(StockIconId.Folder), true),
            new("Old tool", Stock(StockIconId.Application), false),
            new("Music", Stock(StockIconId.AudioFiles), true),
            new("Shared drive", Stock(StockIconId.DriveNet), true),
            new("Mail", Stock(StockIconId.Users), true)
        ];
    }
}
