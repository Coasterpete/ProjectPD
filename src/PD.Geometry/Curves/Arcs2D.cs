namespace PD.Geometry;

/// <summary>A circular arc with a signed sweep in turns. Affine rotations use radians.</summary>
public sealed class CircularArc2D : Curve2D
{
    public CircularArc2D(Point2D center, double radius, double startTurns, double sweepTurns)
    {
        ArcNumerics.Validate(radius, radius, 0, startTurns, sweepTurns);
        Center = center;
        Radius = radius;
        StartTurns = startTurns;
        SweepTurns = sweepTurns;
    }

    public Point2D Center { get; }
    public double Radius { get; }
    public double StartTurns { get; }
    public double SweepTurns { get; }
    public override ParameterInterval Domain => CurveNumerics.UnitDomain;
    public override bool IsClosed => Math.Abs(SweepTurns) == 1;
    public override bool IsPeriodic => IsClosed;

    internal override CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side) =>
        ArcNumerics.Evaluate(Center, Radius, Radius, 0, StartTurns, SweepTurns, parameter, order);
}

/// <summary>An elliptical arc. The axis rotation, angular start, and signed sweep are measured in turns.</summary>
public sealed class EllipticalArc2D : Curve2D
{
    public EllipticalArc2D(Point2D center, double radiusX, double radiusY,
        double rotationTurns, double startTurns, double sweepTurns)
    {
        ArcNumerics.Validate(radiusX, radiusY, rotationTurns, startTurns, sweepTurns);
        Center = center;
        RadiusX = radiusX;
        RadiusY = radiusY;
        RotationTurns = rotationTurns;
        StartTurns = startTurns;
        SweepTurns = sweepTurns;
    }

    public Point2D Center { get; }
    public double RadiusX { get; }
    public double RadiusY { get; }
    public double RotationTurns { get; }
    public double StartTurns { get; }
    public double SweepTurns { get; }
    public override ParameterInterval Domain => CurveNumerics.UnitDomain;
    public override bool IsClosed => Math.Abs(SweepTurns) == 1;
    public override bool IsPeriodic => IsClosed;

    internal override CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side) =>
        ArcNumerics.Evaluate(Center, RadiusX, RadiusY, RotationTurns, StartTurns, SweepTurns, parameter, order);
}

internal static class ArcNumerics
{
    internal static void Validate(double radiusX, double radiusY, double rotationTurns, double startTurns, double sweepTurns)
    {
        GeometryValue.RequireFinite(radiusX, nameof(radiusX));
        GeometryValue.RequireFinite(radiusY, nameof(radiusY));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radiusX);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radiusY);
        RequireTurnRange(rotationTurns, nameof(rotationTurns));
        RequireTurnRange(startTurns, nameof(startTurns));
        RequireTurnRange(sweepTurns, nameof(sweepTurns));
        if (sweepTurns == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sweepTurns), "A sweep must be nonzero.");
        }
    }

    internal static CurveJet2D Evaluate(Point2D center, double rx, double ry, double rotationTurns,
        double startTurns, double sweepTurns, double parameter, int order)
    {
        double turn = parameter == 1 && Math.Abs(sweepTurns) == 1
            ? startTurns : Math.FusedMultiplyAdd(sweepTurns, parameter, startTurns);
        (double sine, double cosine) = double.SinCosPi(2 * turn);
        (double sr, double cr) = double.SinCosPi(2 * rotationTurns);
        double rate = Math.Tau * sweepTurns;
        Point2D point = CurveNumerics.Point(
            (cr * (rx * cosine) - sr * (ry * sine)) + center.X,
            (sr * (rx * cosine) + cr * (ry * sine)) + center.Y);
        Vector2D first = default, second = default, third = default;
        if (order >= 1) { first = Rotate(rx * (-sine * rate), ry * (cosine * rate)); }
        if (order >= 2) { second = Rotate(rx * (-cosine * rate * rate), ry * (-sine * rate * rate)); }
        if (order >= 3) { third = Rotate(rx * (sine * rate * rate * rate), ry * (-cosine * rate * rate * rate)); }
        return new(point, order, first, second, third);

        Vector2D Rotate(double x, double y) => CurveNumerics.Vector(cr * x - sr * y, sr * x + cr * y);
    }

    private static void RequireTurnRange(double value, string name)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > 1)
        {
            throw new ArgumentOutOfRangeException(name, "The angle must be between -1 and 1 turns.");
        }
    }
}
