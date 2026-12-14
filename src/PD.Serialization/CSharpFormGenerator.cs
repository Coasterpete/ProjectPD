using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using PD.Designer;
using PD.Rendering.Images;
using A = Avalonia.Controls;
using AM = Avalonia.Media;

namespace PD.Serialization.CSharp;

public enum CSharpFormSourceStyle { FullyQualified, Readable }

public sealed record CSharpFormOptions(string Namespace, string? FileStem = null)
{
    public CSharpFormSourceStyle SourceStyle { get; init; }
}
public sealed record CSharpOutputFile(string RelativePath, ImmutableArray<byte> Bytes);
public sealed record CSharpSourceLocation(string RelativePath, int Line);

public enum CSharpHandwrittenMemberKind { EventHandler, Command, Converter }

/// <summary>
/// A member that the generated partial class uses and the developer implements in the handwritten partial class.
/// <see cref="Stub"/> is the starting implementation that create-only scaffolding writes.
/// </summary>
public sealed record CSharpHandwrittenMember(CSharpHandwrittenMemberKind Kind, string Name, string Stub);

public sealed record CSharpFormOutput(
    ImmutableArray<CSharpOutputFile> Files,
    ImmutableDictionary<Guid, CSharpSourceLocation> Declarations)
{
    /// <summary>The generated window class name.</summary>
    public string ClassName { get; init; } = "";

    /// <summary>True when the generated source uses ProjectPD assemblies, such as the mathematical editors.</summary>
    public bool RequiresProjectPD { get; init; }

    /// <summary>Event handlers, commands and converters that the handwritten partial class provides.</summary>
    public ImmutableArray<CSharpHandwrittenMember> HandwrittenMembers { get; init; } = [];

    /// <summary>Authored values that are preserved in the document but not generated, or that are approximated.</summary>
    public ImmutableArray<string> Notes { get; init; } = [];
}

/// <summary>
/// Generates a standalone Avalonia window class from an authored form. The generated partial class builds the same
/// controls that PDV Studio realizes, through public Avalonia APIs only; ProjectPD assemblies are referenced only by
/// forms that contain ProjectPD controls or values. Handwritten code lives in a separate partial class file that
/// generation never touches.
/// </summary>
public sealed partial class CSharpFormGenerator(DesignControlRegistry registry)
{
    private static readonly DesignControlRegistry BuiltIn = DesignControlRegistry.CreateApplicationCatalog();
    private readonly DesignControlRegistry _registry = registry?.IsBuiltIn == true ? BuiltIn :
        registry ?? throw new ArgumentNullException(nameof(registry));

    public CSharpFormOutput Generate(DesignDocument document, CSharpFormOptions options)
        => GenerateForm(document, options, null);

    public CSharpFormOutput Generate(DesignDocument document, CSharpFormOptions options, DesignDocument sharedLibrary)
        => GenerateForm(document, options, sharedLibrary ?? throw new ArgumentNullException(nameof(sharedLibrary)));

    internal CSharpFormOutput GenerateForm(DesignDocument document, CSharpFormOptions options, DesignDocument? sharedLibrary,
        bool standalone = true, DesignProjectDocument? project = null, IReadOnlyDictionary<Guid, DesignDocument>? forms = null)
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
            bool readable = options.SourceStyle == CSharpFormSourceStyle.Readable;
            var scoped = DesignApplicationFeatures.WithLibrary(document, sharedLibrary);
            return new FormEmitter(scoped, _registry, SourceNamespace(options.Namespace!, readable), stem, readable, standalone, project, forms).Emit();
        }
        catch (Exception error) when (FormatRules.IsDataError(error) || error is DesignRejection)
        {
            throw FormatRules.Fail("PD2002", "$", error.GetBaseException().Message, error);
        }
    }

    internal static string SourceNamespace(string value, bool readable) =>
        string.Join('.', value.Split('.').Select(part => readable ? ReadableIdentifier(part) : Identifier(part)));

    /// <summary>
    /// The first line of every generated C# file. Compilers treat the file as generated code, and PDV Studio checks
    /// the line before it replaces a file that its ownership manifest records.
    /// </summary>
    public const string GeneratedNotice = "// <auto-generated by ProjectPD>";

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

    private static readonly HashSet<string> ContextualKeywords = new(StringComparer.Ordinal)
    {
        "add", "allows", "alias", "and", "args", "ascending", "async", "await", "by", "descending", "dynamic", "equals",
        "extension", "field", "file", "from", "get", "global", "group", "init", "into", "join", "let", "managed", "nameof",
        "nint", "not", "notnull", "nuint", "on", "or", "orderby", "partial", "record", "remove", "required", "scoped",
        "select", "set", "unmanaged", "value", "var", "when", "where", "with", "yield"
    };

    /// <summary>An identifier without the verbatim prefix unless a contextual keyword needs it.</summary>
    internal static string ReadableIdentifier(string value)
    {
        string identifier = Identifier(value)[1..];
        return ContextualKeywords.Contains(identifier) ? "@" + identifier : identifier;
    }

    internal static CSharpOutputFile TextFile(string path, string text) =>
        new(path, ImmutableArray.CreateRange(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal))));

    /// <summary>The PascalCase member name for a command or converter ID, such as <c>file.save-as</c> → <c>FileSaveAs</c>.</summary>
    internal static string MemberName(string id, string suffix)
    {
        var builder = new StringBuilder();
        bool upper = true;
        foreach (char ch in id)
        {
            if (!char.IsAsciiLetterOrDigit(ch)) { upper = true; continue; }
            builder.Append(upper ? char.ToUpperInvariant(ch) : ch);
            upper = false;
        }
        if (builder.Length == 0 || char.IsAsciiDigit(builder[0])) { builder.Insert(0, "Connection"); }
        return builder.Append(suffix).ToString();
    }

    private sealed partial class FormEmitter(DesignDocument document, DesignControlRegistry registry, string ns,
        string stem, bool readable, bool standalone, DesignProjectDocument? project, IReadOnlyDictionary<Guid, DesignDocument>? forms)
    {
        private static readonly string[] ImportedNamespaces =
        [
            "Avalonia", "Avalonia.Animation", "Avalonia.Animation.Easings", "Avalonia.Automation", "Avalonia.Controls",
            "Avalonia.Controls.Primitives", "Avalonia.Data", "Avalonia.Data.Converters", "Avalonia.Input", "Avalonia.Interactivity",
            "Avalonia.Layout", "Avalonia.Media", "Avalonia.Media.Imaging", "Avalonia.Styling"
        ];
        private static readonly Lazy<Dictionary<string, int>> ImportedNames = new(CountImportedNames);

        private readonly BinaryAssets _binary = new();
        private readonly List<ElementMapping> _elements = [];
        private readonly Dictionary<Guid, ElementMapping> _byId = [];
        private readonly ImmutableDictionary<Guid, CSharpSourceLocation>.Builder _locations =
            ImmutableDictionary.CreateBuilder<Guid, CSharpSourceLocation>();
        private readonly SourceWriter _source = new();
        private readonly SourceWriter _resources = new();
        private readonly HashSet<string> _names = new(StringComparer.Ordinal) { "selector", "sender", "e", "stream", "name", "family" };
        private readonly Dictionary<string, int> _counters = new(StringComparer.Ordinal);
        private readonly Dictionary<(object Key, Type Target), string> _valueLocals = [];
        private readonly Dictionary<string, string> _bitmaps = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Hash, int? Face), string> _pdAssets = [];
        private readonly Dictionary<string, PD.Rendering.Text.FontFace> _embeddedFonts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _fontAssets = new(StringComparer.Ordinal);
        private readonly SortedSet<string> _usings = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, string> _helpers = new(StringComparer.Ordinal);
        private readonly List<string> _notes = [];
        private readonly List<CSharpHandwrittenMember> _members = [];
        private readonly HashSet<(string Name, string Signature)> _memberKeys = [];
        private ValueCodec _codec = null!;
        private string _className = "";

        private string SourcePath => stem + ".g.cs";
        private string AssetDirectory => $"_pd/{document.Id:N}";
        private string AssetPrefix => $"ProjectPD.Generated.{document.Id:N}.";

        private sealed record ElementMapping(DesignElement Element, DesignControlDescriptor Descriptor,
            DesignSlotDescriptor Slot, string Variable, bool IsField);

        internal CSharpFormOutput Emit()
        {
            if (document.Window.Name is "InitializeComponent" or "App" or "Program" or "FormCommand" or "ProjectForms")
            {
                throw FormatRules.Fail("PD2003", "$.window.name", $"'{document.Window.Name}' conflicts with an application scaffold name.");
            }
            _className = Id(document.Window.Name);
            _names.Add(document.Window.Name);
            if (document.Window.Content is { } content) { Reserve(content); }
            ReserveHandwrittenMembers();
            if (document.Window.Content is { } root) { Collect(root, DesignValues.WindowSlot); }
            _codec = new ValueCodec(_binary, advanced: true, phaseB: true, phaseC: true, phaseD: true, phaseE: true, phaseF: true);
            PrepareLibrary();

            var body = new SourceWriter();
            var declarationLines = new Dictionary<Guid, int>();
            if (!IsView) { EmitWindow(body); }
            foreach (var item in _elements)
            {
                body.Line();
                declarationLines.Add(item.Element.Id, body.NextLine);
                EmitElement(body, item);
            }
            if (document.Window.Content is { } top)
            {
                body.Line();
                body.Line("// Place each control in its container.");
                Attach(top, body);
                body.Line($"Content = {_byId[top.Id].Variable};");
            }
            EmitTheme(body);
            var connections = new SourceWriter();
            EmitEvents(connections);
            EmitApplicationConnections(connections);
            EmitStructure(connections);

            _source.Line(GeneratedNotice);
            _source.Line("// Generated by PDV Studio from the authored form. Regeneration replaces this file;");
            _source.Line($"// write application code in the handwritten partial class instead, such as {stem}.cs.");
            _source.Line("#nullable enable");
            _source.Line();
            // Members that the class declares come first, so type names can be checked against them.
            string windowType = T(IsView ? typeof(A.UserControl) : typeof(A.Window));
            var fields = _elements.Where(item => item.IsField).Select(item => $"    private {T(item.Descriptor.RuntimeType)} {Id(item.Element.Name!)} = null!;").ToArray();
            var partials = _members.Where(member => member.Kind != CSharpHandwrittenMemberKind.EventHandler).Select(member =>
                $"    private partial {(member.Kind == CSharpHandwrittenMemberKind.Command ? "global::System.Windows.Input.ICommand" : T("Avalonia.Data.Converters.IValueConverter"))} {member.Name} {{ get; }}").ToArray();
            foreach (string space in _usings) { _source.Line($"using {space};"); }
            if (_usings.Count != 0) { _source.Line(); }
            _source.Line($"namespace {ns};");
            _source.Line();
            _locations.Add(document.Window.Id, new(SourcePath, _source.NextLine));
            _source.Line($"partial class {_className} : {windowType}");
            _source.Line("{");
            foreach (string line in fields.Concat(partials)) { _source.Line(line); }
            if (fields.Length + partials.Length != 0) { _source.Line(); }
            _source.Line("    /// <summary>Builds the controls authored in PDV Studio. Call it once, from the constructor.</summary>");
            _source.Line("    private void InitializeComponent()");
            _source.Line("    {");
            if (_resources.NextLine > 1)
            {
                _source.Line("        // Shared values and resources.");
                _source.Append(_resources, "        ");
                _source.Line();
            }
            int bodyStart = _source.NextLine;
            foreach (var entry in declarationLines) { _locations.Add(entry.Key, new(SourcePath, bodyStart + entry.Value - 1)); }
            _source.Append(body, "        ");
            if (connections.NextLine > 1)
            {
                _source.Line();
                _source.Append(connections, "        ");
            }
            _source.Line("    }");
            foreach (var helper in _helpers.Values)
            {
                _source.Line();
                foreach (string line in helper.Split('\n')) { _source.Line(line.Length == 0 ? "" : "    " + line); }
            }
            _source.Line("}");

            string text = _source.ToString();
            var output = ImmutableArray.CreateBuilder<CSharpOutputFile>();
            output.Add(TextFile(SourcePath, text));
            bool requiresProjectPD = text.Contains("global::PD.", StringComparison.Ordinal);
            output.Add(TextFile($"{AssetDirectory}/form.props", FormProps(output, requiresProjectPD)));
            foreach (var notice in _svgNotices) { output.Add(TextFile($"{AssetDirectory}/{notice.Key}.svg.notice.txt", notice.Value)); }
            return new(output.ToImmutable(), _locations.ToImmutable())
            {
                ClassName = _className,
                RequiresProjectPD = requiresProjectPD,
                HandwrittenMembers = [.. _members],
                Notes = [.. _notes.Distinct(StringComparer.Ordinal)]
            };
        }

        // ---- Names ----------------------------------------------------------------------------------------------

        private string Id(string value) => readable ? ReadableIdentifier(value) : Identifier(value);

        private void Reserve(DesignElement element)
        {
            if (element.Name is { } name) { _names.Add(name); }
            foreach (var child in element.Children) { Reserve(child.Element); }
        }

        /// <summary>A fresh local variable name, readable as <c>button1</c> or legacy-style as <c>__element1</c>.</summary>
        private string Local(string hint)
        {
            string stemName = readable ? char.ToLowerInvariant(hint[0]) + hint[1..] : "__" + hint;
            if (readable && !DesignValues.IsIdentifier(stemName)) { stemName = "item"; }
            while (true)
            {
                int next = _counters.TryGetValue(stemName, out int count) ? count + 1 : 1;
                _counters[stemName] = next;
                string candidate = stemName + next.ToString(CultureInfo.InvariantCulture);
                if (_names.Add(candidate)) { return candidate; }
            }
        }

        private static string LocalHint(string text)
        {
            var builder = new StringBuilder();
            bool upper = false;
            foreach (char ch in text)
            {
                if (!char.IsAsciiLetterOrDigit(ch)) { upper = builder.Length != 0; continue; }
                builder.Append(upper ? char.ToUpperInvariant(ch) : ch);
                upper = false;
            }
            return builder.Length == 0 || char.IsAsciiDigit(builder[0]) ? "resource" : builder.ToString();
        }

        /// <summary>The name of a type in generated source: short where a using directive makes it unambiguous.</summary>
        private string T(Type type)
        {
            if (!readable || type.IsGenericType || type.IsArray || type.IsNested || Nullable.GetUnderlyingType(type) is not null ||
                type.Namespace is null)
            {
                return ValueCodec.TypeName(type);
            }
            return T(type.FullName!);
        }

        private string T(string fullName)
        {
            int dot = fullName.LastIndexOf('.');
            string space = fullName[..dot], name = fullName[(dot + 1)..];
            if (readable && ImportedNamespaces.Contains(space) && ImportedNames.Value.TryGetValue(name, out int count) && count == 1 &&
                !_names.Contains(name))
            {
                _usings.Add(space);
                return name;
            }
            return "global::" + fullName;
        }

        private static Dictionary<string, int> CountImportedNames()
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var assemblies = new[]
            {
                typeof(Avalonia.AvaloniaObject).Assembly, typeof(A.Control).Assembly, typeof(Avalonia.Data.ReflectionBinding).Assembly
            }.Distinct();
            foreach (var type in assemblies.SelectMany(assembly => assembly.GetExportedTypes()))
            {
                if (type.IsNested || !ImportedNamespaces.Contains(type.Namespace)) { continue; }
                string name = type.IsGenericType ? type.Name[..type.Name.IndexOf('`')] : type.Name;
                counts[name] = counts.TryGetValue(name, out int count) ? count + 1 : 1;
            }
            // The implicit global usings of SDK projects must not make a short name ambiguous.
            var system = typeof(object).Assembly;
            foreach (string space in new[] { "System", "System.IO", "System.Threading", "System.Threading.Tasks", "System.Collections.Generic" })
            {
                foreach (var name in counts.Keys.ToArray())
                {
                    if (system.GetType(space + "." + name) is not null) { counts[name] = 2; }
                }
            }
            foreach (var name in counts.Keys.ToArray())
            {
                if (typeof(Enumerable).Assembly.GetType("System.Linq." + name) is not null) { counts[name] = 2; }
            }
            return counts;
        }

        private void Note(string text) => _notes.Add(text);

        private void AddHelper(string name, string text) => _helpers.TryAdd(name, text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd());

        // ---- Elements -------------------------------------------------------------------------------------------

        private void Collect(DesignElement element, DesignSlotDescriptor parentSlot)
        {
            var configured = registry.Get(element.TypeId);
            var builtIn = BuiltIn.TryGet(element.TypeId, out var candidate) ? candidate! : throw Mapping(element.Id, element.TypeId);
            if (configured.RuntimeType != builtIn.RuntimeType) { throw Mapping(element.Id, element.TypeId); }
            string variable = element.Name is { } name
                ? readable ? Id(name) : "this." + Id(name)
                : Local(readable ? builtIn.RuntimeType.Name : "element");
            var item = new ElementMapping(element, builtIn, parentSlot, variable, element.Name is not null);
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

        private void EmitElement(SourceWriter output, ElementMapping item)
        {
            var element = item.Element;
            string target = item.Variable;
            output.Line($"// {Label(item)} ({item.Descriptor.DisplayName})");
            string declaration = item.IsField ? target : "var " + target;
            output.Line($"{declaration} = new {T(item.Descriptor.RuntimeType)}();");
            string? styleClass = element.TypeId switch
            {
                "pd.tool-bar" => "pd-tool-bar", "pd.status-bar" => "pd-status-bar", "pd.window-title-bar" => "pd-title-bar", _ => null
            };
            if (styleClass is not null) { output.Line($"{target}.Classes.Add({ValueCodec.Quote(styleClass)});"); }
            if (element.PlotResourceId is Guid plot) { EmitPlot(output, target, plot); }
            EmitProperties(output, item);
            EmitTree(output, item);
        }

        /// <summary>Emits the authored properties in the order <see cref="AvaloniaRealization.Apply"/> realizes them.</summary>
        private void EmitProperties(SourceWriter output, ElementMapping item)
        {
            var element = item.Element;
            var descriptor = item.Descriptor;
            var configured = registry.Get(element.TypeId);
            var authored = new Dictionary<string, DesignValue>(StringComparer.Ordinal);
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            string path = "$.element." + element.Id.ToString("D");
            foreach (var pair in element.Properties)
            {
                var property = DesignModel.FindProperty(descriptor, item.Slot, pair.Key);
                if (property is null || property != DesignModel.FindProperty(configured, item.Slot, pair.Key)) { throw Mapping(element.Id, pair.Key); }
                object? value = _library.Resolve(pair.Value, property.ValueType);
                if (property.Validate is { } validate && !validate(value))
                {
                    throw FormatRules.Fail("PD2002", path + "." + pair.Key, $"{property.DisplayName}: the value is outside its valid range.");
                }
                authored[pair.Key] = pair.Value;
                values[pair.Key] = value;
            }
            var properties = DesignModel.ApplicableProperties(descriptor, item.Slot).ToArray();
            var composites = new List<string>();
            foreach (var property in properties)
            {
                if (property.Target is DesignPropertyTarget.Composite { Kind: "items" or "rows" or "columns" or "split" } early &&
                    !composites.Contains(early.Kind))
                {
                    composites.Add(early.Kind);
                    EmitComposite(output, item, early.Kind, values);
                }
            }
            int applied = composites.Count;
            foreach (var property in properties)
            {
                bool present = values.TryGetValue(property.Id, out object? value);
                authored.TryGetValue(property.Id, out var source);
                if (!present && property.RealizeDefault) { (present, value, source) = (true, property.DefaultValue, null); }
                switch (property.Target)
                {
                    case DesignPropertyTarget.Member member when present:
                        // A menu item's header is generated with its access key.
                        if (element.TypeId == "pd.menu-item" && member.Name == "Header") { break; }
                        var info = AvaloniaRealization.FindMember(descriptor.RuntimeType, member.Name)!;
                        output.Line($"{item.Variable}.{member.Name} = {ValueExpression(info.PropertyType, member.Name, source, value, path + "." + property.Id)};");
                        break;
                    case DesignPropertyTarget.Attached attached when present:
                        var setter = AvaloniaRealization.FindSetter(attached)!;
                        string expression = ValueExpression(setter.GetParameters()[1].ParameterType, attached.Name, source, value, path + "." + property.Id);
                        output.Line($"{T(attached.Owner)}.Set{attached.Name}({item.Variable}, {expression});");
                        break;
                    case DesignPropertyTarget.Composite composite when !composites.Contains(composite.Kind):
                        composites.Add(composite.Kind);
                        break;
                    case DesignPropertyTarget.Preserved preserved when element.Properties.ContainsKey(property.Id):
                        output.Line($"// Not generated: {property.DisplayName}. {preserved.Reason}");
                        Note($"{Label(item)}: {property.DisplayName} is preserved in the design but not generated. {preserved.Reason}");
                        break;
                }
            }
            foreach (string kind in composites.Skip(applied)) { EmitComposite(output, item, kind, values); }
        }

        private void EmitComposite(SourceWriter output, ElementMapping item, string kind, IReadOnlyDictionary<string, object?> values)
        {
            string target = item.Variable;
            bool Has(params string[] ids) => ids.Any(values.ContainsKey);
            TValue Read<TValue>(string id, TValue fallback) => values.TryGetValue(id, out var value) && value is TValue typed ? typed : fallback;
            switch (kind)
            {
                case "visibility" when Has("visibility"):
                    var visibility = Read("visibility", Visibility.Visible);
                    output.Line($"{target}.IsVisible = {Bool(visibility == Visibility.Visible)};");
                    if (visibility == Visibility.Hidden)
                    {
                        Note($"{Label(item)}: Hidden is generated as IsVisible = false; Avalonia does not reserve layout space for hidden controls.");
                    }
                    break;
                case "transform" when Has("local-transform", "scale", "translation", "rotation-radians"):
                    var matrix = AvaloniaRealization.TransformOf(Read("local-transform", PD.Geometry.Affine2D.Identity),
                        Read("scale", new PD.Geometry.Vector2D(1, 1)), Read("translation", default(PD.Geometry.Vector2D)), Read("rotation-radians", 0d));
                    if (matrix == PD.Geometry.Affine2D.Identity) { break; }
                    var m = AvaloniaRealization.ToMatrix(matrix);
                    output.Line($"{target}.RenderTransform = new {T(typeof(AM.MatrixTransform))}(new {T(typeof(Avalonia.Matrix))}(" +
                        $"{D(m.M11)}, {D(m.M12)}, {D(m.M21)}, {D(m.M22)}, {D(m.M31)}, {D(m.M32)}));");
                    output.Line($"{target}.RenderTransformOrigin = {T(typeof(Avalonia.RelativePoint))}.TopLeft;");
                    break;
                case "classes":
                    foreach (string name in Read("classes", ImmutableArray<string>.Empty))
                    {
                        output.Line($"{target}.Classes.Add({ValueCodec.Quote(name)});");
                    }
                    break;
                case "font" when Read<PD.Rendering.Text.TextFormat?>("text-format", null) is { } format:
                    foreach (var (name, value) in AvaloniaRealization.FontValues(format))
                    {
                        if (AvaloniaRealization.FindMember(item.Descriptor.RuntimeType, name) is { CanWrite: true })
                        {
                            output.Line($"{target}.{name} = {Value(value)};");
                        }
                    }
                    break;
                case "snap" when Has("snap-to-step", "step"):
                    output.Line($"{target}.IsSnapToTickEnabled = {Bool(Read("snap-to-step", false))};");
                    output.Line($"{target}.TickFrequency = {D(Read("step", 1d))};");
                    break;
                case "multiline" when Has("is-multiline"):
                    bool multiline = Read("is-multiline", false);
                    output.Line($"{target}.AcceptsReturn = {Bool(multiline)};");
                    output.Line($"{target}.TextWrapping = {Value(multiline ? AM.TextWrapping.Wrap : AM.TextWrapping.NoWrap)};");
                    break;
                case "items":
                    foreach (var entry in Read("items", ImmutableArray<SelectionItem>.Empty))
                    {
                        string text = ValueCodec.Quote(FormatRules.CheckText(entry.Text, "$.items"));
                        if (entry.AccessibleName is not { } accessible) { output.Line($"{target}.Items.Add({text});"); continue; }
                        Type container = item.Descriptor.RuntimeType == typeof(A.ComboBox) ? typeof(A.ComboBoxItem) : typeof(A.ListBoxItem);
                        output.Line($"{target}.Items.Add(new {T(container)} {{ Content = {text}, " +
                            $"[{T(typeof(Avalonia.Automation.AutomationProperties))}.NameProperty] = {ValueCodec.Quote(accessible)} }});");
                    }
                    break;
                case "rows" or "columns":
                    bool rows = kind == "rows";
                    foreach (var track in Read(kind, ImmutableArray<GridTrack>.Empty))
                    {
                        string type = T(rows ? typeof(A.RowDefinition) : typeof(A.ColumnDefinition));
                        var limits = new List<string>();
                        if (track.Min != 0) { limits.Add($"{(rows ? "MinHeight" : "MinWidth")} = {D(track.Min)}"); }
                        if (track.Max is double max) { limits.Add($"{(rows ? "MaxHeight" : "MaxWidth")} = {D(max)}"); }
                        output.Line($"{target}.{(rows ? "RowDefinitions" : "ColumnDefinitions")}.Add(new {type}({Value(AvaloniaRealization.Length(track))})" +
                            (limits.Count == 0 ? ");" : " { " + string.Join(", ", limits) + " });"));
                    }
                    break;
                case "split":
                    var definition = Read("definition", SplitLayout.DefaultDefinition);
                    double thickness = Read("splitter-thickness", 6d);
                    EmitSplit(output, target, definition, thickness);
                    break;
                case "image-filter" when Has("filter"):
                    output.Line($"{T(typeof(AM.RenderOptions))}.SetBitmapInterpolationMode({target}, " +
                        Value(Read("filter", ImageFilter.Linear) == ImageFilter.Nearest
                            ? AM.Imaging.BitmapInterpolationMode.None : AM.Imaging.BitmapInterpolationMode.MediumQuality) + ");");
                    break;
                case "icon" when Read<ControlIcon?>("icon", null) is { } icon:
                    output.Line($"{target}.Icon = {IconExpression(icon)};");
                    break;
                case "menu-kind":
                    var menuKind = Read("kind", MenuItemKind.Command);
                    if (menuKind is MenuItemKind.Check or MenuItemKind.Radio)
                    {
                        output.Line($"{target}.ToggleType = {Value(menuKind == MenuItemKind.Check ? A.MenuItemToggleType.CheckBox : A.MenuItemToggleType.Radio)};");
                    }
                    break;
                case "access-key":
                    // A menu item's header carries its access key as an underscore, and "-" makes a separator.
                    string header = Read("kind", MenuItemKind.Command) == MenuItemKind.Separator ? "-"
                        : AvaloniaRealization.HeaderWithAccessKey(Read("header", ""), Read<Key?>("access-key", null));
                    if (header.Length != 0) { output.Line($"{target}.Header = {ValueCodec.Quote(FormatRules.CheckText(header, "$.header"))};"); }
                    break;
            }
        }

        private void EmitSplit(SourceWriter output, string target, SplitDefinition definition, double thickness)
        {
            bool horizontal = definition.Orientation == Orientation.Horizontal;
            var first = AvaloniaRealization.Length(definition.FirstTrack);
            var second = AvaloniaRealization.Length(definition.SecondTrack);
            if (definition.CollapsedPane == SplitPane.First) { first = new(0, A.GridUnitType.Pixel); }
            if (definition.CollapsedPane == SplitPane.Second) { second = new(0, A.GridUnitType.Pixel); }
            string collection = horizontal ? "ColumnDefinitions" : "RowDefinitions";
            string trackType = T(horizontal ? typeof(A.ColumnDefinition) : typeof(A.RowDefinition));
            output.Line("// A split view is a three-track grid: first pane, splitter, second pane.");
            foreach (var length in new[] { first, new A.GridLength(thickness, A.GridUnitType.Pixel), second })
            {
                output.Line($"{target}.{collection}.Add(new {trackType}({Value(length)}));");
            }
            string splitter = Local("splitter");
            output.Line($"var {splitter} = new {T(typeof(A.GridSplitter))} {{ Background = {T(typeof(AM.Brushes))}.Transparent, " +
                $"ResizeDirection = {Value(horizontal ? A.GridResizeDirection.Columns : A.GridResizeDirection.Rows)} }};");
            output.Line($"{T(typeof(A.Grid))}.Set{(horizontal ? "Column" : "Row")}({splitter}, 1);");
            output.Line($"{target}.Children.Add({splitter});");        }

        private string Label(ElementMapping item) => item.Element.Name ?? item.Descriptor.DisplayName;

        private string IconExpression(ControlIcon icon) => icon switch
        {
            VectorControlIcon vector => $"new global::PD.Controls.VectorView {{ Source = {PdSource(typeof(PD.Rendering.Vector.VectorAsset), vector.Source, "$.icon")} }}",
            RasterControlIcon raster => $"new {T(typeof(A.Image))} {{ Source = {BitmapLocal(raster.Source, "$.icon")} }}",
            _ => "null"
        };

        private void Attach(DesignElement element, SourceWriter output)
        {
            var item = _byId[element.Id];
            foreach (var child in element.Children) { Attach(child.Element, output); }
            foreach (var slot in item.Descriptor.Slots)
            {
                var children = element.Children.Where(child => child.SlotId == slot.Id).ToArray();
                if (children.Length == 0) { continue; }
                string target = item.Variable;
                switch (slot.Id)
                {
                    case "tabs":
                        foreach (var child in children)
                        {
                            output.Line($"{target}.Items.Add(new {T(typeof(A.TabItem))} {{ Header = {Header(child, "Tab")}, Content = {_byId[child.Element.Id].Variable} }});");
                            NoteTabSettings(child);
                        }
                        break;
                    case "panes":
                        EmitWorkspace(output, item);
                        break;
                    case "items":
                        string collection = typeof(A.ItemsControl).IsAssignableFrom(item.Descriptor.RuntimeType) ? "Items" : "Children";
                        foreach (var child in children) { output.Line($"{target}.{collection}.Add({_byId[child.Element.Id].Variable});"); }
                        break;
                    case "context-menu":
                        output.Line($"{target}.ContextMenu = {_byId[children[0].Element.Id].Variable};");
                        break;
                    case "first" or "second":
                        // The split view's panes occupy tracks 0 and 2 on either side of the splitter.
                        var definition = DesignApplicationFeatures.Read(element.Properties, "definition", SplitLayout.DefaultDefinition);
                        string pane = _byId[children[0].Element.Id].Variable;
                        if (slot.Id == "second")
                        {
                            output.Line($"{T(typeof(A.Grid))}.Set{(definition.Orientation == Orientation.Horizontal ? "Column" : "Row")}({pane}, 2);");
                        }
                        output.Line($"{target}.Children.Add({pane});");
                        break;
                    case "children":
                        foreach (var child in children) { output.Line($"{target}.Children.Add({_byId[child.Element.Id].Variable});"); }
                        break;
                    case "content":
                        string member = typeof(A.Border).IsAssignableFrom(item.Descriptor.RuntimeType) ? "Child" : "Content";
                        output.Line($"{target}.{member} = {_byId[children[0].Element.Id].Variable};");
                        break;
                    default:
                        throw Mapping(element.Id, slot.Id);
                }
            }
        }

        private string Header(DesignChild child, string fallback) =>
            child.Properties.TryGetValue(BuiltInDesignControls.TabHeader, out var value) && _library.Resolve(value, typeof(string)) is string text
                ? ValueCodec.Quote(FormatRules.CheckText(text, "$.tab.header")) : ValueCodec.Quote(fallback);

        private void NoteTabSettings(DesignChild child)
        {
            if (child.Properties.ContainsKey(BuiltInDesignControls.TabHeaderTemplate))
            {
                Note("Tab header appearances are preserved in the design but not generated; Avalonia tabs use their theme.");
            }
            if (child.Properties.TryGetValue("is-closable", out var closable) && closable.LiteralValue is true)
            {
                Note("Closable tabs are preserved in the design but not generated; Avalonia tab items have no close button.");
            }
        }

        // ---- Window ---------------------------------------------------------------------------------------------

        private void EmitWindow(SourceWriter output)
        {
            var window = document.Window;
            output.Line("// The window.");
            foreach (var entry in window.Properties.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var property = DesignValues.WindowProperties.First(p => p.Id == entry.Key);
                var value = _library.Resolve(entry.Value, property.ValueType);
                switch (entry.Key)
                {
                    case "title":
                        output.Line($"Title = {ValueCodec.Quote(FormatRules.CheckText((string?)value ?? "", "$.window.title"))};");
                        break;
                    case "chrome" when value is WindowChromeMode.Custom:
                        output.Line("// Custom chrome: the form draws its own title bar, so the system title bar is removed.");
                        output.Line($"WindowDecorations = {Value(A.WindowDecorations.BorderOnly)};");
                        break;
                    case "resizable" when value is false:
                        output.Line("CanResize = false;");
                        break;
                    case "minimum-client-size" when value is WindowSize minimum:
                        output.Line($"MinWidth = {D(minimum.Width)};");
                        output.Line($"MinHeight = {D(minimum.Height)};");
                        break;
                    case "maximum-client-size" when value is WindowSize maximum:
                        output.Line($"MaxWidth = {D(maximum.Width)};");
                        output.Line($"MaxHeight = {D(maximum.Height)};");
                        break;
                }
            }
            output.Line($"Width = {D(window.ClientSize.Width)};");
            output.Line($"Height = {D(window.ClientSize.Height)};");
            if (document.Features.StartupPlacement != WindowStartupPlacement.Default)
            {
                output.Line($"WindowStartupLocation = {Value(document.Features.StartupPlacement == WindowStartupPlacement.CenterOwner ? A.WindowStartupLocation.CenterOwner : A.WindowStartupLocation.CenterScreen)};");
            }
            if (document.Features.IconResourceId is Guid icon)
            {
                var image = (RasterImage)_library.Get(icon);
                string resource = AssetResource(image, "$.features.iconResourceId");
                AddStreamHelper();
                output.Line($"Icon = new {T(typeof(A.WindowIcon))}(__OpenAsset({ValueCodec.Quote(resource)}));");
            }
        }

        private void EmitEvents(SourceWriter output)
        {
            var lines = new List<string>();
            foreach (var entry in document.Window.EventHandlers.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var descriptor = registry.WindowEvents.FirstOrDefault(item => item.Id == entry.Key) ?? throw Mapping(document.Window.Id, entry.Key);
                var eventName = IsView ? entry.Key == "opened" ? "Loaded" : "Unloaded" : descriptor.ClrEvent;
                lines.Add($"{eventName} += {Handler(entry.Value, descriptor)};");
            }
            foreach (var item in _elements)
            {
                foreach (var entry in item.Element.EventHandlers.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    var descriptor = item.Descriptor.Events.FirstOrDefault(candidate => candidate.Id == entry.Key) ?? throw Mapping(item.Element.Id, entry.Key);
                    if (descriptor.ClrEvent is not { } name)
                    {
                        lines.Add($"// Not generated: {Label(item)} {descriptor.DisplayName} -> {entry.Value}. Avalonia has no matching event.");
                        Note($"{Label(item)}: the {descriptor.DisplayName} event has no Avalonia equivalent and is not connected.");
                        continue;
                    }
                    lines.Add($"{item.Variable}.{name} += {Handler(entry.Value, descriptor)};");
                }
            }
            if (lines.Count == 0) { return; }
            output.Line("// Connect events to the handlers in the handwritten partial class.");
            foreach (string line in lines) { output.Line(line); }
        }

        private string Handler(string name, DesignEventDescriptor descriptor)
        {
            string identifier = Id(name);
            string args = ValueCodec.TypeName(descriptor.HandlerEventArgsType ?? typeof(EventArgs));
            if (_memberKeys.Add((identifier, args)))
            {
                _members.Add(new(CSharpHandwrittenMemberKind.EventHandler, identifier,
                    $"private void {identifier}(object? sender, {args} e)\n{{\n}}"));
            }
            return identifier;
        }

        // ---- Values ---------------------------------------------------------------------------------------------

        /// <summary>
        /// The expression of an authored value assigned to an Avalonia member of type <paramref name="target"/>. Values
        /// that come from named resources become shared locals, so the generated code shows where each one is used.
        /// </summary>
        private string ValueExpression(Type target, string member, DesignValue? authored, object? value, string path)
        {
            object? key = authored switch
            {
                DesignResourceReference reference => reference.Key,
                DesignResourceIdReference reference => reference.Id,
                _ => null
            };
            if (key is null) { return Literal(target, member, value, path); }
            if (_valueLocals.TryGetValue((key, target), out var local)) { return local; }
            string hint = key is Guid id && document.ResourceLibrary.TryGetValue(id, out var resource) ? LocalHint(resource.Name)
                : key is string name ? LocalHint(name) : "resource";
            string expression = Literal(target, member, value, path);
            local = Local(readable ? hint : "resource");
            _resources.Line($"var {local} = {expression};");
            _valueLocals.Add((key, target), local);
            return local;
        }

        private string Literal(Type target, string member, object? value, string path)
        {
            Type raw = Nullable.GetUnderlyingType(target) ?? target;
            if (value is CursorShape shape && raw == typeof(Avalonia.Input.Cursor))
            {
                return $"new {T(typeof(Avalonia.Input.Cursor))}({Value(AvaloniaRealization.Cursor(shape))})";
            }
            if (value is RasterImage image && raw.IsAssignableFrom(typeof(AM.Imaging.Bitmap))) { return BitmapLocal(image, path); }
            object? converted = AvaloniaRealization.Convert(value, target, member);
            return converted is null || IsAvaloniaValue(converted) ? Value(converted) : PdSource(target, value, path);
        }

        private static bool IsAvaloniaValue(object value)
        {
            Type type = value.GetType();
            return type.IsPrimitive || value is string or TimeSpan || type.Namespace?.StartsWith("Avalonia", StringComparison.Ordinal) == true;
        }

        private string PdSource(Type type, object? value, string path) => _codec.Source(type, value, path, Asset);

        private static string D(double value) => ValueCodec.Double(value);

        private static string Bool(bool value) => value ? "true" : "false";

        /// <summary>The C# expression of an Avalonia value.</summary>
        private string Value(object? value)
        {
            switch (value)
            {
                case null: return "null";
                case string text: return ValueCodec.Quote(FormatRules.CheckText(text, "$"));
                case bool flag: return Bool(flag);
                case double number:
                    return double.IsNaN(number) ? "double.NaN" : double.IsPositiveInfinity(number) ? "double.PositiveInfinity"
                        : double.IsNegativeInfinity(number) ? "double.NegativeInfinity" : D(number);
                case int number: return number.ToString(CultureInfo.InvariantCulture);
                case TimeSpan span: return $"global::System.TimeSpan.FromTicks({span.Ticks.ToString(CultureInfo.InvariantCulture)}L)";
                case Enum member:
                    string type = T(member.GetType());
                    return Enum.IsDefined(member.GetType(), member) && Enum.GetName(member.GetType(), member) is { } name
                        ? type + "." + name
                        : $"({type}){System.Convert.ToInt64(member, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)}";
                case Avalonia.Thickness t:
                    return t.IsUniform ? $"new {T(typeof(Avalonia.Thickness))}({D(t.Left)})"
                        : $"new {T(typeof(Avalonia.Thickness))}({D(t.Left)}, {D(t.Top)}, {D(t.Right)}, {D(t.Bottom)})";
                case Avalonia.CornerRadius c:
                    return c.IsUniform ? $"new {T(typeof(Avalonia.CornerRadius))}({D(c.TopLeft)})"
                        : $"new {T(typeof(Avalonia.CornerRadius))}({D(c.TopLeft)}, {D(c.TopRight)}, {D(c.BottomRight)}, {D(c.BottomLeft)})";
                case AM.Color color:
                    return $"{T(typeof(AM.Color))}.FromArgb({color.A}, {color.R}, {color.G}, {color.B})";
                case AM.SolidColorBrush solid:
                    return $"new {T(typeof(AM.SolidColorBrush))}({Value(solid.Color)})";
                case AM.LinearGradientBrush linear:
                    return $"new {T(typeof(AM.LinearGradientBrush))} {{ StartPoint = {Value(linear.StartPoint)}, EndPoint = {Value(linear.EndPoint)}, " +
                        $"GradientStops = {Stops(linear.GradientStops)} }}";
                case AM.RadialGradientBrush radial:
                    return $"new {T(typeof(AM.RadialGradientBrush))} {{ Center = {Value(radial.Center)}, GradientOrigin = {Value(radial.GradientOrigin)}, " +
                        $"RadiusX = {Value(radial.RadiusX)}, RadiusY = {Value(radial.RadiusY)}, GradientStops = {Stops(radial.GradientStops)} }}";
                case Avalonia.RelativePoint point:
                    return $"new {T(typeof(Avalonia.RelativePoint))}({D(point.Point.X)}, {D(point.Point.Y)}, {Value(point.Unit)})";
                case Avalonia.RelativeScalar scalar:
                    return $"new {T(typeof(Avalonia.RelativeScalar))}({D(scalar.Scalar)}, {Value(scalar.Unit)})";
                case AM.FontFamily family:
                    return FontFamilyExpression(family.Name);
                case A.GridLength length:
                    return length.GridUnitType == A.GridUnitType.Auto ? $"{T(typeof(A.GridLength))}.Auto"
                        : $"new {T(typeof(A.GridLength))}({D(length.Value)}, {Value(length.GridUnitType)})";
            }
            throw FormatRules.Fail("PD2003", "$", $"No approved C# mapping for {value.GetType().Name}.");
        }

        private string Stops(AM.GradientStops stops) =>
            $"new {T(typeof(AM.GradientStops))} {{ " +
            string.Join(", ", stops.Select(stop => $"new {T(typeof(AM.GradientStop))}({Value(stop.Color)}, {D(stop.Offset)})")) + " }";

        /// <summary>
        /// A font family. Families supplied by a font embedded in the design load from the application's Avalonia
        /// resources; other families are system fonts.
        /// </summary>
        private string FontFamilyExpression(string family)
        {
            if (!_embeddedFonts.TryGetValue(family, out var face)) { return $"new {T(typeof(AM.FontFamily))}({ValueCodec.Quote(family)})"; }
            _fontAssets.Add(_binary.Register(face, "$.fonts." + family));
            AddHelper("__EmbeddedFont", $$"""
                /// <summary>A font family from the fonts that the form embeds as Avalonia resources.</summary>
                private static {{T(typeof(AM.FontFamily))}} __EmbeddedFont(string family) =>
                    new($"avares://{typeof({{_className}}).Assembly.GetName().Name}/{{AssetDirectory}}/fonts#{family}");
                """);
            return $"__EmbeddedFont({ValueCodec.Quote(family)})";
        }

        // ---- Assets ---------------------------------------------------------------------------------------------

        private string AssetResource(RasterImage image, string path) => AssetPrefix + _binary.Register(image, path);

        private void AddStreamHelper() => AddHelper("__OpenAsset", $$"""
            /// <summary>Opens a file that the form embeds in the application assembly.</summary>
            private static global::System.IO.Stream __OpenAsset(string name) =>
                typeof({{_className}}).Assembly.GetManifestResourceStream(name)
                    ?? throw new global::System.IO.FileNotFoundException("A generated form asset is missing.", name);
            """);

        /// <summary>An Avalonia bitmap decoded once from an embedded image.</summary>
        private string BitmapLocal(RasterImage image, string path)
        {
            string resource = AssetResource(image, path);
            if (_bitmaps.TryGetValue(resource, out var local)) { return local; }
            local = Local("bitmap");
            AddStreamHelper();
            string type = T(typeof(AM.Imaging.Bitmap));
            _resources.Line($"{type} {local};");
            _resources.Line($"using (var stream = __OpenAsset({ValueCodec.Quote(resource)}))");
            _resources.Line($"    {local} = new {type}(stream);");
            _bitmaps.Add(resource, local);
            return local;
        }

        /// <summary>A ProjectPD image or font face, for ProjectPD controls and values.</summary>
        private string Asset(string hash, int? face)
        {
            if (_pdAssets.TryGetValue((hash, face), out var local)) { return local; }
            local = Local(face is null ? "image" : "fontFace");
            AddStreamHelper();
            AddHelper("__PdAssets", """
                private static readonly global::System.Lazy<global::PD.Rendering.AssetServices> __PdAssets =
                    new(global::PD.Rendering.Skia.SkiaAssetServices.Create);
                """);
            string loader = face is int index
                ? $"__PdAssets.Value.Fonts.Load(stream, {index.ToString(CultureInfo.InvariantCulture)})"
                : "__PdAssets.Value.Images.Decode(stream)";
            string type = face is null ? "global::PD.Rendering.Images.RasterImage" : "global::PD.Rendering.Text.FontFace";
            _resources.Line($"{type} {local};");
            _resources.Line($"using (var stream = __OpenAsset({ValueCodec.Quote(AssetPrefix + hash)}))");
            _resources.Line($"    {local} = {loader};");
            _pdAssets.Add((hash, face), local);
            return local;
        }

        /// <summary>
        /// The MSBuild items of the form: embedded assets with their license notices, embedded fonts as Avalonia
        /// resources, and the ProjectPD reference when the form needs it. The handwritten project imports this file.
        /// </summary>
        private string FormProps(ImmutableArray<CSharpOutputFile>.Builder output, bool requiresProjectPD)
        {
            var props = new SourceWriter();
            props.Line("<!-- Generated by PDV Studio. Regeneration replaces this file. -->");
            props.Line("<Project>");
            // In a project, Generated/ProjectAssets.props references ProjectPD once for all forms.
            if (requiresProjectPD && standalone) { ProjectPDReference(props); }
            if (_binary.Entries.Any())
            {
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
                    string notice = $"assets/{hash}.license.txt";
                    output.Add(TextFile($"{AssetDirectory}/{notice}", license.Notice));
                    props.Line($"    <None Update=\"$(MSBuildThisFileDirectory){notice}\" CopyToOutputDirectory=\"PreserveNewest\" CopyToPublishDirectory=\"PreserveNewest\" />");
                    if (entry.Value.Kind == "font" && _fontAssets.Contains(hash))
                    {
                        string font = $"fonts/{hash}{FontExtension(entry.Value.Bytes)}";
                        output.Add(new($"{AssetDirectory}/{font}", ImmutableArray.CreateRange(entry.Value.Bytes)));
                        props.Line($"    <AvaloniaResource Include=\"$(MSBuildThisFileDirectory){font}\" Link=\"{AssetDirectory}/{font}\" />");
                    }
                    if (entry.Value.Kind != "font" || _pdAssets.Keys.Any(key => key.Hash == hash))
                    {
                        string file = $"assets/{hash}.{entry.Value.Kind}";
                        output.Add(new($"{AssetDirectory}/{file}", ImmutableArray.CreateRange(entry.Value.Bytes)));
                        props.Line($"    <EmbeddedResource Include=\"$(MSBuildThisFileDirectory){file}\" LogicalName=\"{AssetPrefix}{hash}\" />");
                    }
                }
                props.Line("  </ItemGroup>");
            }
            props.Line("</Project>");
            return props.ToString();
        }

        private static string FontExtension(byte[] bytes) =>
            bytes.Length >= 4 && bytes[0] == 'O' && bytes[1] == 'T' && bytes[2] == 'T' && bytes[3] == 'O' ? ".otf"
            : bytes.Length >= 4 && bytes[0] == 't' && bytes[1] == 't' && bytes[2] == 'c' && bytes[3] == 'f' ? ".ttc" : ".ttf";

        private static DesignAuthoringException Mapping(Guid id, string value) =>
            FormatRules.Fail("PD2003", "$.element", $"No approved C# mapping for '{value}'.", id: id);
    }

    /// <summary>The MSBuild reference to ProjectPD's controls, for applications that use them.</summary>
    internal static void ProjectPDReference(SourceWriter props)
    {
        props.Line("  <!-- This application uses ProjectPD. Outside a checkout restore from the distributed SDK feed. -->");
        props.Line("  <!-- command-line builds find a ProjectPD checkout above the project, or take -p:ProjectPDRoot=path. -->");
        props.Line("  <PropertyGroup>");
        props.Line("    <ProjectPDRoot Condition=\"'$(ProjectPDRoot)' == ''\">$([MSBuild]::GetDirectoryNameOfFileAbove('$(MSBuildProjectDirectory)', 'ProjectPD.slnx'))</ProjectPDRoot>");
        props.Line("    <RestoreConfigFile Condition=\"'$(RestoreConfigFile)' == '' and '$(ProjectPDRoot)' != '' and Exists('$(ProjectPDRoot)/NuGet.Config')\">$(ProjectPDRoot)/NuGet.Config</RestoreConfigFile>");
        props.Line("  </PropertyGroup>");
        props.Line("  <ItemGroup Condition=\"'$(ProjectPDRoot)' != '' and Exists('$(ProjectPDRoot)/src/PD.Controls/PD.Controls.csproj')\">");
        props.Line("    <ProjectReference Include=\"$(ProjectPDRoot)/src/PD.Controls/PD.Controls.csproj\" />");
        props.Line("  </ItemGroup>");
        var sdk = System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(
            typeof(CSharpFormGenerator).Assembly).Single(a => a.Key == "ProjectPDSdk").Value;
        props.Line("  <ItemGroup Condition=\"'$(ProjectPDRoot)' == '' or !Exists('$(ProjectPDRoot)/src/PD.Controls/PD.Controls.csproj')\">");
        props.Line($"    <PackageReference Include=\"ProjectPD.Controls\" Version=\"[{sdk}]\" />");
        props.Line("  </ItemGroup>");
    }

    internal sealed class SourceWriter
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
