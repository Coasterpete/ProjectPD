using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using PD.Controls;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Designer;

internal static class DesignResourceSemantics
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Members = new();

    internal static bool Equal(DesignResource first, DesignResource second) =>
        ReferenceEquals(first, second) || first.Id == second.Id && first.Name == second.Name && first.Kind == second.Kind &&
        first.OriginalSvg.AsSpan().SequenceEqual(second.OriginalSvg.AsSpan()) && EqualValue(first.Value, second.Value, 0);

    internal static IEnumerable<string> AssetHashes(DesignResource entry)
    {
        if (!entry.OriginalSvg.IsDefaultOrEmpty) { yield return Hash(entry.OriginalSvg.AsSpan()); }
        if (AssetHash(entry.Value) is { } value) { yield return value; }
    }

    internal static string? AssetHash(DesignValue value) => value.LiteralValue switch
    {
        RasterImage image when !image.EncodedSource.IsEmpty => Hash(image.EncodedSource),
        FontFace face => face.Id.Sha256.ToLowerInvariant(),
        FontDescription { Face: { } face } => face.Id.Sha256.ToLowerInvariant(),
        TextFormat { Font.Face: { } face } => face.Id.Sha256.ToLowerInvariant(),
        DesignTypography { Font: { } font } => AssetHash(font),
        DesignFont { Face: { } face } => AssetHash(face),
        _ => null
    };

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static bool EqualValue(object? first, object? second, int depth)
    {
        if (ReferenceEquals(first, second)) { return true; }
        if (depth > 96 || first is null || second is null || first.GetType() != second.GetType()) { return false; }
        var type = first.GetType();
        switch (first, second)
        {
            case (double a, double b): return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
            case (RasterImage a, RasterImage b):
                return !a.EncodedSource.IsEmpty && a.EncodedSource.SequenceEqual(b.EncodedSource);
            case (FontFace a, FontFace b): return a.Id == b.Id;
            case (DesignValue a, DesignValue b):
                return a.LiteralType is { } literal ? literal == b.LiteralType && EqualValue(a.LiteralValue, b.LiteralValue, depth + 1) : a == b;
            case (ColorRgba32 a, ColorRgba32 b): return a == b;
            case (EasingFunction { Kind: EasingKind.Custom }, _): return false;
        }

        if (first is IEnumerable aSequence && second is IEnumerable bSequence && first is not string)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            {
                var isDefault = type.GetProperty(nameof(ImmutableArray<int>.IsDefault))!;
                if ((bool)isDefault.GetValue(first)! || (bool)isDefault.GetValue(second)!) { return false; }
            }
            return aSequence.Cast<object?>().SequenceEqual(bSequence.Cast<object?>(), new MemberComparer(depth + 1));
        }

        if (!HasAuthoredMembers(type)) { return first.Equals(second); }
        var fields = Members.GetOrAdd(type, static current => current.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod is not null).ToArray());
        foreach (var field in fields)
        {
            if (!EqualValue(field.GetValue(first), field.GetValue(second), depth + 1)) { return false; }
        }
        return true;
    }

    private static bool HasAuthoredMembers(Type type) =>
        type.Assembly == typeof(DesignResource).Assembly && type.Name.StartsWith("Design", StringComparison.Ordinal) ||
        type.Assembly == typeof(Point2D).Assembly && type.Namespace == typeof(Point2D).Namespace ||
        type.Assembly == typeof(VectorAsset).Assembly &&
            (typeof(VectorNode).IsAssignableFrom(type) || typeof(VectorGeometry).IsAssignableFrom(type) ||
                type == typeof(VectorAsset) || type == typeof(VectorPaint) || type == typeof(VectorClip) ||
                typeof(DrawingBrush).IsAssignableFrom(type) || type == typeof(GradientStop) || type == typeof(StrokeStyle) ||
                type == typeof(FontDescription) || type == typeof(FontStyle) || type == typeof(TextFormat)) ||
        type == typeof(PlotViewport) || type == typeof(TimelineKey) || type == typeof(TimelineRegion) || type == typeof(Thickness);

    private sealed class MemberComparer(int depth) : IEqualityComparer<object?>
    {
        public new bool Equals(object? x, object? y) => EqualValue(x, y, depth);
        public int GetHashCode(object? obj) => 0;
    }
}
