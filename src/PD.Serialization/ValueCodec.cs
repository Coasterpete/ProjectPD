using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Themes;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Serialization;

internal sealed partial class ValueCodec(BinaryAssets binary, bool advanced = false)
{
    private sealed record Field(string Name, PropertyInfo Property);
    private sealed record Shape(Type Type, string Tag, Field[] Fields,
        Func<object?[], object> Read, Func<string[], object?[], string>? Construct = null);

    private static readonly Dictionary<Type, Shape> Shapes = CreateShapes();
    private static readonly Dictionary<Type, string> Tags = new()
    {
        [typeof(string)] = "string", [typeof(bool)] = "bool",
        [typeof(sbyte)] = "i8", [typeof(byte)] = "u8", [typeof(short)] = "i16", [typeof(ushort)] = "u16",
        [typeof(int)] = "i32", [typeof(uint)] = "u32", [typeof(long)] = "i64", [typeof(ulong)] = "u64",
        [typeof(double)] = "f64", [typeof(DrawingBrush)] = "brush", [typeof(Curve2D)] = "curve",
        [typeof(RasterImage)] = "raster", [typeof(ImmutableArray<GridTrack>)] = "grid-tracks",
        [typeof(ImmutableArray<SelectionItem>)] = "items",
        [typeof(LayoutAlignment)] = "enum:alignment", [typeof(Orientation)] = "enum:orientation",
        [typeof(Visibility)] = "enum:visibility", [typeof(CursorShape)] = "enum:cursor",
        [typeof(GridUnit)] = "enum:grid-unit", [typeof(DockSide)] = "enum:dock-side",
        [typeof(WindowChromeMode)] = "enum:window-chrome", [typeof(ScrollBarVisibility)] = "enum:scrollbar-visibility",
        [typeof(ImageFilter)] = "enum:image-filter", [typeof(VectorFit)] = "enum:vector-fit",
        [typeof(SplitPane)] = "enum:split-pane", [typeof(StrokeCap)] = "enum:stroke-cap",
        [typeof(StrokeJoin)] = "enum:stroke-join", [typeof(FillRule)] = "enum:fill-rule",
        [typeof(CatmullRomParameterization)] = "enum:catmull-rom-parameterization",
        [typeof(CatmullRomBoundary)] = "enum:catmull-rom-boundary",
        [typeof(VectorGradientInterpolation)] = "enum:vector-gradient-interpolation",
        [typeof(FontStretch)] = "enum:font-stretch", [typeof(FontSlant)] = "enum:font-slant",
        [typeof(TextDirection)] = "enum:text-direction", [typeof(TextAlignment)] = "enum:text-alignment",
        [typeof(TextWrap)] = "enum:text-wrap",
        [typeof(ImmutableArray<string>)] = "design-classes", [typeof(FontFace)] = "design-font-face",
        [typeof(ControlTemplate)] = "design-template", [typeof(ControlIcon)] = "design-icon",
        [typeof(AppearanceSlot)] = "design-appearance-slot", [typeof(AppearanceTarget)] = "design-appearance-target",
        [typeof(AppearanceScale)] = "design-appearance-scale", [typeof(StyleStates)] = "design-style-states",
        [typeof(DesignResourceKind)] = "design-resource-kind", [typeof(EasingKind)] = "design-easing-kind",
        [typeof(EasingDirection)] = "design-easing-direction", [typeof(ScalarBoundary)] = "design-scalar-boundary",
        [typeof(TimelineInterpolation)] = "design-timeline-interpolation"
    };

    private static readonly Dictionary<string, Type> Types = Tags.Concat(Shapes.Values.Select(
        shape => new KeyValuePair<Type, string>(shape.Type, shape.Tag))).ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    private int _entries;

    internal string Tag(Type type, string path)
    {
        if (Nullable.GetUnderlyingType(type) is { } raw) { return "nullable:" + Tag(raw, path); }
        string tag = Tags.TryGetValue(type, out var known) ? known :
            Shapes.TryGetValue(type, out var shape) ? shape.Tag : throw Unsupported(path, type.Name);
        CheckVersion(tag, path);
        return tag;
    }

    internal Type ResolveTag(string tag, string path)
    {
        const string nullable = "nullable:";
        CheckVersion(tag.StartsWith(nullable, StringComparison.Ordinal) ? tag[nullable.Length..] : tag, path);
        if (tag.StartsWith(nullable, StringComparison.Ordinal) &&
            Types.TryGetValue(tag[nullable.Length..], out var raw) && raw.IsValueType)
        {
            return typeof(Nullable<>).MakeGenericType(raw);
        }
        return Types.TryGetValue(tag, out var type) ? type : throw Unsupported(path, tag);
    }

    internal object? Read(Type type, JsonElement value, string path)
    {
        try { return ReadValue(type, value, path); }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1005", path, error.GetBaseException().Message, error);
        }
    }

    private object? ReadValue(Type type, JsonElement json, string path)
    {
        if (json.ValueKind == JsonValueKind.Null)
        {
            if (Nullable.GetUnderlyingType(type) is not null || !type.IsValueType) { return null; }
            throw FormatRules.Fail("PD1005", path, $"'{type.Name}' cannot be null.");
        }
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(DesignValue)) { return ReadEnvelope(json, path); }
        if (type == typeof(Guid))
        {
            return Guid.TryParseExact(FormatRules.ReadText(json, path), "D", out Guid id) ? id : throw Unsupported(path, "GUID");
        }
        if (type == typeof(StyleStates)) { return (StyleStates)json.GetInt32(); }
        switch (Type.GetTypeCode(type))
        {
            case TypeCode.String: return FormatRules.ReadText(json, path);
            case TypeCode.Boolean: return json.GetBoolean();
            case TypeCode.Double: return Finite(json.GetDouble(), path);
        }
        if (type.IsEnum)
        {
            string member = FormatRules.ReadText(json, path);
            return Tags.ContainsKey(type) && Enum.IsDefined(type, member) ? Enum.Parse(type, member) : throw Unsupported(path, member);
        }
        if (IsInteger(type))
        {
            return type == typeof(sbyte) ? (object)json.GetSByte() :
                type == typeof(byte) ? (object)json.GetByte() :
                type == typeof(short) ? (object)json.GetInt16() :
                type == typeof(ushort) ? (object)json.GetUInt16() :
                type == typeof(int) ? (object)json.GetInt32() :
                type == typeof(uint) ? (object)json.GetUInt32() :
                type == typeof(long) ? (object)json.GetInt64() : json.GetUInt64();
        }
        if (SequenceType(type) is { } itemType)
        {
            int count = json.GetArrayLength();
            Count(count, path);
            Array items = Array.CreateInstance(itemType, count);
            int index = 0;
            foreach (var item in json.EnumerateArray())
            {
                items.SetValue(Read(itemType, item, $"{path}[{index}]"), index);
                index++;
            }
            return type.GetGenericTypeDefinition() == typeof(ImmutableArray<>)
                ? PackSequence.MakeGenericMethod(itemType).Invoke(null, [items]) : items;
        }
        if (type == typeof(RasterImage)) { return binary.Raster(FormatRules.ReadText(json, path), path); }
        if (type == typeof(FontFace))
        {
            var file = new ObjectFields(json, path, "sha256 faceIndex");
            return binary.Font(file.Text("sha256"), file["faceIndex"].GetInt32(), path);
        }

        bool variant = type.IsAbstract;
        if (variant)
        {
            if (!json.TryGetProperty("kind", out var kind) || !Types.TryGetValue(FormatRules.ReadText(kind, path), out var actual) ||
                !type.IsAssignableFrom(actual))
            {
                throw Unsupported(path, type.Name + " discriminator");
            }
            type = actual;
        }
        var shape = ShapeFor(type, path);
        CheckVersion(shape.Tag, path);
        Count(1, path);
        string fields = string.Join(' ', shape.Fields.Select(field => field.Name));
        var obj = new ObjectFields(json, path, variant ? "kind " + fields : fields);
        return shape.Read(shape.Fields.Select(f => Read(f.Property.PropertyType, obj[f.Name], $"{path}.{f.Name}")).ToArray());
    }

    internal void Write(Utf8JsonWriter json, Type type, object? value, string path)
    {
        if (value is null) { json.WriteNullValue(); return; }
        type = Nullable.GetUnderlyingType(type) ?? type;
        switch (value)
        {
            case DesignValue design: WriteEnvelope(json, design, path); return;
            case Guid id: json.WriteStringValue(id); return;
            case StyleStates states: json.WriteNumberValue((int)states); return;
            case EasingFunction { Kind: EasingKind.Custom }: throw Unsupported(path, "custom easing callback");
            case string str: json.WriteStringValue(FormatRules.CheckText(str, path)); return;
            case bool boolean: json.WriteBooleanValue(boolean); return;
            case double number: json.WriteNumberValue(Finite(number, path)); return;
            case Enum member: json.WriteStringValue(EnumName(member, path)); return;
            case RasterImage raster: json.WriteStringValue(binary.Register(raster, path)); return;
            case FontFace font:
                json.WriteStartObject();
                json.WriteString("sha256", binary.Register(font, path));
                json.WriteNumber("faceIndex", font.Id.FaceIndex);
                json.WriteEndObject();
                return;
        }
        if (IsInteger(type))
        {
            json.WriteRawValue(((IFormattable)value).ToString(null, CultureInfo.InvariantCulture));
            return;
        }
        if (SequenceType(type) is { } itemType)
        {
            json.WriteStartArray();
            int index = 0;
            foreach (object? item in (IEnumerable)value)
            {
                Count(1, path);
                Write(json, itemType, item, $"{path}[{index++}]");
            }
            json.WriteEndArray();
            return;
        }
        var shape = ShapeFor(value.GetType(), path);
        CheckVersion(shape.Tag, path);
        Count(1, path);
        json.WriteStartObject();
        if (type.IsAbstract) { json.WriteString("kind", shape.Tag); }
        foreach (var field in shape.Fields)
        {
            json.WritePropertyName(field.Name);
            Write(json, field.Property.PropertyType, field.Property.GetValue(value), $"{path}.{field.Name}");
        }
        json.WriteEndObject();
    }

    internal Func<object, string?>? SharedExpression { get; set; }

    internal string Source(Type type, object? value, string path, Func<string, int?, string> asset)
    {
        if (value is null) { return "null"; }
        if (SharedExpression?.Invoke(value) is { } shared) { return shared; }
        type = Nullable.GetUnderlyingType(type) ?? type;
        switch (value)
        {
            case string str: return Quote(FormatRules.CheckText(str, path));
            case bool boolean: return boolean ? "true" : "false";
            case Guid id: return $"new global::System.Guid(\"{id:D}\")";
            case StyleStates states: return $"({TypeName(type)}){(int)states}";
            case EasingFunction { Kind: EasingKind.Custom }: throw Unsupported(path, "custom easing callback");
            case double number: return Double(Finite(number, path));
            case Enum member: return TypeName(type) + "." + EnumName(member, path);
            case RasterImage raster: return asset(binary.Register(raster, path), null);
            case FontFace font: return asset(binary.Register(font, path), font.Id.FaceIndex);
        }
        if (IsInteger(type))
        {
            string number = ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture);
            if (type == typeof(int)) { return number; }
            if (type == typeof(long)) { return number + "L"; }
            if (type == typeof(ulong)) { return number + "UL"; }
            if (type == typeof(uint)) { return number + "U"; }
            return $"({TypeName(type)})({number})";
        }
        if (SequenceType(type) is { } itemType)
        {
            var items = new List<string>();
            foreach (object? item in (IEnumerable)value)
            {
                Count(1, path);
                items.Add(Source(itemType, item, path, asset));
            }
            return "[" + string.Join(", ", items) + "]";
        }
        var shape = ShapeFor(value.GetType(), path);
        Count(1, path);
        var values = shape.Fields.Select(field => field.Property.GetValue(value)).ToArray();
        var args = shape.Fields.Select((field, i) => Source(field.Property.PropertyType, values[i], path + "." + field.Name, asset)).ToArray();
        return shape.Construct?.Invoke(args, values) ?? $"new {TypeName(shape.Type)}({string.Join(", ", args)})";
    }

    internal static string TypeName(Type type)
    {
        if (type.IsArray) { return TypeName(type.GetElementType()!) + "[]"; }
        if (Nullable.GetUnderlyingType(type) is { } raw) { return TypeName(raw) + "?"; }
        if (type.IsGenericType)
        {
            return "global::" + type.GetGenericTypeDefinition().FullName!.Split((char)96)[0] +
                "<" + string.Join(", ", type.GetGenericArguments().Select(TypeName)) + ">";
        }
        return "global::" + type.FullName!.Replace('+', '.');
    }

    internal static string Double(double value) => BitConverter.DoubleToInt64Bits(value) == long.MinValue ?
        "-0.0D" : value.ToString("R", CultureInfo.InvariantCulture) + "D";

    internal static string Quote(string str)
    {
        var output = new StringBuilder(str.Length + 2).Append('"');
        foreach (char ch in str)
        {
            output.Append(ch switch
            {
                '"' => "\\\"", '\\' => "\\\\", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
                >= ' ' and <= '~' => ch.ToString(), _ => "\\u" + ((int)ch).ToString("x4", CultureInfo.InvariantCulture)
            });
        }
        return output.Append('"').ToString();
    }

    private static bool IsInteger(Type type) =>
        Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.UInt64 && !type.IsEnum;

    private static Type? SequenceType(Type type) =>
        type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) ||
            type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        ? type.GetGenericArguments()[0] : null;

    private static readonly MethodInfo PackSequence =
        typeof(ValueCodec).GetMethod(nameof(Pack), BindingFlags.Static | BindingFlags.NonPublic)!;

    private static ImmutableArray<T> Pack<T>(T[] items) => ImmutableArray.CreateRange(items);

    internal DesignValue ReadEnvelope(JsonElement json, string path)
    {
        Count(1, path);
        if (json.TryGetProperty("resourceId", out _))
        {
            if (!advanced) { throw Unsupported(path, "version 2 resource reference"); }
            return new DesignResourceIdReference(new ObjectFields(json, path, "resourceId").Guid("resourceId"));
        }
        if (json.TryGetProperty("resource", out _))
        {
            return new DesignResourceReference(new ObjectFields(json, path, "resource").Text("resource"));
        }
        var fields = new ObjectFields(json, path, "type value");
        Type type = ResolveTag(fields.Text("type"), path);
        object? value = Read(type, fields["value"], path + ".value");
        return (DesignValue)Activator.CreateInstance(typeof(DesignLiteral<>).MakeGenericType(type), [value])!;
    }

    internal void WriteEnvelope(Utf8JsonWriter json, DesignValue value, string path)
    {
        Count(1, path);
        json.WriteStartObject();
        if (value is DesignResourceIdReference id)
        {
            if (!advanced) { throw Unsupported(path, "version 2 resource reference"); }
            json.WriteString("resourceId", id.Id);
        }
        else if (value is DesignResourceReference legacy)
        {
            json.WriteString("resource", FormatRules.CheckText(legacy.Key, path));
        }
        else
        {
            Type type = value.LiteralType ?? throw Unsupported(path, "expected a typed value");
            json.WriteString("type", Tag(type, path));
            json.WritePropertyName("value");
            Write(json, type, value.LiteralValue, path + ".value");
        }
        json.WriteEndObject();
    }

    private void CheckVersion(string tag, string path)
    {
        if (!advanced && tag.StartsWith("design-", StringComparison.Ordinal)) { throw Unsupported(path, tag); }
    }

    private static string EnumName(Enum value, string path) =>
        Tags.ContainsKey(value.GetType()) && Enum.GetName(value.GetType(), value) is { } name ?
            name : throw Unsupported(path, value.GetType().Name + " member");

    private static double Finite(double value, string path) => double.IsFinite(value) ? value :
        throw FormatRules.Fail("PD1005", path, "A binary64 value must be finite.");

    private static Shape ShapeFor(Type type, string path) =>
        Shapes.TryGetValue(type, out var shape) ? shape : throw Unsupported(path, type.Name);

    private static DesignAuthoringException Unsupported(string path, string value) =>
        FormatRules.Fail("PD1005", path, $"Unsupported value '{value}'. Use a registered ProjectPD value or asset.");

    private void Count(int count, string path)
    {
        if (count > FormatRules.MaximumGeometryEntries - _entries) { throw FormatRules.Limit(path, "typed value entries"); }
        _entries += count;
    }
}
