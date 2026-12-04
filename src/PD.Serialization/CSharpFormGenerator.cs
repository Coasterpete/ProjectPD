using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Layout;
using PD.Platform;

namespace PD.Serialization.CSharp;

public enum CSharpFormSourceStyle { FullyQualified, Readable }

public sealed record CSharpFormOptions(string Namespace, string? FileStem = null)
{
    public CSharpFormSourceStyle SourceStyle { get; init; }
}
public sealed record CSharpOutputFile(string RelativePath, ImmutableArray<byte> Bytes);
public sealed record CSharpSourceLocation(string RelativePath, int Line);
public sealed record CSharpFormOutput(
    ImmutableArray<CSharpOutputFile> Files,
    ImmutableDictionary<Guid, CSharpSourceLocation> Declarations);

public sealed partial class CSharpFormGenerator(DesignControlRegistry registry)
{
    private static readonly DesignControlRegistry BuiltIn = DesignControlRegistry.CreateApplicationCatalog();
    private readonly DesignControlRegistry _registry = registry?.IsBuiltIn == true ? BuiltIn :
        registry ?? throw new ArgumentNullException(nameof(registry));

    public CSharpFormOutput Generate(DesignDocument document, CSharpFormOptions options)
        => GenerateForm(document, options, null, hosted: false);

    public CSharpFormOutput Generate(DesignDocument document, CSharpFormOptions options, DesignDocument sharedLibrary)
        => GenerateForm(document, options, sharedLibrary ?? throw new ArgumentNullException(nameof(sharedLibrary)), hosted: false);

    internal CSharpFormOutput GenerateForm(DesignDocument document, CSharpFormOptions options,
        DesignDocument? sharedLibrary, bool hosted)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            var namespaceParts = (options.Namespace ?? "").Split('.');
            if (!namespaceParts.All(IsSourceIdentifier))
            {
                throw FormatRules.Fail("PD2001", "$.namespace", "Enter a valid dot-separated C# namespace.");
            }
            // Apply the same structural, value and allocation limits as persistence.
            var codec = new DesignDocumentCodec(_registry);
            if (sharedLibrary is null) { codec.Write(Stream.Null, document); }
            else { codec.Write(Stream.Null, document, DesignDocumentFormatVersion.Automatic, sharedLibrary); }
            string stem = options.FileStem ?? DefaultFileStem(document);
            if (!IsFileStem(stem)) { throw FormatRules.Fail("PD2001", "$.fileStem", "Use a portable Windows-safe file stem."); }

            if (!Enum.IsDefined(options.SourceStyle)) { throw FormatRules.Fail("PD2001", "$.sourceStyle", "Unknown source style."); }
            var scoped = DesignApplicationFeatures.WithLibrary(document, sharedLibrary);
            return new FormEmitter(scoped, _registry, string.Join('.', namespaceParts.Select(Identifier)), stem,
                options.SourceStyle == CSharpFormSourceStyle.Readable, hosted || FormatRules.RequiresVersion3(document),
                sharedLibrary?.ResourceLibrary.Keys.ToImmutableHashSet() ?? []).Emit();
        }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD2002", "$", error.GetBaseException().Message, error);
        }
    }

    internal static bool IsFileStem(string value)
    {
        if (value.Length is < 1 or > 120 || value is "." or ".." ||
            value.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_'))) { return false; }
        string upper = value.ToUpperInvariant();
        return upper is not ("CON" or "PRN" or "AUX" or "NUL") &&
            !(upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) ||
                upper.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(upper[3]));
    }

    internal static string DefaultFileStem(DesignDocument document) => IsFileStem(document.Window.Name)
        ? document.Window.Name : $"Form_{document.Id:N}";

    private static bool IsSourceIdentifier(string value) =>
        DesignValues.IsIdentifier(value) && !value.Any(char.IsSurrogate);

    internal static string Identifier(string value) => IsSourceIdentifier(value) ? "@" + value :
        throw FormatRules.Fail("PD2001", "$.identifier", $"'{value}' cannot be emitted as a C# identifier.");

    internal static CSharpOutputFile TextFile(string path, string text) =>
        new(path, ImmutableArray.CreateRange(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal))));

    private sealed partial class FormEmitter(DesignDocument document, DesignControlRegistry registry, string ns,
        string stem, bool readable, bool hosted, ImmutableHashSet<Guid> sharedResources)
    {
        private readonly BinaryAssets _binary = new();
        private readonly Dictionary<(string Hash, int? Face), string> _assetLocals = [];
        private readonly SortedDictionary<string, string> _resourceLocals = new(StringComparer.Ordinal);
        private readonly List<ElementMapping> _elements = [];
        private readonly Dictionary<Guid, ElementMapping> _byId = [];
        private readonly ImmutableDictionary<Guid, CSharpSourceLocation>.Builder _locations =
            ImmutableDictionary.CreateBuilder<Guid, CSharpSourceLocation>();
        private readonly SourceWriter _source = new();
        private int _locals;
        private string SourcePath => stem + ".g.cs";
        private string AssetDirectory => $"_pd/{document.Id:N}";
        private string AssetPrefix => $"ProjectPD.Generated.{document.Id:N}.";

        private sealed record ElementMapping(DesignElement Element, DesignControlDescriptor Descriptor,
            DesignSlotDescriptor Slot, string Variable);

        internal CSharpFormOutput Emit()
        {
            if (document.Window.Content is { } content) { Collect(content, DesignValues.WindowSlot); }
            var values = new ValueCodec(_binary, advanced: FormatRules.RequiresVersion2(document) || hosted, phaseB: hosted, phaseD: true);
            PrepareLibrary(values);
            var initialization = new SourceWriter();
            var subscriptions = new SourceWriter();
            string className = Identifier(document.Window.Name);
            var declarationLines = new Dictionary<Guid, int>();

            foreach (var item in _elements)
            {
                var element = item.Element;
                string target = item.Variable;
                string declaration = element.Name is null && !hosted ? $"var {target}" : target;
                declarationLines.Add(element.Id, initialization.NextLine);
                initialization.Line($"{declaration} = new {ValueCodec.TypeName(item.Descriptor.RuntimeType)}();");
                if (element.PlotResourceId is Guid plot) { EmitPlot(initialization, target, plot, values); }
                EmitProperties(initialization, item, values);
                if (hosted) { EmitTree(initialization, item, values); }
                foreach (var entry in element.EventHandlers.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    if (!item.Descriptor.Events.Any(descriptor => descriptor.Id == entry.Key))
                    {
                        throw Mapping(element.Id, entry.Key);
                    }
                    subscriptions.Line(EventConnection(target, entry.Key, Identifier(entry.Value), element.Id));
                }
            }
            // Complete each subtree before its parent attaches it, as designer realization does.
            Attach(document.Window.Content, initialization, values);
            if (document.ThemeId is Guid theme)
            {
                initialization.Line($"global::PD.Themes.Styling.SetTheme(__root, {LibraryExpression(theme, values)});");
            }
            initialization.Line(document.Window.Content is { } root
                ? $"__root.Content = {_byId[root.Id].Variable};" : "__root.Content = null;");

            // Resource expressions can register assets. Generate them before writing asset declarations.
            var application = new SourceWriter();
            if (hosted) { EmitApplicationConnections(application, values); }
            var resources = new SourceWriter();
            foreach (var entry in _resourceLocals)
            {
                var literal = document.Resources[entry.Key];
                Type type = literal.LiteralType!;
                // Reference values may explicitly be null.
                string declared = ValueCodec.TypeName(type) + (!type.IsValueType && literal.LiteralValue is null ? "?" : "");
                resources.Line($"{declared} {entry.Value} = {values.Source(type, literal.LiteralValue, "$.resources." + entry.Key, Asset)};");
            }

            _source.Line("// <auto-generated by ProjectPD>");
            _source.Line("#nullable enable");
            _source.Line();
            _source.Line($"namespace {ns};");
            _source.Line();
            if (readable)
            {
                _source.Line("using __PdControlRoot = global::PD.Controls.ControlRoot;");
                _source.Line("using __PdAssets = global::PD.Rendering.AssetServices;");
                _source.Line();
            }
            _source.Line($"internal partial class {className}");
            _source.Line("{");
            _source.Line("    private bool __initialized;");
            _source.Line("    private bool __windowConnected;");
            if (hosted)
            {
                _source.Line("    private bool __applicationConnected;");
                _source.Line("    internal global::System.Collections.Generic.Dictionary<global::System.Guid, object>? __SharedResources { get; init; }");
                _source.Line("    private T __GetShared<T>(global::System.Guid id, global::System.Func<T> create) where T : notnull");
                _source.Line("    {");
                _source.Line("        if (__SharedResources is null) return create();");
                _source.Line("        if (__SharedResources.TryGetValue(id, out var existing)) return (T)existing;");
                _source.Line("        T value = create();");
                _source.Line("        __SharedResources.Add(id, value);");
                _source.Line("        return value;");
                _source.Line("    }");
            }
            foreach (var item in _elements.Where(item => hosted || item.Element.Name is not null))
            {
                string field = item.Element.Name is { } name ? Identifier(name) : item.Variable;
                _source.Line($"    private {ValueCodec.TypeName(item.Descriptor.RuntimeType)} {field} = null!;");
            }
            if (hosted)
            {
                foreach (var entry in _assetLocals)
                {
                    string assetType = entry.Key.Face is null
                        ? "global::PD.Rendering.Images.RasterImage" : "global::PD.Rendering.Text.FontFace";
                    _source.Line($"    private {assetType} {entry.Value} = null!;");
                }
            }
            _source.Line();
            _locations.Add(document.Window.Id, new(SourcePath, _source.NextLine));
            EmitWindow(values);
            _source.Line();
            _source.Line(readable
                ? "    internal void InitializeComponent(__PdControlRoot __root, __PdAssets __assets)"
                : "    internal void InitializeComponent(global::PD.Controls.ControlRoot __root, global::PD.Rendering.AssetServices __assets)");
            _source.Line("    {");
            _source.Line("        global::System.ArgumentNullException.ThrowIfNull(__root);");
            _source.Line("        global::System.ArgumentNullException.ThrowIfNull(__assets);");
            _source.Line("        if (__initialized || __root.Content is not null)");
            _source.Line("            throw new global::System.InvalidOperationException(\"InitializeComponent needs a new form and an empty content root.\");");
            _source.Line("        __initialized = true;");
            _source.Line();
            foreach (var entry in _assetLocals)
            {
                string streamName = ValueCodec.Quote(AssetPrefix + entry.Key.Hash);
                string loader = entry.Key.Face is { } face
                    ? $"__assets.Fonts.Load(__stream, {face.ToString(CultureInfo.InvariantCulture)})"
                    : "__assets.Images.Decode(__stream)";
                if (!hosted)
                {
                    _source.Line($"        {(entry.Key.Face is null ? "global::PD.Rendering.Images.RasterImage" : "global::PD.Rendering.Text.FontFace")} {entry.Value};");
                }
                _source.Line($"        using (var __stream = typeof({className}).Assembly.GetManifestResourceStream({streamName})");
                _source.Line("            ?? throw new global::System.IO.FileNotFoundException(\"A generated form asset is missing.\"))");
                _source.Line($"            {entry.Value} = {loader};");
            }
            _source.Append(resources, "        ");
            _source.Append(_advancedResources, "        ");
            if (_resourceLocals.Count != 0 || _assetLocals.Count != 0) { _source.Line(); }
            foreach (var entry in declarationLines)
            {
                _locations.Add(entry.Key, new(SourcePath, _source.NextLine + entry.Value - 1));
            }
            _source.Append(initialization, "        ");
            _source.Append(subscriptions, "        ");
            _source.Line("    }");
            _source.Line();
            _source.Line("    internal void ConnectWindowEvents(global::PD.Platform.IPlatformWindow __window)");
            _source.Line("    {");
            _source.Line("        global::System.ArgumentNullException.ThrowIfNull(__window);");
            _source.Line("        if (!__initialized || __windowConnected)");
            _source.Line("            throw new global::System.InvalidOperationException(\"ConnectWindowEvents requires an initialized form and can run once.\");");
            _source.Line("        __windowConnected = true;");
            foreach (var entry in document.Window.EventHandlers.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                string name = entry.Key switch
                {
                    "closing" => "Closing", "closed" => "Closed", "size-changed" => "SizeChanged", "scale-changed" => "ScaleChanged",
                    _ => throw Mapping(document.Window.Id, entry.Key)
                };
                _source.Line($"        __window.{name} += this.{Identifier(entry.Value)};");
            }
            _source.Line("    }");
            if (hosted) { _source.Append(application, "    "); }
            _source.Line("}");

            var output = ImmutableArray.CreateBuilder<CSharpOutputFile>();
            output.Add(TextFile(SourcePath, _source.ToString()));
            if (_assetLocals.Count != 0) { EmitAssets(output); }
            foreach (var notice in _svgNotices) { output.Add(TextFile($"{AssetDirectory}/{notice.Key}.svg.notice.txt", notice.Value)); }
            return new(output.ToImmutable(), _locations.ToImmutable());
        }

        private void Collect(DesignElement element, DesignSlotDescriptor parentSlot)
        {
            var configured = registry.Get(element.TypeId);
            var builtIn = BuiltIn.TryGet(element.TypeId, out var candidate) ? candidate! : throw Mapping(element.Id, element.TypeId);
            if (configured.RuntimeType != builtIn.RuntimeType) { throw Mapping(element.Id, element.TypeId); }
            var item = new ElementMapping(element, builtIn, parentSlot,
                element.Name is null ? $"__element{++_locals}" : "this." + Identifier(element.Name));
            _elements.Add(item);
            _byId.Add(element.Id, item);
            foreach (var child in element.Children)
            {
                var slot = builtIn.Slots.FirstOrDefault(slot => slot.Id == child.SlotId) ?? throw Mapping(element.Id, child.SlotId);
                foreach (var assignment in child.Properties)
                {
                    if (!slot.Properties.Any(property => property.Id == assignment.Key))
                    {
                        throw Mapping(child.Element.Id, assignment.Key);
                    }
                }
                Collect(child.Element, slot);
            }
        }

        private void EmitProperties(SourceWriter output, ElementMapping item, ValueCodec codec)
        {
            string target = item.Variable;
            var authored = item.Element.Properties;
            var configured = registry.Get(item.Element.TypeId);
            var assignments = authored.Select(entry =>
            {
                var property = DesignModel.FindProperty(item.Descriptor, item.Slot, entry.Key)?.Property;
                if (property is null || property != DesignModel.FindProperty(configured, item.Slot, entry.Key)?.Property)
                {
                    throw Mapping(item.Element.Id, entry.Key);
                }
                return (entry.Key, Property: property, entry.Value);
            }).OrderBy(entry => DesignRealization.PropertyOrder(entry.Property))
                .ThenBy(entry => entry.Property.Name, StringComparer.Ordinal).ToArray();
            string path = "$.element." + item.Element.Id.ToString("D");
            var min = assignments.FirstOrDefault(pair => pair.Property == RangeControl.MinimumProperty);
            var max = assignments.FirstOrDefault(pair => pair.Property == RangeControl.MaximumProperty);
            bool range = min.Property is not null || max.Property is not null;
            if (range)
            {
                string first = min.Value is null ? $"{target}.Minimum" : Assignment(codec, typeof(double), min.Value, path);
                string second = max.Value is null ? $"{target}.Maximum" : Assignment(codec, typeof(double), max.Value, path);
                output.Line($"{target}.SetRange({first}, {second});");
            }
            foreach (var entry in assignments)
            {
                if (range && (entry.Property == min.Property || entry.Property == max.Property)) { continue; }
                if (range && entry.Property == RangeControl.ValueProperty &&
                    _library.Resolve(entry.Value, typeof(double)) is double value &&
                    BitConverter.DoubleToInt64Bits(value) == long.MinValue)
                {
                    Clear(nameof(RangeControl.ValueProperty));
                }
                string expression = Assignment(codec, entry.Property.ValueType, entry.Value, path + "." + entry.Key);
                if (readable && (entry.Property == TextBlock.TextProperty || entry.Property == LayoutElement.WidthProperty ||
                    entry.Property == LayoutElement.HeightProperty))
                {
                    output.Line($"{target}.{entry.Property.Name} = {expression};");
                }
                else
                {
                    output.Line($"{target}.SetValue({PropertyExpression(entry.Property)}, {expression});");
                }
            }
            if (range)
            {
                if (min.Value is null) { Clear(nameof(RangeControl.MinimumProperty)); }
                if (max.Value is null) { Clear(nameof(RangeControl.MaximumProperty)); }
                if (!assignments.Any(entry => entry.Property == RangeControl.ValueProperty)) { Clear(nameof(RangeControl.ValueProperty)); }
            }
            void Clear(string name) => output.Line($"{target}.ClearValue(global::PD.Controls.RangeControl.{name});");
        }

        private void Attach(DesignElement? element, SourceWriter output, ValueCodec codec)
        {
            if (element is null) { return; }
            var item = _byId[element.Id];
            foreach (var child in element.Children) { Attach(child.Element, output, codec); }
            foreach (var slot in item.Descriptor.Slots)
            {
                var children = element.Children.Where(child => child.SlotId == slot.Id).ToArray();
                string target = item.Variable;
                if (slot.Id == "tabs")
                {
                    output.Line($"{target}.Items =");
                    output.Line("[");
                    foreach (var child in children)
                    {
                        string header = child.Properties.TryGetValue(BuiltInDesignControls.TabHeader, out var value)
                            ? Assignment(codec, typeof(string), value, "$.tab.header") : "\"Tab\"";
                        string template = TabSettings(child, codec);
                        output.Line($"    new global::PD.Controls.TabItem(\"{child.Element.Id:N}\", {header}, {_byId[child.Element.Id].Variable}){template},");
                    }
                    output.Line("];");
                    continue;
                }
                if (slot.Id == "panes") { EmitWorkspace(output, item, children, codec); continue; }
                if (slot.Id == "items")
                {
                    output.Line($"{target}.Items = [{string.Join(", ", children.Select(child => _byId[child.Element.Id].Variable))}];");
                    continue;
                }
                if (slot.Id == "context-menu")
                {
                    foreach (var child in children)
                    {
                        output.Line($"global::PD.Controls.ContextMenu.SetMenu({target}, {_byId[child.Element.Id].Variable});");
                    }
                    continue;
                }
                string? member = slot.Id switch
                {
                    "first" => "FirstContent", "second" => "SecondContent", "children" => null,
                    "content" => item.Descriptor.RuntimeType == typeof(Border) ? "Child" : "Content",
                    _ => throw Mapping(element.Id, slot.Id)
                };
                foreach (var child in children)
                {
                    string variable = _byId[child.Element.Id].Variable;
                    output.Line(member is null ? $"{target}.AddChild({variable});" : $"{target}.{member} = {variable};");
                }
            }
        }

        private void EmitWindow(ValueCodec codec)
        {
            var window = document.Window;
            WriteOptions("()", assetAware: false);
            if (hosted) { WriteOptions("(global::PD.Rendering.AssetServices assets)", assetAware: true); }

            void WriteOptions(string parameters, bool assetAware)
            {
            _source.Line($"    internal global::PD.Platform.WindowOptions CreateWindowOptions{parameters} => new()");
            _source.Line("    {");
            _source.Line($"        InitialClientSize = new({ValueCodec.Double(window.ClientSize.Width)}, {ValueCodec.Double(window.ClientSize.Height)}),");
            foreach (var entry in window.Properties.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var property = DesignValues.WindowProperties.First(p => p.Id == entry.Key);
                string member = entry.Key switch
                {
                    "title" => "Title", "chrome" => "Chrome", "resizable" => "IsResizable",
                    "minimum-client-size" => "MinimumClientSize", "maximum-client-size" => "MaximumClientSize",
                    _ => throw Mapping(window.Id, entry.Key)
                };
                var resolved = _library.Resolve(entry.Value, property.ValueType);
                string expression = codec.Source(property.ValueType, resolved, "$.window." + entry.Key, Asset);
                _source.Line($"        {member} = {expression},");
            }
            if (assetAware && document.Features.StartupPlacement != WindowStartupPlacement.Default)
            {
                _source.Line($"        StartupPlacement = global::PD.Platform.WindowStartupPlacement.{document.Features.StartupPlacement},");
            }
            if (assetAware && document.Features.IconResourceId is Guid icon)
            {
                var image = (PD.Rendering.Images.RasterImage)_library.Get(icon);
                string hash = _binary.Register(image, "$.features.iconResourceId");
                _source.Line($"        Icon = __ReadIcon(assets, {ValueCodec.Quote(AssetPrefix + hash)}),");
            }
            _source.Line("    };");
            }
            if (document.Features.IconResourceId is not null)
            {
                _source.Line("    private static global::PD.Platform.WindowIcon __ReadIcon(global::PD.Rendering.AssetServices assets, string key)");
                _source.Line("    {");
                _source.Line($"        using var stream = typeof({Identifier(window.Name)}).Assembly.GetManifestResourceStream(key)");
                _source.Line("            ?? throw new global::System.IO.FileNotFoundException(\"A generated window icon is missing.\");");
                _source.Line("        var image = assets.Images.Decode(stream);");
                _source.Line("        byte[] pixels = new byte[checked(image.Stride * image.PixelHeight)];");
                _source.Line("        image.CopyPixelsTo(pixels);");
                _source.Line("        return new global::PD.Platform.WindowIcon(new(image.PixelWidth, image.PixelHeight), pixels);");
                _source.Line("    }");
            }
        }

        private string Assignment(ValueCodec codec, Type type, DesignValue value, string path)
        {
            if (value is DesignResourceIdReference guidReference)
            {
                string resource = LibraryExpression(guidReference.Id, codec);
                return type == typeof(ControlIcon) ? IconExpression(guidReference.Id, resource) : resource;
            }
            if (value is not DesignResourceReference reference) { return codec.Source(type, value.LiteralValue, path, Asset); }
            if (!_resourceLocals.TryGetValue(reference.Key, out var name))
            {
                name = $"__resource{_resourceLocals.Count + 1}";
                _resourceLocals.Add(reference.Key, name);
            }
            return name;
        }

        private string Asset(string hash, int? face)
        {
            if (!_assetLocals.TryGetValue((hash, face), out var name))
            {
                name = $"__asset{_assetLocals.Count + 1}";
                _assetLocals.Add((hash, face), name);
            }
            return name;
        }

        private void EmitAssets(ImmutableArray<CSharpOutputFile>.Builder output)
        {
            var props = new SourceWriter();
            props.Line("<!-- Generated by ProjectPD. -->");
            props.Line("<Project>");
            props.Line("  <ItemGroup>");
            foreach (var entry in _binary.Entries)
            {
                string hash = entry.Key;
                if (!document.AssetLicenses.TryGetValue(hash, out var license) ||
                    !license.AllowRedistribution || string.IsNullOrWhiteSpace(license.Notice))
                {
                    throw FormatRules.Fail("PD2101", "$.assets." + hash,
                        "The asset requires a developer-supplied redistribution grant and notice before export.");
                }
                string suffix = entry.Value.Kind == "font" ? "font" : entry.Value.Kind;
                string file = $"assets/{hash}.{suffix}";
                string notice = $"assets/{hash}.license.txt";
                output.Add(new($"{AssetDirectory}/{file}", ImmutableArray.CreateRange(entry.Value.Bytes)));
                output.Add(TextFile($"{AssetDirectory}/{notice}", license.Notice));
                props.Line($"    <EmbeddedResource Include=\"$(MSBuildThisFileDirectory){file}\" LogicalName=\"{AssetPrefix}{hash}\" />");
                props.Line($"    <None Update=\"$(MSBuildThisFileDirectory){notice}\" CopyToOutputDirectory=\"PreserveNewest\" CopyToPublishDirectory=\"PreserveNewest\" />");
            }
            props.Line("  </ItemGroup>");
            props.Line("</Project>");
            output.Add(TextFile($"{AssetDirectory}/assets.props", props.ToString()));
        }

        private static string EventConnection(string target, string id, string handler, Guid element)
        {
            string member = id switch
            {
                "activated" => "global::PD.Controls.ButtonBase.ActivatedEvent",
                "activating" => "global::PD.Controls.ButtonBase.ActivatingEvent",
                "pointer-pressed" => "global::PD.Input.InputEvents.PointerPressed",
                "pointer-released" => "global::PD.Input.InputEvents.PointerReleased",
                "key-pressed" => "global::PD.Input.InputEvents.KeyPressed",
                "key-released" => "global::PD.Input.InputEvents.KeyReleased",
                _ => ""
            };
            if (member.Length != 0) { return $"{target}.AddHandler({member}, this.{handler});"; }
            member = id switch
            {
                "checked-changed" => "CheckedChanged", "text-changed" => "TextChanged",
                "selection-changed" => "SelectionChanged", "value-changed" => "ValueChanged",
                _ => throw Mapping(element, id)
            };
            return $"{target}.{member} += this.{handler};";
        }

        private static DesignAuthoringException Mapping(Guid id, string value) =>
            FormatRules.Fail("PD2003", "$.element", $"No approved C# mapping for '{value}'.", id: id);
    }

    private sealed class SourceWriter
    {
        private readonly List<string> _lines = [];
        internal int NextLine => _lines.Count + 1;
        internal void Line(string text = "") => _lines.Add(text);
        internal void Append(SourceWriter source, string indent)
        {
            foreach (string line in source._lines) { Line(line.Length == 0 ? "" : indent + line); }
        }
        public override string ToString() => string.Join('\n', _lines) + "\n";
    }
}
