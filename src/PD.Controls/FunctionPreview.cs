using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using QuantumDynamix.Mathematics;

namespace PD.Controls;

/// <summary>A sampled inspection view. Use the MathFunction diagnostics for mathematical guarantees.</summary>
internal sealed class FunctionPreview : Control
{
    internal static readonly StyledProperty<IBrush?> PlotBackgroundProperty =
        AvaloniaProperty.Register<FunctionPreview, IBrush?>("PlotBackground");

    static FunctionPreview() => AffectsRender<FunctionPreview>(PlotBackgroundProperty);

    private MathFunction? _function;
    private double[] _boundaries = [];
    private double _lower, _upper = 1;
    private double _horizontalZoom = 1, _verticalZoom = 1;
    private readonly bool _thumbnail;
    private readonly Pen[] _traces = [new(Brushes.DodgerBlue), new(Brushes.Orange), new(Brushes.MediumSeaGreen), new(Brushes.MediumOrchid)];
    private static readonly Pen Guide = new(Brushes.Gray);

    internal FunctionPreview(bool thumbnail = false)
    {
        _thumbnail = thumbnail;
        ClipToBounds = true;
        IsHitTestVisible = !thumbnail;
    }

    internal int TraceMask { get; private set; } = 1;
    internal bool ShowJoins { get; private set; } = true;
    internal bool ShowLimits { get; private set; } = true;
    internal event Action<double>? Inspected;

    internal void SetFunction(MathFunction function)
    {
        _function = function;
        _boundaries = [function.Minimum, .. function.Breakpoints, function.Maximum];
        Fit();
    }

    internal void SetDisplay(int traceMask, bool showJoins, bool showLimits)
    {
        TraceMask = traceMask;
        ShowJoins = showJoins;
        ShowLimits = showLimits;
        Fit();
    }

    internal void Zoom(double x, double y)
    {
        _horizontalZoom = Math.Clamp(_horizontalZoom * x, 1, 1024);
        _verticalZoom = Math.Clamp(_verticalZoom * y, 1, 1024);
        InvalidateVisual();
    }

    private void Fit()
    {
        _lower = double.PositiveInfinity;
        _upper = double.NegativeInfinity;
        foreach (var (_, jet, _) in Samples(_thumbnail ? 12 : 96))
        {
            for (int order = 0; order <= jet.DerivativeOrder; order++)
            {
                if ((TraceMask & (1 << order)) == 0) { continue; }
                double value = jet.Derivative(order);
                _lower = Math.Min(_lower, value);
                _upper = Math.Max(_upper, value);
            }
        }
        if (!double.IsFinite(_lower) || !double.IsFinite(_upper)) { (_lower, _upper) = (0, 1); }
        InvalidateVisual();
    }

    private IEnumerable<(double X, MathJet Jet, bool StartsSpan)> Samples(int budget)
    {
        if (_function is not { } function) { yield break; }
        int count = Math.Clamp(budget / (_boundaries.Length - 1), 2, budget);
        double center = function.Minimum + (function.Maximum - function.Minimum) / 2;
        double half = (function.Maximum - function.Minimum) / (2 * _horizontalZoom);
        for (int span = 1; span < _boundaries.Length; span++)
        {
            double start = Math.Max(_boundaries[span - 1], center - half);
            double end = Math.Min(_boundaries[span], center + half);
            if (!(end > start)) { continue; }
            bool starts = true;
            for (int i = 0; i <= count; i++)
            {
                double x = i == count ? end : start + (end - start) * (i / (double)count);
                MathEvaluationSide side = i == 0 ? MathEvaluationSide.Right : i == count ? MathEvaluationSide.Left : MathEvaluationSide.Automatic;
                MathJet jet;
                try { jet = function.Evaluate(x, side); }
                catch (ArithmeticException) { starts = true; continue; }
                yield return (x, jet, starts);
                starts = false;
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (GetValue(PlotBackgroundProperty) is { } paint) { context.FillRectangle(paint, new Rect(Bounds.Size)); }
        if (_function is not { } function || Bounds.Width < 12 || Bounds.Height < 12) { return; }
        double margin = _thumbnail ? 3 : 8;
        double width = Bounds.Width - 2 * margin, height = Bounds.Height - 2 * margin;
        double valueScale = Math.Max(Math.Max(Math.Abs(_lower), Math.Abs(_upper)), 1);
        double low = _lower / valueScale, high = _upper / valueScale;
        double middle = (low + high) / 2;
        double range = high == low ? 1 : high - low;
        context.DrawRectangle(null, Guide, new Rect(margin, margin, width, height));
        if (!_thumbnail && ShowJoins)
        {
            foreach (double x in function.Breakpoints)
            {
                double px = X(x);
                if (px >= margin && px <= width + margin)
                {
                    context.DrawLine(Guide, new(px, margin), new(px, margin + height));
                }
            }
        }
        if (!_thumbnail && ShowLimits)
        {
            foreach (double x in _boundaries)
            {
                if (X(x) < margin || X(x) > margin + width) { continue; }
                var sides = EvaluateLimits(function, x);
                if (sides is not { } result) { continue; }
                var (left, right, point) = result;
                if ((TraceMask & 1) != 0 && left.Value != right.Value)
                {
                    if (left.Value != point.Value) { context.DrawEllipse(null, _traces[0], new Point(X(x), Y(left.Value)), 3, 3); }
                    if (right.Value != point.Value) { context.DrawEllipse(null, _traces[0], new Point(X(x), Y(right.Value)), 3, 3); }
                    context.DrawEllipse(Brushes.DodgerBlue, null, new Point(X(x), Y(point.Value)), 2, 2);
                }
                if (left.DerivativeOrder < 3 || right.DerivativeOrder < 3)
                {
                    context.DrawEllipse(null, Guide, new Point(X(x), margin + 4), 3, 3);
                }
            }
        }

        var previous = new Point?[4];
        foreach (var (x, jet, starts) in Samples(_thumbnail ? 20 : Math.Clamp((int)(width * 2), 64, 1600)))
        {
            if (starts) { Array.Clear(previous); }
            for (int order = 0; order < previous.Length; order++)
            {
                if ((TraceMask & (1 << order)) == 0 || order > jet.DerivativeOrder)
                {
                    previous[order] = null;
                    continue;
                }
                var point = new Point(X(x), Y(jet.Derivative(order)));
                if (previous[order] is { } last) { context.DrawLine(_traces[order], last, point); }
                previous[order] = point;
            }
        }

        double X(double x) => margin + width * (.5 + ((x - function.Minimum) / (function.Maximum - function.Minimum) - .5) * _horizontalZoom);
        double Y(double value) => margin + height * (.5 - Math.Clamp((value / valueScale - middle) / range * _verticalZoom, -4096, 4096));
    }

    private static (MathJet Left, MathJet Right, MathJet Point)? EvaluateLimits(MathFunction function, double x)
    {
        try
        {
            return (function.Evaluate(x, x == function.Minimum ? MathEvaluationSide.Right : MathEvaluationSide.Left),
                function.Evaluate(x, x == function.Maximum ? MathEvaluationSide.Left : MathEvaluationSide.Right), function.Evaluate(x));
        }
        catch (ArithmeticException) { return null; }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_function is not { } function || Bounds.Width <= 16) { return; }
        double fraction = Math.Clamp((e.GetPosition(this).X - 8) / (Bounds.Width - 16), 0, 1);
        fraction = .5 + (fraction - .5) / _horizontalZoom;
        Inspected?.Invoke(fraction == 1 ? function.Maximum : function.Minimum + (function.Maximum - function.Minimum) * fraction);
    }
}
