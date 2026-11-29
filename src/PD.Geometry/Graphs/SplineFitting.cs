using QuantumDynamix.Mathematics;

namespace PD.Geometry;

public enum FitStatus { Success, Infeasible, RankDeficient, NumericalFailure }

public readonly record struct ScalarFitSample(double Parameter, double Value, double Weight = 1);
public readonly record struct CurveFitSample(double Parameter, Point2D Point, double Weight = 1);
public readonly record struct ScalarFitConstraint(double Parameter, int DerivativeOrder, double Value,
    EvaluationSide Side = EvaluationSide.Automatic);
public readonly record struct CurveFitConstraint(double Parameter, int DerivativeOrder, double X, double Y,
    EvaluationSide Side = EvaluationSide.Automatic);

public sealed record FitResult<T>(T? Candidate, FitDiagnostics Diagnostics) where T : class;
public sealed record FitDiagnostics(FitStatus Status, string Message, int DataRank, int ConstraintRank,
    double WeightedResidualNorm, double MaximumRelativeConstraintResidual);

public static class SplineFitting
{
    public static FitResult<ScalarSpline> FitScalar(SplineDefinition definition, ReadOnlySpan<ScalarFitSample> samples,
        ReadOnlySpan<ScalarFitConstraint> constraints = default, double constraintTolerance = 1e-9)
    {
        ArgumentNullException.ThrowIfNull(definition);
        FitNumerics.ValidateProblem(definition, samples.Length, constraints.Length, constraintTolerance);
        var data = new (double Parameter, double Value, double Weight)[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            data[i] = (samples[i].Parameter, samples[i].Value, samples[i].Weight);
        }

        try
        {
            var equations = FitNumerics.Equations(definition, constraints);
            var (matrix, targets) = SplineSystems.Data(data, definition.ControlPointCount,
                parameter => FitNumerics.Row(definition, parameter, 0, EvaluationSide.Right));
            return ScalarResult(definition, FitNumerics.Solve(matrix, targets, equations, null, constraintTolerance));
        }
        catch (ArithmeticException error)
        {
            return new(null, FitNumerics.NumericalFailure(error));
        }
    }

    public static FitResult<SplineCurve2D> FitCurve(SplineDefinition definition, ReadOnlySpan<CurveFitSample> samples,
        ReadOnlySpan<CurveFitConstraint> constraints = default, double constraintTolerance = 1e-9)
    {
        ArgumentNullException.ThrowIfNull(definition);
        FitNumerics.ValidateProblem(definition, samples.Length, constraints.Length, constraintTolerance);
        ScalarFitSample[] x = new ScalarFitSample[samples.Length];
        ScalarFitSample[] y = new ScalarFitSample[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            CurveFitSample sample = samples[i];
            x[i] = new(sample.Parameter, sample.Point.X, sample.Weight);
            y[i] = new(sample.Parameter, sample.Point.Y, sample.Weight);
        }

        FitResult<ScalarSpline> first = FitScalar(definition, x, FitNumerics.Component(constraints, false), constraintTolerance);
        if (first.Candidate is null)
        {
            return new(null, first.Diagnostics);
        }
        FitResult<ScalarSpline> second = FitScalar(definition, y, FitNumerics.Component(constraints, true), constraintTolerance);
        if (second.Candidate is null)
        {
            return new(null, second.Diagnostics);
        }

        Point2D[] controls = FitNumerics.Combine(first.Candidate.Coefficients, second.Candidate.Coefficients);
        return new(new(definition, controls), FitNumerics.Combine(first.Diagnostics, second.Diagnostics));
    }

    public static FitResult<ScalarSpline> InterpolateScalar(SplineDefinition definition, ReadOnlySpan<GraphKeyframe> keys,
        double constraintTolerance = 1e-9)
    {
        ArgumentNullException.ThrowIfNull(definition);
        GraphNumerics.ValidateKeys(keys);
        FitNumerics.ValidateProblem(definition, 0, keys.Length, constraintTolerance);
        ScalarFitConstraint[] constraints = new ScalarFitConstraint[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            constraints[i] = new(keys[i].Coordinate, 0, keys[i].Value, EvaluationSide.Right);
        }

        return FitScalar(definition, [], constraints, constraintTolerance);
    }

    private static FitResult<ScalarSpline> ScalarResult(SplineDefinition definition, FitResult<double[]> result) =>
        new(result.Candidate is null ? null : new(definition, result.Candidate), result.Diagnostics);
}

public sealed record SmoothingOptions(double Strength, ParameterInterval? Region = null, int? RoughnessOrder = null,
    bool LockBoundaries = true, int BoundaryDerivativeOrder = 3, int QuadratureSubdivisions = 2,
    double ValueScale = 1, double ConstraintTolerance = 1e-9, Func<double, double>? RoughnessWeight = null);
public sealed record SmoothingResult<T>(T Source, T? Candidate, FitDiagnostics Diagnostics, SmoothingMetrics Metrics) where T : class;
public readonly record struct SmoothingMetrics(double OriginalRoughness, double CandidateRoughness,
    double MaximumSampleDeviation, int FrozenControlCount, int QuadratureSampleCount);

public static class SplineSmoothing
{
    public static SmoothingResult<ScalarSpline> SmoothScalar(ScalarSpline source, SmoothingOptions options,
        ReadOnlySpan<int> lockedControls = default, ReadOnlySpan<ScalarFitConstraint> constraints = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var setup = Prepare(source.Definition, options, lockedControls, constraints.Length);
        try
        {
            var equations = SmoothingEquations(source.Definition, options, setup.Region, constraints, source.Evaluate);
            List<FairingRow> rows = Rows(source.Definition, options, setup.Breaks, setup.Region.Width, 2, null);
            double[] original = source.Coefficients.ToArray();
            FitResult<double[]> fit = FitNumerics.Fair(original, rows, equations, setup.Locked, options);
            ScalarSpline? candidate = fit.Candidate is null ? null :
                options.Strength == 0 ? source : new(source.Definition, fit.Candidate);
            double maximum = candidate is null ? 0 : Compare(rows, setup.Breaks,
                x => Math.Abs(source.Evaluate(x, EvaluationSide.Right).Value - candidate.Evaluate(x, EvaluationSide.Right).Value));
            var (before, after) = SplineSystems.Roughness(rows, original, fit.Candidate);
            return new(source, candidate, fit.Diagnostics, new(before, after, maximum, setup.Locked.Length, rows.Count));
        }
        catch (ArithmeticException error)
        {
            return new(source, null, FitNumerics.NumericalFailure(error), default);
        }
    }

    public static SmoothingResult<SplineCurve2D> SmoothCurve(SplineCurve2D source, SmoothingOptions options,
        ReadOnlySpan<int> lockedControls = default, ReadOnlySpan<CurveFitConstraint> constraints = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var setup = Prepare(source.Definition, options, lockedControls, constraints.Length);
        try
        {
            var length = new ArcLengthMap2D(source);
            double total = length.DistanceAt(setup.Region.Maximum).Length - length.DistanceAt(setup.Region.Minimum).Length;
            List<FairingRow> rows = Rows(source.Definition, options, setup.Breaks, total, 3, SpeedDerivatives);
            var eqX = SmoothingEquations(source.Definition, options, setup.Region, FitNumerics.Component(constraints, false),
                (parameter, side) => Component(source.Evaluate(parameter, options.BoundaryDerivativeOrder, side), false));
            var eqY = SmoothingEquations(source.Definition, options, setup.Region, FitNumerics.Component(constraints, true),
                (parameter, side) => Component(source.Evaluate(parameter, options.BoundaryDerivativeOrder, side), true));
            double[] x = source.ControlPoints.Select(p => p.X).ToArray();
            double[] y = source.ControlPoints.Select(p => p.Y).ToArray();
            FitResult<double[]> fitX = FitNumerics.Fair(x, rows, eqX, setup.Locked, options);
            FitResult<double[]> fitY = FitNumerics.Fair(y, rows, eqY, setup.Locked, options);
            if (fitX.Candidate is null || fitY.Candidate is null)
            {
                return new(source, null, fitX.Candidate is null ? fitX.Diagnostics : fitY.Diagnostics,
                    new(0, 0, 0, setup.Locked.Length, rows.Count));
            }

            Point2D[] controls = FitNumerics.Combine(fitX.Candidate, fitY.Candidate);
            if (source.IsClosed && !source.IsPeriodic && controls[0] != controls[^1])
            {
                return new(source, null, new(FitStatus.NumericalFailure, "The fit did not retain exact nonperiodic endpoint closure.",
                    fitX.Diagnostics.DataRank, fitX.Diagnostics.ConstraintRank, 0, double.PositiveInfinity),
                    new(0, 0, 0, setup.Locked.Length, rows.Count));
            }
            SplineCurve2D candidate = options.Strength == 0 ? source : new(source.Definition, controls, source.IsClosed);
            var (beforeX, afterX) = SplineSystems.Roughness(rows, x, fitX.Candidate);
            var (beforeY, afterY) = SplineSystems.Roughness(rows, y, fitY.Candidate);
            double maximum = Compare(rows, setup.Breaks, parameter => CurveNumerics.Length(
                source.Evaluate(parameter).Position - candidate.Evaluate(parameter).Position));
            return new(source, candidate, FitNumerics.Combine(fitX.Diagnostics, fitY.Diagnostics),
                new(beforeX + beforeY, afterX + afterY, maximum, setup.Locked.Length, rows.Count));
        }
        catch (ArithmeticException error)
        {
            return new(source, null, FitNumerics.NumericalFailure(error), default);
        }

        (double Speed, double First, double Second) SpeedDerivatives(double parameter)
        {
            CurveJet2D jet = source.Evaluate(parameter, 3, EvaluationSide.Right);
            Vector2D velocity = jet.Derivative(1);
            double speed = CurveNumerics.Length(velocity);
            if (!(speed > 0)) { throw new ArithmeticException("Arc-length fairing requires nonzero original speed at each evaluation."); }
            Vector2D tangent = CurveNumerics.Normalize(velocity);
            Vector2D acceleration = jet.Derivative(2);
            double first = Dot(tangent, acceleration);
            Vector2D relative = acceleration - tangent * first;
            double second = Dot(CurveNumerics.Vector(relative.X / speed, relative.Y / speed), acceleration) + Dot(tangent, jet.Derivative(3));
            return (speed, first, second);
        }

        static double Dot(Vector2D a, Vector2D b) => CurveNumerics.Finite(a.X * b.X + a.Y * b.Y);
    }

    private static (ParameterInterval Region, double[] Breaks, int[] Locked) Prepare(SplineDefinition definition,
        SmoothingOptions options, ReadOnlySpan<int> lockedControls, int constraintCount)
    {
        ArgumentNullException.ThrowIfNull(options);
        GeometryValue.RequireExtent(options.Strength, nameof(options.Strength));
        GeometryValue.RequireFinite(options.ValueScale, nameof(options.ValueScale));
        if (options.RoughnessOrder is < 1 or > 3 || options.ValueScale <= 0 ||
            options.BoundaryDerivativeOrder is < 0 or > 3 || options.QuadratureSubdivisions < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        ParameterInterval region = options.Region ?? definition.Domain;
        region.RequirePositive(nameof(options.Region));
        definition.Domain.RequireArgument(region.Minimum, nameof(options.Region));
        definition.Domain.RequireArgument(region.Maximum, nameof(options.Region));
        double[] breaks = definition.Breakpoints.Where(x => x > region.Minimum && x < region.Maximum)
            .Prepend(region.Minimum).Append(region.Maximum).ToArray();
        FitNumerics.ValidateProblem(definition, (breaks.LongLength - 1) * options.QuadratureSubdivisions * 30,
            constraintCount + (options.LockBoundaries ? (options.BoundaryDerivativeOrder + 1) * 2L : 0), options.ConstraintTolerance);

        var locked = new HashSet<int>();
        foreach (int index in lockedControls)
        {
            if ((uint)index >= (uint)definition.ControlPointCount) { throw new ArgumentOutOfRangeException(nameof(lockedControls)); }
            locked.Add(index);
        }
        for (int index = 0; index < definition.Knots.Count - definition.Degree - 1; index++)
        {
            if ((region.Minimum > definition.Domain.Minimum && definition.Knots[index] < region.Minimum) ||
                (region.Maximum < definition.Domain.Maximum && definition.Knots[index + definition.Degree + 1] > region.Maximum))
            {
                locked.Add(definition.ControlIndex(index));
            }
        }
        return (region, breaks, locked.Order().ToArray());
    }

    private static List<FairingRow> Rows(SplineDefinition definition, SmoothingOptions options, double[] spans,
        double extent, int defaultOrder, Func<double, (double, double, double)>? speed) =>
        SplineSystems.FairingRows(spans, options.RoughnessOrder ?? defaultOrder, extent,
            options.QuadratureSubdivisions, options.ValueScale, options.RoughnessWeight,
            (parameter, order) => FitNumerics.Row(definition, parameter, order, EvaluationSide.Right), speed);

    private static List<LinearEquation> SmoothingEquations(SplineDefinition definition, SmoothingOptions options,
        ParameterInterval region, ReadOnlySpan<ScalarFitConstraint> constraints, Func<double, EvaluationSide, ScalarJet> evaluate)
    {
        List<LinearEquation> result = FitNumerics.Equations(definition, constraints);
        if (options.LockBoundaries)
        {
            foreach ((double parameter, EvaluationSide side) in new[]
                { (region.Minimum, EvaluationSide.Right), (region.Maximum, EvaluationSide.Left) })
            {
                ScalarJet original = evaluate(parameter, side);
                for (int order = 0; order <= options.BoundaryDerivativeOrder; order++)
                {
                    result.Add(new(FitNumerics.Row(definition, parameter, order, side), original.Derivative(order)));
                }
            }
        }
        return result;
    }

    private static ScalarJet Component(CurveJet2D jet, bool y) => new(
        y ? jet.Position.Y : jet.Position.X, At(1, jet, y), At(2, jet, y), At(3, jet, y), jet.DerivativeOrder);

    private static double Compare(List<FairingRow> rows, double[] breaks, Func<double, double> measure) =>
        rows.Select(row => row.Parameter).Concat(breaks).Max(parameter => CurveNumerics.Finite(measure(parameter)));

    private static double AtComponent(Vector2D vector, bool y) => y ? vector.Y : vector.X;

    private static double At(int order, CurveJet2D jet, bool y) =>
        jet.DerivativeOrder < order ? 0 : AtComponent(jet.Derivative(order), y);
}

internal static class FitNumerics
{
    internal static void ValidateProblem(SplineDefinition definition, long rows, long constraints, double tolerance)
    {
        if (!(tolerance > 0) || !double.IsFinite(tolerance)) { throw new ArgumentOutOfRangeException(nameof(tolerance)); }
        int count = definition.ControlPointCount;
        if (count > 512 || rows > 1048576 / count || constraints > 1048576 / count)
        {
            throw new ArgumentException("The dense fitting system exceeds the Phase B matrix limits.");
        }
    }

    internal static double[] Row(SplineDefinition definition, double parameter, int order, EvaluationSide side)
    {
        GraphNumerics.RequireEvaluation(definition.Domain, parameter, side);
        if (order is < 0 or > 3) { throw new ArgumentOutOfRangeException(nameof(order)); }
        if (side == EvaluationSide.Automatic && definition.ContinuityAt(parameter) < order)
        {
            throw new ArgumentException("A constraint at a nonsmooth knot requires an explicit side.", nameof(side));
        }
        definition.SelectLimit(ref parameter, ref side);
        int count = definition.Degree + 1;
        Span<double> local = stackalloc double[count * (order + 1)];
        int first = definition.Basis(parameter, order, side, local);
        double[] result = new double[definition.ControlPointCount];
        for (int j = 0; j < count; j++)
        {
            result[definition.ControlIndex(first + j)] += local[count * order + j];
        }
        return result;
    }

    internal static List<LinearEquation> Equations(SplineDefinition definition, ReadOnlySpan<ScalarFitConstraint> constraints)
    {
        List<LinearEquation> result = new(constraints.Length);
        foreach (ScalarFitConstraint constraint in constraints)
        {
            GeometryValue.RequireFinite(constraint.Value, nameof(constraints));
            result.Add(new(Row(definition, constraint.Parameter, constraint.DerivativeOrder, constraint.Side), constraint.Value));
        }
        return result;
    }

    internal static ScalarFitConstraint[] Component(ReadOnlySpan<CurveFitConstraint> constraints, bool y)
    {
        ScalarFitConstraint[] result = new ScalarFitConstraint[constraints.Length];
        for (int i = 0; i < result.Length; i++)
        {
            CurveFitConstraint c = constraints[i];
            result[i] = new(c.Parameter, c.DerivativeOrder, y ? c.Y : c.X, c.Side);
        }
        return result;
    }

    internal static FitResult<double[]> Fair(double[] original, List<FairingRow> rows, List<LinearEquation> equations,
        int[] locked, SmoothingOptions options)
    {
        if (options.Strength == 0)
        {
            double residual = equations.Select(e => Math.Abs(ConstrainedLeastSquares.Dot(e.Row, original) - e.Target) /
                Math.Max(1, Math.Abs(e.Target))).DefaultIfEmpty(0).Max();
            return residual <= options.ConstraintTolerance
                ? new(original, new(FitStatus.Success, "Strength zero preserves the original coefficients.", 0, 0, 0, residual))
                : new(null, new(FitStatus.Infeasible, "The original coefficients do not satisfy the supplied constraints.", 0, 0, 0, residual));
        }

        var (matrix, targets) = SplineSystems.FairingData(original, rows, options.Strength);
        return Solve(matrix, targets, equations, locked.ToDictionary(index => index, index => original[index]), options.ConstraintTolerance);
    }

    internal static FitResult<double[]> Solve(double[,] matrix, double[] targets, List<LinearEquation> equations,
        IReadOnlyDictionary<int, double>? locked, double tolerance)
    {
        LeastSquaresSolution solution = ConstrainedLeastSquares.Solve(matrix, targets, equations, locked, tolerance);
        FitStatus status = solution.Values is not null ? FitStatus.Success :
            solution.Infeasible ? FitStatus.Infeasible : FitStatus.RankDeficient;
        return new(solution.Values, new(status, solution.Message, solution.Rank, solution.ConstraintRank, solution.Residual, solution.ConstraintResidual));
    }

    internal static FitDiagnostics NumericalFailure(ArithmeticException error) =>
        new(FitStatus.NumericalFailure, error.Message, 0, 0, double.PositiveInfinity, double.PositiveInfinity);

    internal static Point2D[] Combine(IReadOnlyList<double> x, IReadOnlyList<double> y) =>
        Enumerable.Range(0, x.Count).Select(i => new Point2D(x[i], y[i])).ToArray();

    internal static FitDiagnostics Combine(FitDiagnostics x, FitDiagnostics y) =>
        new(FitStatus.Success, "Both coordinate fits satisfy the constraints.", Math.Min(x.DataRank, y.DataRank),
            Math.Min(x.ConstraintRank, y.ConstraintRank), double.Hypot(x.WeightedResidualNorm, y.WeightedResidualNorm),
            Math.Max(x.MaximumRelativeConstraintResidual, y.MaximumRelativeConstraintResidual));
}
