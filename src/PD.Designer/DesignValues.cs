using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Designer;

internal sealed class DesignRejection(string message) : Exception(message);

internal static class DesignValues
{
    private static readonly HashSet<Type> SupportedTypes =
    [
        typeof(string), typeof(bool), typeof(sbyte), typeof(byte), typeof(short), typeof(ushort),
        typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(double),
        typeof(ColorRgba32), typeof(DrawingBrush), typeof(SolidBrush), typeof(LinearGradientBrush),
        typeof(RadialGradientBrush), typeof(TextFormat), typeof(RasterImage), typeof(VectorAsset),
        typeof(Thickness), typeof(Affine2D), typeof(Point2D), typeof(Vector2D), typeof(Size2D),
        typeof(Rect2D), typeof(Path2D), typeof(Curve2D), typeof(WindowSize), typeof(GridTrack), typeof(SplitDefinition),
        typeof(ImmutableArray<GridTrack>), typeof(ImmutableArray<SelectionItem>),
        typeof(ImmutableArray<string>), typeof(ControlTemplate), typeof(ControlIcon), typeof(FontFace), typeof(FontDescription),
        typeof(TimeSpan), typeof(GridAppearance), typeof(NumericPresentation), typeof(PlotPresentationOptions), typeof(FunctionDefinition)
    ];

    internal static readonly DesignSlotDescriptor WindowSlot = new(
        "content", DesignLayoutKind.Single, 1, [], (_, _) => { });

    internal static readonly ImmutableArray<DesignSlotPropertyDescriptor> WindowProperties =
    [
        new("title", "Title", typeof(string), ""),
        new("chrome", "Chrome", typeof(WindowChromeMode), WindowChromeMode.Standard),
        new("resizable", "Resizable", typeof(bool), true),
        new("minimum-client-size", "Minimum client size", typeof(WindowSize?), null),
        new("maximum-client-size", "Maximum client size", typeof(WindowSize?), null)
    ];

    private static readonly HashSet<string> ReservedNames = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class",
        "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event",
        "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if",
        "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null",
        "object", "operator", "out", "override", "params", "private", "protected", "public", "readonly",
        "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct",
        "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while", "__arglist", "__makeref", "__reftype", "__refvalue",
        "InitializeComponent", "CreateWindow", "CreateContent", "CreateWindowOptions", "ConnectWindowEvents", "ConnectApplication",
        "Window", "Content", "Resources",
        "Equals", "GetHashCode", "GetType", "MemberwiseClone", "ReferenceEquals", "ToString", "Finalize"
    };

    internal static string IdentifierError(string? text)
    {
        string value = text ?? "";
        var reason = value.Length == 0 ? "A C# name is required." :
            ReservedNames.Contains(value) || value.StartsWith("__", StringComparison.Ordinal) ? $"'{value}' is reserved." :
            char.IsDigit(value[0]) ? "A C# name cannot start with a digit." :
            "Use a letter or underscore first, then letters, digits or underscores without spaces or punctuation.";
        var suggestion = new StringBuilder();
        bool capitalize = true;
        foreach (char c in value)
        {
            if (!char.IsLetterOrDigit(c)) { capitalize = true; continue; }
            if (suggestion.Length == 0 && char.IsDigit(c)) { suggestion.Append("View"); }
            suggestion.Append(capitalize ? char.ToUpperInvariant(c) : c);
            capitalize = false;
        }
        string name = suggestion.ToString();
        return reason + $" Try '{(IsIdentifier(name) ? name : "MyView")}'.";
    }

    internal static bool IsIdentifier(string value)
    {
        if (value.Length == 0 || ReservedNames.Contains(value) || value.StartsWith("__", StringComparison.Ordinal) ||
            !value.IsNormalized(NormalizationForm.FormC)) { return false; }

        bool first = true;
        foreach (Rune rune in value.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            bool letter = category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
                or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
                or UnicodeCategory.LetterNumber;
            bool continuation = category is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.ConnectorPunctuation;
            if (!letter && rune.Value != '_' && (first || !continuation)) { return false; }
            first = false;
        }
        return true;
    }

    internal static bool Supports(Type? type)
    {
        if (type is null) { return false; }
        Type raw = Nullable.GetUnderlyingType(type) ?? type;
        return raw.IsEnum || SupportedTypes.Contains(raw);
    }

    internal static bool Accepts(Type type, object? value)
    {
        Type raw = Nullable.GetUnderlyingType(type) ?? type;
        return value is null ? !type.IsValueType || raw != type : raw.IsInstanceOfType(value);
    }

    internal static object? ReadLiteral(DesignValue value)
    {
        Type? type = value.LiteralType;
        object? literal = value.LiteralValue;
        if (type is null || !Supports(type) || !Accepts(type, literal) || literal switch
            {
                DrawingBrush brush => !SupportedTypes.Contains(brush.GetType()),
                double number => !double.IsFinite(number),
                Enum choice => !Enum.IsDefined(choice.GetType(), choice) && !choice.GetType().IsDefined(typeof(FlagsAttribute), false),
                ImmutableArray<GridTrack> tracks => tracks.IsDefault,
                ImmutableArray<SelectionItem> items => items.IsDefault || items.Any(item => item?.Text is null),
                GridAppearance grid => !grid.IsValid,
                NumericPresentation number => !number.IsValid,
                PlotPresentationOptions plot => !plot.IsValid,
                _ => false
            })
        {
            throw new DesignRejection("The authored value is not a supported immutable literal.");
        }
        return literal;
    }

    internal static object? Resolve(
        DesignValue value, Type expected, ImmutableDictionary<string, DesignValue> resources)
    {
        if (value is DesignResourceReference reference)
        {
            if (string.IsNullOrWhiteSpace(reference.Key) || !resources.TryGetValue(reference.Key, out var target))
            {
                throw new DesignRejection($"Resource '{reference.Key}' does not exist.");
            }
            value = target;
        }
        object? literal = ReadLiteral(value);
        Type raw = Nullable.GetUnderlyingType(expected) ?? expected;
        Type stored = Nullable.GetUnderlyingType(value.LiteralType!) ?? value.LiteralType!;
        if (!raw.IsAssignableFrom(stored) || !Accepts(expected, literal))
        {
            throw new DesignRejection($"The authored value must be {expected.Name}.");
        }
        return literal;
    }

    internal static DesignValue Box(Type type, object? value)
    {
        if (!Supports(type) || !Accepts(type, value))
        {
            throw new DesignRejection($"The authored value must be {type.Name}.");
        }
        return (DesignValue)Activator.CreateInstance(typeof(DesignLiteral<>).MakeGenericType(type), [value])!;
    }

    internal static bool Equal(DesignValue? first, DesignValue? second)
    {
        if (Equals(first, second)) { return true; }
        if (first?.LiteralType is null || first.LiteralType != second?.LiteralType) { return false; }
        return (first.LiteralValue, second.LiteralValue) switch
        {
            (ImmutableArray<GridTrack> a, ImmutableArray<GridTrack> b) =>
                !a.IsDefault && !b.IsDefault && a.AsSpan().SequenceEqual(b.AsSpan()),
            (ImmutableArray<SelectionItem> a, ImmutableArray<SelectionItem> b) =>
                !a.IsDefault && !b.IsDefault && a.AsSpan().SequenceEqual(b.AsSpan()),
            _ => false
        };
    }

    internal static T Read<T>(ImmutableDictionary<string, DesignValue> properties, string id,
        ImmutableDictionary<string, DesignValue> resources, T defaultValue) =>
        properties.TryGetValue(id, out var value) ? (T)Resolve(value, typeof(T), resources)! : defaultValue;

    /// <summary>Formats a value for display with the invariant culture; doubles use the shortest round-trip form.</summary>
    internal static string Display(object? value) => value switch
    {
        null => "",
        IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };
}
