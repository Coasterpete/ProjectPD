using PD.Geometry;
using SkiaSharp;

namespace PD.Rendering.Skia;

internal sealed class ScalarPlotReplay(GradientShaders gradients) : IDisposable
{
    private const int MaximumNodes = 262_144;
    private const int MaximumDepth = 40;
    private readonly ReplayResourceCache<ScalarKey, ScalarPath> _paths = new(96, 2 * 1024 * 1024);
    internal ResourceCacheStatistics Statistics => _paths.Statistics;

    internal void Draw(SKCanvas canvas, DrawingCommand.ScalarPlot plot, DeviceTransform transform, SKPaint paint,
        DeviceTransform? strokeFrame = null)
    {
        if (transform.IsSingular) { return; }
        var conversion = new DrawingConversion(transform, new(plot.Domain.Minimum, 0), nameof(DrawingCommand.ScalarPlot));
        using var path = Realize(plot, transform, conversion);
        conversion.UseCertifiedPositionBound(path.Value.PositionError);
        using var shader = plot.Brush is SolidBrush ? default : gradients.Get(plot.Brush, conversion, brushDiagnostic: true);
        paint.Shader = shader.Value;
        paint.Color = plot.Brush is SolidBrush solid ? DrawingReplay.ToColor(solid.Color) : SKColors.White;
        paint.Style = SKPaintStyle.Stroke;
        try
        {
            if (strokeFrame is { } frame)
            {
                DrawingReplay.StrokeInFrame(canvas, path.Value.Native, conversion, paint, plot.Pen, frame);
            }
            else
            {
                DrawingReplay.SetMatrix(canvas, conversion, paint, plot.Pen);
                canvas.DrawPath(path.Value.Native, paint);
            }
        }
        finally { paint.Shader = null; }
    }

    private BorrowedResource<ScalarPath> Realize(DrawingCommand.ScalarPlot plot, DeviceTransform transform,
        DrawingConversion conversion)
    {
        if (plot.ErrorBound is not null || !ScalarPlotCertificates.HasImmutableEvaluation(plot.Function))
        {
            return new(Build(plot, conversion), owned: true);
        }
        var key = new ScalarKey(new(plot.Function), plot.Domain, transform);
        if (_paths.TryGet(key, out var cached)) { return cached; }
        var result = Build(plot, conversion);
        return _paths.Add(key with { Function = key.Function.Weaken() }, result, result.Weight);
    }

    private static ScalarPath Build(DrawingCommand.ScalarPlot plot, DrawingConversion conversion)
    {
        IScalarFunction function = plot.Function;
        var certificate = plot.ErrorBound ?? ScalarPlotCertificates.Create(function) ??
            throw conversion.Failure("scalar certificate", "The function has no certified plot bound.");
        if (function.Breakpoints.Count > MaximumNodes)
        {
            throw conversion.Failure("scalar subdivision", "The breakpoint limit was exceeded.");
        }
        var coordinates = new List<double> { plot.Domain.Minimum };
        double previous = function.Domain.Minimum;
        foreach (double coordinate in function.Breakpoints)
        {
            if (!double.IsFinite(coordinate) || coordinate <= previous || coordinate >= function.Domain.Maximum)
            {
                throw conversion.Failure("scalar breakpoints", "Breakpoints must be finite and strictly ordered inside the domain.");
            }
            previous = coordinate;
            if (coordinate > plot.Domain.Minimum && coordinate < plot.Domain.Maximum) { coordinates.Add(coordinate); }
        }
        coordinates.Add(plot.Domain.Maximum);

        using var builder = new SKPathBuilder();
        int remaining = MaximumNodes;
        for (int index = 1; index < coordinates.Count; index++)
        {
            double first = coordinates[index - 1], last = coordinates[index];
            Point2D start = new(first, function.Evaluate(first, EvaluationSide.Right).Value);
            Point2D end = new(last, function.Evaluate(last, EvaluationSide.Left).Value);
            builder.MoveTo(conversion.Point(start, "scalar endpoint"));
            Append(start, end, 0);
        }
        return new ScalarPath(builder.Detach(), conversion.ErrorBound,
            256 + 24L * (MaximumNodes - remaining + coordinates.Count));

        void Append(Point2D a, Point2D b, int depth)
        {
            if (remaining-- <= 0)
            {
                throw conversion.Failure("scalar subdivision", "The subdivision node limit was exceeded.");
            }
            double? error = certificate(new(a.X, b.X));
            if (error is not double bound || !double.IsFinite(bound) || bound < 0)
            {
                throw conversion.Failure("scalar certificate", "The specified span has no finite nonnegative error bound.");
            }
            if (conversion.AcceptsScalarChord(bound))
            {
                builder.LineTo(conversion.Point(b, "scalar endpoint"));
                return;
            }
            double middle = a.X + (b.X - a.X) / 2;
            if (depth == MaximumDepth || middle <= a.X || middle >= b.X)
            {
                throw conversion.Failure("scalar subdivision", "The span cannot meet the device approximation budget.");
            }
            Point2D point = new(middle, function.Evaluate(middle).Value);
            Append(a, point, depth + 1);
            Append(point, b, depth + 1);
        }
    }

    public void Dispose() => _paths.Dispose();

    private readonly record struct ScalarKey(ReplayIdentity<IScalarFunction> Function, ParameterInterval Domain,
        DeviceTransform Transform);

    private sealed record ScalarPath(SKPath Native, double PositionError, long Weight) : IDisposable
    {
        public void Dispose() => Native.Dispose();
    }
}
