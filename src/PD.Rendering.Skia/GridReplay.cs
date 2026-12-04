using PD.Geometry;
using SkiaSharp;
using static PD.Rendering.DrawingCommand;

namespace PD.Rendering.Skia;

internal static class GridReplay
{
    private const int MaximumLinesPerAxis = 256;
    private const int MaximumMarksPerAxis = 40;

    internal static void Draw(SKCanvas canvas, GridDraw grid, DeviceTransform transform, SKPaint paint,
        GradientShaders gradients, PathReplayCache paths)
    {
        if (transform.IsSingular || canvas.DeviceClipBounds.IsEmpty) { return; }
        var appearance = grid.Appearance;
        var viewport = grid.Viewport;
        double a = transform.A.ToDouble(), b = transform.B.ToDouble();
        double c = transform.C.ToDouble(), d = transform.D.ToDouble();
        double xScale = double.Hypot(a, c), yScale = double.Hypot(b, d);
        double area = Math.Abs(a * d - b * c);
        double xDensity = area / yScale, yDensity = area / xScale;
        if (!(xDensity > 0 && yDensity > 0 && double.IsFinite(xDensity) && double.IsFinite(yDensity))) { return; }

        var visible = VisibleBounds(canvas.DeviceClipBounds, viewport, transform.X.ToDouble(), transform.Y.ToDouble(), a, b, c, d);
        if (visible.Width == 0 || visible.Height == 0) { return; }
        SKPaint? fill = null;
        int saved = canvas.Save();
        try
        {
            if (appearance.ClipToViewport) { Replay(new ClipRectangle(viewport)); }
            bool vertical = appearance.ShowVertical && appearance.Pattern.HasFlag(GridPattern.Lines);
            bool horizontal = appearance.ShowHorizontal && appearance.Pattern.HasFlag(GridPattern.Lines);
            bool dots = appearance.ShowVertical && appearance.ShowHorizontal && appearance.Pattern.HasFlag(GridPattern.Dots);
            bool crosses = appearance.ShowVertical && appearance.ShowHorizontal && appearance.Pattern.HasFlag(GridPattern.Crosses);
            bool marks = dots || crosses;
            int maximum = marks ? MaximumMarksPerAxis : MaximumLinesPerAxis;
            double xOrigin = appearance.Origin.X + appearance.Offset.X;
            double yOrigin = appearance.Origin.Y + appearance.Offset.Y;
            double minimumX = Math.Max(appearance.MinimumSpacingPixels / xDensity, visible.Width / (maximum - 2));
            double minimumY = Math.Max(appearance.MinimumSpacingPixels / yDensity, visible.Height / (maximum - 2));
            double majorX = appearance.HorizontalSpacing * appearance.HorizontalMajorInterval;
            double majorY = appearance.VerticalSpacing * appearance.VerticalMajorInterval;
            Span<double> majorXs = stackalloc double[maximum];
            Span<double> majorYs = stackalloc double[maximum];
            majorXs = majorXs[..Positions(majorXs, visible.X, visible.Right, xOrigin, majorX, minimumX, thin: true)];
            majorYs = majorYs[..Positions(majorYs, visible.Y, visible.Bottom, yOrigin, majorY, minimumY, thin: true)];
            if (appearance.ShowMinor)
            {
                Span<double> xs = stackalloc double[marks ? maximum * 2 : maximum];
                Span<double> ys = stackalloc double[marks ? maximum * 2 : maximum];
                int nx = Minor(xs[..maximum], majorXs, visible.X, visible.Right, xOrigin,
                    appearance.HorizontalSpacing, appearance.HorizontalSubdivisions, minimumX);
                int ny = Minor(ys[..maximum], majorYs, visible.Y, visible.Bottom, yOrigin,
                    appearance.VerticalSpacing, appearance.VerticalSubdivisions, minimumY);
                if (marks)
                {
                    majorXs.CopyTo(xs[nx..]);
                    majorYs.CopyTo(ys[ny..]);
                    xs = xs[..(nx + majorXs.Length)];
                    ys = ys[..(ny + majorYs.Length)];
                }
                else
                {
                    xs = xs[..nx];
                    ys = ys[..ny];
                }
                DrawTier(xs, ys, nx, ny, appearance.MinorColor ?? new(141, 156, 178, 67), 1);
            }
            DrawTier(majorXs, majorYs, majorXs.Length, majorYs.Length,
                appearance.MajorColor ?? new(112, 132, 159, 110), appearance.MajorEmphasis);

            void DrawTier(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, int lineXs, int lineYs,
                ColorRgba32 color, double emphasis)
            {
                bool drawMarks = marks && !xs.IsEmpty && !ys.IsEmpty &&
                    (lineXs != 0 || lineYs != 0);
                var stroke = new StrokeStyle(appearance.LineThickness * emphasis);
                if ((!vertical || lineXs == 0) && (!horizontal || lineYs == 0) && !drawMarks) { return; }
                color = color with { Alpha = AssetReplay.Alpha(color.Alpha / 255d * appearance.Opacity) };
                double dot = appearance.DotDiameter * emphasis;
                double halfX = (appearance.CrossSize.Width > 0 ? appearance.CrossSize.Width : 5) * emphasis / 2;
                double halfY = (appearance.CrossSize.Height > 0 ? appearance.CrossSize.Height : 5) * emphasis / 2;
                Span<NativeMark> nativeXs = stackalloc NativeMark[drawMarks ? xs.Length : 0];
                Span<NativeMark> nativeYs = stackalloc NativeMark[drawMarks ? ys.Length : 0];
                bool fast = Prepare(xs, ys, nativeXs, nativeYs, out var conversion);
                SolidBrush? brush = fast ? null : new(color);
                float strokeWidth = 0;
                if (fast)
                {
                    canvas.SetMatrix(conversion!.Matrix);
                    SKColor nativeColor = DrawingReplay.ToColor(color);
                    paint.Color = nativeColor;
                    paint.Style = SKPaintStyle.Stroke;
                    strokeWidth = paint.StrokeWidth;
                    FillPaint().Color = nativeColor;
                }

                if (vertical)
                {
                    foreach (double x in xs[..lineXs])
                    {
                        LineAt(x, visible.Y, x, visible.Bottom);
                    }
                }
                if (horizontal)
                {
                    foreach (double y in ys[..lineYs])
                    {
                        LineAt(visible.X, y, visible.Right, y);
                    }
                }
                if (!drawMarks) { return; }

                // Each primitive keeps its source-over operation, including where a
                // dot, both cross arms and the grid lines cover the same pixel.
                var majorXMarks = xs[lineXs..];
                var majorYMarks = ys[lineYs..];
                for (int ix = 0; ix < xs.Length; ix++)
                {
                    double x = xs[ix];
                    bool major = ix >= lineXs || majorXMarks.Contains(x);
                    for (int iy = 0; iy < ys.Length; iy++)
                    {
                        double y = ys[iy];
                        if (major && (iy >= lineYs || majorYMarks.Contains(y))) { continue; }
                        if (fast)
                        {
                            NativeMark nx = nativeXs[ix], ny = nativeYs[iy];
                            if (dots && dot > 0) { canvas.DrawOval(new(nx.DotLow, ny.DotLow, nx.DotHigh, ny.DotHigh), fill!); }
                            if (crosses)
                            {
                                DrawPreparedLine(new(nx.CrossLow, ny.Center), new(nx.CrossHigh, ny.Center),
                                    x - halfX, y, x + halfX, y);
                                DrawPreparedLine(new(nx.Center, ny.CrossLow), new(nx.Center, ny.CrossHigh),
                                    x, y - halfY, x, y + halfY);
                            }
                        }
                        else
                        {
                            if (dots) { Replay(new Ellipse(new(new(x - dot / 2, y - dot / 2, dot, dot)), brush!, null)); }
                            if (crosses)
                            {
                                ReplayLine(x - halfX, y, x + halfX, y);
                                ReplayLine(x, y - halfY, x, y + halfY);
                            }
                        }
                    }
                }

                bool Prepare(ReadOnlySpan<double> xPositions, ReadOnlySpan<double> yPositions,
                    Span<NativeMark> xMarks, Span<NativeMark> yMarks, out DrawingConversion? candidate)
                {
                    candidate = null;
                    if (transform.X.Abs() > DrawingReplay.LargePan || transform.Y.Abs() > DrawingReplay.LargePan)
                    {
                        return false;
                    }
                    try
                    {
                        candidate = new(transform, default, nameof(GridDraw));
                        var xAxis = candidate.GridCoordinates(horizontal: true);
                        var yAxis = candidate.GridCoordinates(horizontal: false);
                        if (vertical && lineXs != 0)
                        {
                            foreach (double x in xPositions[..lineXs]) { xAxis.Convert(x); }
                            if (yAxis.Convert(visible.Y) == yAxis.Convert(visible.Bottom)) { return false; }
                        }
                        if (horizontal && lineYs != 0)
                        {
                            foreach (double y in yPositions[..lineYs]) { yAxis.Convert(y); }
                            if (xAxis.Convert(visible.X) == xAxis.Convert(visible.Right)) { return false; }
                        }
                        if (drawMarks &&
                            (!PrepareMarks(ref xAxis, xPositions, xMarks, dots ? dot : 0, crosses ? halfX : 0) ||
                             !PrepareMarks(ref yAxis, yPositions, yMarks, dots ? dot : 0, crosses ? halfY : 0)))
                        {
                            return false;
                        }
                        if (!candidate.CertifyGrid(xAxis, yAxis)) { return false; }
                        if (vertical && lineXs != 0 || horizontal && lineYs != 0 || crosses && drawMarks)
                        {
                            candidate.ApplyStroke(paint, stroke);
                        }
                        return true;
                    }
                    catch (DrawingConversionException)
                    {
                        return false;
                    }
                }

                void LineAt(double x0, double y0, double x1, double y1)
                {
                    if (fast)
                    {
                        DrawPreparedLine(new((float)x0, (float)y0), new((float)x1, (float)y1), x0, y0, x1, y1);
                    }
                    else { ReplayLine(x0, y0, x1, y1); }
                }

                void DrawPreparedLine(SKPoint start, SKPoint end, double x0, double y0, double x1, double y1)
                {
                    if (start == end) { return; }
                    if (!DrawingReplay.NeedsLineOutline(conversion!.Matrix, start, end, strokeWidth))
                    {
                        canvas.DrawLine(start, end, paint);
                        return;
                    }

                    SKPath outline;
                    try { outline = DrawingReplay.BuildLineOutline(conversion, start, end, paint); }
                    catch (DrawingConversionException)
                    {
                        ReplayLine(x0, y0, x1, y1);
                        conversion.ApplyStroke(paint, stroke);
                        paint.Style = SKPaintStyle.Stroke;
                        canvas.SetMatrix(conversion.Matrix);
                        return;
                    }
                    using (outline)
                    {
                        canvas.DrawPath(outline, fill!);
                    }
                }

                void ReplayLine(double x0, double y0, double x1, double y1)
                {
                    if (x0 == x1 && y0 == y1) { return; }
                    Replay(new Line(new(new(x0, y0), new(x1, y1)), brush ??= new(color), stroke));
                }
            }
        }
        finally
        {
            fill?.Dispose();
            canvas.RestoreToCount(saved);
        }

        SKPaint FillPaint() => fill ??= new() { IsAntialias = paint.IsAntialias };
        void Replay(DrawingCommand command) => DrawingReplay.ReplayShape(canvas, command, transform, paint, gradients, paths);
    }

    private readonly record struct NativeMark(float Center, float DotLow, float DotHigh, float CrossLow, float CrossHigh);

    private static bool PrepareMarks(ref DrawingConversion.GridAxis axis, ReadOnlySpan<double> coordinates,
        Span<NativeMark> marks, double dot, double halfCross)
    {
        if (!double.IsFinite(halfCross)) { return false; }
        for (int i = 0; i < coordinates.Length; i++)
        {
            double coordinate = coordinates[i];
            float center = axis.Convert(coordinate);
            float dotLow = 0, dotHigh = 0, crossLow = center, crossHigh = center;
            if (dot > 0)
            {
                double low = coordinate - dot / 2;
                dotLow = axis.Convert(low);
                dotHigh = axis.Convert((ExactBinary)low + dot);
                if (!(dotHigh > dotLow)) { return false; }
            }
            if (halfCross > 0)
            {
                double low = coordinate - halfCross, high = coordinate + halfCross;
                if (!double.IsFinite(low) || !double.IsFinite(high)) { return false; }
                crossLow = axis.Convert(low);
                crossHigh = axis.Convert(high);
                if (low != high && crossLow == crossHigh) { return false; }
            }
            marks[i] = new(center, dotLow, dotHigh, crossLow, crossHigh);
        }
        return true;
    }

    private static int Minor(Span<double> result, ReadOnlySpan<double> major,
        double low, double high, double origin, double spacing, int subdivisions, double minimum)
    {
        double step = spacing / subdivisions;
        if (step < minimum) { step = spacing; }
        int count = Positions(result, low, high, origin, step, minimum, thin: false);
        double tolerance = step * 1e-6;
        int next = 0, written = 0;
        foreach (double value in result[..count])
        {
            while (next < major.Length && major[next] < value && value - major[next] >= tolerance) { next++; }
            if (next == major.Length || Math.Abs(major[next] - value) >= tolerance) { result[written++] = value; }
        }
        return written;
    }

    private static int Positions(Span<double> result, double low, double high, double origin, double spacing,
        double minimum, bool thin)
    {
        if (thin && spacing > 0 && spacing < minimum) { spacing *= Math.Ceiling(minimum / spacing); }
        if (!double.IsFinite(spacing) || spacing < minimum || spacing <= 0) { return 0; }
        double remainder = (low % spacing - origin % spacing) % spacing;
        double first = low + (remainder < 0 ? -remainder : remainder == 0 ? 0 : spacing - remainder);
        int index = 0;
        for (; index < result.Length; index++)
        {
            double value = Math.FusedMultiplyAdd(index, spacing, first);
            if (!double.IsFinite(value) || value > high || index != 0 && value <= result[index - 1]) { break; }
            result[index] = value;
        }
        return index;
    }

    private static Rect2D VisibleBounds(SKRectI clip, Rect2D viewport, double x, double y,
        double a, double b, double c, double d)
    {
        double determinant = a * d - b * c;
        if (!double.IsFinite(determinant) || determinant == 0) { return viewport; }
        var topLeft = Map(clip.Left - 1d, clip.Top - 1d);
        var topRight = Map(clip.Right + 1d, clip.Top - 1d);
        var bottomLeft = Map(clip.Left - 1d, clip.Bottom + 1d);
        var bottomRight = Map(clip.Right + 1d, clip.Bottom + 1d);
        double left = Math.Max(viewport.X, Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X)));
        double right = Math.Min(viewport.Right, Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X)));
        double top = Math.Max(viewport.Y, Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y)));
        double bottom = Math.Min(viewport.Bottom, Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y)));
        return double.IsFinite(left) && double.IsFinite(right) && double.IsFinite(top) && double.IsFinite(bottom)
            ? new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top)) : viewport;

        (double X, double Y) Map(double deviceX, double deviceY) =>
            ((d * (deviceX - x) - b * (deviceY - y)) / determinant, (a * (deviceY - y) - c * (deviceX - x)) / determinant);
    }
}
