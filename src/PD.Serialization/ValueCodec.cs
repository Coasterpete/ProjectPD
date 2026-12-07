using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PD.Controls;
using PD.Designer;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using QuantumDynamix.Mathematics;

namespace PD.Serialization;

internal sealed partial class ValueCodec(BinaryAssets binary, bool advanced = false, bool phaseB = false, bool phaseC = false, bool phaseD = false,
    bool phaseE = false, bool phaseF = false)
{
    private sealed record Field(string Name, PropertyInfo Property, bool Optional = false);
    private sealed record Shape(Type Type, string Tag, Field[] Fields,
        Func<object?[], object> Read, Func<string[], object?[], string>? Construct = null);

    private static readonly Dictionary<Type, Shape> Shapes = CreateShapes(false);
    private static readonly Dictionary<Type, Shape> PhaseCShapes = CreateShapes(true);
    private static readonly Dictionary<Type, Shape> PhaseDShapes = CreateShapes(true, phaseD: true);
    private static readonly Dictionary<Type, Shape> PhaseEShapes = CreateShapes(true, phaseD: true, phaseE: true);
    private static readonly Dictionary<Type, Shape> PhaseFShapes = CreateShapes(true, phaseD: true, phaseE: true, phaseF: true);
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
        [typeof(PlotStrokeWidthMode)] = "enum:plot-stroke-width",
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
        [typeof(TimelineInterpolation)] = "design-timeline-interpolation",
        [typeof(BindingMode)] = "phase-binding-mode", [typeof(BindingUpdateTrigger)] = "phase-update-trigger",
        [typeof(ShortcutKeyKind)] = "phase-shortcut-key-kind", [typeof(Key)] = "phase-key",
        [typeof(KeyModifiers)] = "phase-key-modifiers", [typeof(TransitionTriggers)] = "phase-transition-triggers",
        [typeof(WindowCaptionAction)] = "phase-caption-action", [typeof(WindowStartupPlacement)] = "phase-window-placement",
        [typeof(WindowChromeHitRole)] = "phase-chrome-role", [typeof(MenuItemKind)] = "phase-menu-kind",
        [typeof(DockRole)] = "phase-dock-role", [typeof(GridResizeAxis)] = "phase-grid-resize-axis",
        [typeof(TimeSpan)] = "phase-duration", [typeof(GridPattern)] = "v5-grid-pattern",
        [typeof(NumericNotation)] = "v5-numeric-notation",
        [typeof(FunctionKind)] = "v7-function-kind", [typeof(FunctionApproach)] = "v7-function-approach",
        [typeof(FunctionPickerCategory)] = "v7-function-picker-category"
    };

    private static readonly Dictionary<string, Type> Types = Tags.Concat(PhaseCShapes.Values.Select(
        shape => new KeyValuePair<Type, string>(shape.Type, shape.Tag))).ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    private int _entries;

    internal string Tag(Type type, string path)
    {
        if (Nullable.GetUnderlyingType(type) is { } raw) { return "nullable:" + Tag(raw, path); }
        string tag = Tags.TryGetValue(type, out var known) ? known :
            PhaseCShapes.TryGetValue(type, out var shape) ? shape.Tag : throw Unsupported(path, type.Name);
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
        if (type == typeof(TransitionTriggers)) { return (TransitionTriggers)json.GetInt32(); }
        if (type == typeof(KeyModifiers)) { return (KeyModifiers)json.GetInt32(); }
        if (type == typeof(TimeSpan)) { return TimeSpan.FromTicks(json.GetInt64()); }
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
        string fields = string.Join(' ', shape.Fields.Select(field => field.Optional ? field.Name + "?" : field.Name));
        var obj = new ObjectFields(json, path, variant ? "kind " + fields : fields);
        return shape.Read(shape.Fields.Select(f => f.Optional && !obj.Contains(f.Name) ? null :
            Read(f.Property.PropertyType, obj[f.Name], $"{path}.{f.Name}")).ToArray());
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
            case TransitionTriggers triggers: json.WriteNumberValue((int)triggers); return;
            case KeyModifiers modifiers: json.WriteNumberValue((int)modifiers); return;
            case TimeSpan duration: json.WriteNumberValue(duration.Ticks); return;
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
            var fieldValue = field.Property.GetValue(value);
            if (field.Optional && fieldValue is null) { continue; }
            json.WritePropertyName(field.Name);
            Write(json, field.Property.PropertyType, fieldValue, $"{path}.{field.Name}");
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
            case TransitionTriggers triggers: return $"({TypeName(type)}){(int)triggers}";
            case KeyModifiers modifiers: return $"({TypeName(type)}){(int)modifiers}";
            case TimeSpan duration: return $"global::System.TimeSpan.FromTicks({duration.Ticks}L)";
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
        var shape = value is FontDescription { Variations.IsEmpty: false } or TextFormat { Tracking: not 0 } or
            SharedRegionBoundary or SharedRegionJoin or FontVariation
            ? PhaseCShapes[value.GetType()] : ShapeFor(value.GetType(), path);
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
        if (!phaseB && tag.StartsWith("phase-", StringComparison.Ordinal)) { throw Unsupported(path, tag); }
        if (!phaseC && tag.StartsWith("v4-", StringComparison.Ordinal)) { throw Unsupported(path, tag); }
        if (!phaseD && tag.StartsWith("v5-", StringComparison.Ordinal)) { throw Unsupported(path, tag); }
        if (!phaseE && tag.StartsWith("v6-", StringComparison.Ordinal)) { throw Unsupported(path, tag); }
        if (!phaseF && tag.StartsWith("v7-", StringComparison.Ordinal)) { throw Unsupported(path, tag); }
    }

    private static string EnumName(Enum value, string path) =>
        Tags.ContainsKey(value.GetType()) && Enum.GetName(value.GetType(), value) is { } name ?
            name : throw Unsupported(path, value.GetType().Name + " member");

    private static double Finite(double value, string path) => double.IsFinite(value) ? value :
        throw FormatRules.Fail("PD1005", path, "A binary64 value must be finite.");

    private Shape ShapeFor(Type type, string path)
    {
        if (!(phaseF ? PhaseFShapes : phaseC && phaseD && phaseE ? PhaseEShapes : phaseC && phaseD ? PhaseDShapes : phaseC ? PhaseCShapes : Shapes)
            .TryGetValue(type, out var shape))
        {
            throw Unsupported(path, type.Name);
        }
        if (shape.Tag.StartsWith("v5-", StringComparison.Ordinal) || shape.Tag.StartsWith("v6-", StringComparison.Ordinal) ||
            shape.Tag.StartsWith("v7-", StringComparison.Ordinal))
        {
            CheckVersion(shape.Tag, path);
        }
        return shape;
    }

    internal static bool UsesVersion7(object? value, int depth = 0)
    {
        if (depth > 64) { throw FormatRules.Fail("PD1006", "$", "The scalar definition is too deeply nested."); }
        return value switch
        {
            DesignValue authored => UsesVersion7(authored.LiteralValue, depth + 1),
            FunctionDefinition or FunctionPickerCategory or DesignScalarFunction.Mathematical or DesignScalarFunction.Resource => true,
            DesignFormFeatures features => features.Transitions.Any(transition =>
                transition.Function is not null || UsesVersion7(transition.Options.Easing, depth + 1)) ||
                features.Bindings.Any(binding => UsesVersion7(binding.FallbackValue, depth + 1) ||
                    UsesVersion7(binding.NullValue, depth + 1) || UsesVersion7(binding.SampleValue, depth + 1)) ||
                features.Commands.Any(command => UsesVersion7(command.Parameter, depth + 1)) ||
                features.Shortcuts.Any(shortcut => UsesVersion7(shortcut.Parameter, depth + 1)) ||
                features.Inspections.Any(inspection => inspection.SampleRows.Any(row => UsesVersion7(row.SampleValue, depth + 1))),
            EasingFunction easing => easing.Kind >= EasingKind.Exponential,
            DesignStyle style => style.Setters.Any(setter => UsesVersion7(setter.Value, depth + 1)),
            DesignGraph graph => UsesVersion7(graph.SharedRegions, depth + 1) ||
                graph.Series.OfType<DesignGraphSeries.Scalar>().Any(series => UsesVersion7(series.Function, depth + 1)),
            DesignTimeline timeline => timeline.Channels.Any(channel => channel.Functions is not null ||
                channel.Keys.Any(key => UsesVersion7(key.Easing, depth + 1))) ||
                UsesVersion7(timeline.SharedRegions, depth + 1),
            DesignSharedRegions shared => shared.Channels.Any(channel => channel.Functions.Any(function => UsesVersion7(function, depth + 1))),
            DesignScalarFunction.Segment segment => UsesVersion7(segment.Function, depth + 1),
            DesignScalarFunction.Restriction restriction => UsesVersion7(restriction.Function, depth + 1),
            DesignScalarFunction.Remap map => UsesVersion7(map.Function, depth + 1),
            DesignScalarFunction.Piecewise pieces => pieces.Segments.Any(piece => UsesVersion7(piece, depth + 1)),
            DesignScalarFunction.Easing easing => UsesVersion7(easing.Value, depth + 1),
            DesignScalarFunction.Keyframes keys => UsesVersion7(keys.Easing, depth + 1),
            _ => false
        };
    }

    internal static bool UsesVersion5(object? value) => value switch
    {
        GridAppearance or PlotPresentationOptions or NumericPresentation or GridPattern or NumericNotation => true,
        DesignValue authored => authored.LiteralType == typeof(GridAppearance) || authored.LiteralType == typeof(PlotPresentationOptions) ||
            authored.LiteralType == typeof(NumericPresentation) || UsesVersion5(authored.LiteralValue),
        DesignStyle style => style.Setters.Any(setter => UsesVersion5(setter.Value)),
        DesignTheme theme => theme.ReferenceDark.HasValue,
        DesignFormFeatures features => features.Bindings.Any(binding => UsesVersion5(binding.FallbackValue) ||
            UsesVersion5(binding.NullValue) || UsesVersion5(binding.SampleValue)) ||
            features.Commands.Any(command => UsesVersion5(command.Parameter)) ||
            features.Shortcuts.Any(shortcut => UsesVersion5(shortcut.Parameter)) ||
            features.Inspections.Any(inspection => inspection.SampleRows.Any(row => UsesVersion5(row.SampleValue))) ||
            features.Transitions.Any(transition => (transition.Options.Triggers &
                (TransitionTriggers.Focus | TransitionTriggers.Selection | TransitionTriggers.Expanded)) != 0),
        _ => false
    };

    /// <summary>True for authored values that need version 6: plot strokes with a fixed display width.</summary>
    internal static bool UsesVersion6(object? value) => value switch
    {
        DesignValue authored => UsesVersion6(authored.LiteralValue),
        DesignGraph graph => graph.Series.Any(series => Fixed(series.Appearance)) || UsesVersion6(graph.SharedRegions),
        DesignTimeline timeline => timeline.Channels.Any(channel => Fixed(channel.Appearance)) || UsesVersion6(timeline.SharedRegions),
        DesignSharedRegions shared => shared.Channels.Any(channel => Fixed(channel.Appearance)),
        DesignPlotStroke stroke => Fixed(stroke),
        _ => false
    };

    private static bool Fixed(DesignPlotStroke stroke) => stroke.WidthMode != PlotStrokeWidthMode.GraphCoordinates;

    internal static bool UsesVersion4(object? value, int depth = 0)
    {
        if (value is null) { return false; }
        if (depth > FormatRules.MaximumJsonDepth) { throw FormatRules.Limit("$", "typed value depth"); }
        return value switch
        {
            DesignValue authored => UsesVersion4(authored.LiteralValue, depth + 1),
            FontDescription font => !font.Variations.IsEmpty,
            TextFormat text => text.Tracking != 0 || !text.Font.Variations.IsEmpty,
            DesignFont font => !font.Variations.IsEmpty,
            DesignTypography text => text.Tracking != 0 || UsesVersion4(text.Font, depth + 1),
            DesignVectorArtwork art => UsesVersion4(art.Root, depth + 1),
            DesignVectorNode node => !node.IsVisible || node.IsLocked || node.TransformOrigin != default ||
                node is DesignVectorGroup group && group.Children.Any(child => UsesVersion4(child, depth + 1)),
            DesignGraph graph => graph.SharedRegions is not null || graph.View.SharedRegionDisplay is not null || graph.Series.OfType<DesignGraphSeries.Scalar>()
                .Any(series => UsesVersion4(series.Function, depth + 1)),
            DesignTimeline timeline => timeline.SharedRegions is not null || timeline.View.SharedRegionDisplay is not null,
            DesignScalarFunction.Restriction or DesignScalarFunction.Remap => true,
            DesignScalarFunction.Segment segment => UsesVersion4(segment.Function, depth + 1),
            DesignScalarFunction.Piecewise pieces => pieces.Segments.Any(piece => UsesVersion4(piece, depth + 1)),
            DesignStyle style => style.Setters.Any(setter => UsesVersion4(setter.Value, depth + 1)),
            DesignFormFeatures features => features.Bindings.Any(binding => UsesVersion4(binding.FallbackValue, depth + 1) ||
                UsesVersion4(binding.NullValue, depth + 1) || UsesVersion4(binding.SampleValue, depth + 1)) ||
                features.Commands.Any(command => UsesVersion4(command.Parameter, depth + 1)) ||
                features.Shortcuts.Any(shortcut => UsesVersion4(shortcut.Parameter, depth + 1)) ||
                features.Inspections.Any(inspection => inspection.SampleRows.Any(row => UsesVersion4(row.SampleValue, depth + 1))),
            _ => false
        };
    }

    private static DesignAuthoringException Unsupported(string path, string value) =>
        FormatRules.Fail("PD1005", path, $"Unsupported value '{value}'. Use a registered ProjectPD value or asset.");

    private void Count(int count, string path)
    {
        if (count > FormatRules.MaximumGeometryEntries - _entries) { throw FormatRules.Limit(path, "typed value entries"); }
        _entries += count;
    }
}
