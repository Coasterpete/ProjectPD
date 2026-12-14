using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.VisualTree;
using PD.Controls;
using PD.Geometry;
using AvaloniaControl = Avalonia.Controls.Control;

namespace PD.Designer;

internal sealed class IncrementalRealizationFailure(Exception inner) : Exception("Incremental preparation failed.", inner);

/// <summary>
/// The design-time realization of an authored document: real Avalonia controls built from the document, the map
/// between controls and element IDs, and the validated model. The designer surface hosts <see cref="Root"/>; the
/// controls never receive application callbacks.
/// </summary>
internal sealed class DesignRealization : IDisposable
{
    private bool _ownsVisuals = true;
    internal List<DesignRealization> Instances { get; } = [];
    internal bool Blocked(Guid id)
    {
        while (Model.Nodes.TryGetValue(id, out var node))
        {
            if (node.Element.Metadata.GetValueOrDefault("studio.lock") == "true" ||
                node.Element.Metadata.GetValueOrDefault("studio.hide") == "true") { return true; }
            id = node.ParentId;
        }
        return false;
    }

    private DesignRealization(DesignerPreviewServices services, DesignModel model, WindowSize client)
    {
        Model = model;
        Frame = new Border();
        Root = new ThemeVariantScope { Child = Frame, Width = client.Width, Height = client.Height };
        PdControl.SetTextServices(Root, services.TextServices);
        if (model.Resources.Theme is { } theme)
        {
            Root.Styles.Add(theme.Create());
            Root.RequestedThemeVariant = theme.Variant ?? services.Variant;
        }
        else { Root.RequestedThemeVariant = services.Variant; }
    }

    internal DesignModel Model { get; private set; }
    internal Dictionary<Guid, AvaloniaControl> Visuals { get; } = [];
    internal Dictionary<AvaloniaControl, Guid> Ids { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The authored window's client area, sized to the authored client size.</summary>
    internal ThemeVariantScope Root { get; }

    /// <summary>The window background that hosts the authored content.</summary>
    internal Border Frame { get; }

    internal AvaloniaControl? Content => Frame.Child as AvaloniaControl;

    /// <summary>Paints the theme's window background behind the content, as a generated window shows it.</summary>
    internal void ShowWindowBackground() =>
        Frame.Bind(Border.BackgroundProperty, Frame.GetResourceObservable("SystemControlBackgroundAltHighBrush"));

    internal static DesignRealization Build(DesignDocument document, DesignControlRegistry registry,
        DesignerPreviewServices services, ConditionalWeakTable<AvaloniaControl, object> created,
        DesignDocument? sharedLibrary = null, bool editing = true)
    {
        var candidate = new DesignRealization(services, DesignModel.Read(document, registry, sharedLibrary: sharedLibrary),
            document.Window.ClientSize);
        try
        {
            if (document.Window.Content is { } content)
            {
                candidate.Frame.Child = candidate.BuildElement(content, registry, created, document.Features);
                if (editing)
                {
                    foreach (var node in candidate.Model.Nodes.Values)
                    {
                        if (node.Element.Metadata.GetValueOrDefault("studio.hide") == "true")
                        { candidate.Visuals[node.Element.Id].Opacity = 0; }
                    }
                }
            }
            return candidate;
        }
        catch (Exception failure)
        {
            try { candidate.Dispose(); }
            catch (Exception cleanup) { throw new AggregateException(failure, cleanup); }
            throw;
        }
    }

    private AvaloniaControl BuildElement(DesignElement element, DesignControlRegistry registry,
        ConditionalWeakTable<AvaloniaControl, object> created, DesignFormFeatures? features)
    {
        var descriptor = registry.Get(element.TypeId);
        if (RealizationDiagnostics.Current is { } work) { work.Visuals++; }
        AvaloniaControl visual = descriptor.CreateVisual() ??
            throw new DesignRejection($"The '{descriptor.DisplayName}' factory returned null.");
        if (!visual.CheckAccess() || visual.Parent is not null || visual.GetVisualParent() is not null ||
            !created.TryAdd(visual, new object()))
        {
            throw new DesignRejection($"The '{descriptor.DisplayName}' factory must return a fresh, detached control.");
        }
        Visuals.Add(element.Id, visual);
        Ids.Add(visual, element.Id);
        if (!descriptor.RuntimeType.IsInstanceOfType(visual))
        {
            throw new DesignRejection($"The '{descriptor.DisplayName}' factory returned an incompatible control.");
        }

        var node = Model.Get(element.Id);
        if (element.PlotResourceId is Guid plot) { Model.Resources.ApplyPlot(visual, plot); }
        ApplyProperties(visual, element, descriptor, node.Slot, Model.Resources, Samples(element, descriptor, node.Slot, features));
        if (features is { IsEmpty: false }) { InstallSamples(visual, element, features); }

        var children = element.Children.Select(child => new DesignSlotChild(
            ResolveSlot(child, descriptor, Model.Resources), BuildElement(child.Element, registry, created, features))).ToArray();
        foreach (var slot in descriptor.Slots)
        {
            slot.AttachChildren(visual, [.. children.Where(child => child.Child.SlotId == slot.Id)]);
        }
        if (element.TypeId == "pd.workspace-host" && visual is ContentControl workspace)
        {
            var panes = DesignApplicationFeatures.Panes(element);
            var layout = features?.Workspaces.FirstOrDefault(item => item.TargetId == element.Id)?.Layout ??
                DesignApplicationFeatures.DefaultWorkspace(panes);
            var paneViews = children.ToDictionary(child => child.Child.Element.Id.ToString("N"), StringComparer.Ordinal);
            workspace.Content = ArrangeWorkspace(layout.Root, layout.HiddenPaneIds.ToHashSet(StringComparer.Ordinal), paneViews);
        }
        foreach (var child in children)
        {
            if (!OwnedBy(visual, child.Visual))
            {
                throw new DesignRejection($"Slot '{child.Child.SlotId}' did not attach its authored child.");
            }
            if (element.TypeId == "pd.grid" && visual is Grid grid) { ValidateGridCell(grid, child.Visual); }
        }
        return visual;
    }

    private bool OwnedBy(AvaloniaControl owner, AvaloniaControl child)
    {
        if (child is ContextMenu context) { return ReferenceEquals(owner.ContextMenu, context); }
        for (var parent = child.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, owner)) { return true; }
            if (parent is AvaloniaControl control && Ids.ContainsKey(control)) { return false; }
        }
        return false;
    }

    /// <summary>Realizes each docking group as tabs and each split as a resizable Avalonia grid.</summary>
    private static AvaloniaControl ArrangeWorkspace(DockNode node, HashSet<string> hidden,
        IReadOnlyDictionary<string, DesignSlotChild> panes)
    {
        if (node is DockSplit split)
        {
            var grid = SplitLayout.Create();
            SplitLayout.Configure(grid, split.Definition, 6);
            SplitLayout.SetPane(grid, ArrangeWorkspace(split.First, hidden, panes), first: true);
            SplitLayout.SetPane(grid, ArrangeWorkspace(split.Second, hidden, panes), first: false);
            return grid;
        }

        var group = (DockGroup)node;
        var tabs = new TabControl();
        foreach (string id in group.PaneIds)
        {
            var pane = panes[id];
            var tab = new TabItem
            {
                Header = DesignApplicationFeatures.Read(pane.Child.Properties, BuiltInDesignControls.TabHeader, "Pane"),
                Content = pane.Visual, IsVisible = !hidden.Contains(id)
            };
            tabs.Items.Add(tab);
            if (id == group.SelectedPaneId) { tabs.SelectedItem = tab; }
        }
        if (group.SelectedPaneId is null) { tabs.SelectedItem = tabs.Items.OfType<TabItem>().FirstOrDefault(tab => tab.IsVisible); }
        return tabs;
    }

    /// <summary>The design-time sample values of bound properties, which replace the authored values in the realization.</summary>
    private Dictionary<string, object?>? Samples(DesignElement element, DesignControlDescriptor descriptor, DesignSlotDescriptor slot,
        DesignFormFeatures? features)
    {
        if (features is null || features.IsEmpty) { return null; }
        Dictionary<string, object?>? samples = null;
        foreach (var binding in features.Bindings)
        {
            if (binding.TargetId != element.Id || binding.SampleValue is not { } sample) { continue; }
            var property = DesignModel.FindProperty(descriptor, slot, binding.PropertyId)!;
            (samples ??= new(StringComparer.Ordinal))[property.Id] = Model.Resources.Resolve(sample, property.ValueType);
        }
        return samples;
    }

    private void InstallSamples(AvaloniaControl visual, DesignElement element, DesignFormFeatures features)
    {
        if (visual is PD.Controls.PropertyGrid grid &&
            features.Inspections.FirstOrDefault(item => item.TargetId == element.Id) is { } inspection)
        {
            grid.Rows = [.. inspection.SampleRows.Select(row => new PropertyGridRow(row.Id, row.Label, DesignValues.Display(DesignValues.ReadLiteral(row.SampleValue))))];
        }
        if (visual is TreeView tree && features.Trees.FirstOrDefault(item => item.TargetId == element.Id) is { } definition)
        {
            tree.Items.Clear();
            foreach (var root in definition.Roots) { tree.Items.Add(BuildTree(root)); }
        }

        TreeViewItem BuildTree(DesignTreeItem item)
        {
            ControlIcon? icon = item.IconResourceId is Guid id
                ? (ControlIcon?)Model.Resources.Resolve(new DesignResourceIdReference(id), typeof(ControlIcon)) : null;
            var result = new TreeViewItem { Header = AvaloniaRealization.TreeHeader(item.Text, icon) };
            foreach (var child in item.Children) { result.Items.Add(BuildTree(child)); }
            return result;
        }
    }

    private static DesignChild ResolveSlot(DesignChild child, DesignControlDescriptor descriptor, DesignResources resources)
    {
        var properties = child.Properties;
        foreach (var pair in properties)
        {
            if (pair.Value is not (DesignResourceReference or DesignResourceIdReference)) { continue; }
            var slot = descriptor.Slots.First(item => item.Id == child.SlotId);
            Type type = slot.Properties.First(item => item.Id == pair.Key).ValueType;
            properties = properties.SetItem(pair.Key, DesignValues.Box(type, resources.Resolve(pair.Value, type)));
        }
        return child with { Properties = properties };
    }

    private static void ValidateGridCell(Grid grid, AvaloniaControl visual)
    {
        int rows = Math.Max(1, grid.RowDefinitions.Count), columns = Math.Max(1, grid.ColumnDefinitions.Count);
        if (Grid.GetRowSpan(visual) > rows - Grid.GetRow(visual) || Grid.GetColumnSpan(visual) > columns - Grid.GetColumn(visual))
        {
            throw new DesignRejection("A grid cell and its spans must fit the authored tracks.");
        }
    }

    /// <summary>Applies every authored property of an element, resolving resources, and clears the absent ones.</summary>
    internal static void ApplyProperties(AvaloniaControl visual, DesignElement element, DesignControlDescriptor descriptor,
        DesignSlotDescriptor slot, DesignResources resources, IReadOnlyDictionary<string, object?>? overrides = null)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in element.Properties)
        {
            var definition = DesignModel.FindProperty(descriptor, slot, pair.Key)!;
            object? value = resources.Resolve(pair.Value, definition.ValueType);
            if (definition.Validate is { } validate && !validate(value))
            {
                throw new DesignRejection($"{definition.DisplayName}: the value is outside its valid range.");
            }
            values[pair.Key] = value;
        }
        if (overrides is not null)
        {
            foreach (var pair in overrides) { values[pair.Key] = pair.Value; }
        }
        try { AvaloniaRealization.Apply(visual, descriptor, DesignModel.ApplicableProperties(descriptor, slot), values); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or InvalidCastException or
            System.Reflection.TargetInvocationException)
        {
            throw new DesignRejection(error.GetBaseException().Message);
        }
    }

    /// <summary>
    /// Updates the realization in place when an edit changes only element properties or metadata. Structural, resource
    /// and slot changes return false, and the caller performs full realization, which remains the reference.
    /// </summary>
    internal bool TryPatch(DesignDocument current, DesignDocument candidate, DesignControlRegistry registry, out string? path)
    {
        path = null;
        if (!registry.IsBuiltIn || !ReferenceEquals(current.ResourceLibrary, candidate.ResourceLibrary) ||
            !ReferenceEquals(current.Resources, candidate.Resources) || current.ThemeId != candidate.ThemeId)
        {
            return false;
        }

        RealizationDiagnostics.Current?.Probe?.Invoke("validation");
        var next = DesignModel.Read(candidate, registry, Model.Resources, previous: Model);
        next.ValidateRelationships(candidate, registry);
        List<DesignElement> changed = [];
        if (!Same(current.Window.Content, candidate.Window.Content)) { return false; }
        try
        {
            foreach (var element in changed)
            {
                RealizationDiagnostics.Current?.Probe?.Invoke("assignment");
                var descriptor = registry.Get(element.TypeId);
                ApplyProperties(Visuals[element.Id], element, descriptor, next.Get(element.Id).Slot, next.Resources);
            }
            if (current.Window.ClientSize != candidate.Window.ClientSize)
            {
                Root.Width = candidate.Window.ClientSize.Width;
                Root.Height = candidate.Window.ClientSize.Height;
            }
            RealizationDiagnostics.Current?.Probe?.Invoke("publication");
            Model = next;
            path = changed.Count == 0 ? "metadata" : "properties";
            return true;
        }
        catch (Exception error) { throw new IncrementalRealizationFailure(error); }

        bool Same(DesignElement? old, DesignElement? future)
        {
            if (ReferenceEquals(old, future)) { return true; }
            if (old is null || future is null || old.Id != future.Id || old.TypeId != future.TypeId ||
                old.PlotResourceId != future.PlotResourceId || old.Children.Length != future.Children.Length) { return false; }
            if (old.Metadata != future.Metadata) { return false; }
            if (!ReferenceEquals(old.Properties, future.Properties) && !SameValues(old.Properties, future.Properties))
            {
                if (changed.Count >= 64) { return false; }
                changed.Add(future);
            }
            for (int i = 0; i < old.Children.Length; i++)
            {
                var a = old.Children[i];
                var b = future.Children[i];
                if (a.SlotId != b.SlotId || !SameValues(a.Properties, b.Properties) || !Same(a.Element, b.Element)) { return false; }
            }
            return true;
        }

        static bool SameValues(ImmutableDictionary<string, DesignValue> a, ImmutableDictionary<string, DesignValue> b) =>
            ReferenceEquals(a, b) || a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && DesignValues.Equal(pair.Value, other));
    }

    // Geometry queries. The document coordinate space is the client area of the authored window, the local space of
    // Root. Avalonia lays the realization out when the designer surface hosts it; EnsureLayout runs a pending pass first.

    /// <summary>The authored client size.</summary>
    internal Size2D ViewportSize => new(Root.Width, Root.Height);

    /// <summary>Completes any pending Avalonia layout pass so that bounds reflect the current document.</summary>
    internal void EnsureLayout()
    {
        if (TopLevel.GetTopLevel(Root) is not null) { Root.UpdateLayout(); }
    }

    /// <summary>Whether a control is attached under Root, visible, and arranged.</summary>
    internal bool IsShown(Visual visual) =>
        visual.IsEffectivelyVisible && (ReferenceEquals(visual, Root) || Root.IsVisualAncestorOf(visual));

    internal static Rect2D LocalBounds(Visual visual) => new(0, 0, visual.Bounds.Width, visual.Bounds.Height);

    /// <summary>Converts a point between two controls' local spaces; null denotes the document space.</summary>
    internal bool TryConvertPoint(Visual? from, Visual? to, Point2D point, out Point2D result)
    {
        result = default;
        if (!TryGetTransform(from, to, out var transform)) { return false; }
        result = transform.Transform(point);
        return true;
    }

    /// <summary>The affine map from one control's local space to another's, including render transforms.</summary>
    internal bool TryGetTransform(Visual? from, Visual? to, out Affine2D transform)
    {
        transform = Affine2D.Identity;
        from ??= Root;
        to ??= Root;
        if (ReferenceEquals(from, to)) { return true; }
        if (!IsShown(from) && !ReferenceEquals(from, Root) || !IsShown(to) && !ReferenceEquals(to, Root)) { return false; }
        if (from.TransformToVisual(to) is not { } matrix) { return false; }
        transform = new Affine2D(matrix.M11, matrix.M21, matrix.M12, matrix.M22, matrix.M31, matrix.M32);
        return double.IsFinite(transform.M11) && double.IsFinite(transform.OffsetX);
    }

    /// <summary>The document-space bounding box of a control's local rectangle, clipped by clipping ancestors.</summary>
    internal Rect2D GetClippedBounds(Visual visual, Rect2D local)
    {
        if (!TryQuadBounds(visual, local, out var bounds)) { return default; }
        for (var parent = visual.GetVisualParent(); parent is not null && !ReferenceEquals(parent, Root.GetVisualParent());
            parent = parent.GetVisualParent())
        {
            if (!parent.ClipToBounds || !TryQuadBounds(parent, LocalBounds(parent), out var clip)) { continue; }
            double left = Math.Max(bounds.X, clip.X), top = Math.Max(bounds.Y, clip.Y);
            double right = Math.Min(bounds.Right, clip.Right), bottom = Math.Min(bounds.Bottom, clip.Bottom);
            bounds = right > left && bottom > top ? new(left, top, right - left, bottom - top) : default;
        }
        return bounds;
    }

    private bool TryQuadBounds(Visual visual, Rect2D local, out Rect2D bounds)
    {
        bounds = default;
        if (!TryGetTransform(visual, null, out var transform)) { return false; }
        Point2D[] points = [transform.Transform(new Point2D(local.X, local.Y)), transform.Transform(new Point2D(local.Right, local.Y)),
            transform.Transform(new Point2D(local.Right, local.Bottom)), transform.Transform(new Point2D(local.X, local.Bottom))];
        double left = points.Min(point => point.X), top = points.Min(point => point.Y);
        bounds = new(left, top, points.Max(point => point.X) - left, points.Max(point => point.Y) - top);
        return true;
    }

    /// <summary>
    /// The deepest authored control under a document point, honoring visibility, clipping and z-order. Template parts
    /// resolve to the authored control that owns them.
    /// </summary>
    internal AvaloniaControl? HitTest(Point2D document) => Content is { } content ? Hit(content, document) : null;

    private AvaloniaControl? Hit(Visual visual, Point2D document)
    {
        if (visual is AvaloniaControl element && Ids.TryGetValue(element, out Guid id) && Blocked(id)) { return null; }
        if (!visual.IsVisible || !TryConvertPoint(null, visual, document, out var local)) { return null; }
        bool inside = local.X >= 0 && local.Y >= 0 && local.X < visual.Bounds.Width && local.Y < visual.Bounds.Height;
        if (visual.ClipToBounds && !inside) { return null; }
        var children = visual.GetVisualChildren().Select((child, index) => (child, index))
            .OrderByDescending(entry => entry.child.ZIndex).ThenByDescending(entry => entry.index);
        foreach (var (child, _) in children)
        {
            if (Hit(child, document) is { } hit) { return hit; }
        }
        return inside && visual is AvaloniaControl control && Ids.ContainsKey(control) ? control : null;
    }

    /// <summary>The arranged row heights and column widths of a grid, with a single track for an axis without definitions.</summary>
    internal static (ImmutableArray<double> Rows, ImmutableArray<double> Columns) Tracks(Grid grid)
    {
        ImmutableArray<double> rows = grid.RowDefinitions.Count == 0 ? [grid.Bounds.Height] :
            [.. grid.RowDefinitions.Select(row => row.ActualHeight)];
        ImmutableArray<double> columns = grid.ColumnDefinitions.Count == 0 ? [grid.Bounds.Width] :
            [.. grid.ColumnDefinitions.Select(column => column.ActualWidth)];
        return (rows, columns);
    }

    /// <summary>The padding and border insets of a container's content area.</summary>
    internal static Thickness ContentInsets(AvaloniaControl control)
    {
        var padding = control switch
        {
            Decorator decorator => decorator.Padding,
            Avalonia.Controls.Primitives.TemplatedControl templated => templated.Padding,
            _ => default
        };
        var border = control switch
        {
            Border frame => frame.BorderThickness,
            Avalonia.Controls.Primitives.TemplatedControl templated => templated.BorderThickness,
            _ => default
        };
        return new(Math.Max(0, padding.Left + border.Left), Math.Max(0, padding.Top + border.Top),
            Math.Max(0, padding.Right + border.Right), Math.Max(0, padding.Bottom + border.Bottom));
    }

    /// <summary>Detaches the authored content for hosting in a preview window. The realization no longer owns it.</summary>
    internal AvaloniaControl? ExtractContent()
    {
        var result = Content;
        Frame.Child = null;
        _ownsVisuals = false;
        return result;
    }

    public void Dispose()
    {
        if (!_ownsVisuals) { return; }
        _ownsVisuals = false;
        Frame.Child = null;
        foreach (var instance in Instances.ToArray()) { instance.Dispose(); }
        Instances.Clear();
        DisposeVisuals(Visuals.Values.Reverse());
    }

    internal static void DisposeVisuals(IEnumerable<AvaloniaControl> visuals)
    {
        List<Exception>? errors = null;
        foreach (var visual in visuals)
        {
            if (visual is not IDisposable disposable) { continue; }
            try { disposable.Dispose(); }
            catch (Exception error) { (errors ??= []).Add(error); }
        }
        if (errors is not null) { throw new AggregateException(errors); }
    }
}
