using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Layout;

namespace PD.Serialization.CSharp;

public sealed partial class CSharpFormGenerator
{
    private sealed partial class FormEmitter
    {
        private void EmitApplicationConnections(SourceWriter output, ValueCodec codec)
        {
            output.Line("internal global::PD.Controls.FormConnections? __ConnectionOverrides { get; init; }");
            output.Line("private static T __Resolve<T>(global::System.Func<T?> getOverride, global::System.Func<T> getDefault) where T : class");
            output.Line("{");
            output.Line("    try { return getOverride() ?? getDefault(); }");
            output.Line("    catch (global::System.Collections.Generic.KeyNotFoundException) { return getDefault(); }");
            output.Line("}");
            output.Line("internal void ConnectApplication(global::PD.Controls.ApplicationHost host, global::PD.Controls.ApplicationWindow window, global::PD.Controls.FormConnections connections)");
            output.Line("{");
            output.Line("    if (!__windowConnected || __applicationConnected)");
            output.Line("        throw new global::System.InvalidOperationException(\"ConnectApplication requires an initialized window and can run once.\");");
            output.Line("    __applicationConnected = true;");
            var features = document.Features;
            foreach (var binding in features.Bindings.OrderBy(item => item.TargetId).ThenBy(item => item.PropertyId, StringComparer.Ordinal))
            {
                var item = _byId[binding.TargetId];
                PropertyDefinition property = DesignModel.FindProperty(item.Descriptor, item.Slot, binding.PropertyId)!.Property;
                var source = features.Sources.First(entry => entry.Id == binding.SourceId);
                Type sourceType = codec.ResolveTag(source.ValueTag, "$.features.sources");
                string targetName = ValueCodec.TypeName(property.ValueType);
                string sourceName = ValueCodec.TypeName(sourceType);
                string getter = $"GetSource<{sourceName}>({ValueCodec.Quote(binding.SourceId)})";
                string sourceExpression = Resolve(getter);
                string converterExpression = "";
                if (binding.ConverterId is { } converterId)
                {
                    var info = features.Converters.First(entry => entry.Id == converterId);
                    if (codec.ResolveTag(info.TargetValueTag, "$.features.converters") != property.ValueType)
                    {
                        throw Mapping(binding.TargetId, binding.PropertyId + " converter type");
                    }
                    converterExpression = Resolve(
                        $"GetConverter<{sourceName}, {targetName}>({ValueCodec.Quote(converterId)})") + ", ";
                }
                else if (sourceType != property.ValueType)
                {
                    throw Mapping(binding.TargetId, binding.PropertyId + " requires a typed converter");
                }
                string options = $"new global::PD.Core.BindingOptions<{targetName}>(global::PD.Core.BindingMode.{binding.Mode}, " +
                    $"global::PD.Core.BindingUpdateTrigger.{binding.UpdateTrigger})";
                var substitutions = new List<string>();
                if (binding.FallbackValue is { } fallback)
                {
                    substitutions.Add("HasFallbackValue = true");
                    substitutions.Add("FallbackValue = " + RuntimeValue(fallback, property.ValueType));
                }
                if (binding.NullValue is { } nullValue)
                {
                    substitutions.Add("HasNullValue = true");
                    substitutions.Add("NullValue = " + RuntimeValue(nullValue, property.ValueType));
                }
                if (substitutions.Count != 0) { options += " { " + string.Join(", ", substitutions) + " }"; }
                output.Line($"    window.Own({item.Variable}.Bind({PropertyExpression(property)}, {sourceExpression}, host.Dispatcher, {converterExpression}{options}));");
            }
            foreach (var command in features.Commands.OrderBy(item => item.TargetId))
            {
                string target = _byId[command.TargetId].Variable;
                output.Line($"    {target}.Command = host.Commands.GetRequired({ValueCodec.Quote(command.CommandId)});");
                if (command.Parameter is { } parameter)
                {
                    output.Line($"    {target}.CommandParameter = {RuntimeValue(parameter, parameter.LiteralType!)};");
                }
                if (_byId[command.TargetId].Descriptor.RuntimeType == typeof(MenuItem) &&
                    features.Shortcuts.FirstOrDefault(item => item.CommandId == command.CommandId) is { } shortcut)
                {
                    string label = MenuOwnershipText(shortcut.Gesture);
                    output.Line($"    {target}.ShortcutDisplayText = {ValueCodec.Quote(label)};");
                }
            }
            foreach (var caption in features.CaptionButtons.OrderBy(item => item.TargetId))
            {
                output.Line($"    {_byId[caption.TargetId].Variable}.Command = window.GetCaptionCommand(global::PD.Controls.WindowCaptionAction.{caption.Action});");
            }
            foreach (var inspection in features.Inspections.OrderBy(item => item.TargetId))
            {
                string getter = $"GetInspection({ValueCodec.Quote(inspection.SourceId)})";
                output.Line($"    {_byId[inspection.TargetId].Variable}.Source = {Resolve(getter)};");
            }
            foreach (var shortcut in features.Shortcuts.OrderBy(item => item.ScopeId).ThenBy(item => item.CommandId, StringComparer.Ordinal)
                .ThenBy(item => item.Gesture.KeyKind).ThenBy(item => item.Gesture.Modifiers).ThenBy(item => item.Gesture.Key))
            {
                string gesture = codec.Source(typeof(ShortcutGesture), shortcut.Gesture, "$.features.shortcuts", Asset);
                string parameter = shortcut.Parameter is { } value ? RuntimeValue(value, value.LiteralType!) : "null";
                string scope = shortcut.ScopeId is Guid id ? _byId[id].Variable : "null";
                string shortcutExpression = $"new global::PD.Controls.ShortcutBinding({gesture}, host.Commands.GetRequired({ValueCodec.Quote(shortcut.CommandId)}), {parameter})";
                output.Line($"    window.Own(window.Root.RegisterShortcut({shortcutExpression} {{ AllowRepeat = {Bool(shortcut.AllowRepeat)}, AllowInTextEditor = {Bool(shortcut.AllowInTextEditor)} }}, {scope}));");
            }
            foreach (var transition in features.Transitions.OrderBy(item => item.TargetId).ThenBy(item => item.PropertyId, StringComparer.Ordinal))
            {
                var item = _byId[transition.TargetId];
                PropertyDefinition property = DesignModel.FindProperty(item.Descriptor, item.Slot, transition.PropertyId)!.Property;
                string options = codec.Source(typeof(TransitionOptions), transition.Options, "$.features.transitions", Asset);
                output.Line($"    window.Own(global::PD.Controls.ControlTransitions.Attach(host.Animations, {item.Variable}, {PropertyExpression(property)}, {options}));");
            }
            output.Line("}");

            string RuntimeValue(DesignValue authored, Type type)
            {
                object? value = _library.Resolve(authored, type);
                var original = codec.SharedExpression;
                codec.SharedExpression = null;
                try { return codec.Source(type, value, "$.features", Asset); }
                finally { codec.SharedExpression = original; }
            }
        }

        private static string Resolve(string getter) =>
            $"__Resolve(() => __ConnectionOverrides?.{getter}, () => connections.{getter})";

        private static string MenuOwnershipText(ShortcutGesture gesture)
        {
            string label = gesture.Modifiers.HasFlag(PD.Platform.KeyModifiers.Control) ? "Ctrl+" : "";
            if (gesture.Modifiers.HasFlag(PD.Platform.KeyModifiers.Shift)) { label += "Shift+"; }
            return label + gesture.Key;
        }

        private string TabSettings(DesignChild child, ValueCodec codec)
        {
            var settings = new List<string>();
            if (child.Properties.TryGetValue(BuiltInDesignControls.TabHeaderTemplate, out var appearance))
            {
                settings.Add("HeaderTemplate = " + Assignment(codec, typeof(ControlTemplate), appearance, "$.tab.headerTemplate"));
            }
            if (child.Properties.TryGetValue("is-closable", out var closable))
            {
                settings.Add("IsClosable = " + Assignment(codec, typeof(bool), closable, "$.tab.isClosable"));
            }
            return settings.Count == 0 ? "" : " { " + string.Join(", ", settings) + " }";
        }

        private void EmitTree(SourceWriter output, ElementMapping item, ValueCodec codec)
        {
            if (document.Features.Trees.FirstOrDefault(tree => tree.TargetId == item.Element.Id) is not { } tree) { return; }
            output.Line($"{item.Variable}.Items = [{string.Join(", ", tree.Roots.Select(Node))}];");

            string Node(DesignTreeItem node)
            {
                string icon = node.IconResourceId is Guid id ? IconExpression(id, LibraryExpression(id, codec)) : "null";
                return $"new global::PD.Controls.TreeItem({ValueCodec.Quote(node.Id)}, {ValueCodec.Quote(node.Text)}, " +
                    $"[{string.Join(", ", node.Children.Select(Node))}], {icon})";
            }
        }

        private void EmitWorkspace(SourceWriter output, ElementMapping item, DesignChild[] children, ValueCodec codec)
        {
            WorkspaceLayout layout = document.Features.Workspaces.FirstOrDefault(entry => entry.TargetId == item.Element.Id)?.Layout ??
                DesignRealization.DefaultWorkspace([.. children.Select(child => new DockPane(
                    DesignApplicationFeatures.Read(child.Properties, "dock-role", DockRole.Document),
                    new TabItem(child.Element.Id.ToString("N"), "", new Canvas())))]);
            output.Line($"{item.Variable}.SetWorkspace([");
            foreach (var child in children)
            {
                string header = child.Properties.TryGetValue("header", out var value)
                    ? Assignment(codec, typeof(string), value, "$.pane.header") : "\"Pane\"";
                var role = DesignApplicationFeatures.Read(child.Properties, "dock-role", DockRole.Document);
                string variable = _byId[child.Element.Id].Variable;
                output.Line($"    new global::PD.Controls.DockPane(global::PD.Controls.DockRole.{role}, " +
                    $"new global::PD.Controls.TabItem(\"{child.Element.Id:N}\", {header}, {variable}){TabSettings(child, codec)}),");
            }
            output.Line($"], {codec.Source(typeof(WorkspaceLayout), layout, "$.features.workspaces", Asset)});");
        }

        private static string PropertyExpression(PropertyDefinition property)
        {
            if (property == PD.Themes.Styling.ClassesProperty) { return "global::PD.Themes.Styling.ClassesProperty"; }
            if (property == WindowChrome.HitRoleProperty) { return "global::PD.Core.WindowChrome.HitRoleProperty"; }
            if (property == ToolTipService.TextProperty) { return "global::PD.Controls.ToolTipService.TextProperty"; }
            if (property == ToolTipService.DelayProperty) { return "global::PD.Controls.ToolTipService.DelayProperty"; }
            return $"{ValueCodec.TypeName(property.OwnerType)}.{property.Name}Property";
        }

        private static string Bool(bool value) => value ? "true" : "false";
    }
}

public sealed record CSharpProjectOutput(ImmutableArray<CSharpOutputFile> Files,
    ImmutableDictionary<Guid, CSharpFormOutput> Forms);

public sealed class CSharpApplicationGenerator(DesignControlRegistry registry)
{
    private readonly CSharpFormGenerator _generator = new(registry);

    public CSharpProjectOutput Generate(DesignProjectDocument project, IReadOnlyDictionary<Guid, DesignDocument> forms,
        DesignDocument? sharedLibrary = null)
    {
        DesignProjectCodec.Validate(project);
        ArgumentNullException.ThrowIfNull(forms);
        if (forms.Count != project.Forms.Length || (project.SharedLibraryPath is null) != (sharedLibrary is null))
        {
            throw FormatRules.Fail("PD2201", "$", "Provide exactly the project forms and its declared shared library.");
        }
        if (sharedLibrary is not null)
        {
            if (sharedLibrary.Window.Content is not null || !sharedLibrary.Features.IsEmpty)
            {
                throw FormatRules.Fail("PD2201", "$.sharedLibraryPath", "Expected a resource-only version 2 form.");
            }
            new DesignDocumentCodec(registry).Write(Stream.Null, sharedLibrary, FormatRules.LibraryVersion(sharedLibrary));
        }
        var outputs = ImmutableDictionary.CreateBuilder<Guid, CSharpFormOutput>();
        var files = ImmutableArray.CreateBuilder<CSharpOutputFile>();
        var identities = new HashSet<Guid> { project.Id };
        if (sharedLibrary is not null) { identities.Add(sharedLibrary.Id); identities.Add(sharedLibrary.Window.Id); }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ProjectForms", "Startup" };
        var ns = string.Join(".", project.Namespace.Split('.').Select(CSharpFormGenerator.Identifier));
        var source = new System.Text.StringBuilder();
        source.AppendLine("// <auto-generated by ProjectPD>").AppendLine("#nullable enable")
            .AppendLine($"namespace {ns};")
            .AppendLine("public sealed class ProjectForms(global::PD.Controls.ApplicationHost host, global::PD.Controls.FormConnections connections)")
            .AppendLine("{")
            .AppendLine("    private readonly global::System.Collections.Generic.Dictionary<global::System.Guid, object> __resources = new();")
            .AppendLine("    private readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::PD.Controls.ApplicationWindow, string> __owners = new();");
        foreach (DesignProjectForm entry in project.Forms)
        {
            if (!forms.TryGetValue(entry.FormId, out var document) || document.Id != entry.FormId ||
                !identities.Add(document.Id) || !identities.Add(document.Window.Id) || !names.Add(document.Window.Name))
            {
                throw FormatRules.Fail("PD2201", "$.forms", $"Invalid identity or generated type for '{entry.DisplayName}'.");
            }
            string method = CSharpFormGenerator.Identifier("Create" + document.Window.Name);
            string type = CSharpFormGenerator.Identifier(document.Window.Name);
            var output = _generator.GenerateForm(document, new(project.Namespace, $"Form_{document.Id:N}")
            {
                SourceStyle = (CSharpFormSourceStyle)project.Generation.SourceStyle
            }, sharedLibrary, hosted: true);
            outputs.Add(entry.FormId, output);
            files.AddRange(output.Files);
            source.AppendLine($"    public global::PD.Controls.ApplicationWindow {method}(global::PD.Controls.ApplicationWindow? owner = null, global::PD.Controls.FormConnections? overrides = null)")
                .AppendLine("    {");
            if (entry.OwnerFormId is Guid owner)
            {
                source.AppendLine($"        if (owner is null || !__owners.TryGetValue(owner, out var ownerId) || ownerId != \"{owner:N}\")")
                    .AppendLine("            throw new global::System.ArgumentException(\"Provide an open instance of the declared owning form.\", nameof(owner));");
            }
            else
            {
                source.AppendLine("        if (owner is not null) throw new global::System.ArgumentException(\"This form is independent.\", nameof(owner));");
            }
            source.AppendLine($"        var form = new {type} {{ __SharedResources = __resources, __ConnectionOverrides = overrides }};")
                .AppendLine("        var created = host.CreateWindow(form.CreateWindowOptions(host.Assets), window =>")
                .AppendLine("        {")
                .AppendLine("            form.InitializeComponent(window.Root, host.Assets);")
                .AppendLine("            form.ConnectWindowEvents(window.Window);")
                .AppendLine("            form.ConnectApplication(host, window, connections);")
                .AppendLine($"        }}, owner, modal: {(entry.WindowKind == DesignWindowKind.Modal ? "true" : "false")});")
                .AppendLine($"        __owners.Add(created, \"{entry.FormId:N}\");")
                .AppendLine("        return created;")
                .AppendLine("    }");
        }
        source.AppendLine("    public global::PD.Controls.ApplicationWindow CreateStartup(global::PD.Controls.FormConnections? overrides = null) =>")
            .AppendLine($"        {CSharpFormGenerator.Identifier("Create" + forms[project.StartupFormId].Window.Name)}(overrides: overrides);")
            .AppendLine("}");
        files.Add(CSharpFormGenerator.TextFile("ProjectForms.g.cs", source.ToString()));
        var props = new System.Text.StringBuilder("<Project>\n");
        props.AppendLine("  <ItemGroup>")
            .AppendLine("    <Compile Remove=\"$(MSBuildThisFileDirectory)Form_*.g.cs;$(MSBuildThisFileDirectory)ProjectForms.g.cs\" />");
        foreach (var formSource in files.Where(file => file.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal)).ToArray())
        {
            props.AppendLine($"    <Compile Include=\"$(MSBuildThisFileDirectory){formSource.RelativePath}\" />");
        }
        props.AppendLine("  </ItemGroup>");
        foreach (var asset in files.Where(file => file.RelativePath.EndsWith("/assets.props", StringComparison.Ordinal)).ToArray())
        {
            props.AppendLine($"  <Import Project=\"$(MSBuildThisFileDirectory){asset.RelativePath}\" />");
        }
        props.AppendLine("</Project>");
        files.Add(CSharpFormGenerator.TextFile("ProjectAssets.props", props.ToString()));
        return new(files.ToImmutable(), outputs.ToImmutable());
    }
}
