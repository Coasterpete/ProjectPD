namespace PD.Rendering;

internal readonly record struct PrototypeColor(byte Red, byte Green, byte Blue, byte Alpha = 255);
internal readonly record struct PrototypePoint(float X, float Y);
internal readonly record struct PrototypeRect(float X, float Y, float Width, float Height);

internal abstract record PrototypeCommand
{
    private PrototypeCommand() { }

    internal sealed record FillRectangle(PrototypeRect Bounds, PrototypeColor Color) : PrototypeCommand;
    internal sealed record FillRoundedRectangle(
        PrototypeRect Bounds, float Radius, PrototypeColor Color) : PrototypeCommand;
    internal sealed record FillEllipse(PrototypeRect Bounds, PrototypeColor Color) : PrototypeCommand;
    internal sealed record StrokeLine(
        PrototypePoint Start, PrototypePoint End, float Width, PrototypeColor Color) : PrototypeCommand;
    internal sealed record StrokeQuadratic(
        PrototypePoint Start, PrototypePoint Control, PrototypePoint End, float Width, PrototypeColor Color)
        : PrototypeCommand;
    internal sealed record StrokeCubic(
        PrototypePoint Start, PrototypePoint Control1, PrototypePoint Control2, PrototypePoint End,
        float Width, PrototypeColor Color) : PrototypeCommand;
    internal sealed record StrokeConic(
        PrototypePoint Start, PrototypePoint Control, PrototypePoint End,
        float Weight, float Width, PrototypeColor Color) : PrototypeCommand;
}

internal sealed class PrototypeScene
{
    private readonly PrototypeCommand[] _commands;

    internal PrototypeScene(PrototypeColor clearColor, ReadOnlySpan<PrototypeCommand> commands)
    {
        ClearColor = clearColor;
        _commands = commands.ToArray();
        foreach (PrototypeCommand command in _commands)
        {
            switch (command)
            {
                case PrototypeCommand.FillRectangle rectangle:
                    ValidateBounds(rectangle.Bounds);
                    break;
                case PrototypeCommand.FillRoundedRectangle rounded:
                    ValidateBounds(rounded.Bounds);
                    if (!float.IsFinite(rounded.Radius) || rounded.Radius < 0 ||
                        rounded.Radius > Math.Min(rounded.Bounds.Width, rounded.Bounds.Height) / 2)
                    {
                        throw new ArgumentOutOfRangeException(nameof(commands), "The corner radius must fit the rectangle.");
                    }
                    break;
                case PrototypeCommand.FillEllipse ellipse:
                    ValidateBounds(ellipse.Bounds);
                    break;
                case PrototypeCommand.StrokeLine line:
                    ValidateStroke(line.Width, line.Start, line.End);
                    break;
                case PrototypeCommand.StrokeQuadratic quadratic:
                    ValidateStroke(quadratic.Width, quadratic.Start, quadratic.Control, quadratic.End);
                    break;
                case PrototypeCommand.StrokeCubic cubic:
                    ValidateStroke(cubic.Width, cubic.Start, cubic.Control1, cubic.Control2, cubic.End);
                    break;
                case PrototypeCommand.StrokeConic conic:
                    ValidateStroke(conic.Width, conic.Start, conic.Control, conic.End);
                    if (!float.IsFinite(conic.Weight) || conic.Weight <= 0)
                    {
                        throw new ArgumentOutOfRangeException(nameof(commands), "Conic weight must be finite and positive.");
                    }
                    break;
                default:
                    throw new ArgumentException("Each element must be a supported drawing command.", nameof(commands));
            }
        }
    }

    internal PrototypeColor ClearColor { get; }
    internal ReadOnlySpan<PrototypeCommand> Commands => _commands;

    private static void ValidateBounds(PrototypeRect bounds)
    {
        if (!float.IsFinite(bounds.X) || !float.IsFinite(bounds.Y) ||
            !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) ||
            bounds.Width < 0 || bounds.Height < 0 ||
            !float.IsFinite(bounds.X + bounds.Width) || !float.IsFinite(bounds.Y + bounds.Height))
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Bounds must be finite with nonnegative dimensions.");
        }
    }

    private static void ValidateStroke(float width, params ReadOnlySpan<PrototypePoint> points)
    {
        if (!float.IsFinite(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Stroke width must be finite and positive.");
        }

        foreach (PrototypePoint point in points)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
            {
                throw new ArgumentOutOfRangeException(nameof(points), "Stroke coordinates must be finite.");
            }
        }
    }
}
