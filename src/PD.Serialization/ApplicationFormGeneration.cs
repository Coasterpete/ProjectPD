using System.Collections.Immutable;
using System.Text.RegularExpressions;
using PD.Designer;
using PD.Geometry;
using A = Avalonia.Controls;
using AM = Avalonia.Media;

namespace PD.Serialization.CSharp;

public sealed partial class CSharpFormGenerator
{
    private static readonly Regex PropertyPath = new(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.CultureInvariant);

    private sealed partial class FormEmitter
    {
        private readonly Dictionary<string, string> _commandNames = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _converterNames = new(StringComparer.Ordinal);

        /// <summary>
        /// Commands and converters become partial properties that the handwritten class implements, so the compiler
        /// reports any that are missing and the developer owns what each one does.
        /// </summary>
        private void ReserveHandwrittenMembers()
        {
            var features = document.Features;
            if (features.IsEmpty) { return; }
            var commands = features.Commands.Select(item => item.CommandId).Concat(features.Shortcuts.Select(item => item.CommandId))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            foreach (string id in commands) { Reserve(id, "Command", _commandNames, CSharpHandwrittenMemberKind.Command); }
            var converters = features.Bindings.Select(item => item.ConverterId).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            foreach (string id in converters) { Reserve(id, "Converter", _converterNames, CSharpHandwrittenMemberKind.Converter); }

            void Reserve(string id, string suffix, Dictionary<string, string> names, CSharpHandwrittenMemberKind kind)
            {
                string name = MemberName(id, suffix);
                if (!_names.Add(name) || names.ContainsValue(name))
                {
                    throw FormatRules.Fail("PD2003", "$.features", $"'{id}' becomes the member {name}, which another name already uses.");
                }
                string baseName = name[..^suffix.Length];
                string field = "_" + char.ToLowerInvariant(name[0]) + name[1..];
                names.Add(id, name);
                _names.Add(field);
                string stub = kind == CSharpHandwrittenMemberKind.Command
                    ? $$"""
                        private ICommand? {{field}};

                        /// <summary>The '{{id}}' command. Buttons, menu items and shortcuts that use it run Execute{{baseName}}.</summary>
                        private partial ICommand {{name}} => {{field}} ??= new FormCommand(Execute{{baseName}});

                        private void Execute{{baseName}}(object? parameter)
                        {
                            // Write what the command does here.
                        }
                        """
                    : $$"""
                        private IValueConverter? {{field}};

                        /// <summary>
                        /// Converts the values of the bindings that use '{{id}}'. Replace the pass-through placeholder with your
                        /// own IValueConverter; two-way bindings also need ConvertBack.
                        /// </summary>
                        private partial IValueConverter {{name}} => {{field}} ??= new FuncValueConverter<object?, object?>(value => value);
                        """;
                _members.Add(new(kind, name, stub.Replace("\r\n", "\n", StringComparison.Ordinal)));
            }
        }

        private void EmitApplicationConnections(SourceWriter output)
        {
            var features = document.Features;
            if (!IsView) { EmitTitleBars(output); }
            if (features.IsEmpty) { return; }
            EmitBindings(output, features);
            EmitCommands(output, features);
            EmitShortcuts(output, features);
            EmitTransitions(output, features);
            if (!features.Inspections.IsEmpty)
            {
                output.Line("// Property grids show the rows that the DataContext provides.");
                foreach (var inspection in features.Inspections.OrderBy(item => item.TargetId))
                {
                    output.Line($"{_byId[inspection.TargetId].Variable}.Bind(global::PD.Controls.PropertyGrid.RowsProperty, " +
                        $"new {T("Avalonia.Data.ReflectionBinding")}({ValueCodec.Quote(BindingPath(inspection.SourceId))}));");
                }
            }
            if (!features.CaptionButtons.IsEmpty)
            {
                output.Line("// Caption buttons of the custom title bar.");
                string state = T(typeof(A.WindowState));
                foreach (var caption in features.CaptionButtons.OrderBy(item => item.TargetId))
                {
                    string action = caption.Action switch
                    {
                        WindowCaptionAction.Minimize => $"WindowState = {state}.Minimized",
                        WindowCaptionAction.ToggleMaximize => $"WindowState = WindowState == {state}.Maximized ? {state}.Normal : {state}.Maximized",
                        _ => "Close()"
                    };
                    output.Line($"{_byId[caption.TargetId].Variable}.Click += (_, _) => {action};");
                }
            }
        }

        private void EmitTitleBars(SourceWriter output)
        {
            bool custom = document.Window.Properties.TryGetValue("chrome", out var chrome) &&
                _library.Resolve(chrome, typeof(WindowChromeMode)) is WindowChromeMode.Custom;
            var bars = _elements.Where(item => item.Element.TypeId == "pd.window-title-bar").ToArray();
            if (!custom || bars.Length == 0) { return; }
            bool resizable = !(document.Window.Properties.TryGetValue("resizable", out var value) && _library.Resolve(value, typeof(bool)) is false);
            output.Line("// Drag the window by its custom title bar.");
            foreach (var bar in bars)
            {
                output.Line($"{bar.Variable}.PointerPressed += (_, e) =>");
                output.Line("{");
                output.Line("    if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { BeginMoveDrag(e); }");
                output.Line("};");
                if (resizable)
                {
                    string state = T(typeof(A.WindowState));
                    output.Line($"{bar.Variable}.DoubleTapped += (_, _) => WindowState = WindowState == {state}.Maximized ? {state}.Normal : {state}.Maximized;");
                }
            }
        }

        private static string BindingPath(string id) => PropertyPath.IsMatch(id) ? id :
            throw FormatRules.Fail("PD2003", "$.features.sources", $"The binding source '{id}' must be a property path such as Customer.Name.");

        private void EmitBindings(SourceWriter output, DesignFormFeatures features)
        {
            if (features.Bindings.IsEmpty) { return; }
            output.Line("// Bindings read their values from properties of the window's DataContext.");
            foreach (var binding in features.Bindings.OrderBy(item => item.TargetId).ThenBy(item => item.PropertyId, StringComparer.Ordinal))
            {
                var item = _byId[binding.TargetId];
                var property = DesignModel.FindProperty(item.Descriptor, item.Slot, binding.PropertyId) ?? throw Mapping(binding.TargetId, binding.PropertyId);
                var (owner, name) = property.Target switch
                {
                    DesignPropertyTarget.Member member => (item.Descriptor.RuntimeType, member.Name),
                    DesignPropertyTarget.Attached attached => (attached.Owner, attached.Name),
                    _ => (null, "")
                };
                if (owner is null || AvaloniaRealization.FindAvaloniaProperty(owner, name) is not { } avalonia)
                {
                    output.Line($"// Not generated: the binding of {Label(item)} {property.DisplayName}. It has no single Avalonia property.");
                    Note($"{Label(item)}: the binding of {property.DisplayName} is preserved but not generated; it has no single Avalonia property.");
                    continue;
                }
                var settings = new List<string>
                {
                    $"Mode = {T("Avalonia.Data.BindingMode")}.{binding.Mode}"
                };
                if (binding.Mode is BindingMode.TwoWay or BindingMode.OneWayToSource)
                {
                    string trigger = binding.UpdateTrigger switch
                    {
                        BindingUpdateTrigger.PropertyChanged => "PropertyChanged",
                        BindingUpdateTrigger.Explicit => "Explicit",
                        _ => "LostFocus"
                    };
                    settings.Add($"UpdateSourceTrigger = {T("Avalonia.Data.UpdateSourceTrigger")}.{trigger}");
                    if (binding.UpdateTrigger == BindingUpdateTrigger.EditCommit)
                    {
                        Note($"{Label(item)}: the edit-commit update of {property.DisplayName} is generated as LostFocus, Avalonia's nearest trigger.");
                    }
                }
                if (binding.ConverterId is { } converter) { settings.Add($"Converter = {_converterNames[converter]}"); }
                if (binding.FallbackValue is { } fallback)
                {
                    settings.Add($"FallbackValue = {Literal(avalonia.PropertyType, name, _library.Resolve(fallback, property.ValueType), "$.features.bindings")}");
                }
                if (binding.NullValue is { } nullValue)
                {
                    settings.Add($"TargetNullValue = {Literal(avalonia.PropertyType, name, _library.Resolve(nullValue, property.ValueType), "$.features.bindings")}");
                }
                output.Line($"{item.Variable}.Bind({PropertyField(owner, name)}, new {T("Avalonia.Data.ReflectionBinding")}({ValueCodec.Quote(BindingPath(binding.SourceId))}) {{ {string.Join(", ", settings)} }});");
            }
        }

        private void EmitCommands(SourceWriter output, DesignFormFeatures features)
        {
            if (features.Commands.IsEmpty) { return; }
            output.Line("// Commands are implemented in the handwritten partial class.");
            foreach (var command in features.Commands.OrderBy(item => item.TargetId))
            {
                var item = _byId[command.TargetId];
                output.Line($"{item.Variable}.Command = {_commandNames[command.CommandId]};");
                if (command.Parameter is { } parameter) { output.Line($"{item.Variable}.CommandParameter = {Parameter(parameter)};"); }
                if (item.Element.TypeId == "pd.menu-item" &&
                    features.Shortcuts.FirstOrDefault(entry => entry.CommandId == command.CommandId) is { } shortcut &&
                    Gesture(shortcut.Gesture) is { } gesture)
                {
                    output.Line($"{item.Variable}.InputGesture = {gesture};");
                }
            }
        }

        private void EmitShortcuts(SourceWriter output, DesignFormFeatures features)
        {
            if (features.Shortcuts.IsEmpty) { return; }
            output.Line("// Track pressed keys until release, including releases consumed by a control.");
            output.Line("var __pdPressedKeys = new global::System.Collections.Generic.HashSet<int>();");
            output.Line((IsView ? "Unloaded" : "Deactivated") + " += (_, _) => __pdPressedKeys.Clear();");
            output.Line("AddHandler(global::Avalonia.Input.InputElement.KeyUpEvent, (_, __keyUp) => __pdPressedKeys.Remove(__keyUp.PhysicalKey == default ? (int)__keyUp.Key : -(int)__keyUp.PhysicalKey), global::Avalonia.Interactivity.RoutingStrategies.Tunnel, true);");
            output.Line("AddHandler(global::Avalonia.Input.InputElement.KeyDownEvent, (_, __keyDown) =>");
            output.Line("{");
            output.Line("    bool __repeated = !__pdPressedKeys.Add(__keyDown.PhysicalKey == default ? (int)__keyDown.Key : -(int)__keyDown.PhysicalKey);");
            output.Line("    bool __editing = false;");
            output.Line("    for (var __scope = __keyDown.Source as global::Avalonia.Visual; __scope != null; __scope = global::Avalonia.VisualTree.VisualExtensions.GetVisualParent(__scope))");
            output.Line("    {");
            output.Line("        __editing |= __scope is global::Avalonia.Controls.TextBox;");
            foreach (var shortcut in features.Shortcuts.OrderBy(item => item.ScopeId).ThenBy(item => item.CommandId, StringComparer.Ordinal)
                .ThenBy(item => item.Gesture.KeyKind).ThenBy(item => item.Gesture.Modifiers).ThenBy(item => item.Gesture.Key))
            {
                if (ShortcutMatch(shortcut.Gesture) is not { } match)
                {
                    output.Line($"// Not generated: the {shortcut.Gesture.Modifiers}+{shortcut.Gesture.Key} shortcut has no Avalonia key gesture.");
                    Note($"The {shortcut.Gesture.Modifiers}+{shortcut.Gesture.Key} shortcut for '{shortcut.CommandId}' has no Avalonia key gesture and is not generated.");
                    continue;
                }
                string scope = shortcut.ScopeId is Guid id ? _byId[id].Variable : "this";
                string policy = (shortcut.AllowRepeat ? "" : " && !__repeated") + (shortcut.AllowInTextEditor ? "" : " && !__editing");
                output.Line($"        if (ReferenceEquals(__scope, {scope}){policy} && {match})");
                output.Line("        {");
                output.Line($"            var __command = this.{_commandNames[shortcut.CommandId]};");
                output.Line($"            object? __parameter = {(shortcut.Parameter is { } parameter ? Parameter(parameter) : "null")};");
                output.Line("            if (__command?.CanExecute(__parameter) == true)");
                output.Line("            {");
                output.Line("                __keyDown.Handled = true;");
                output.Line("                __command.Execute(__parameter);");
                output.Line("                return;");
                output.Line("            }");
                output.Line("        }");
            }
            output.Line("    }");
            output.Line("}, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);");
        }

        private string? ShortcutMatch(ShortcutGesture gesture)
        {
            if (gesture.KeyKind == ShortcutKeyKind.Logical)
            {
                return Gesture(gesture) is { } match ? $"{match}.Matches(__keyDown)" : null;
            }
            return AvaloniaRealization.PhysicalGesture(gesture) is { } physical
                ? $"__keyDown.PhysicalKey == global::Avalonia.Input.PhysicalKey.{physical.Key} && __keyDown.KeyModifiers == {Value(physical.Modifiers)}"
                : null;
        }

        private string? Gesture(ShortcutGesture gesture)
        {
            if (AvaloniaRealization.Gesture(gesture) is not { } key) { return null; }
            string modifiers = key.KeyModifiers == Avalonia.Input.KeyModifiers.None ? "" : ", " + Value(key.KeyModifiers);
            return $"new {T(typeof(Avalonia.Input.KeyGesture))}({Value(key.Key)}{modifiers})";
        }

        private string Parameter(DesignValue parameter)
        {
            object? value = _library.Resolve(parameter, parameter.LiteralType!);
            return value is null || IsAvaloniaValue(value) ? Value(value) : PdSource(parameter.LiteralType!, value, "$.features.parameter");
        }

        private void EmitTransitions(SourceWriter output, DesignFormFeatures features)
        {
            if (features.Transitions.IsEmpty) { return; }
            output.Line("// Transitions animate changes of these properties.");
            var started = new HashSet<Guid>();
            foreach (var transition in features.Transitions.OrderBy(item => item.TargetId).ThenBy(item => item.PropertyId, StringComparer.Ordinal))
            {
                var item = _byId[transition.TargetId];
                var property = DesignModel.FindProperty(item.Descriptor, item.Slot, transition.PropertyId) ?? throw Mapping(transition.TargetId, transition.PropertyId);
                var (owner, name) = property.Target switch
                {
                    DesignPropertyTarget.Member member => (item.Descriptor.RuntimeType, member.Name),
                    DesignPropertyTarget.Attached attached => (attached.Owner, attached.Name),
                    _ => (null, "")
                };
                var avalonia = owner is null ? null : AvaloniaRealization.FindAvaloniaProperty(owner, name);
                Type? valueType = avalonia is null ? null : Nullable.GetUnderlyingType(avalonia.PropertyType) ?? avalonia.PropertyType;
                string? transitionType = valueType == typeof(double) ? "Avalonia.Animation.DoubleTransition"
                    : valueType == typeof(Avalonia.Thickness) ? "Avalonia.Animation.ThicknessTransition"
                    : valueType == typeof(Avalonia.CornerRadius) ? "Avalonia.Animation.CornerRadiusTransition"
                    : valueType == typeof(AM.IBrush) ? "Avalonia.Animation.BrushTransition" : null;
                if (transitionType is null)
                {
                    output.Line($"// Not generated: the {property.DisplayName} transition of {Label(item)}. Avalonia has no matching transition.");
                    Note($"{Label(item)}: the {property.DisplayName} transition is preserved but not generated; Avalonia has no matching transition.");
                    continue;
                }
                if (started.Add(item.Element.Id)) { output.Line($"{item.Variable}.Transitions ??= new {T("Avalonia.Animation.Transitions")}();"); }
                var settings = new List<string>
                {
                    $"Property = {PropertyField(owner!, name)}", $"Duration = {Duration(transition.Options.Duration)}"
                };
                if (transition.Function is { } function)
                {
                    settings.Add($"Easing = new __PdEasing({Scalar(function, "$.features.transitions")})");
                    AddScalarEasing();
                }
                else if (transition.Options.Easing is { } easing) { settings.Add($"Easing = {Easing(easing)}"); }
                output.Line($"{item.Variable}.Transitions.Add(new {T(transitionType)} {{ {string.Join(", ", settings)} }});");
            }
            Note("Authored transitions run whenever their property changes; the legacy state triggers are preserved in the design.");
        }

        private static string Duration(TimeSpan duration) => duration.Ticks % TimeSpan.TicksPerMillisecond == 0
            ? $"global::System.TimeSpan.FromMilliseconds({ValueCodec.Double(duration.TotalMilliseconds)})"
            : $"global::System.TimeSpan.FromTicks({duration.Ticks}L)";

        /// <summary>
        /// Avalonia's built-in easings for the standard polynomial and sine curves; the ProjectPD definition for the
        /// curves Avalonia does not provide, so no authored easing changes shape.
        /// </summary>
        private string Easing(EasingFunction easing)
        {
            string direction = easing.Direction switch { EasingDirection.In => "In", EasingDirection.Out => "Out", _ => "InOut" };
            string? builtIn = easing.Kind switch
            {
                EasingKind.Linear => "LinearEasing",
                EasingKind.Quadratic or EasingKind.Cubic or EasingKind.Quartic or EasingKind.Quintic or EasingKind.Sine => $"{easing.Kind}Ease{direction}",
                _ => null
            };
            if (builtIn is not null) { return $"new {T("Avalonia.Animation.Easings." + builtIn)}()"; }
            AddScalarEasing();
            return $"new __PdEasing({PdSource(typeof(EasingFunction), easing, "$.features.transitions")})";
        }

        private void AddScalarEasing() =>
            AddHelper("__PdEasing", """
                /// <summary>Evaluates the authored ProjectPD function.</summary>
                private sealed class __PdEasing(global::PD.Geometry.IScalarFunction function) : global::Avalonia.Animation.Easings.Easing
                {
                    public override double Ease(double progress) => function.Evaluate(progress).Value;
                }
                """);

        private void EmitTree(SourceWriter output, ElementMapping item)
        {
            if (document.Features.Trees.FirstOrDefault(tree => tree.TargetId == item.Element.Id) is not { } tree) { return; }
            foreach (var root in tree.Roots) { output.Line($"{item.Variable}.Items.Add({Node(root)});"); }

            string Node(DesignTreeItem node)
            {
                string text = ValueCodec.Quote(FormatRules.CheckText(node.Text, "$.features.trees"));
                string header = text;
                if (node.IconResourceId is Guid id &&
                    _library.Resolve(new DesignResourceIdReference(id), typeof(ControlIcon)) is ControlIcon icon)
                {
                    header = $"new {T(typeof(A.StackPanel))} {{ Orientation = {Value(Avalonia.Layout.Orientation.Horizontal)}, Spacing = 4D, " +
                        $"Children = {{ {IconExpression(icon)}, new {T(typeof(A.TextBlock))} {{ Text = {text} }} }} }}";
                }
                string children = node.Children.IsEmpty ? "" : ", Items = { " + string.Join(", ", node.Children.Select(Node)) + " }";
                return $"new {T(typeof(A.TreeViewItem))} {{ Header = {header}{children} }}";
            }
        }

        private void EmitWorkspace(SourceWriter output, ElementMapping item)
        {
            var panes = DesignApplicationFeatures.Panes(item.Element);
            var layout = document.Features.Workspaces.FirstOrDefault(entry => entry.TargetId == item.Element.Id)?.Layout ??
                DesignApplicationFeatures.DefaultWorkspace(panes);
            var byId = panes.ToDictionary(pane => pane.Id, StringComparer.Ordinal);
            var hidden = layout.HiddenPaneIds.ToHashSet(StringComparer.Ordinal);
            output.Line("// The authored workspace contains tab groups and resizable pane splits.");
            output.Line($"{item.Variable}.HorizontalContentAlignment = {Value(Avalonia.Layout.HorizontalAlignment.Stretch)};");
            output.Line($"{item.Variable}.VerticalContentAlignment = {Value(Avalonia.Layout.VerticalAlignment.Stretch)};");
            string root = EmitNode(layout.Root);
            output.Line($"{item.Variable}.Content = {root};");

            string EmitNode(DockNode node)
            {
                if (node is DockSplit split)
                {
                    string grid = Local("workspaceSplit");
                    output.Line($"var {grid} = new {T(typeof(A.Grid))}();");
                    EmitSplit(output, grid, split.Definition, 6);
                    string first = EmitNode(split.First);
                    string second = EmitNode(split.Second);
                    string axis = split.Definition.Orientation == Orientation.Horizontal ? "Column" : "Row";
                    output.Line($"{T(typeof(A.Grid))}.Set{axis}({second}, 2);");
                    output.Line($"{grid}.Children.Add({first});");
                    output.Line($"{grid}.Children.Add({second});");
                    return grid;
                }
                var group = (DockGroup)node;
                string tabs = Local("workspaceTabs");
                string? selected = group.SelectedPaneId ?? group.PaneIds.FirstOrDefault(id => !hidden.Contains(id));
                output.Line($"var {tabs} = new {T(typeof(A.TabControl))}();");
                foreach (string id in group.PaneIds)
                {
                    var pane = byId[id];
                    string tab = Local("tab");
                    output.Line($"var {tab} = new {T(typeof(A.TabItem))} {{ Header = {Header(pane.Child, "Pane")}, Content = {_byId[pane.Child.Element.Id].Variable} }};");
                    if (hidden.Contains(id)) { output.Line($"{tab}.IsVisible = false;"); }
                    output.Line($"{tabs}.Items.Add({tab});");
                    if (id == selected) { output.Line($"{tabs}.SelectedItem = {tab};"); }
                    NoteTabSettings(pane.Child);
                }
                return tabs;
            }
        }
    }
}

public sealed record CSharpProjectOutput(ImmutableArray<CSharpOutputFile> Files,
    ImmutableDictionary<Guid, CSharpFormOutput> Forms)
{
    /// <summary>True when any form uses ProjectPD assemblies.</summary>
    public bool RequiresProjectPD { get; init; }

    /// <summary>The C# class name of each form.</summary>
    public ImmutableDictionary<Guid, string> ClassNames { get; init; } = ImmutableDictionary<Guid, string>.Empty;
}

/// <summary>
/// Generates every form of a multi-window project, the <c>ProjectForms</c> class that creates them with their declared
/// owners, and <c>Generated/ProjectAssets.props</c>, which the handwritten project file imports.
/// </summary>
public sealed partial class CSharpApplicationGenerator(DesignControlRegistry registry)
{
    private readonly CSharpFormGenerator _generator = new(registry);

    public CSharpProjectOutput Generate(DesignProjectDocument project, IReadOnlyDictionary<Guid, DesignDocument> forms,
        DesignDocument? sharedLibrary = null)
    {
        ArgumentNullException.ThrowIfNull(forms);
        DesignProjectCodec.ValidateLinks(project, forms);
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
        bool readable = (CSharpFormSourceStyle)project.Generation.SourceStyle == CSharpFormSourceStyle.Readable;
        var outputs = ImmutableDictionary.CreateBuilder<Guid, CSharpFormOutput>();
        var classNames = ImmutableDictionary.CreateBuilder<Guid, string>();
        var files = ImmutableArray.CreateBuilder<CSharpOutputFile>();
        var identities = new HashSet<Guid> { project.Id };
        if (sharedLibrary is not null) { identities.Add(sharedLibrary.Id); identities.Add(sharedLibrary.Window.Id); }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ProjectForms", "App", "Program", "FormCommand" };
        string ns = CSharpFormGenerator.SourceNamespace(project.Namespace, readable);
        foreach (DesignProjectForm entry in project.Forms)
        {
            if (!forms.TryGetValue(entry.FormId, out var document) || document.Id != entry.FormId ||
                !identities.Add(document.Id) || !identities.Add(document.Window.Id) || !names.Add(document.Window.Name))
            {
                throw FormatRules.Fail("PD2201", "$.forms", $"Invalid identity or generated type for '{entry.DisplayName}'.");
            }
            var output = _generator.GenerateForm(document, new(project.Namespace, $"Form_{document.Id:N}")
            {
                SourceStyle = (CSharpFormSourceStyle)project.Generation.SourceStyle
            }, sharedLibrary, standalone: false, project, forms);
            outputs.Add(entry.FormId, output);
            classNames.Add(entry.FormId, output.ClassName);
            files.AddRange(output.Files);
        }

        string window = readable ? "Avalonia.Controls.Window" : "global::Avalonia.Controls.Window";
        var source = new System.Text.StringBuilder();
        source.AppendLine(CSharpFormGenerator.GeneratedNotice)
            .AppendLine("// Generated by PDV Studio from the project. Regeneration replaces this file.")
            .AppendLine("#nullable enable")
            .AppendLine()
            .AppendLine($"namespace {ns};")
            .AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Creates the forms of the project. Each form's handwritten file provides its parameterless constructor,")
            .AppendLine("/// which calls InitializeComponent.")
            .AppendLine("/// </summary>")
            .AppendLine("public static partial class ProjectForms")
            .AppendLine("{");
        EmitStartup(source, project, window, classNames[project.StartupFormId]);
        foreach (DesignProjectForm entry in project.Forms)
        {
            string type = classNames[entry.FormId];
            string bare = type.TrimStart('@');
            source.AppendLine();
            if (entry.OwnerFormId is Guid owner)
            {
                string ownerType = classNames[owner];
                if (entry.WindowKind == DesignWindowKind.Modal)
                {
                    source.AppendLine($"    /// <summary>Shows {bare} as a modal dialog over <paramref name=\"owner\"/>; completes when it closes.</summary>")
                        .AppendLine($"    public static global::System.Threading.Tasks.Task Show{bare}Async({ownerType} owner) => new {type}().ShowDialog(owner);");
                }
                else
                {
                    source.AppendLine($"    /// <summary>Shows {bare} as a window owned by <paramref name=\"owner\"/>.</summary>")
                        .AppendLine($"    public static {type} Show{bare}({ownerType} owner)")
                        .AppendLine("    {")
                        .AppendLine($"        var form = new {type}();")
                        .AppendLine("        form.Show(owner);")
                        .AppendLine("        return form;")
                        .AppendLine("    }");
                }
            }
            else
            {
                source.AppendLine($"    /// <summary>Creates a new {bare} instance.</summary>")
                    .AppendLine($"    public static {type} Create{bare}() => new();");
            }
        }
        source.AppendLine("}");
        if (!project.Navigation.IsEmpty)
        {
            using var reader = new StreamReader(typeof(PageHistory).Assembly.GetManifestResourceStream("PageHistory.cs")!);
            reader.ReadLine();
            source.Append(reader.ReadToEnd());
        }
        files.Add(CSharpFormGenerator.TextFile("ProjectForms.g.cs", source.ToString()));

        bool requiresProjectPD = outputs.Values.Any(output => output.RequiresProjectPD);
        var props = new CSharpFormGenerator.SourceWriter();
        props.Line("<!-- Generated by PDV Studio. Regeneration replaces this file. -->");
        props.Line("<Project>");
        if (requiresProjectPD) { CSharpFormGenerator.ProjectPDReference(props); }
        props.Line("  <ItemGroup>");
        props.Line("    <Compile Remove=\"$(MSBuildThisFileDirectory)Form_*.g.cs;$(MSBuildThisFileDirectory)ProjectForms.g.cs\" />");
        foreach (var formSource in files.Where(file => file.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal)).ToArray())
        {
            props.Line($"    <Compile Include=\"$(MSBuildThisFileDirectory){formSource.RelativePath}\" />");
        }
        props.Line("  </ItemGroup>");
        foreach (var asset in files.Where(file => file.RelativePath.EndsWith("/form.props", StringComparison.Ordinal)).ToArray())
        {
            props.Line($"  <Import Project=\"$(MSBuildThisFileDirectory){asset.RelativePath}\" />");
        }
        props.Line("</Project>");
        files.Add(CSharpFormGenerator.TextFile("ProjectAssets.props", props.ToString()));
        return new(files.ToImmutable(), outputs.ToImmutable())
        {
            RequiresProjectPD = requiresProjectPD,
            ClassNames = classNames.ToImmutable()
        };
    }
}
