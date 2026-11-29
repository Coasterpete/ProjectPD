using System.Runtime.CompilerServices;
using PD.Geometry;
using static PD.Rendering.PrototypeCommand;

namespace PD.Rendering;

internal static class PrototypeDrawing
{
    private static readonly ConditionalWeakTable<PrototypeScene, PortableFrame> Snapshots = new();

    internal static PortableFrame FrameFor(PrototypeScene scene) => Snapshots.GetValue(scene, Translate);

    internal static DrawingCommandList CommandsFor(PrototypeScene scene) => FrameFor(scene).Commands;

    internal static ColorRgba32 Color(PrototypeColor color) => new(color.Red, color.Green, color.Blue, color.Alpha);

    private static PortableFrame Translate(PrototypeScene scene)
    {
        var context = new DrawingContext();
        foreach (PrototypeCommand command in scene.Commands)
        {
            switch (command)
            {
                case FillRectangle rectangle:
                    context.FillRectangle(Rectangle(rectangle.Bounds), Brush(rectangle.Color));
                    break;
                case FillRoundedRectangle rounded:
                    context.FillRoundedRectangle(new(Rectangle(rounded.Bounds), new(rounded.Radius, rounded.Radius)),
                        Brush(rounded.Color));
                    break;
                case FillEllipse ellipse:
                    context.FillEllipse(new(Rectangle(ellipse.Bounds)), Brush(ellipse.Color));
                    break;
                case StrokeLine line:
                    context.DrawLine(new(Point(line.Start), Point(line.End)), Brush(line.Color), new(line.Width));
                    break;
                case StrokeQuadratic quad:
                    context.StrokePath(Curve(quad.Start, new QuadraticBezierSegment2D(Point(quad.Control), Point(quad.End))),
                        Brush(quad.Color), new(quad.Width));
                    break;
                case StrokeCubic cubic:
                    context.StrokePath(Curve(cubic.Start,
                        new CubicBezierSegment2D(Point(cubic.Control1), Point(cubic.Control2), Point(cubic.End))),
                        Brush(cubic.Color), new(cubic.Width));
                    break;
                case StrokeConic conic:
                    context.StrokePath(Curve(conic.Start,
                        new RationalQuadraticBezierSegment2D(Point(conic.Control), Point(conic.End), conic.Weight)),
                        Brush(conic.Color), new(conic.Width));
                    break;
                default:
                    throw new InvalidOperationException("Unsupported prototype command.");
            }
        }

        return new(context.Finish(), Color(scene.ClearColor));
    }

    private static SolidBrush Brush(PrototypeColor color) => new(Color(color));
    private static Point2D Point(PrototypePoint point) => new(point.X, point.Y);
    private static Rect2D Rectangle(PrototypeRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);
    private static Path2D Curve(PrototypePoint start, PathSegment2D segment) => new([new(Point(start), [segment])]);
}
