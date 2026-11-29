using System.Globalization;
using PD.Geometry;

namespace PD.Rendering.Vector;

internal ref struct SvgNumbers
{
    private readonly ReadOnlySpan<char> _source;
    private int _next;

    internal SvgNumbers(ReadOnlySpan<char> source) => _source = source;

    internal char Peek
    {
        get
        {
            Space();
            return _next < _source.Length ? _source[_next] : '\0';
        }
    }

    internal bool Consume(char value)
    {
        if (Peek != value) { return false; }
        _next++;
        return true;
    }

    internal char Character()
    {
        char value = Peek;
        if (value == '\0') { throw Invalid("Unexpected end of SVG data."); }
        _next++;
        return value;
    }

    internal string Name()
    {
        Space();
        int start = _next;
        while (_next < _source.Length && char.IsAsciiLetter(_source[_next])) { _next++; }
        if (_next == start) { throw Invalid("Expected an SVG name."); }
        return _source[start.._next].ToString();
    }

    internal double Number(bool separator = false)
    {
        if (separator) { Consume(','); }
        Space();
        int start = _next;
        if (At('+') || At('-')) { _next++; }
        int digits = ReadDigits();
        if (At('.'))
        {
            _next++;
            digits += ReadDigits();
        }
        if (digits == 0) { throw Invalid("Expected an SVG number."); }
        if (At('e') || At('E'))
        {
            _next++;
            if (At('+') || At('-')) { _next++; }
            if (ReadDigits() == 0) { throw Invalid("Invalid SVG exponent."); }
        }
        if (_next - start > 96 || !double.TryParse(_source[start.._next], NumberStyles.Float,
            CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
        {
            throw Invalid("SVG number exceeds the supported numeric range.");
        }
        return value;
    }

    internal bool Flag()
    {
        Consume(',');
        return Character() switch
        {
            '0' => false,
            '1' => true,
            _ => throw Invalid("An elliptical arc flag must be 0 or 1.")
        };
    }

    internal void End()
    {
        if (Peek != '\0') { throw Invalid("Unexpected SVG data."); }
    }

    internal static double Scalar(string value, bool allowPixels = false)
    {
        ReadOnlySpan<char> token = value.AsSpan().Trim();
        if (allowPixels && token.EndsWith("px", StringComparison.Ordinal)) { token = token[..^2]; }
        var input = new SvgNumbers(token);
        double result = input.Number();
        input.End();
        return result;
    }

    internal static double Fraction(string value)
    {
        string token = value.Trim();
        return token.EndsWith('%') ? Scalar(token[..^1]) / 100 : Scalar(token);
    }

    internal static AssetException Invalid(string message) => new(AssetFailure.InvalidData, message);

    internal static AssetException Unsupported(string feature) =>
        new(AssetFailure.UnsupportedFeature, $"Unsupported SVG feature: {feature}.");

    private int ReadDigits()
    {
        int start = _next;
        while (_next < _source.Length && char.IsAsciiDigit(_source[_next])) { _next++; }
        return _next - start;
    }

    private bool At(char value) => _next < _source.Length && _source[_next] == value;

    private void Space()
    {
        while (_next < _source.Length && _source[_next] is ' ' or '\t' or '\r' or '\n') { _next++; }
    }
}

internal static class SvgGeometryReader
{
    internal static Affine2D Transform(string? source)
    {
        if (source is null) { return Affine2D.Identity; }
        var input = new SvgNumbers(source);
        Affine2D result = Affine2D.Identity;
        Span<double> args = stackalloc double[6];
        int operations = 0;
        while (input.Peek != '\0')
        {
            if (++operations > 256) { throw VectorAsset.Limit("transform operations"); }
            string name = input.Name();
            if (!input.Consume('(')) { throw SvgNumbers.Invalid("Expected an SVG transform argument list."); }
            int count = 0;
            while (!input.Consume(')'))
            {
                if (count == args.Length) { throw SvgNumbers.Invalid("Too many SVG transform arguments."); }
                args[count] = input.Number(count > 0);
                count++;
            }

            Affine2D transform = (name, count) switch
            {
                ("matrix", 6) => new(args[0], args[2], args[1], args[3], args[4], args[5]),
                ("translate", 1 or 2) => Affine2D.CreateTranslation(args[0], count == 1 ? 0 : args[1]),
                ("scale", 1 or 2) => Affine2D.CreateScale(args[0], count == 1 ? args[0] : args[1]),
                ("rotate", 1) => Rotation(args[0]),
                ("rotate", 3) => Affine2D.CreateTranslation(-args[1], -args[2]).Then(Rotation(args[0]))
                    .Then(Affine2D.CreateTranslation(args[1], args[2])),
                ("skewX", 1) => new(1, Math.Tan(args[0] * Math.PI / 180), 0, 1, 0, 0),
                ("skewY", 1) => new(1, 0, Math.Tan(args[0] * Math.PI / 180), 1, 0, 0),
                _ => throw SvgNumbers.Unsupported($"transform {name} with {count} arguments")
            };
            result = transform.Then(result);
            if (input.Consume(',') && input.Peek == '\0') { throw SvgNumbers.Invalid("Trailing SVG transform delimiter."); }
        }
        return result;

        static Affine2D Rotation(double angle)
        {
            (double sine, double cosine) = double.SinCosPi(Math.IEEERemainder(angle, 360) / 180);
            return new(cosine, -sine, sine, cosine, 0, 0);
        }
    }

    internal static Path2D Points(string source, bool close, FillRule rule, ref int operations)
    {
        var input = new SvgNumbers(source);
        if (input.Peek == '\0') { return new([], rule); }
        Count(ref operations);
        Point2D start = Point(ref input, false, default);
        var lines = new List<PathSegment2D>();
        while (input.Peek != '\0')
        {
            Count(ref operations);
            lines.Add(new LinePathSegment2D(Point(ref input, true, default)));
        }
        return new([new(start, lines.ToArray(), close)], rule);
    }

    internal static Path2D Path(string source, FillRule rule, ref int operations)
    {
        var input = new SvgNumbers(source);
        var contours = new List<PathContour2D>();
        var segments = new List<PathSegment2D>();
        Point2D cursor = default, first = default, previousControl = default;
        char currentCommand = '\0', previousCommand = '\0';
        bool open = false, hasMove = false;
        while (input.Peek != '\0')
        {
            Count(ref operations);
            bool explicitCommand = char.IsAsciiLetter(input.Peek);
            if (explicitCommand) { currentCommand = input.Character(); }
            bool relative = char.IsAsciiLetterLower(currentCommand);
            char verb = char.ToUpperInvariant(currentCommand);
            if (!hasMove && verb != 'M') { throw SvgNumbers.Invalid("An SVG path must begin with a move."); }
            Point2D origin = relative ? cursor : default;
            if (verb == 'M')
            {
                if (open) { Flush(false); }
                cursor = Point(ref input, !explicitCommand, origin);
                first = cursor;
                open = hasMove = true;
                currentCommand = relative ? 'l' : 'L';
            }
            else if (verb == 'Z')
            {
                if (open) { Flush(true); }
                cursor = first;
                currentCommand = '\0';
            }
            else
            {
                if (!open) { first = cursor; open = true; }
                PathSegment2D? segment;
                switch (verb)
                {
                    case 'L':
                        segment = new LinePathSegment2D(Point(ref input, !explicitCommand, origin));
                        break;
                    case 'H':
                        segment = new LinePathSegment2D(new(input.Number(!explicitCommand) + origin.X, cursor.Y));
                        break;
                    case 'V':
                        segment = new LinePathSegment2D(new(cursor.X, input.Number(!explicitCommand) + origin.Y));
                        break;
                    case 'C':
                    case 'S':
                        Point2D c1 = verb == 'C' ? Point(ref input, !explicitCommand, origin) :
                            previousCommand is 'C' or 'S' ? Reflect(cursor, previousControl) : cursor;
                        Point2D c2 = Point(ref input, verb == 'C' || !explicitCommand, origin);
                        segment = new CubicBezierSegment2D(c1, c2, Point(ref input, true, origin));
                        previousControl = c2;
                        break;
                    case 'Q':
                    case 'T':
                        Point2D q = verb == 'Q' ? Point(ref input, !explicitCommand, origin) :
                            previousCommand is 'Q' or 'T' ? Reflect(cursor, previousControl) : cursor;
                        segment = new QuadraticBezierSegment2D(q, Point(ref input, verb == 'Q' || !explicitCommand, origin));
                        previousControl = q;
                        break;
                    case 'A':
                        double rx = input.Number(!explicitCommand), ry = input.Number(true);
                        double rotation = Math.IEEERemainder(input.Number(true), 360) / 360;
                        bool large = input.Flag(), sweep = input.Flag();
                        Point2D end = Point(ref input, true, origin);
                        if (rx < 0 || ry < 0) { throw SvgNumbers.Invalid("An elliptical arc radius cannot be negative."); }
                        segment = cursor == end ? null : rx == 0 || ry == 0
                            ? new LinePathSegment2D(end) : new EllipticalArcSegment2D(end, rx, ry, rotation, large, sweep);
                        break;
                    default:
                        throw SvgNumbers.Invalid("Unknown SVG path command.");
                }

                if (segment is not null)
                {
                    segments.Add(segment);
                    cursor = segment.End;
                }
            }
            previousCommand = verb;
        }
        if (open) { Flush(false); }
        return new(contours.ToArray(), rule);

        void Flush(bool close)
        {
            contours.Add(new(first, segments.ToArray(), close));
            segments.Clear();
            open = false;
        }
    }

    private static Point2D Point(ref SvgNumbers input, bool separator, Point2D offset) =>
        new(input.Number(separator) + offset.X, input.Number(true) + offset.Y);

    private static Point2D Reflect(Point2D location, Point2D control) => location + (location - control);

    internal static void Count(ref int operations)
    {
        if (++operations > VectorAsset.MaximumSegments) { throw VectorAsset.Limit("path segments"); }
    }
}
