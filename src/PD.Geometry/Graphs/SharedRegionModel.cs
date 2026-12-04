using System.Collections.Immutable;

namespace PD.Geometry;

public sealed record SharedRegionBoundary(string Id, double Coordinate);

/// <summary>The tolerances are in value and horizontal-domain derivative units.</summary>
public sealed record SharedRegionJoin(string BoundaryId, bool LinkValue, double? ValueTolerance = null,
    double? SlopeTolerance = null);

public sealed record SharedRegionChannel(string Id, string Name, ImmutableArray<IScalarFunction> Functions,
    ImmutableArray<SharedRegionJoin> Joins);

public sealed class SharedRegionContinuityException(string channelId, string boundaryId, ContinuityDiagnostic diagnostic,
    double tolerance) : ArgumentException(FormattableString.Invariant(
        $"Channel '{channelId}' at boundary '{boundaryId}' ({diagnostic.Coordinate:R}) requires C{diagnostic.RequiredOrder} continuity within {tolerance:R}. The sides match through order {diagnostic.MatchingOrder}. Adjust the adjoining {(diagnostic.MatchingOrder < 0 ? "endpoint values" : "slopes")} or change the constraint."))
{
    public string ChannelId { get; } = channelId;
    public string BoundaryId { get; } = boundaryId;
    public ContinuityDiagnostic Diagnostic { get; } = diagnostic;
}

/// <summary>One ordered partition shared by immutable scalar channels. Each local function owns its parameter domain.</summary>
public sealed class SharedRegionModel
{
    private readonly ImmutableArray<PiecewiseScalarFunction> _world;

    public SharedRegionModel(ImmutableArray<SharedRegionBoundary> boundaries, ImmutableArray<SharedRegionChannel> channels)
    {
        if (boundaries.IsDefault || boundaries.Length is < 2 or > 1025 || channels.IsDefault || channels.Length is < 1 or > 64 ||
            (boundaries.Length - 1) * channels.Length > 4096)
        {
            throw new ArgumentException("Supply 1–1024 regions, 1–64 channels, and at most 4096 channel regions.");
        }

        var boundaryIds = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < boundaries.Length; index++)
        {
            var boundary = boundaries[index];
            if (boundary is null || string.IsNullOrWhiteSpace(boundary.Id) || !boundaryIds.Add(boundary.Id) ||
                !double.IsFinite(boundary.Coordinate) || index > 0 && !(boundary.Coordinate > boundaries[index - 1].Coordinate))
            {
                throw new ArgumentException("Boundaries need unique IDs and strictly increasing finite coordinates.", nameof(boundaries));
            }
        }
        Domain = new(boundaries[0].Coordinate, boundaries[^1].Coordinate);
        Domain.RequirePositive(nameof(boundaries));
        Boundaries = boundaries;
        Channels = channels;

        var channelIds = new HashSet<string>(StringComparer.Ordinal);
        var world = ImmutableArray.CreateBuilder<PiecewiseScalarFunction>(channels.Length);
        foreach (var channel in channels)
        {
            if (channel is null || string.IsNullOrWhiteSpace(channel.Id) || string.IsNullOrWhiteSpace(channel.Name) ||
                !channelIds.Add(channel.Id) || channel.Functions.IsDefault || channel.Joins.IsDefault ||
                channel.Functions.Length != boundaries.Length - 1)
            {
                throw new ArgumentException("Each channel needs a unique ID, a name, and one function per region.", nameof(channels));
            }
            var functions = new IScalarFunction[channel.Functions.Length];
            for (int index = 0; index < functions.Length; index++)
            {
                IScalarFunction local = channel.Functions[index] ?? throw new ArgumentException("A region function is missing.");
                if (!ScalarPlotCertificates.SupportsBound(local))
                {
                    throw new ArgumentException("Choose a built-in easing, envelope, Hermite curve, scalar spline, or supported piecewise definition with a certified plot bound.");
                }
                functions[index] = Map(local, local.Domain, new(boundaries[index].Coordinate, boundaries[index + 1].Coordinate));
            }
            var joins = new HashSet<string>(StringComparer.Ordinal);
            foreach (var join in channel.Joins)
            {
                ArgumentNullException.ThrowIfNull(join);
                int index = InteriorBoundary(join.BoundaryId);
                if (!joins.Add(join.BoundaryId) || join.SlopeTolerance is not null && join.ValueTolerance is null && !join.LinkValue)
                {
                    throw new ArgumentException("Each interior boundary can have one constraint. C1 requires a C0 constraint.");
                }
                if (join.LinkValue || join.ValueTolerance is not null || join.SlopeTolerance is not null)
                {
                    double coordinate = boundaries[index].Coordinate;
                    double valueTolerance = join.LinkValue ? 0 : join.ValueTolerance!.Value;
                    double[] tolerances = join.SlopeTolerance is double slope ? [valueTolerance, slope] : [valueTolerance];
                    GraphNumerics.RequireTolerances(tolerances);
                    var diagnostic = GraphNumerics.Compare(coordinate, functions[index - 1].Evaluate(coordinate, EvaluationSide.Left),
                        functions[index].Evaluate(coordinate, EvaluationSide.Right), tolerances);
                    if (diagnostic.MatchingOrder < diagnostic.RequiredOrder)
                    {
                        int failed = diagnostic.MatchingOrder < 0 ? 0 : 1;
                        throw new SharedRegionContinuityException(channel.Id, join.BoundaryId,
                            diagnostic with { RequiredOrder = failed }, tolerances[failed]);
                    }
                }
            }
            world.Add(new(functions, allowDiscontinuities: true));
        }
        _world = world.MoveToImmutable();
    }

    public ImmutableArray<SharedRegionBoundary> Boundaries { get; }
    public ImmutableArray<SharedRegionChannel> Channels { get; }
    public ParameterInterval Domain { get; }

    public PiecewiseScalarFunction Function(string channelId) => _world[ChannelIndex(channelId)];

    public SharedRegionModel MoveBoundary(string boundaryId, double coordinate)
    {
        int index = InteriorBoundary(boundaryId);
        if (coordinate == Boundaries[index].Coordinate) { return this; }
        if (!(coordinate > Boundaries[index - 1].Coordinate && coordinate < Boundaries[index + 1].Coordinate))
        {
            throw new ArgumentOutOfRangeException(nameof(coordinate), FormattableString.Invariant(
                $"Move '{boundaryId}' strictly between {Boundaries[index - 1].Coordinate:R} and {Boundaries[index + 1].Coordinate:R}."));
        }
        return new(Boundaries.SetItem(index, Boundaries[index] with { Coordinate = coordinate }), Channels);
    }

    public SharedRegionModel Split(string newBoundaryId, double coordinate)
    {
        Domain.RequireArgument(coordinate, nameof(coordinate));
        int index = 0;
        while (index < Boundaries.Length - 1 && Boundaries[index + 1].Coordinate < coordinate) { index++; }
        if (!(coordinate > Boundaries[index].Coordinate && coordinate < Boundaries[index + 1].Coordinate))
        {
            throw new ArgumentException("Split at a coordinate strictly inside an existing region.", nameof(coordinate));
        }
        return new(Boundaries.Insert(index + 1, new(newBoundaryId, coordinate)), [.. Channels.Select(channel =>
        {
            var function = channel.Functions[index];
            var domain = new ParameterInterval(Boundaries[index].Coordinate, Boundaries[index + 1].Coordinate);
            double split = ScalarDomainMap.Convert(coordinate, domain, function.Domain);
            return channel with { Functions = channel.Functions.SetItem(index, new ScalarRegion(function,
                new(function.Domain.Minimum, split))).Insert(index + 1, new ScalarRegion(function, new(split, function.Domain.Maximum))) };
        })]);
    }

    public SharedRegionModel Merge(string boundaryId)
    {
        int index = InteriorBoundary(boundaryId);
        return new(Boundaries.RemoveAt(index), [.. Channels.Select(channel => channel with
        {
            Functions = channel.Functions.SetItem(index - 1, new PiecewiseScalarFunction([
                Map(channel.Functions[index - 1], channel.Functions[index - 1].Domain,
                    new(Boundaries[index - 1].Coordinate, Boundaries[index].Coordinate)),
                Map(channel.Functions[index], channel.Functions[index].Domain,
                    new(Boundaries[index].Coordinate, Boundaries[index + 1].Coordinate))], allowDiscontinuities: true)).RemoveAt(index),
            Joins = channel.Joins.RemoveAll(join => join.BoundaryId == boundaryId)
        })]);
    }

    public SharedRegionModel SetFunction(string channelId, string leftBoundaryId, IScalarFunction function)
    {
        int channel = ChannelIndex(channelId);
        int region = BoundaryIndex(leftBoundaryId);
        if (region == Boundaries.Length - 1) { throw new ArgumentException("Choose the left boundary of a region.", nameof(leftBoundaryId)); }
        return Replace(channel, Channels[channel].Functions.SetItem(region, function), Channels[channel].Joins);
    }

    public SharedRegionModel SetJoin(string channelId, SharedRegionJoin join)
    {
        ArgumentNullException.ThrowIfNull(join);
        int channel = ChannelIndex(channelId);
        return Replace(channel, Channels[channel].Functions,
            Channels[channel].Joins.RemoveAll(item => item.BoundaryId == join.BoundaryId).Add(join));
    }

    public SharedRegionModel SetEndpointValue(string channelId, string boundaryId, EvaluationSide side, double value)
    {
        GeometryValue.RequireFinite(value, nameof(value));
        int channel = ChannelIndex(channelId), index = InteriorBoundary(boundaryId);
        var definition = Channels[channel];
        bool linked = definition.Joins.Any(join => join.BoundaryId == boundaryId && join.LinkValue);
        if (side is not (EvaluationSide.Left or EvaluationSide.Right)) { throw new ArgumentOutOfRangeException(nameof(side)); }
        var functions = definition.Functions;
        if (linked || side == EvaluationSide.Left) { functions = functions.SetItem(index - 1, WithValue(functions[index - 1], true)); }
        if (linked || side == EvaluationSide.Right) { functions = functions.SetItem(index, WithValue(functions[index], false)); }
        return Replace(channel, functions, definition.Joins);

        IScalarFunction WithValue(IScalarFunction function, bool end)
        {
            if (function is PiecewiseScalarFunction { Keyframes.Count: 2 } piecewise)
            {
                var keys = piecewise.Keyframes.ToArray();
                keys[end ? 1 : 0] = keys[end ? 1 : 0] with { Value = value };
                return piecewise.Segments[0] is FunctionSegment segment
                    ? PiecewiseScalarFunction.FromKeyframes(keys, segment.Function)
                    : PiecewiseScalarFunction.CubicHermite(keys);
            }
            if (function is FunctionSegment { Function: EasingFunction easing } transition)
            {
                double first = end ? transition.Evaluate(transition.Domain.Minimum).Value : value;
                double last = end ? value : transition.Evaluate(transition.Domain.Maximum).Value;
                return FunctionSegment.Transition(transition.Domain, first, last, easing);
            }
            throw new ArgumentException("Endpoint editing requires a two-key easing or Hermite region. Replace this region's function or edit its coefficients.");
        }
    }

    public ContinuityDiagnostic InspectJoin(string channelId, string boundaryId, ReadOnlySpan<double> tolerances)
    {
        double coordinate = Boundaries[InteriorBoundary(boundaryId)].Coordinate;
        var function = Function(channelId);
        GraphNumerics.RequireTolerances(tolerances);
        return GraphNumerics.Compare(coordinate, function.Evaluate(coordinate, EvaluationSide.Left),
            function.Evaluate(coordinate, EvaluationSide.Right), tolerances);
    }

    private SharedRegionModel Replace(int index, ImmutableArray<IScalarFunction> functions, ImmutableArray<SharedRegionJoin> joins) =>
        new(Boundaries, Channels.SetItem(index, Channels[index] with { Functions = functions, Joins = joins }));

    private int ChannelIndex(string id)
    {
        for (int i = 0; i < Channels.Length; i++) { if (Channels[i].Id == id) { return i; } }
        throw new ArgumentException($"Unknown channel '{id}'.", nameof(id));
    }

    private int BoundaryIndex(string id)
    {
        for (int i = 0; i < Boundaries.Length; i++) { if (Boundaries[i].Id == id) { return i; } }
        throw new ArgumentException($"Unknown boundary '{id}'.", nameof(id));
    }

    private int InteriorBoundary(string id)
    {
        int index = BoundaryIndex(id);
        if (index > 0 && index < Boundaries.Length - 1) { return index; }
        throw new ArgumentException($"'{id}' is an outer endpoint. Choose an interior boundary.", nameof(id));
    }

    private static IScalarFunction Map(IScalarFunction function, ParameterInterval source, ParameterInterval target) =>
        source == target ? function : new ScalarDomainMap(function, source, target);
}

/// <summary>Maps a positive subinterval of a scalar definition affinely into another positive domain.</summary>
public sealed class ScalarDomainMap : IScalarFunction
{
    private readonly double[] _points;
    private readonly double[] _sourcePoints;
    private readonly double _scale;

    public ScalarDomainMap(IScalarFunction function, ParameterInterval sourceDomain, ParameterInterval domain)
    {
        ArgumentNullException.ThrowIfNull(function);
        sourceDomain.RequirePositive(nameof(sourceDomain));
        domain.RequirePositive(nameof(domain));
        function.Domain.RequireArgument(sourceDomain.Minimum, nameof(sourceDomain));
        function.Domain.RequireArgument(sourceDomain.Maximum, nameof(sourceDomain));
        Function = function;
        SourceDomain = sourceDomain;
        Domain = domain;
        _scale = sourceDomain.Width / domain.Width;
        if (!double.IsFinite(_scale) || _scale == 0) { throw new ArgumentException("The region domain scale is outside binary64 range."); }
        _sourcePoints = [.. function.Breakpoints.Where(point => point > sourceDomain.Minimum && point < sourceDomain.Maximum)];
        _points = [.. _sourcePoints.Select(point => Convert(point, sourceDomain, domain))];
        Breakpoints = Array.AsReadOnly(_points);
        GraphNumerics.RequireBreakpoints(domain, Breakpoints);
    }

    public IScalarFunction Function { get; }
    public ParameterInterval SourceDomain { get; }
    public ParameterInterval Domain { get; }
    public IReadOnlyList<double> Breakpoints { get; }

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic)
    {
        GraphNumerics.RequireEvaluation(Domain, coordinate, side);
        side = coordinate == Domain.Minimum ? EvaluationSide.Right : coordinate == Domain.Maximum ? EvaluationSide.Left : side;
        var jet = Function.Evaluate(ToSource(coordinate), side);
        double Scale(int order)
        {
            if (jet.DerivativeOrder < order) { return 0; }
            double result = jet.Derivative(order);
            for (int i = 0; i < order; i++) { result *= _scale; }
            return CurveNumerics.Finite(result);
        }
        return new(jet.Value, Scale(1), Scale(2), Scale(3), jet.DerivativeOrder);
    }

    internal double ToSource(double coordinate)
    {
        int index = Array.BinarySearch(_points, coordinate);
        return index >= 0 ? _sourcePoints[index] : Convert(coordinate, Domain, SourceDomain);
    }

    internal static double Convert(double coordinate, ParameterInterval from, ParameterInterval to)
    {
        if (coordinate == from.Minimum) { return to.Minimum; }
        if (coordinate == from.Maximum) { return to.Maximum; }
        double t = (coordinate - from.Minimum) / from.Width;
        return Math.Clamp(Math.FusedMultiplyAdd(t, to.Width, to.Minimum), to.Minimum, to.Maximum);
    }
}
