using static WidgetDesk.Interop.Native;

namespace WidgetDesk;

/// <summary>
/// Edge/centre alignment for dragged widgets. Returns a snapped top-left in
/// screen pixels, using the other visible widgets and the work area as guides.
/// </summary>
internal static class Snapping
{
    public static (int X, int Y) Snap(
        RECT dragged,
        IReadOnlyList<RECT> others,
        RECT workArea,
        int gapPx,
        int marginPx,
        int thresholdPx)
    {
        var bestDx = 0;
        var bestDxDistance = int.MaxValue;
        var bestDy = 0;
        var bestDyDistance = int.MaxValue;

        var left = dragged.Left;
        var right = dragged.Right;
        var top = dragged.Top;
        var bottom = dragged.Bottom;
        var centerX = (dragged.Left + dragged.Right) / 2;
        var centerY = (dragged.Top + dragged.Bottom) / 2;

        void ConsiderX(int target, int current)
        {
            var delta = target - current;
            var distance = Math.Abs(delta);
            if (distance <= thresholdPx && distance < bestDxDistance)
            {
                bestDxDistance = distance;
                bestDx = delta;
            }
        }

        void ConsiderY(int target, int current)
        {
            var delta = target - current;
            var distance = Math.Abs(delta);
            if (distance <= thresholdPx && distance < bestDyDistance)
            {
                bestDyDistance = distance;
                bestDy = delta;
            }
        }

        foreach (var other in others)
        {
            // Align edges and centres.
            ConsiderX(other.Left, left);
            ConsiderX(other.Right, right);
            ConsiderX((other.Left + other.Right) / 2, centerX);

            ConsiderY(other.Top, top);
            ConsiderY(other.Bottom, bottom);
            ConsiderY((other.Top + other.Bottom) / 2, centerY);

            // Snap side by side / stacked with a consistent gap.
            ConsiderX(other.Right + gapPx, left);
            ConsiderX(other.Left - gapPx, right);
            ConsiderY(other.Bottom + gapPx, top);
            ConsiderY(other.Top - gapPx, bottom);
        }

        // Screen edges.
        ConsiderX(workArea.Left + marginPx, left);
        ConsiderX(workArea.Right - marginPx, right);
        ConsiderY(workArea.Top + marginPx, top);
        ConsiderY(workArea.Bottom - marginPx, bottom);

        return (left + bestDx, top + bestDy);
    }
}
