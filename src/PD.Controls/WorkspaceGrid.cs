using Avalonia;
using Avalonia.Controls;
using PD.Geometry;
using PD.Rendering;

namespace PD.Controls;

internal enum DragDirection { Free, Horizontal, Vertical }

internal sealed record WorkspaceGrid(bool AutomaticX, bool AutomaticY, bool Ticks, bool Zero,
    bool Snap, double StepX, double StepY, double Radius, DragDirection Direction,
    Func<IEnumerable<Point2D>>? Landmarks = null, double Frames = 0)
{
    internal DrawingBrush? AxisLabels { get; init; }
    internal DrawingBrush? TickMarks { get; init; }

    internal static double DeviceScale(Control owner)
    {
        var root = TopLevel.GetTopLevel(owner);
        return root is null ? 1 : root.RenderScaling * (owner.TransformToVisual(root)?.M11 ?? 1);
    }

    internal GridAppearance Resolve(GridAppearance grid, PlotFrame frame) => grid with
    {
        HorizontalSpacing = AutomaticX ? PlotTicks.Spacing(frame.View.Horizontal, frame.Bounds.Width, 90) / grid.HorizontalMajorInterval : grid.HorizontalSpacing,
        VerticalSpacing = AutomaticY ? PlotTicks.Spacing(frame.View.Vertical, frame.Bounds.Height, 60) / grid.VerticalMajorInterval : grid.VerticalSpacing
    };

    // Project the lattice only. Mark diameters and stroke widths stay in display units.
    internal static GridAppearance Project(GridAppearance grid, Point2D origin, double sx, double sy) =>
        grid with { Origin = origin, Offset = default, HorizontalSpacing = grid.HorizontalSpacing * sx,
            VerticalSpacing = grid.VerticalSpacing * sy };

    internal static double Attract(double value, double origin, double step, double pixels, double radius,
        double[]? landmarks = null, double fps = 0)
    {
        double units = fps > 0 ? (value - origin) * fps : (value - origin) / step;
        double index = Math.Round(units, MidpointRounding.AwayFromZero);
        double target = fps > 0 ? origin + index / fps : Math.FusedMultiplyAdd(index, step, origin);
        double distance = Math.Abs(target - value);
        if (landmarks is { Length: > 0 })
        {
            int at = Array.BinarySearch(landmarks, value);
            if (at >= 0) { return value; }
            at = ~at;
            for (int i = Math.Max(0, at - 1); i < Math.Min(at + 1, landmarks.Length); i++)
            {
                double delta = Math.Abs(landmarks[i] - value);
                if (delta <= distance) { target = landmarks[i]; distance = delta; }
            }
        }
        return pixels > 0 && distance * pixels <= radius ? target : value;
    }

    internal Point2D Adjust(Point2D value, Point2D anchor, Point2D origin, double px, double py,
        bool bypass, SnapTargets? targets)
    {
        bool active = Snap && !bypass;
        return new(Direction == DragDirection.Vertical ? anchor.X :
            active ? Attract(value.X, origin.X, StepX, px, Radius, targets?.X, Frames) : value.X,
            Direction == DragDirection.Horizontal ? anchor.Y :
            active ? Attract(value.Y, origin.Y, StepY, py, Radius, targets?.Y) : value.Y);
    }
}

internal sealed class SnapTargets
{
    internal readonly double[] X;
    internal readonly double[] Y;
    internal SnapTargets(IEnumerable<Point2D> points)
    {
        var data = points.Append(default).ToArray();
        X = data.Select(p => p.X).Order().ToArray();
        Y = data.Select(p => p.Y).Order().ToArray();
    }
}
