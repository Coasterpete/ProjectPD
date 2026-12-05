using PD.Geometry;
using PD.Rendering.Vector;
using SkiaSharp;
using static PD.Rendering.DrawingCommand;

namespace PD.Rendering.Skia;

internal static class DrawingReplay
{
    internal const double LargeLocalAnchor = 65_536;
    internal const double LargePan = 1_048_576;
    private const int MaximumOpacityGroups = 8;
    private const long MaximumOpacityBytes = 128L * 1024 * 1024;
    internal static void Run(SKCanvas canvas, DrawingCommandList commands, Affine2D view, double scale)
    {
        using var gradients = new GradientShaders();
        using var paths = new PathReplayCache();
        using var assets = new AssetReplay(gradients, paths);
        Run(canvas, commands, view, scale, gradients, paths, assets);
    }

    internal static void Run(SKCanvas canvas, DrawingCommandList commands, Affine2D view, double scale,
        GradientShaders gradients, PathReplayCache paths, AssetReplay assets)
    {
        DeviceTransform transform = DeviceTransform.From(Affine2D.CreateScale(scale, scale)).Prepend(view);
        var stack = new Stack<(DeviceTransform Transform, int SaveCount, long OpacityBytes, DeviceTransform? StrokeFrame)>();
        // Inside a geometry scope, strokes keep their width in the frame outside the outermost scope.
        DeviceTransform? strokeFrame = null;
        long opacityBytes = 0;
        int opacityGroups = 0;
        using var paint = new SKPaint { IsAntialias = true };
        int root = canvas.Save();
        try
        {
            foreach (DrawingCommand command in commands.Commands)
            {
                switch (command)
                {
                    case Transform push:
                        stack.Push((transform, canvas.Save(), 0, strokeFrame));
                        transform = transform.Prepend(push.LocalToParent);
                        break;
                    case GeometryTransform geometry:
                        stack.Push((transform, canvas.Save(), 0, strokeFrame));
                        strokeFrame ??= transform;
                        transform = transform.Prepend(geometry.GeometryToLocal);
                        break;
                    case ClipRectangle or ClipPath:
                        stack.Push((transform, canvas.Save(), 0, strokeFrame));
                        ReplayShape(canvas, command, transform, paint, gradients, paths);
                        break;
                    case OpacityGroup group:
                        SKRectI clip = canvas.DeviceClipBounds;
                        if (group.Opacity == 1 || group.Opacity == 0 || clip.IsEmpty)
                        {
                            stack.Push((transform, canvas.Save(), 0, strokeFrame));
                            if (group.Opacity == 0) { canvas.ClipRect(SKRect.Empty); }
                            break;
                        }
                        long bytes = checked((long)clip.Width * clip.Height * 4);
                        if (opacityGroups == MaximumOpacityGroups || bytes > MaximumOpacityBytes - opacityBytes)
                        {
                            throw new InvalidOperationException("The frame exceeds the CPU opacity-group backing buffer limit.");
                        }
                        using (var composite = new SKPaint { Color = SKColors.White.WithAlpha(AssetReplay.Alpha(group.Opacity)) })
                        {
                            canvas.ResetMatrix();
                            var bounds = new SKRect(clip.Left, clip.Top, clip.Right, clip.Bottom);
                            stack.Push((transform, canvas.SaveLayer(bounds, composite), bytes, strokeFrame));
                        }
                        opacityBytes += bytes;
                        opacityGroups++;
                        break;
                    case Restore:
                        (transform, int saveCount, long released, strokeFrame) = stack.Pop();
                        canvas.RestoreToCount(saveCount);
                        opacityBytes -= released;
                        if (released != 0) { opacityGroups--; }
                        break;
                    case TextDraw text:
                        assets.Text(canvas, text, transform);
                        break;
                    case ImageDraw image:
                        assets.Image(canvas, image, transform);
                        break;
                    case VectorDraw vector:
                        assets.Vector(canvas, vector, transform);
                        break;
                    case ScalarPlot scalar:
                        assets.DrawScalar(canvas, scalar, transform, paint, strokeFrame);
                        break;
                    case GridDraw grid:
                        GridReplay.Draw(canvas, grid, transform, paint, gradients, paths);
                        break;
                    case Draw:
                        ReplayShape(canvas, command, transform, paint, gradients, paths, strokeFrame: strokeFrame);
                        break;
                }
            }
        }
        finally
        {
            canvas.RestoreToCount(root);
        }
    }

    internal static void ReplayShape(SKCanvas canvas, DrawingCommand command, DeviceTransform transform, SKPaint paint,
        GradientShaders gradients, PathReplayCache paths, VectorPaint? vector = null, DeviceTransform? strokeFrame = null)
    {
        if (transform.IsSingular || IsEmpty(command))
        {
            if (command is ClipRectangle or ClipPath)
            {
                canvas.ClipRect(SKRect.Empty);
            }

            return;
        }

        Point2D anchor = Anchor(command);
        // Native primitives derive data such as oval centers in float. Rebase large
        // local positions and large pans even when the submitted edges are exact.
        if (Math.Abs(anchor.X) >= LargeLocalAnchor || Math.Abs(anchor.Y) >= LargeLocalAnchor ||
            (anchor != default && (transform.X.Abs() > LargePan || transform.Y.Abs() > LargePan)))
        {
            Submit(canvas, command, transform, anchor, paint, gradients, paths, vector, strokeFrame);
            return;
        }

        try
        {
            Submit(canvas, command, transform, default, paint, gradients, paths, vector, strokeFrame);
        }
        catch (DrawingConversionException) when (anchor != default)
        {
            // All conversion checks precede any change to canvas state.
            Submit(canvas, command, transform, anchor, paint, gradients, paths, vector, strokeFrame);
        }
    }

    private static void Submit(SKCanvas canvas, DrawingCommand command, DeviceTransform transform, Point2D origin,
        SKPaint paint, GradientShaders gradients, PathReplayCache paths, VectorPaint? vector, DeviceTransform? strokeFrame)
    {
        var conversion = new DrawingConversion(transform, origin, command.GetType().Name);
        if (command is Draw draw)
        {
            paint.Style = draw.Style is null ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
            if (draw.Brush is SolidBrush solid)
            {
                paint.Color = vector is null ? ToColor(solid.Color) :
                    ToColor(solid.Color).WithAlpha(AssetReplay.Alpha(solid.Color.Alpha / 255d * vector.Opacity));
            }
            else
            {
                // Shader coordinates share the shape's origin, with independent
                // precision checks so paint data cannot affect path topology.
                using BorrowedResource<SKShader> shader = vector is null
                    ? gradients.Get(draw.Brush, conversion, brushDiagnostic: true)
                    : AssetReplay.VectorShader(draw.Brush, vector, conversion, gradients);
                paint.Color = SKColors.White.WithAlpha(AssetReplay.Alpha(vector?.Opacity ?? 1));
                paint.Shader = shader.Value;
                try
                {
                    SubmitGeometry(canvas, command, conversion, paint, paths, strokeFrame);
                }
                finally
                {
                    paint.Shader = null;
                }
                return;
            }
        }

        SubmitGeometry(canvas, command, conversion, paint, paths, strokeFrame);
    }

    private static void SubmitGeometry(SKCanvas canvas, DrawingCommand command, DrawingConversion conversion, SKPaint paint,
        PathReplayCache paths, DeviceTransform? strokeFrame)
    {
        if (strokeFrame is { } frame && command is Draw { Style: { } style })
        {
            using SKPath local = FramePath(command, conversion, paths);
            StrokeInFrame(canvas, local, conversion, paint, style, frame);
            return;
        }

        switch (command)
        {
            case Rectangle rect:
                SKRect rectBounds = conversion.Rectangle(rect.Bounds);
                SetMatrix(canvas, conversion, paint, rect.Style);
                canvas.DrawRect(rectBounds, paint);
                break;
            case RoundedRectangle rounded:
                SKRect roundedBounds = conversion.Rectangle(rounded.Shape.Bounds);
                Size2D radii = rounded.Shape.CornerRadii;
                if (radii.Width == 0 || radii.Height == 0)
                {
                    SetMatrix(canvas, conversion, paint, rounded.Style);
                    canvas.DrawRect(roundedBounds, paint);
                    break;
                }

                (float rx, float ry) = conversion.Radii(radii, rounded.Shape.Bounds, roundedBounds);
                SetMatrix(canvas, conversion, paint, rounded.Style);
                canvas.DrawRoundRect(roundedBounds, rx, ry, paint);
                break;
            case Ellipse ellipse:
                SKRect oval = conversion.Rectangle(ellipse.Shape.Bounds);
                SetMatrix(canvas, conversion, paint, ellipse.Style);
                canvas.DrawOval(oval, paint);
                break;
            case Line line:
                SKPoint start = conversion.Point(line.Shape.Start);
                SKPoint end = conversion.Point(line.Shape.End);
                if (start == end)
                {
                    throw conversion.Failure("line endpoints", "Distinct endpoints collapse after narrowing.");
                }

                DrawLine(canvas, conversion, start, end, paint, line.Style!);
                break;
            case PathDraw drawPath:
                using (var path = paths.Get(drawPath.Shape, conversion, filling: drawPath.Style is null))
                {
                    SetMatrix(canvas, conversion, paint, drawPath.Style);
                    canvas.DrawPath(path.Value, paint);
                }
                break;
            case ClipRectangle clip:
                SKRect rectangle = conversion.Rectangle(clip.Bounds);
                canvas.SetMatrix(conversion.Matrix);
                canvas.ClipRect(rectangle, SKClipOperation.Intersect, antialias: true);
                break;
            case ClipPath clip:
                using (var path = paths.Get(clip.Shape, conversion, filling: true))
                {
                    canvas.SetMatrix(conversion.Matrix);
                    canvas.ClipPath(path.Value, SKClipOperation.Intersect, antialias: true);
                }
                break;
        }
    }

    // Builds the stroked outline source in the conversion's local coordinates, exactly as an ordinary stroke would.
    private static SKPath FramePath(DrawingCommand command, DrawingConversion conversion, PathReplayCache paths)
    {
        if (command is PathDraw drawPath)
        {
            using var built = paths.Get(drawPath.Shape, conversion, filling: false);
            return new SKPath(built.Value);
        }
        using var builder = new SKPathBuilder();
        switch (command)
        {
            case Rectangle rect:
                builder.AddRect(conversion.Rectangle(rect.Bounds));
                break;
            case RoundedRectangle rounded:
                SKRect bounds = conversion.Rectangle(rounded.Shape.Bounds);
                Size2D radii = rounded.Shape.CornerRadii;
                if (radii.Width == 0 || radii.Height == 0) { builder.AddRect(bounds); break; }
                (float rx, float ry) = conversion.Radii(radii, rounded.Shape.Bounds, bounds);
                builder.AddRoundRect(new SKRoundRect(bounds, rx, ry));
                break;
            case Ellipse ellipse:
                builder.AddOval(conversion.Rectangle(ellipse.Shape.Bounds));
                break;
            case Line line:
                SKPoint start = conversion.Point(line.Shape.Start);
                SKPoint end = conversion.Point(line.Shape.End);
                if (start == end) { throw conversion.Failure("line endpoints", "Distinct endpoints collapse after narrowing."); }
                builder.MoveTo(start);
                builder.LineTo(end);
                break;
            default:
                throw conversion.Failure("frame stroke", "The primitive has no stroked outline.");
        }
        return builder.Detach();
    }

    /// <summary>
    /// Strokes a path whose geometry was converted with the full map, using a width defined in the logical frame.
    /// The path is mapped to device coordinates with the same native matrix and stroked there, so independent
    /// horizontal and vertical scaling of the geometry does not distort the pen. Shaders keep geometry coordinates.
    /// </summary>
    internal static void StrokeInFrame(SKCanvas canvas, SKPath local, DrawingConversion conversion, SKPaint paint,
        StrokeStyle style, DeviceTransform frame)
    {
        conversion.ApplyFrameStroke(paint, style, frame);
        using var device = new SKPath(local);
        device.Transform(conversion.Matrix);
        SKShader? shader = paint.Shader;
        using SKShader? mapped = shader?.WithLocalMatrix(conversion.Matrix);
        paint.Shader = mapped ?? shader;
        try
        {
            canvas.ResetMatrix();
            canvas.DrawPath(device, paint);
        }
        finally { paint.Shader = shader; }
    }

    internal static SKPath BuildPath(Path2D path, DrawingConversion conversion, bool filling)
    {
        if (path.Contours.Any(contour => contour.Segments.Any(segment => segment is CurvePathSegment2D or EllipticalArcSegment2D)))
        {
            return AdvancedPathConversion.Build(path, conversion, filling);
        }

        using var builder = new SKPathBuilder
        {
            FillType = path.FillRule == FillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding
        };
        var submitted = new Dictionary<SKPoint, Point2D>();
        PathContour2D? soleContour = null;
        int emittedContours = 0;

        foreach (PathContour2D contour in path.Contours)
        {
            if (!HasExtent(contour) || (filling && PathTopology.IsCollinear(contour)))
            {
                continue;
            }

            emittedContours++;
            soleContour = contour;
            Point2D start = contour.Start;
            builder.MoveTo(Convert(start, contour.Segments[0].GetType().Name));
            foreach (PathSegment2D segment in contour.Segments)
            {
                string family = segment.GetType().Name;
                SKPoint end = Convert(segment.End, family);
                switch (segment)
                {
                    case LinePathSegment2D:
                        builder.LineTo(end);
                        break;
                    case QuadraticBezierSegment2D quadratic:
                        builder.QuadTo(Convert(quadratic.Control, family), end);
                        break;
                    case CubicBezierSegment2D cubic:
                        builder.CubicTo(Convert(cubic.Control1, family), Convert(cubic.Control2, family), end);
                        break;
                    case RationalQuadraticBezierSegment2D conic:
                        SKPoint control = Convert(conic.Control, family);
                        float weight = conversion.ConicWeight(start, conic.Control, conic.End, conic.Weight);
                        if (weight == 1f)
                        {
                            builder.QuadTo(control, end);
                        }
                        else
                        {
                            builder.ConicTo(control, end, weight);
                        }

                        break;
                    default:
                        throw conversion.Failure("path segment", $"Unsupported segment {segment.GetType().Name}.");
                }

                start = segment.End;
            }

            if (contour.IsClosed)
            {
                builder.Close();
            }
        }

        if (filling && !conversion.PathDefinitionIsExact &&
            (emittedContours != 1 || !PathTopology.PreservesSimpleContour(soleContour!, submitted)))
        {
            throw conversion.Failure("path topology",
                "Narrowing changes the definition of a contour whose winding and contacts cannot be guaranteed.");
        }

        return builder.Detach();

        SKPoint Convert(Point2D point, string family)
        {
            SKPoint native = conversion.Point(point, family);
            if (submitted.TryGetValue(native, out Point2D previous) && previous != point)
            {
                throw conversion.Failure("path points", FormattableString.Invariant(
                    $"{family} points {previous} and {point} collapse to ({native.X:R}, {native.Y:R})."));
            }

            submitted[native] = point;
            return native;
        }
    }

    private static bool HasExtent(PathContour2D contour) =>
        contour.Segments.Any(segment => segment is CurvePathSegment2D or EllipticalArcSegment2D) ||
        PathTopology.Points(contour).Any(point => point != contour.Start);

    private static bool IsEmpty(DrawingCommand command) => command switch
    {
        Rectangle rect => IsEmpty(rect.Bounds),
        RoundedRectangle rounded => IsEmpty(rounded.Shape.Bounds),
        Ellipse ellipse => IsEmpty(ellipse.Shape.Bounds),
        Line line => line.Shape.Start == line.Shape.End,
        PathDraw path => !path.Shape.Contours.Any(HasExtent),
        ClipRectangle clip => IsEmpty(clip.Bounds),
        ClipPath clip => !clip.Shape.Contours.Any(HasExtent),
        _ => false
    };

    private static bool IsEmpty(Rect2D bounds) => bounds.Width == 0 || bounds.Height == 0;

    private static Point2D Anchor(DrawingCommand command) => command switch
    {
        Rectangle rect => new(rect.Bounds.X, rect.Bounds.Y),
        RoundedRectangle rounded => new(rounded.Shape.Bounds.X, rounded.Shape.Bounds.Y),
        Ellipse ellipse => new(ellipse.Shape.Bounds.X, ellipse.Shape.Bounds.Y),
        Line line => line.Shape.Start,
        PathDraw path => path.Shape.Contours.First(HasExtent).Start,
        ClipRectangle clip => new(clip.Bounds.X, clip.Bounds.Y),
        ClipPath clip => clip.Shape.Contours.First(HasExtent).Start,
        _ => default
    };

    internal static void SetMatrix(SKCanvas canvas, DrawingConversion conversion, SKPaint paint, StrokeStyle? style)
    {
        if (style is not null)
        {
            conversion.ApplyStroke(paint, style);
        }

        canvas.SetMatrix(conversion.Matrix);
    }

    private static void DrawLine(SKCanvas canvas, DrawingConversion conversion, SKPoint start, SKPoint end,
        SKPaint paint, StrokeStyle style)
    {
        conversion.ApplyStroke(paint, style);
        SKMatrix matrix = conversion.Matrix;
        if (!NeedsLineOutline(matrix, start, end, paint.StrokeWidth))
        {
            canvas.SetMatrix(matrix);
            canvas.DrawLine(start, end, paint);
            return;
        }

        using SKPath outline = BuildLineOutline(conversion, start, end, paint);
        paint.Style = SKPaintStyle.Fill;
        canvas.SetMatrix(matrix);
        canvas.DrawPath(outline, paint);
    }

    internal static bool NeedsLineOutline(SKMatrix matrix, SKPoint start, SKPoint end, float strokeWidth)
    {
        double dx = (double)end.X - start.X;
        double dy = (double)end.Y - start.Y;
        double deviceLength = double.Hypot(matrix.ScaleX * dx + matrix.SkewX * dy, matrix.SkewY * dx + matrix.ScaleY * dy);
        double determinant = (double)matrix.ScaleX * matrix.ScaleY - (double)matrix.SkewX * matrix.SkewY;
        double deviceWidth = strokeWidth * Math.Abs(determinant) * double.Hypot(dx, dy) / deviceLength;
        return !(deviceWidth >= 0.5);
    }

    internal static SKPath BuildLineOutline(DrawingConversion conversion, SKPoint start, SKPoint end, SKPaint paint)
    {
        // Skia can substitute a hairline when a stroke projects to a fraction of a
        // pixel. Ask its stroker for the local shape before applying the canvas map.
        using var builder = new SKPathBuilder();
        builder.MoveTo(start);
        builder.LineTo(end);
        using SKPath centerline = builder.Detach();
        return paint.GetFillPath(centerline)
            ?? throw conversion.Failure("line outline", "Skia could not generate a filled outline.");
    }

    internal static SKColor ToColor(ColorRgba32 color) => new(color.Red, color.Green, color.Blue, color.Alpha);
}
