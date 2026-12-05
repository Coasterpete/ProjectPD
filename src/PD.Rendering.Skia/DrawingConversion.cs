using PD.Geometry;
using SkiaSharp;

namespace PD.Rendering.Skia;

internal readonly record struct DeviceTransform(
    ExactBinary A, ExactBinary B, ExactBinary C, ExactBinary D, ExactBinary X, ExactBinary Y)
{
    internal static DeviceTransform From(Affine2D transform) =>
        new(transform.M11, transform.M12, transform.M21, transform.M22, transform.OffsetX, transform.OffsetY);

    // Keep ancestor, view, and DPI composition exact until the native handoff.
    internal DeviceTransform Prepend(Affine2D local)
    {
        if (local == Affine2D.Identity) { return this; }
        (ExactBinary a, ExactBinary c) = MapVector(local.M11, local.M21);
        (ExactBinary b, ExactBinary d) = MapVector(local.M12, local.M22);
        (ExactBinary x, ExactBinary y) = MapPoint(local.OffsetX, local.OffsetY);
        return new(a, b, c, d, x, y);
    }

    internal int Orientation => (A * D - B * C).Sign;
    internal bool IsSingular => Orientation == 0;

    internal (ExactBinary X, ExactBinary Y) MapVector(ExactBinary x, ExactBinary y) =>
        (A * x + B * y, C * x + D * y);

    internal (ExactBinary X, ExactBinary Y) MapPoint(ExactBinary x, ExactBinary y) =>
        (A * x + B * y + X, C * x + D * y + Y);

    internal string Describe() =>
        FormattableString.Invariant($"[{A.ToDouble():R}, {B.ToDouble():R}, {X.ToDouble():R}; {C.ToDouble():R}, {D.ToDouble():R}, {Y.ToDouble():R}]");
}

internal sealed class DrawingConversionException(string message) : InvalidOperationException(message);

internal sealed class DrawingConversion
{
    internal const double NumericalBudget = 0.0625;
    // Keep native coordinates and coefficients away from overflow in products and squared lengths.
    private const double LocalLimit = 281_474_976_710_656; // 2^48
    private const double DeviceLimit = 33_554_432; // 2^25, the longest side allowed by the backing allocation limit.
    private readonly DeviceTransform _source;
    private readonly DeviceTransform _native;
    private readonly Point2D _origin;
    private readonly string _shape;
    private ExactBinary _positionError;
    private ExactBinary _shapeError;
    private ExactBinary _approximationError;

    internal DrawingConversion(DeviceTransform transform, Point2D origin, string shape, SKMatrix? submittedMatrix = null)
    {
        _source = transform;
        _origin = origin;
        _shape = shape;
        (ExactBinary x, ExactBinary y) = transform.MapPoint(origin.X, origin.Y);
        if (transform.A.Abs() > LocalLimit || transform.B.Abs() > LocalLimit ||
            transform.C.Abs() > LocalLimit || transform.D.Abs() > LocalLimit)
        {
            throw Failure("matrix range", "A linear coefficient exceeds the supported native range.");
        }

        // SKMatrix uses the same rows for point mapping. The last row disables perspective.
        Matrix = submittedMatrix ?? new SKMatrix(Single(transform.A, "matrix scale X"), Single(transform.B, "matrix skew X"),
            Single(x, "matrix translation X"), Single(transform.C, "matrix skew Y"),
            Single(transform.D, "matrix scale Y"), Single(y, "matrix translation Y"), 0, 0, 1);
        _native = new(Matrix.ScaleX, Matrix.SkewX, Matrix.SkewY, Matrix.ScaleY, Matrix.TransX, Matrix.TransY);
        if (_native.Orientation != _source.Orientation)
        {
            throw Failure("matrix narrowing", "A nonsingular map becomes singular or changes orientation.");
        }
    }

    internal SKMatrix Matrix { get; }
    internal DeviceTransform Transform => _source;
    internal Point2D Origin => _origin;

    internal GridAxis GridCoordinates(bool horizontal) => horizontal
        ? new(this, _source.A, _source.C, _native.A, _native.C)
        : new(this, _source.B, _source.D, _native.B, _native.D);

    internal bool CertifyGrid(GridAxis x, GridAxis y)
    {
        ExactBinary error = x.Error + y.Error +
            (_source.X - _native.X).Abs() + (_source.Y - _native.Y).Abs();
        if (error > NumericalBudget ||
            x.DeviceX + y.DeviceX + _native.X.Abs() > DeviceLimit ||
            x.DeviceY + y.DeviceY + _native.Y.Abs() > DeviceLimit)
        {
            return false;
        }
        _positionError = error;
        return true;
    }

    // At the zero origin, a point's residual is the sum of its two axis
    // contributions and the translation residual. Bound their L1 norm and the
    // native device range for every combination of the prepared coordinates.
    internal struct GridAxis(DrawingConversion conversion, ExactBinary a, ExactBinary b,
        ExactBinary nativeA, ExactBinary nativeB)
    {
        internal ExactBinary Error { get; private set; }
        internal ExactBinary DeviceX { get; private set; }
        internal ExactBinary DeviceY { get; private set; }

        internal float Convert(ExactBinary coordinate)
        {
            if (!(coordinate.Abs() < DrawingReplay.LargeLocalAnchor))
            {
                throw conversion.Failure("grid coordinates", "The grid may require a rebased primitive.");
            }
            float value = conversion.Single(coordinate, "grid coordinate");
            ExactBinary nx = nativeA * value, ny = nativeB * value;
            Error = ExactBinary.Max(Error, (a * coordinate - nx).Abs() + (b * coordinate - ny).Abs());
            DeviceX = ExactBinary.Max(DeviceX, nx.Abs());
            DeviceY = ExactBinary.Max(DeviceY, ny.Abs());
            return value;
        }
    }

    internal DrawingConversion ForBrush(DrawingBrush brush) => new(this, brush.GetType().Name);

    private DrawingConversion(DrawingConversion source, string shape)
    {
        _source = source._source;
        _native = source._native;
        _origin = source._origin;
        _shape = shape;
        Matrix = source.Matrix;
    }

    internal bool PathDefinitionIsExact { get; private set; } = true;
    internal double ErrorBound
    {
        get
        {
            ExactBinary error = _positionError + _shapeError;
            double bound = error.ToDouble();
            return double.IsFinite(bound) && error > bound ? double.BitIncrement(bound) : bound;
        }
    }

    internal SKPoint Point(Point2D point, string? family = null) => Point(point.X, point.Y, family);

    internal SKPoint BoundedPoint(SpanPoint enclosure, string family, SKPoint? shared = null)
    {
        Point2D center = enclosure.Representative;
        SKPoint native = shared ?? Point((ExactBinary)_origin.X + center.X, (ExactBinary)_origin.Y + center.Y, family);
        (ExactBinary x, ExactBinary y) = _source.MapPoint((ExactBinary)_origin.X + center.X, (ExactBinary)_origin.Y + center.Y);
        (ExactBinary nx, ExactBinary ny) = _native.MapPoint(native.X, native.Y);
        ExactBinary dx = ExactBinary.Max(((ExactBinary)enclosure.MinX - center.X).Abs(), ((ExactBinary)enclosure.MaxX - center.X).Abs());
        ExactBinary dy = ExactBinary.Max(((ExactBinary)enclosure.MinY - center.Y).Abs(), ((ExactBinary)enclosure.MaxY - center.Y).Abs());
        ExactBinary bound = (x - nx).Abs() + (y - ny).Abs()
            + (_source.A.Abs() + _source.C.Abs()) * dx + (_source.B.Abs() + _source.D.Abs()) * dy;
        _positionError = ExactBinary.Max(_positionError, bound);
        RequireBudget(family + " enclosed position");
        return native;
    }

    // Induced L1 norm of the exact composed device transform. Translation
    // cancels from approximation differences and is checked in BoundedPoint.
    internal bool AcceptsAdvancedChord(double localError)
    {
        ExactBinary norm = ExactBinary.Max(_source.A.Abs() + _source.C.Abs(), _source.B.Abs() + _source.D.Abs());
        return !(norm * localError > 0.1875);
    }

    internal bool AcceptsScalarChord(double verticalError) =>
        !((_source.B.Abs() + _source.D.Abs()) * verticalError > 0.1875);

    internal void UseCertifiedPositionBound(double bound)
    {
        _positionError = ExactBinary.Max(_positionError, bound);
        RequireBudget("cached scalar position");
    }

    internal double AdvancedApproximationBound
    {
        get
        {
            double rounded = _approximationError.ToDouble();
            return _approximationError > rounded ? Math.BitIncrement(rounded) : rounded;
        }
    }

    internal void RecordAdvancedChord(double localError)
    {
        ExactBinary norm = ExactBinary.Max(_source.A.Abs() + _source.C.Abs(), _source.B.Abs() + _source.D.Abs());
        _approximationError = ExactBinary.Max(_approximationError, norm * localError);
    }

    internal void BoundAdvancedWeight(CertifiedSpan span, float weight, string family)
    {
        SpanBounds bounds = span.GetBounds(Affine2D.Identity);
        ExactBinary dx = (ExactBinary)bounds.Right - bounds.Left;
        ExactBinary dy = (ExactBinary)bounds.Bottom - bounds.Top;
        ExactBinary diameter = (_source.A.Abs() + _source.C.Abs()) * dx + (_source.B.Abs() + _source.D.Abs()) * dy;
        double error = span.ConicWeightError(weight);
        if (!double.IsFinite(error))
        {
            throw Failure(family + " weight", "The rational weight error could not be bounded.");
        }
        // The change in the middle control's normalized share is at most
        // |w-w'| / max(1,w,w'). Lower-bound that divisor by a power of two.
        int exponent = Math.ILogB(Math.Max(1, weight));
        _shapeError = ExactBinary.Max(_shapeError, (diameter * error).Scale(-exponent));
        RequireBudget(family + " enclosed weight");
    }

    internal (ExactBinary Position, ExactBinary Shape, bool Exact) SaveBounds() =>
        (_positionError, _shapeError, PathDefinitionIsExact);

    internal void RestoreBounds((ExactBinary Position, ExactBinary Shape, bool Exact) bounds)
    {
        (_positionError, _shapeError, PathDefinitionIsExact) = bounds;
    }

    internal (SKMatrix Matrix, ExactBinary Span) LinearGradient(Point2D start, Point2D end)
    {
        SKPoint anchor = Point(start, "gradient");
        Point(end, "gradient");
        ExactBinary x = (ExactBinary)end.X - start.X;
        ExactBinary y = (ExactBinary)end.Y - start.Y;
        float dx = Single(x, "gradient axis X");
        float dy = Single(y, "gradient axis Y");
        if (dx == 0 && dy == 0)
        {
            throw Failure("gradient axis", "The axis collapses after narrowing.");
        }

        (ExactBinary sx, ExactBinary sy) = _source.MapVector(x, y);
        (ExactBinary nx, ExactBinary ny) = _native.MapVector(dx, dy);
        _shapeError = (sx - nx).Abs() + (sy - ny).Abs();
        RequireBudget("gradient axis");
        return (new(dx, -dy, anchor.X, dy, dx, anchor.Y, 0, 0, 1), sx.Abs() + sy.Abs());
    }

    internal (SKMatrix Matrix, ExactBinary Span) RadialGradient(Point2D center, double radius)
    {
        SKPoint anchor = Point(center, "gradient");
        float r = PositiveSingle(radius, "gradient radius");
        if (r > LocalLimit)
        {
            throw Failure("gradient radius", "The radius exceeds the supported native range.");
        }

        ExactBinary sourceRadius = radius;
        _shapeError = ColumnError(_source.A, _source.C, _native.A, _native.C, sourceRadius, r) +
            ColumnError(_source.B, _source.D, _native.B, _native.D, sourceRadius, r);
        RequireBudget("gradient radius");
        ExactBinary span = sourceRadius * (_source.A.Abs() + _source.B.Abs() + _source.C.Abs() + _source.D.Abs());
        if (span > DeviceLimit)
        {
            throw Failure("gradient radius", "The mapped radius exceeds the supported device range.");
        }

        return (new(r, 0, anchor.X, 0, r, anchor.Y, 0, 0, 1), span);
    }

    internal void CheckFontSize(double authored, float size, double inkWidth, double inkHeight)
    {
        if (authored == size) { return; }
        ExactBinary difference = ((ExactBinary)authored - size).Abs();
        ExactBinary extent = difference * ((_source.A.Abs() + _source.C.Abs()) * inkWidth
            + (_source.B.Abs() + _source.D.Abs()) * inkHeight);
        if (extent > 0)
        {
            // Check the size residual without losing precision to division by the font size.
            if ((NumericalBudget - _positionError - _shapeError) * authored < extent)
            {
                throw Failure("font size narrowing", "The scaled glyph extent exceeds the numerical conversion budget.");
            }
        }
    }

    internal void CheckGradientOffset(double offset, float submitted, ExactBinary span) =>
        RequireBudget("gradient offset", ((ExactBinary)offset - submitted).Abs() * span);

    internal SKRect Rectangle(Rect2D bounds)
    {
        ExactBinary left = bounds.X;
        ExactBinary top = bounds.Y;
        ExactBinary right = left + bounds.Width;
        ExactBinary bottom = top + bounds.Height;
        SKPoint first = Point(left, top);
        SKPoint last = Point(right, bottom);
        Point(left, bottom);
        Point(right, top);
        var rect = new SKRect(first.X, first.Y, last.X, last.Y);
        if (!(rect.Width > 0) || !(rect.Height > 0) ||
            !float.IsFinite(rect.Width) || !float.IsFinite(rect.Height))
        {
            throw Failure("rectangle edges", "Positive extents collapse or overflow after narrowing.");
        }

        return rect;
    }

    internal (float X, float Y) Radii(Size2D radii, Rect2D sourceBounds, SKRect nativeBounds)
    {
        float x = PositiveSingle(radii.Width, "corner radius X");
        float y = PositiveSingle(radii.Height, "corner radius Y");
        ExactBinary nativeWidth = (ExactBinary)nativeBounds.Right - (double)nativeBounds.Left;
        ExactBinary nativeHeight = (ExactBinary)nativeBounds.Bottom - (double)nativeBounds.Top;
        if (((ExactBinary)x).Scale(1) > nativeWidth || ((ExactBinary)y).Scale(1) > nativeHeight ||
            ((ExactBinary)x).Scale(1) > (double)nativeBounds.Width || ((ExactBinary)y).Scale(1) > (double)nativeBounds.Height)
        {
            throw Failure("corner radii", "The narrowed radii would be clamped by Skia.");
        }

        // A corner is an edge anchor plus independent radius multiples in [-1, 1].
        _shapeError = ColumnError(_source.A, _source.C, _native.A, _native.C, radii.Width, x) +
            ColumnError(_source.B, _source.D, _native.B, _native.D, radii.Height, y);
        if (((ExactBinary)radii.Width).Scale(1) < sourceBounds.Width && (nativeWidth - ((ExactBinary)x).Scale(1)).Sign == 0 ||
            ((ExactBinary)radii.Height).Scale(1) < sourceBounds.Height && (nativeHeight - ((ExactBinary)y).Scale(1)).Sign == 0)
        {
            throw Failure("corner radii", "A straight side collapses after narrowing.");
        }

        RequireBudget("corner radii");
        return (x, y);
    }

    internal float ConicWeight(Point2D start, Point2D control, Point2D end, double weight)
    {
        float native = PositiveSingle(weight, "conic weight");
        // Keep direct native conics in a conservative range. More extreme weights
        // need their own bounded conversion before the backend can consume them.
        if (native < 1f / 4096 || native > 4096f)
        {
            throw Failure("conic weight", FormattableString.Invariant($"Weight {weight:R} narrows to {native:R} outside the supported [2^-12, 2^12] range."));
        }

        if (native == weight)
        {
            return native;
        }

        PathDefinitionIsExact = false;
        ExactBinary distance = ExactBinary.Max(DeviceDistance(control, start), DeviceDistance(control, end));
        ExactBinary difference = ((ExactBinary)weight - (double)native).Abs();

        // Write the conic as a blend of the control and the endpoint chord.
        // For u=2t(1-t) and v=(1-t)^2+t^2, the middle share is uw/(v+uw).
        // Since u <= v, the change in share is at most |w-w'| / max(1,w,w').
        // Divide by a power of two no greater than that denominator to keep the bound exact.
        int exponent = Math.ILogB(Math.Max(1, Math.Max(weight, native)));
        _shapeError = ExactBinary.Max(_shapeError, (distance * difference).Scale(-exponent));
        RequireBudget(FormattableString.Invariant($"conic weight {weight:R} → {native:R}"));
        return native;
    }

    internal void ApplyStroke(SKPaint paint, StrokeStyle style)
    {
        float width = PositiveSingle(style.Width, "stroke width");
        if (width * 0.5f == 0 || width > LocalLimit)
        {
            throw Failure("stroke width", "The native half-width collapses or the width exceeds the supported native range.");
        }

        float miter = style.Join == StrokeJoin.Miter ? PositiveSingle(style.MiterLimit, "miter limit") : 1;
        ExactBinary sourceHalf = ((ExactBinary)style.Width).Scale(-1);
        ExactBinary nativeHalf = width * 0.5f;
        double extentFactor = style.Cap == StrokeCap.Square ? 2 : 1;
        if (style.Join == StrokeJoin.Miter)
        {
            extentFactor = Math.Max(extentFactor, Math.Max(style.MiterLimit, miter));
        }

        ExactBinary offsets = (ColumnError(_source.A, _source.C, _native.A, _native.C, sourceHalf, nativeHalf) +
            ColumnError(_source.B, _source.D, _native.B, _native.D, sourceHalf, nativeHalf)) * extentFactor;
        if (style.Join == StrokeJoin.Miter)
        {
            // Bound the width and miter parameter contributions. Native join decisions
            // and changes in tangent direction require separate outline evidence.
            offsets += ((ExactBinary)style.MiterLimit - (double)miter).Abs() * sourceHalf *
                (_source.A.Abs() + _source.B.Abs() + _source.C.Abs() + _source.D.Abs());
        }

        RequireBudget("stroke parameters", offsets);
        SetPen(paint, style, width, miter);
    }

    /// <summary>
    /// Applies a stroke whose width is defined in <paramref name="frame"/>, the logical space outside a geometry scope,
    /// for a path that is submitted in device coordinates. A frame that scales its axes equally scales the width exactly.
    /// Another frame uses the geometric mean of its axis scales.
    /// </summary>
    internal void ApplyFrameStroke(SKPaint paint, StrokeStyle style, DeviceTransform frame)
    {
        ExactBinary scale = frame.B.Sign == 0 && frame.C.Sign == 0 && (frame.A.Abs() - frame.D.Abs()).Sign == 0
            ? frame.A.Abs()
            : Math.Sqrt(Math.Abs((frame.A * frame.D - frame.B * frame.C).ToDouble()));
        ExactBinary deviceWidth = (ExactBinary)style.Width * scale;
        float width = Single(deviceWidth, "frame stroke width");
        if (!(width > 0) || width * 0.5f == 0 || width > DeviceLimit)
        {
            throw Failure("frame stroke width", "The native half-width collapses or the width exceeds the supported device range.");
        }

        float miter = style.Join == StrokeJoin.Miter ? PositiveSingle(style.MiterLimit, "miter limit") : 1;
        ExactBinary sourceHalf = deviceWidth.Scale(-1);
        double extentFactor = style.Cap == StrokeCap.Square ? 2 : 1;
        if (style.Join == StrokeJoin.Miter)
        {
            extentFactor = Math.Max(extentFactor, Math.Max(style.MiterLimit, miter));
        }

        // Device coordinates use the identity matrix, so each offset is the half-width difference on both axes.
        ExactBinary offsets = (sourceHalf - (ExactBinary)(width * 0.5f)).Abs() * 2 * extentFactor;
        if (style.Join == StrokeJoin.Miter)
        {
            offsets += ((ExactBinary)style.MiterLimit - (double)miter).Abs() * sourceHalf * 2;
        }

        RequireBudget("frame stroke parameters", offsets);
        SetPen(paint, style, width, miter);
    }

    private void SetPen(SKPaint paint, StrokeStyle style, float width, float miter)
    {
        paint.StrokeWidth = width;
        paint.StrokeMiter = miter;
        paint.StrokeCap = style.Cap switch
        {
            StrokeCap.Butt => SKStrokeCap.Butt,
            StrokeCap.Round => SKStrokeCap.Round,
            StrokeCap.Square => SKStrokeCap.Square,
            _ => throw Failure("stroke cap", "Unsupported cap.")
        };
        paint.StrokeJoin = style.Join switch
        {
            StrokeJoin.Miter => SKStrokeJoin.Miter,
            StrokeJoin.Round => SKStrokeJoin.Round,
            StrokeJoin.Bevel => SKStrokeJoin.Bevel,
            _ => throw Failure("stroke join", "Unsupported join.")
        };
    }

    internal DrawingConversionException Failure(string stage, string details) =>
        new($"Skia conversion of {_shape} failed at {stage}. {details} Effective device transform {_source.Describe()}.");

    private SKPoint Point(ExactBinary x, ExactBinary y, string? family = null)
    {
        ExactBinary localX = x - _origin.X;
        ExactBinary localY = y - _origin.Y;
        if (localX.Abs() > LocalLimit || localY.Abs() > LocalLimit)
        {
            throw Failure(Stage("local range"), "A coordinate exceeds the supported native range.");
        }

        float sx = Single(localX, "local coordinate X");
        float sy = Single(localY, "local coordinate Y");
        PathDefinitionIsExact &= (localX - sx).Sign == 0 && (localY - sy).Sign == 0;
        (ExactBinary sourceX, ExactBinary sourceY) = _source.MapPoint(x, y);
        (ExactBinary nativeX, ExactBinary nativeY) = _native.MapPoint(sx, sy);
        if (nativeX.Abs() > DeviceLimit || nativeY.Abs() > DeviceLimit)
        {
            throw Failure(Stage("device range"), "A mapped coordinate exceeds the supported native range.");
        }

        _positionError = ExactBinary.Max(_positionError, (sourceX - nativeX).Abs() + (sourceY - nativeY).Abs());
        if (_positionError + _shapeError > NumericalBudget)
        {
            throw Failure(Stage("position"), FormattableString.Invariant(
                $"({x.ToDouble():R}, {y.ToDouble():R}) narrows to local ({sx:R}, {sy:R}) with cumulative bound {ErrorBound:R} px over {NumericalBudget} px."));
        }

        return new(sx, sy);

        string Stage(string stage) => family is null ? stage : $"{family} {stage}";
    }

    private ExactBinary DeviceDistance(Point2D first, Point2D second)
    {
        (ExactBinary x, ExactBinary y) = _source.MapVector((ExactBinary)first.X - second.X, (ExactBinary)first.Y - second.Y);
        return x.Abs() + y.Abs();
    }

    private static ExactBinary ColumnError(ExactBinary a, ExactBinary b, ExactBinary c, ExactBinary d,
        ExactBinary source, ExactBinary native) => (a * source - c * native).Abs() + (b * source - d * native).Abs();

    private void RequireBudget(string stage, ExactBinary additional = default)
    {
        ExactBinary error = _positionError + _shapeError + additional;
        if (error > NumericalBudget)
        {
            throw Failure(stage, FormattableString.Invariant($"Bound {error.ToDouble():R} px exceeds {NumericalBudget} px."));
        }
    }

    private float PositiveSingle(double value, string stage)
    {
        float narrowed = Single(value, stage);
        if (!(narrowed > 0))
        {
            throw Failure(stage, FormattableString.Invariant($"Positive value {value:R} collapses to zero."));
        }

        return narrowed;
    }

    private float Single(ExactBinary value, string stage)
    {
        float narrowed = (float)value.ToDouble();
        if (!float.IsFinite(narrowed))
        {
            throw Failure(stage, FormattableString.Invariant($"Value {value.ToDouble():R} exceeds the finite native range."));
        }

        return narrowed;
    }
}
