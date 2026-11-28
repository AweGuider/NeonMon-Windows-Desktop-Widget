namespace NeonMon.UI;

// Finds the dock offset nearest the current one where a pulse's reserved bounds clear every other pulse on its edge.
internal static class PulseSpacing
{
    public static double? FreeOffset(Func<double, Rectangle> boundsAt, double current, bool horizontal, IReadOnlyList<Rectangle> obstacles)
    {
        int Start(Rectangle bounds) => horizontal ? bounds.Left : bounds.Top;
        int End(Rectangle bounds) => horizontal ? bounds.Right : bounds.Bottom;
        bool Clear(double offset) => !obstacles.Any(boundsAt(offset).IntersectsWith);

        if (Clear(current))
        {
            return current;
        }

        double? Solve(Rectangle obstacle, bool before)
        {
            bool Fits(double offset)
            {
                var candidate = boundsAt(offset);
                return before ? End(candidate) <= Start(obstacle) : Start(candidate) >= End(obstacle);
            }

            if (before ? !Fits(0) : !Fits(1))
            {
                return null;
            }

            double low = 0;
            double high = 1;
            for (var i = 0; i < 30; i++)
            {
                var middle = (low + high) / 2;
                if (Fits(middle) == before)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            return before ? low : high;
        }

        // On a tie the pulse moves after the obstacle, as the two-pulse rule did.
        return obstacles
            .SelectMany(obstacle => new[] { (Offset: Solve(obstacle, true), Before: true), (Offset: Solve(obstacle, false), Before: false) })
            .Where(candidate => candidate.Offset is { } offset && Clear(offset))
            .OrderBy(candidate => Math.Abs(candidate.Offset!.Value - current))
            .ThenBy(candidate => candidate.Before)
            .Select(candidate => candidate.Offset)
            .FirstOrDefault();
    }
}
