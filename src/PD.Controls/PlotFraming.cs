using PD.Geometry;

namespace PD.Controls;

internal static class PlotFraming
{
    internal static bool TryFrame(IEnumerable<Point2D> points, PlotViewport previous, double padding, out PlotViewport view)
    {
        view = previous;
        double left = double.PositiveInfinity, top = double.PositiveInfinity;
        double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        foreach (var point in points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) { continue; }
            left = Math.Min(left, point.X);
            right = Math.Max(right, point.X);
            top = Math.Min(top, point.Y);
            bottom = Math.Max(bottom, point.Y);
        }
        if (right < left || bottom < top || !Range(left, right, previous.Horizontal, padding, out var horizontal) ||
            !Range(top, bottom, previous.Vertical, padding, out var vertical)) { return false; }
        view = new(horizontal, vertical);
        return true;
    }

    internal static IEnumerable<Point2D> Evaluate(IScalarFunction function)
    {
        if (function is PiecewiseScalarFunction piecewise)
        {
            foreach (var segment in piecewise.Segments)
            {
                foreach (var point in Evaluate(segment)) { yield return point; }
            }
            yield break;
        }
        var domain = function.Domain;
        for (int index = 0; index <= 128; index++)
        {
            double x = double.Lerp(domain.Minimum, domain.Maximum, index / 128d);
            double y;
            try { y = function.Evaluate(x).Value; }
            catch (ArithmeticException) { continue; }
            catch (GeometryConvergenceException) { continue; }
            if (double.IsFinite(y)) { yield return new(x, y); }
        }
    }

    internal static IEnumerable<Point2D> Shared(SharedRegionModel model, string? channel, string? boundary)
    {
        var channels = model.Channels.Where(item => channel is null || item.Id == channel);
        var selected = model.Boundaries.FirstOrDefault(item => item.Id == boundary);
        if (selected is not null)
        {
            foreach (var item in channels)
            {
                var value = model.Function(item.Id).Evaluate(selected.Coordinate).Value;
                if (double.IsFinite(value)) { yield return new(selected.Coordinate, value); }
            }
            yield break;
        }
        foreach (var item in channels)
        {
            foreach (var function in model.Function(item.Id).Segments)
            {
                foreach (var point in Evaluate(function)) { yield return point; }
            }
        }
    }

    private static bool Range(double low, double high, ParameterInterval prior, double padding, out ParameterInterval axis)
    {
        axis = prior;
        double width = high - low;
        double margin = width == 0 ? Math.Max(prior.Width * .105, Math.Abs(low) * 1e-12) : width * padding;
        double first = low - margin, last = high + margin;
        if (double.IsFinite(last - first) && first < last) { axis = new(first, last); return true; }
        if (double.IsFinite(width) && low < high) { axis = new(low, high); return true; }
        return false;
    }
}
