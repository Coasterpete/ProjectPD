using QuantumDynamix.Mathematics;

namespace PD.Geometry;

/// <summary>Bounds vertical deviation from the chord of the evaluated inward endpoints.</summary>
/// <remarks>Include evaluation error in the bound. Return null if certification is unavailable.</remarks>
public delegate double? ScalarPlotErrorBound(ParameterInterval span);

internal static class ScalarPlotCertificates
{
    internal static bool HasImmutableEvaluation(IScalarFunction function) => function switch
    {
        ScalarSpline or EasingFunction { Kind: not EasingKind.Custom } or PiecewiseScalarFunction.HermiteSpan => true,
        ScalarRegion region => HasImmutableEvaluation(region.Function),
        ScalarDomainMap map => HasImmutableEvaluation(map.Function),
        RiseHoldFallEnvelope => true,
        PiecewiseScalarFunction piecewise => piecewise.Segments.All(HasImmutableEvaluation),
        FunctionSegment segment => HasImmutableEvaluation(segment.Function),
        _ => false
    };

    internal static ScalarPlotErrorBound? Create(IScalarFunction function) => function switch
    {
        ScalarSpline spline => Spline(spline),
        MathematicalScalarFunction mathematical => span => SharedBound(mathematical.Function, span),
        ScalarRegion region => Create(region.Function),
        ScalarDomainMap map => Map(map),
        RiseHoldFallEnvelope envelope => span => Envelope(envelope, span),
        PiecewiseScalarFunction piecewise => Piecewise(piecewise),
        FunctionSegment segment => Segment(segment),
        EasingFunction { Kind: not EasingKind.Custom } easing => span => Easing(easing, span),
        PiecewiseScalarFunction.HermiteSpan hermite => span => Hermite(hermite, span),
        _ => null
    };

    internal static bool SupportsBound(IScalarFunction function) => function switch
    {
        ScalarSpline or RiseHoldFallEnvelope or EasingFunction { Kind: not EasingKind.Custom } or PiecewiseScalarFunction.HermiteSpan => true,
        MathematicalScalarFunction mathematical => mathematical.Function.Enclose(mathematical.Domain.Minimum, mathematical.Domain.Maximum) is not null,
        ScalarRegion region => SupportsBound(region.Function),
        ScalarDomainMap map => SupportsBound(map.Function),
        PiecewiseScalarFunction pieces => pieces.Segments.All(SupportsBound),
        FunctionSegment { Function: EasingFunction { Kind: not EasingKind.Custom } } => true,
        FunctionSegment { Function: MathematicalScalarFunction } segment => SupportsBound(segment.Function),
        FunctionSegment { Scale: 0 } segment => HasImmutableEvaluation(segment),
        _ => false
    };

    private static double? SharedBound(MathFunction function, ParameterInterval span)
    {
        double first = function.Evaluate(span.Minimum, MathEvaluationSide.Right).Value;
        double last = function.Evaluate(span.Maximum, MathEvaluationSide.Left).Value;
        double low = Math.Min(first, last), high = Math.Max(first, last);
        // The inward endpoint values are already known. Enclose the remaining binary64 arguments
        // separately so discontinuous point values on an adjacent span do not enter this bound.
        double left = Math.BitIncrement(span.Minimum), right = Math.BitDecrement(span.Maximum);
        if (left <= right)
        {
            if (function.Enclose(left, right) is not { } range) { return null; }
            low = Math.Min(low, range.Lower);
            high = Math.Max(high, range.Upper);
        }
        double bound = IntervalInput.Difference(high, low).High;
        return double.IsFinite(bound) ? bound : null;
    }

    private static ScalarPlotErrorBound? Map(ScalarDomainMap map)
    {
        if (Create(map.Function) is not { } sourceBound) { return null; }
        return span =>
        {
            double left = map.ToSource(span.Minimum), right = map.ToSource(span.Maximum);
            if (left >= right) { return null; }
            double? deviation = sourceBound(new(left, right));
            if (deviation is not double bound) { return null; }
            // Enclose the difference between the exact affine map and its rounded endpoints.
            Interval a = MapPoint(span.Minimum), b = MapPoint(span.Maximum);
            double coordinateError = Math.Max((a - left.AsInterval()).AbsoluteMaximum,
                (b - right.AsInterval()).AbsoluteMaximum);
            // Two source-coordinate roundings can occur between the endpoints: the normalized
            // binary64 ratio and the fused multiply-add. Include an absolute guard in source units.
            double scale = Math.Max(map.SourceDomain.Width,
                Math.Max(Math.Abs(map.SourceDomain.Minimum), Math.Abs(map.SourceDomain.Maximum)));
            coordinateError = (coordinateError.AsInterval() + Math.ScaleB(scale, -48).AsInterval() +
                Math.ScaleB(double.Epsilon, 4).AsInterval()).High;
            double first = map.Function.Evaluate(left, EvaluationSide.Right).Value;
            double last = map.Function.Evaluate(right, EvaluationSide.Left).Value;
            Interval drift = IntervalInput.Difference(last, first).AbsoluteMaximum.AsInterval() * coordinateError.AsInterval();
            double upper = (bound.AsInterval() + drift.DividePositive(IntervalInput.Difference(right, left))).High;
            return double.IsFinite(upper) ? upper : null;
        };

        Interval MapPoint(double point) => map.SourceDomain.Minimum.AsInterval() +
            IntervalInput.Difference(map.SourceDomain.Maximum, map.SourceDomain.Minimum) *
            IntervalInput.Ratio(map.Domain.Minimum, map.Domain.Maximum, point);
    }

    private static double? Envelope(RiseHoldFallEnvelope envelope, ParameterInterval span)
    {
        if (span.Minimum >= envelope.RiseEnd && span.Maximum <= envelope.FallStart) { return 0; }
        Interval width = span.Maximum <= envelope.RiseEnd ? envelope.RiseEnd.AsInterval() :
            IntervalInput.Difference(1, envelope.FallStart);
        return Chord(envelope, span, 26.25, IntervalInput.Difference(span.Maximum, span.Minimum).DividePositive(width), 1, At);

        Interval At(double point) => point < envelope.RiseEnd
            ? Shoulder(IntervalInput.Ratio(0, envelope.RiseEnd, point)) : point <= envelope.FallStart
                ? Interval.One : Shoulder((Interval.One - IntervalInput.Ratio(envelope.FallStart, 1, point)).Unit());
    }

    private static ScalarPlotErrorBound Spline(ScalarSpline spline)
    {
        var planar = new SplineCurve2D(spline.Definition, spline.Coefficients.Select(value => new Point2D(0, value)).ToArray());
        return span =>
        {
            CertifiedSpan part = CertifiedSpans.For(planar.Slice(span), default).Single();
            double begin = spline.Evaluate(span.Minimum, EvaluationSide.Right).Value;
            double end = spline.Evaluate(span.Maximum, EvaluationSide.Left).Value;
            double endpointError = Math.Max((part.Start.Y - begin.AsInterval()).AbsoluteMaximum,
                (part.End.Y - end.AsInterval()).AbsoluteMaximum);
            return (part.ChordError().AsInterval() + endpointError.AsInterval()).High;
        };
    }

    private static ScalarPlotErrorBound? Piecewise(PiecewiseScalarFunction function)
    {
        ScalarPlotErrorBound?[] bounds = function.Segments.Select(Create).ToArray();
        if (bounds.Any(bound => bound is null)) { return null; }
        return span =>
        {
            int low = 0, high = function.Segments.Count - 1;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (function.Segments[middle].Domain.Maximum <= span.Minimum) { low = middle + 1; }
                else { high = middle; }
            }
            var segment = function.Segments[low];
            return span.Maximum <= segment.Domain.Maximum ? bounds[low]!(span) : null;
        };
    }

    private static ScalarPlotErrorBound? Segment(FunctionSegment segment)
    {
        if (segment.Scale == 0) { return _ => 0; }
        if (segment.Function is MathematicalScalarFunction or EasingFunction { Kind: >= EasingKind.Exponential })
        {
            var shared = new MathFunction(segment.Kernel);
            return span => SharedBound(shared, span);
        }
        if (segment.Function is not EasingFunction { Kind: not EasingKind.Custom } easing) { return null; }
        return span =>
        {
            double? second = EasingSecondDerivative(easing);
            if (second is not double curvature) { return null; }
            var domain = segment.Domain;
            Interval width = IntervalInput.Difference(domain.Maximum, domain.Minimum);
            Interval argumentWidth = IntervalInput.Difference(span.Maximum, span.Minimum).DividePositive(width);
            return Chord(segment, span, curvature, argumentWidth, Math.Abs(segment.Scale), Enclose);

            Interval Enclose(double x) => segment.Offset.AsInterval() + segment.Scale.AsInterval() *
                EncloseEasing(easing, IntervalInput.Ratio(domain.Minimum, domain.Maximum, x));
        };
    }

    private static double? Easing(EasingFunction easing, ParameterInterval span) =>
        easing.Kind >= EasingKind.Exponential ? SharedBound(new MathFunction(easing.Kernel), span) :
        EasingSecondDerivative(easing) is double second
            ? Chord(easing, span, second, IntervalInput.Difference(span.Maximum, span.Minimum), 1,
                x => EncloseEasing(easing, x.AsInterval()))
            : null;

    private static double? EasingSecondDerivative(EasingFunction function)
    {
        double bound = function.Kind switch
        {
            EasingKind.Linear => 0,
            EasingKind.Quadratic => 2,
            EasingKind.Cubic => 6,
            EasingKind.Quartic => 12,
            EasingKind.Quintic => 20,
            EasingKind.Sine or EasingKind.Cosine => 2.5,
            EasingKind.Plateau => PlateauCurvature(function),
            _ => double.PositiveInfinity
        };
        if (function.Direction == EasingDirection.InOut) { bound *= 2; }
        return double.IsFinite(bound) ? bound : null;
    }

    private static double PlateauCurvature(EasingFunction function)
    {
        Interval left = function.HoldStart.AsInterval(), right = IntervalInput.Difference(1, function.HoldEnd);
        // The existing seventh-degree shoulder has |Q''| <= 420/16.
        Interval multiplier = 26.25.AsInterval();
        return Math.Max((multiplier * function.HoldValue.AsInterval()).DividePositive(left * left).High,
            (multiplier * IntervalInput.Difference(1, function.HoldValue)).DividePositive(right * right).High);
    }

    // Verify the pinned evaluator's endpoints against enclosures of its authored
    // expressions. The plotted endpoints themselves still come from Evaluate.
    private static Interval EncloseEasing(EasingFunction easing, Interval t)
    {
        Interval low = At(t.Low), high = At(t.High);
        return new(low.Low, high.High); // Standard easing and reflection are monotone.

        Interval At(double coordinate)
        {
            if (coordinate == 0 || coordinate == 1) { return coordinate.AsInterval(); }
            Interval x = coordinate.AsInterval();
            return easing.Direction switch
            {
                EasingDirection.In => Base(x),
                EasingDirection.Out => Interval.One - Base((Interval.One - x).Unit()),
                EasingDirection.InOut when coordinate <= 0.5 => Interval.Half * Base((x * Interval.Two).Unit()),
                _ => Interval.One - Interval.Half * Base((Interval.Two - Interval.Two * x).Unit())
            };
        }

        Interval Base(Interval x)
        {
            if (easing.Kind == EasingKind.Plateau)
            {
                Interval EvaluateAt(double value)
                {
                    if (value < easing.HoldStart)
                    {
                        return easing.HoldValue.AsInterval() * Shoulder(IntervalInput.Ratio(0, easing.HoldStart, value));
                    }
                    if (value <= easing.HoldEnd) { return easing.HoldValue.AsInterval(); }
                    return easing.HoldValue.AsInterval() + IntervalInput.Difference(1, easing.HoldValue) *
                        Shoulder(IntervalInput.Ratio(easing.HoldEnd, 1, value));
                }
                return new(EvaluateAt(x.Low).Low, EvaluateAt(x.High).High);
            }
            if (easing.Kind is EasingKind.Sine or EasingKind.Cosine)
            {
                Interval sine = Interval.SinCosTurns(x * 0.125.AsInterval()).Sin;
                return Interval.Two * sine * sine;
            }
            int degree = easing.Kind switch
            {
                EasingKind.Quadratic => 2, EasingKind.Cubic => 3,
                EasingKind.Quartic => 4, EasingKind.Quintic => 5, _ => 1
            };
            Interval power = x;
            for (int i = 1; i < degree; i++) { power *= x; }
            return power;
        }
    }

    private static Interval Shoulder(Interval t)
    {
        if (t.Low > 0.5) { return Interval.One - Shoulder((Interval.One - t).Unit()); }
        Interval squared = t * t;
        return squared * squared * (35d.AsInterval() + t * ((-84d).AsInterval() + t * (70d.AsInterval() - 20d.AsInterval() * t)));
    }

    private static double? Hermite(PiecewiseScalarFunction.HermiteSpan function, ParameterInterval span)
    {
        GraphKeyframe a = function.Start, b = function.End;
        Interval width = IntervalInput.Difference(b.Coordinate, a.Coordinate);
        Interval values = IntervalInput.Difference(b.Value, a.Value);
        Interval first = width * a.Slope!.Value.AsInterval(), last = width * b.Slope!.Value.AsInterval();
        Interval secondA = 6d.AsInterval() * values - 4d.AsInterval() * first - 2d.AsInterval() * last;
        Interval secondB = 2d.AsInterval() * first + 4d.AsInterval() * last - 6d.AsInterval() * values;
        double curvature = Math.Max(secondA.AbsoluteMaximum, secondB.AbsoluteMaximum);
        return Chord(function, span, curvature, IntervalInput.Difference(span.Maximum, span.Minimum).DividePositive(width),
            1, At);

        Interval At(double coordinate)
        {
            if (coordinate == a.Coordinate) { return a.Value.AsInterval(); }
            if (coordinate == b.Coordinate) { return b.Value.AsInterval(); }
            Interval t = IntervalInput.Ratio(a.Coordinate, b.Coordinate, coordinate), u = (Interval.One - t).Unit();
            return a.Value.AsInterval() + t * t * (3d.AsInterval() - Interval.Two * t) * values
                + t * u * u * first - t * t * u * last;
        }
    }

    private static double? Chord(IScalarFunction function, ParameterInterval span, double second,
        Interval width, double amplitude, Func<double, Interval> enclose)
    {
        if (!double.IsFinite(second) || !width.IsFinite) { return null; }
        // |f-L| <= M h²/8. The two endpoint enclosures additionally bound the
        // difference between the exact chord and the chord of evaluated values.
        double left = (enclose(span.Minimum) - function.Evaluate(span.Minimum, EvaluationSide.Right).Value.AsInterval()).AbsoluteMaximum;
        double right = (enclose(span.Maximum) - function.Evaluate(span.Maximum, EvaluationSide.Left).Value.AsInterval()).AbsoluteMaximum;
        Interval curvature = second.AsInterval() * width * width * 0.125.AsInterval() * amplitude.AsInterval();
        double bound = (curvature + Math.Max(left, right).AsInterval()).High;
        return double.IsFinite(bound) ? bound : null;
    }
}
