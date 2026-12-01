# M4 Phase C workspace architecture

ProjectPD provides reusable in-window workspaces, retained menu and tool controls, typed property inspection, mathematical editors, and native Windows chrome and window ownership. Applications compose their own visuals and themes. The workspace sample uses the same public control and window APIs.

## Dependency and ownership boundaries

| Assembly | Phase C responsibility |
| --- | --- |
| PD.Core | Property provenance, editing transactions and history, snapshot-captured chrome roles |
| PD.Layout | DockPanel, grid spans, and logical track assignment |
| PD.Controls | Workspace and tab controllers, shared client popups, tools, trees, inspectors, graph and timeline views |
| PD.Input | Presented input, focus, capture, gestures, and arbitration for presses and shortcuts |
| PD.Themes | Existing style and theme cascade and independent inspection of candidate layers |
| PD.Geometry | Authoritative scalar and parametric definitions, scalar certificates, and pinned mathematics |
| PD.Rendering and PD.Rendering.Skia | Portable plot commands and bounded CPU replay with surface-owned caches |
| PD.Platform and PD.Platform.Windows | Portable window options and Win32 hit testing, sizing, ownership and modality |
| PD.Designer and PD.Serialization | Reserved for future designer and persistence work |

The library reference and package graphs retain their existing dependencies. PD.Controls uses internal PD.Geometry helpers for editing and certification. Only the sample composition selects Windows and Skia. Each mutable visual controller belongs to its UI thread. Captured gestures use a stable starting coordinate basis and verify live ownership. Ordinary spatial input requires a compatible presented snapshot. [Retained layout and snapshots](M3RetainedVisuals.md) · [Input architecture](M4InputInfrastructure.md) · [Controls and styles](M4ControlsAndThemes.md)

## Typography

At the original gallery size of 1016 logical units, the 310-unit column cut the final 6.75 units from the heading. Its shaped advance and right ink edge were both 316.75 units. The heading now spans three grid tracks. The bundled italic “f” separately reproduced clipping in a naturally measured TextBlock. The control includes shaped ink in natural measurement and offsets the draw origin using the measured bearing. It preserves logical advances, caret metrics, wrapping and alignment. A slot that cuts into ink still clips it, and ancestor clips keep their existing behavior. The raster regressions use pinned fonts at 100%, 125%, 150%, and 200% with a fractional origin.

## Transactions, layout and docking

EditTransaction captures the starting value, applies validated updates and records one committed action when the value changes. Escape and capture loss cancel applicable drags. Disposing an active transaction cancels it. An overlapping external change can supersede a gesture. EditHistory uses a bounded UI-thread cursor, rejects recursive replay edits and discards redo on a new action.

An Action rejects failed validation or an obsolete target before mutating it. Application observers can run through EditHistory.Changed after replay or through application dispatch after the apply delegate returns. Framework editors check expected state and defer observer delivery. When an existing property callback throws after the expected state has been applied, the workspace adapter routes the exception through the interaction drain after updating history. A rejected replay leaves history and the target state intact. Callback-backed history belongs to the live application. Workspace layout and mathematical definitions supply data for a future document format.

DockPanel assigns each edge in authored order. Grid spans default to one and clamp at the final available track. Track values and constraints use logical binary64 units. GridSplitter reads presented track allocations and applies limits from both neighbors. A user resize can convert an automatic track to a fixed one. SplitView composes that behavior with two content regions and preserves authored sizing while a region is collapsed. Focused splitters accept arrows, Shift steps and Home or End.

WorkspaceLayout holds ordered DockGroup and DockSplit records, IDs, selection and visibility. DockPane associates a runtime TabItem and its content with that data. Tabs retain content objects when switching or docking. Inactive content collapses and leaves pointer and keyboard traversal. A center drop moves or reorders panes within a compatible role, and an edge drop inserts a new split. The drag preview is derived from presented placements. Workspace validation checks pane uniqueness, roles, hidden IDs and node structure before applying a replacement. Floating windows, cross-window docking and automatic hiding strips remain deferred.

## Menus, tools and hierarchy

ControlRoot owns the active client transient. ComboBox, MenuBar and ContextMenu share the overlay layer. Nested branches are arranged within the client and keep a separate active keyboard row. Pressing Escape dismisses the deepest branch first. Outside presses consume the paired release. Commands are checked at activation, and a leaf dismisses its menu before executing application code. Access keys act within an active menu. Explicit Control or Control+Shift conflicts are rejected, explicit bindings take precedence over menu defaults, and duplicate menu shortcut candidates are disabled until the conflict is resolved. The application shortcut path excludes native system-key packets.

Toolbar buttons, toggles, separators and custom content are ordinary ProjectPD controls. ToolBar uses an orientation-aware scrolling viewport and reveals a focused item. StatusBar hosts application content. SVG and mathematical vector icons use VectorAsset and raster icons use RasterImage. The root displays passive tooltip text after pointer dwell and rechecks ownership on dispatch. Pointer activity, deactivation and popup transitions cancel the tooltip.

TreeView indexes immutable authored items by ID, flattens expanded branches and renders only the visible rows with a bounded text cache. The tree uses the same visible order for keyboard navigation and reveal. Applications can supply a row renderer without creating a visual per item. Multi-selection, reparenting and interactive row virtualization remain future work.

## Property inspection

PropertyObjectInspectionSource enumerates registered typed descriptors. InspectValue reports the effective source and separate local, style, theme, inherited and default candidates. Presence distinguishes explicit null and explicit default from absence. A shadowed candidate can change independently of the effective value. Clear removes the authored local assignment and re-enters the normal cascade. Transactions retain local presence during replay. Applications can implement IPropertyInspectionSource for their own models. Registry factories are keyed by a descriptor or by type. A context from a previous inspector generation cannot commit.

The built-in editors handle strings, Boolean values, integers, binary64, enums, nullable values, colors, solid and gradient brushes, and portable geometry and layout values. The Path2D editor handles lines and polynomial Bézier segments with contour closure and fill rule. Advanced curve paths use registered custom editors. Built-in numeric formats are invariant. Enter commits a validated draft. The layer tooltip shows values behind the effective source label.

## Graphs, timelines and numerical fidelity

GraphEditor and TimelineEditor share a logical plot surface, viewport conversion, and virtual pointer gestures. Scalar functions map a horizontal argument to a value. Parametric curves have their own parameter and map it to a plane. Graph edits replace authoritative definitions and preserve Bézier family, spline degree, knots, weights, periodicity and closure. Catmull–Rom uses its authored interpolation points and parameterization and boundary rules. Timeline transitions reuse standard easing, piecewise scalar functions and cubic Hermite spans. A shared region boundary moves for both adjacent regions in the same change. Timeline regions are clipped evaluation views of their channel function.

Scalar plotting splits at declared breakpoints and uses the inward endpoint on each side. Existing span enclosures and normalized analytical derivative bounds with interval endpoint verification bound mathematical error. The adapter allows 0.1875 physical pixel for approximation and 0.0625 for numerical conversion, with a combined maximum of 0.25. Invalid certificates and resource exhaustion fail replay explicitly. Application certificates must enclose the whole requested span and account for evaluation error. Correctness of a caller certificate remains the caller's responsibility.

The scalar path cache belongs to the CPU surface and uses immutable source identity, visible domain and the exact device transform. Custom functions and explicit certificate callbacks bypass the cache. Derived drawing points are never written back to authored models. Shared region identities across channels, per-region function ownership, channel-specific vertical scales, and knot and weight editing are reserved. [Geometry fidelity](VectorFidelityTestPlan.md) · [Pinned mathematics](QuantumDynamixLibMathematicsReviewProposal.md)

## Window chrome, modality and accessibility

WindowOptions chooses standard or custom chrome at creation and carries logical client constraints and ownership. The title, native state and cancellable close still use IPlatformWindow. An application composes WindowTitleBar and assigns Drag or Client roles to visuals. The Windows backend handles native resize edges first, then checks the live path of the presented chrome role. Custom frames use the monitor work area and retain Per-Monitor V2 scaling. Custom maximize buttons use the ProjectPD control path. Windows hover Snap Layouts for those buttons are deferred. [Windows windowing](WindowsWindowing.md) · [Display scaling](DisplayScaling.md) · [Microsoft custom frames](https://learn.microsoft.com/en-us/windows/win32/dwm/customframe) · [Snap Layouts](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/ui/apply-snap-layout-menu)

Nonmodal owned windows are shown through IsVisible. ShowDialogAsync tracks a modal child in the existing dispatcher. Nested dialogs disable their direct owner. A canceled close keeps the session active. Closing or disposing a dialog releases modality and restores an eligible owner, preserving its prior enabled state. Owner disposal force-disposes descendants. Dialog results belong to the application. Native UI Automation, screen-reader qualification and native IME composition remain outside Phase C.

## Future designer integration

The future designer can map authored control identities to TreeItem IDs, present properties through PropertyObjectInspectionSource, and retain dock layout and mathematical definitions in its document model. Runtime controls and snapshots provide live preview and editing. A future C# generator can use the same authored descriptors and geometry to emit the public APIs below.

## Public API additions

The declaration excerpts list the Phase C APIs. Existing inherited members retain their documented contracts.

### Editing transactions in PD.Core

```csharp
public sealed record EditAction(string Description, Action Undo, Action Redo);

public interface IEditSink
{
    void Record(EditAction action);
}

public sealed class EditHistory : IEditSink
{
    public EditHistory(int capacity = 100);
    public int Capacity { get; }
    public bool CanUndo { get; }
    public bool CanRedo { get; }
    public event EventHandler? Changed;
    public void Record(EditAction action);
    public bool Undo();
    public bool Redo();
    public void Clear();
}

public sealed class EditTransaction<T> : IDisposable
{
    public EditTransaction(string description, T original, Action<T> apply,
        IEditSink? sink = null, IEqualityComparer<T>? comparer = null);
    public T Original { get; }
    public T Current { get; }
    public bool IsActive { get; }
    public bool Update(T value);
    public bool Commit();
    public bool Cancel();
    public void Dispose();
}
```

### Workspace layout and resizing

```csharp
// PD.Layout
public enum DockSide { Left, Top, Right, Bottom }

public sealed class DockPanel : LayoutElement
{
    public static readonly Property<bool> LastChildFillProperty;
    public static readonly Property<DockSide> DockProperty;
    public bool LastChildFill { get; set; }
    public static DockSide GetDock(LayoutElement child);
    public static void SetDock(LayoutElement child, DockSide value);
}

// Additions to GridPanel
public static readonly Property<int> RowSpanProperty;
public static readonly Property<int> ColumnSpanProperty;
public static int GetRowSpan(LayoutElement child);
public static void SetRowSpan(LayoutElement child, int value);
public static int GetColumnSpan(LayoutElement child);
public static void SetColumnSpan(LayoutElement child, int value);

// PD.Controls
public enum GridResizeAxis { Columns, Rows }

public sealed class GridSplitter : Control
{
    public static readonly Property<GridResizeAxis> AxisProperty;
    public static readonly Property<int> TrackIndexProperty;
    public static readonly Property<double> KeyboardStepProperty;
    public GridResizeAxis Axis { get; set; }
    public int TrackIndex { get; set; }
    public double KeyboardStep { get; set; }
    public IEditSink? EditSink { get; set; }
    public event EventHandler? ResizeCommitted;
}

public enum SplitPane { None, First, Second }

public readonly record struct SplitDefinition(Orientation Orientation, GridTrack FirstTrack,
    GridTrack SecondTrack, SplitPane CollapsedPane = SplitPane.None);

public sealed class SplitView : Control
{
    public static readonly Property<SplitDefinition> DefinitionProperty;
    public static readonly Property<double> SplitterThicknessProperty;
    public LayoutElement? FirstContent { get; set; }
    public LayoutElement? SecondContent { get; set; }
    public SplitDefinition Definition { get; set; }
    public double SplitterThickness { get; set; }
    public IEditSink? EditSink { get; set; }
    public event EventHandler<ValueChangedEventArgs<SplitDefinition>>? DefinitionChanged;
}
```

### Menus and application commands in PD.Controls

```csharp
public readonly record struct KeyGesture(Key Key, KeyModifiers Modifiers);

public sealed record CommandBinding(KeyGesture Gesture, IControlCommand Command,
    object? Parameter = null);

public abstract record ControlIcon;
public sealed record RasterControlIcon(RasterImage Source) : ControlIcon;
public sealed record VectorControlIcon(VectorAsset Source) : ControlIcon;

public enum MenuItemKind { Command, Check, Radio, Separator }

public sealed class MenuItem : ButtonBase
{
    public static readonly Property<string> HeaderProperty;
    public static readonly Property<ControlIcon?> IconProperty;
    public static readonly Property<MenuItemKind> KindProperty;
    public static readonly Property<bool> IsCheckedProperty;
    public static readonly Property<Key?> AccessKeyProperty;
    public static readonly Property<KeyGesture?> ShortcutProperty;
    public string Header { get; set; }
    public ControlIcon? Icon { get; set; }
    public MenuItemKind Kind { get; set; }
    public bool IsChecked { get; set; }
    public string? RadioGroup { get; set; }
    public Key? AccessKey { get; set; }
    public KeyGesture? Shortcut { get; set; }
    public ImmutableArray<MenuItem> Items { get; set; }
    public bool IsSubmenuOpen { get; }
}

public sealed class MenuBar : Control
{
    public ImmutableArray<MenuItem> Items { get; set; }
    public bool IsMenuOpen { get; }
    public bool TryOpen();
    public bool Close();
}

public sealed class ContextMenu : Control
{
    public static readonly Property<ContextMenu?> MenuProperty;
    public static ContextMenu? GetMenu(Visual visual);
    public static void SetMenu(Visual visual, ContextMenu? value);
    public ImmutableArray<MenuItem> Items { get; set; }
    public bool IsOpen { get; }
    public bool TryOpen(Visual owner, Point2D? ownerLocalAnchor = null);
    public bool Close();
}

// Addition to ControlRoot
public ImmutableArray<CommandBinding> CommandBindings { get; set; }
```

### Tool bars, status and tooltips in PD.Controls

```csharp
public sealed class ToolBar : Control
{
    public static readonly Property<Orientation> OrientationProperty;
    public Orientation Orientation { get; set; }
    public ImmutableArray<LayoutElement> Items { get; set; }
}

public sealed class StatusBar : Control
{
    public static readonly Property<Orientation> OrientationProperty;
    public Orientation Orientation { get; set; }
    public ImmutableArray<LayoutElement> Items { get; set; }
}

public static class ToolTipService
{
    public static readonly Property<string?> TextProperty;
    public static readonly Property<TimeSpan> DelayProperty;
    public static string? GetText(Visual owner);
    public static void SetText(Visual owner, string? value);
    public static TimeSpan GetDelay(Visual owner);
    public static void SetDelay(Visual owner, TimeSpan value);
}
```

### Tabs and docking in PD.Controls

```csharp
public sealed class TabItem : PropertyObject
{
    public TabItem(string id, string header, LayoutElement content);
    public string Id { get; }
    public static readonly Property<string> HeaderProperty;
    public static readonly Property<bool> IsClosableProperty;
    public string Header { get; set; }
    public bool IsClosable { get; set; }
    public LayoutElement Content { get; }
}

public sealed class TabClosingEventArgs : EventArgs
{
    public TabItem Item { get; }
    public bool Cancel { get; set; }
}

public sealed class TabControl : Control
{
    public ImmutableArray<TabItem> Items { get; set; }
    public string? SelectedId { get; set; }
    public bool TryClose(string id);
    public bool TryMove(string id, int index);
    public event EventHandler<TabClosingEventArgs>? TabClosing;
    public event EventHandler<ValueChangedEventArgs<string?>>? SelectionChanged;
}

public enum DockRole { Document, Tool }
public enum DockDropPosition { Center, Left, Top, Right, Bottom }
public abstract record DockNode(string Id);
public sealed record DockGroup(string Id, DockRole Role, ImmutableArray<string> PaneIds,
    string? SelectedPaneId = null) : DockNode(Id);
public sealed record DockSplit(string Id, SplitDefinition Definition, DockNode First, DockNode Second)
    : DockNode(Id);
public sealed record WorkspaceLayout(DockNode Root, ImmutableArray<string> HiddenPaneIds);
public sealed record DockPane(DockRole Role, TabItem Tab);
public readonly record struct DockTarget(string GroupId, DockDropPosition Position, int Index = -1);

public sealed class WorkspaceHost : Control
{
    public ImmutableArray<DockPane> Panes { get; }
    public WorkspaceLayout? Layout { get; }
    public IEditSink? EditSink { get; set; }
    public void SetWorkspace(ImmutableArray<DockPane> panes, WorkspaceLayout layout);
    public bool TryDock(string paneId, DockTarget target, string? newGroupId = null,
        string? newSplitId = null);
    public bool TrySetPaneVisible(string paneId, bool visible);
    public event EventHandler<TabClosingEventArgs>? TabClosing;
    public event EventHandler<ValueChangedEventArgs<WorkspaceLayout?>>? LayoutChanged;
}
```

### Hierarchical objects and property inspection

```csharp
// PD.Controls
public sealed record TreeItem(string Id, string Text, ImmutableArray<TreeItem> Children = default,
    ControlIcon? Icon = null, object? Data = null);

public readonly record struct TreeRow(TreeItem Item, int Depth, bool IsExpanded, bool IsSelected);

public delegate void TreeRowRenderer(DrawingContext context, Rect2D bounds, TreeRow row);

public sealed class TreeView : Control
{
    public static readonly Property<double> ItemHeightProperty;
    public static readonly Property<double> IndentationProperty;
    public ImmutableArray<TreeItem> Items { get; set; }
    public string? SelectedId { get; set; }
    public double ItemHeight { get; set; }
    public double Indentation { get; set; }
    public TreeRowRenderer? RowRenderer { get; set; }
    public bool IsExpanded(string id);
    public bool TrySetExpanded(string id, bool expanded);
    public bool TryReveal(string id);
    public event EventHandler<ValueChangedEventArgs<string?>>? SelectionChanged;
    public event EventHandler<ValueChangedEventArgs<TreeRow>>? ExpansionChanged;
}

// PD.Core
public readonly record struct PropertyValueLayer(bool HasValue, object? Value);

public readonly record struct PropertyValueInspection(object? EffectiveValue,
    PropertyValueSource EffectiveSource, PropertyValueLayer Local, PropertyValueLayer Style,
    PropertyValueLayer Theme, PropertyValueLayer Inherited, object? RegisteredDefault);

// Additions to PropertyObject
public event EventHandler? InspectionChanged;
public PropertyValueInspection InspectValue(PropertyDefinition property);
public bool TrySetLocalValue(PropertyDefinition property, object? value, out string? validationError);
public void ClearLocalValue(PropertyDefinition property);

// PD.Controls
public sealed record PropertyRowDescriptor(string Id, string Name, Type ValueType, bool IsReadOnly,
    PropertyDefinition? Property = null);
public sealed record PropertyRow(PropertyRowDescriptor Descriptor, PropertyValueInspection Value);

public interface IPropertyInspectionSource
{
    event EventHandler? Changed;
    IReadOnlyList<PropertyRow> GetProperties();
    bool TrySetLocalValue(string id, object? value, out string? validationError);
    bool TryClearLocalValue(string id, out string? validationError);
}

public sealed class PropertyObjectInspectionSource : IPropertyInspectionSource
{
    public PropertyObjectInspectionSource(PropertyObject target);
    public PropertyObject Target { get; }
    public event EventHandler? Changed;
    public IReadOnlyList<PropertyRow> GetProperties();
    public bool TrySetLocalValue(string id, object? value, out string? validationError);
    public bool TryClearLocalValue(string id, out string? validationError);
}

public sealed class PropertyEditorContext
{
    public PropertyRow Row { get; }
    public bool TryCommit(object? value, out string? validationError);
    public bool TryClear(out string? validationError);
}

public delegate LayoutElement PropertyEditorFactory(PropertyEditorContext context);

public sealed class PropertyEditorRegistry
{
    public PropertyEditorRegistry();
    public void Register(Type valueType, PropertyEditorFactory factory);
    public void Register(PropertyDefinition property, PropertyEditorFactory factory);
    public bool Unregister(Type valueType);
    public bool Unregister(PropertyDefinition property);
}

public sealed class PropertyGrid : Control
{
    public IPropertyInspectionSource? Source { get; set; }
    public PropertyEditorRegistry? Editors { get; set; }
    public IEditSink? EditSink { get; set; }
    public event EventHandler<ValueChangedEventArgs<PropertyRow>>? PropertyEdited;
}
```

### Graph and timeline mathematics

```csharp
// PD.Geometry
public delegate double? ScalarPlotErrorBound(ParameterInterval span);

// Addition to PD.Rendering.DrawingContext
public void DrawScalarFunction(IScalarFunction function, ParameterInterval domain,
    DrawingBrush brush, StrokeStyle stroke, ScalarPlotErrorBound? errorBound = null);

// PD.Controls
public readonly record struct PlotViewport(ParameterInterval Horizontal, ParameterInterval Vertical);
public readonly record struct PlotAppearance(DrawingBrush Brush, StrokeStyle Stroke);
public readonly record struct GraphPointSelection(string SeriesId, int PointIndex);
public enum GraphPointKind { ControlPoint, InterpolationPoint, ScalarCoefficient }

public abstract record GraphSeries(string Id, PlotAppearance Appearance);
public sealed record ScalarGraphSeries(string Id, IScalarFunction Function, PlotAppearance Appearance,
    ScalarPlotErrorBound? ErrorBound = null) : GraphSeries(Id, Appearance);
public sealed record ParametricGraphSeries(string Id, Curve2D Curve, PlotAppearance Appearance)
    : GraphSeries(Id, Appearance);

public sealed class GraphEditor : Control
{
    public static readonly Property<bool> ShowGridProperty;
    public static readonly Property<bool> ShowAxisLabelsProperty;
    public static readonly Property<string> HorizontalUnitProperty;
    public static readonly Property<string> VerticalUnitProperty;
    public bool ShowGrid { get; set; }
    public bool ShowAxisLabels { get; set; }
    public string HorizontalUnit { get; set; }
    public string VerticalUnit { get; set; }
    public PlotViewport Viewport { get; set; }
    public ImmutableArray<GraphSeries> Series { get; set; }
    public string? SelectedSeriesId { get; set; }
    public GraphPointSelection? Selection { get; set; }
    public IEditSink? EditSink { get; set; }
    public bool TryGraphToLocal(Point2D graph, out Point2D local);
    public bool TryLocalToGraph(Point2D local, out Point2D graph);
    public bool TryGetPoint(GraphPointSelection selection, out Point2D graph, out GraphPointKind kind);
    public bool TryMovePoint(GraphPointSelection selection, Point2D graph);
    public event EventHandler<ValueChangedEventArgs<string?>>? SelectedSeriesChanged;
    public event EventHandler<ValueChangedEventArgs<GraphPointSelection?>>? SelectionChanged;
    public event EventHandler<ValueChangedEventArgs<PlotViewport>>? ViewportChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<GraphSeries>>>? SeriesChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<GraphSeries>>>? EditCommitted;
}

public enum TimelineInterpolation { Eased, CubicHermite }
public sealed record TimelineKey(string Id, GraphKeyframe Keyframe,
    TimelineInterpolation OutgoingInterpolation = TimelineInterpolation.Eased, EasingFunction? Easing = null);
public sealed record TimelineRegion(string Id, string Name, ParameterInterval Domain);
public sealed record TimelineChannel(string Id, string Name, ImmutableArray<TimelineKey> Keys,
    ImmutableArray<TimelineRegion> Regions, PlotAppearance Appearance)
{
    public PiecewiseScalarFunction BuildFunction();
    public ScalarRegion GetRegionFunction(string regionId);
}

public enum TimelineSelectionKind { Keyframe, Region, RegionStart, RegionEnd }
public readonly record struct TimelineSelection(string ChannelId, TimelineSelectionKind Kind, string ItemId);

public sealed class TimelineEditor : Control
{
    public static readonly Property<string> HorizontalUnitProperty;
    public static readonly Property<string> VerticalUnitProperty;
    public string HorizontalUnit { get; set; }
    public string VerticalUnit { get; set; }
    public PlotViewport Viewport { get; set; }
    public ImmutableArray<TimelineChannel> Channels { get; set; }
    public TimelineSelection? Selection { get; set; }
    public double? Position { get; set; }
    public double? SnapInterval { get; set; }
    public double SnapOrigin { get; set; }
    public IEditSink? EditSink { get; set; }
    public bool TryMoveKey(string channelId, string keyId, double coordinate, double value);
    public bool TryMoveRegionBoundary(string channelId, string regionId, bool isStart, double coordinate);
    public event EventHandler<ValueChangedEventArgs<TimelineSelection?>>? SelectionChanged;
    public event EventHandler<ValueChangedEventArgs<PlotViewport>>? ViewportChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<TimelineChannel>>>? ChannelsChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<TimelineChannel>>>? EditCommitted;
}
```

### Window chrome and dialogs

```csharp
// PD.Platform
public enum WindowChromeMode { Standard, Custom }
public enum WindowChromeHitRole { Default, Drag, Client }

// Additions to WindowOptions
public WindowChromeMode Chrome { get; init; }
public WindowSize? MinimumClientSize { get; init; }
public WindowSize? MaximumClientSize { get; init; }
public IPlatformWindow? Owner { get; init; }

public interface IPlatformOwnedWindow : IPlatformWindow
{
    IPlatformWindow? Owner { get; }
    Task ShowDialogAsync();
}

// PD.Core
public static class WindowChrome
{
    public static readonly Property<WindowChromeHitRole> HitRoleProperty;
    public static WindowChromeHitRole GetHitRole(Visual visual);
    public static void SetHitRole(Visual visual, WindowChromeHitRole value);
}

// PD.Controls
public sealed class WindowTitleBar : ContentControl
{
    public WindowTitleBar();
}
```

### Accessibility

```csharp
// Appended members on AccessibleRole
MenuBar, Menu, MenuItem, ToolBar, StatusBar, TabList, TabItem, Tree,
TreeItem, PropertyGrid, PropertyRow, Splitter, Graph, Timeline, TitleBar, Dialog

// PD.Controls
public readonly record struct AccessibilityItem(string Id, string? ParentId,
    ControlAccessibility Accessibility, Rect2D? Bounds, string? Value);

// Addition to Control
public virtual ImmutableArray<AccessibilityItem> GetAccessibilityItems();
```

## Verification and performance

.NET SDK 10.0.404 restored the solution and built Debug and Release with zero build warnings and errors. Discovery, all four Windows test runs and the standalone smoke checks passed. Every test run passed 403 cases, preserving all 383 Phase B identities and all eight original frame hashes. The pinned package SHA-256 remains `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`. [Matrix evidence](../artifacts/m4-workspace/baseline-verification.log) · [Standalone native evidence](../artifacts/m4-workspace/standalone.log)

Release x64 and x86 desktop runs completed at 96 DPI. They drove the Windows input queue to open nested menus and a graph context menu, edit a spline with keyboard Undo and Redo, cancel another drag, zoom and pan, dock a tab with preview and Undo, and open nested modal and nonmodal owned windows. Physical caption dragging, right-edge resizing, native system-menu activation by caption right click, maximize, restore, minimize and drag-to-top snap were observed. Alt+Space keyboard maximization remains unconfirmed on this desktop. Native Alt+F4 closure and the caption system menu were exercised. Custom maximize-button hover Snap Layouts remain deferred. [x64 desktop log](../artifacts/m4-workspace/x64-desktop.log) · [x86 desktop log](../artifacts/m4-workspace/x86-desktop.log)

Release x64 stable workspace replay measured 2.469 ms p50 and 784,530 managed bytes per operation at 1180 × 760. Measured allocation pressure remains highest in continuous spline replay and inspector source replacement. The final matched gallery runs recovered reshaping during theme replacement by retaining natural text layouts independently of arranged replay. The CPU measurements end at offscreen replay or GDI submission. [Completion report with benchmark tables and raw data](../artifacts/m4-workspace/CompletionReport.md)

