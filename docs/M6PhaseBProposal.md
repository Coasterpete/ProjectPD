# M6 Phase B application development infrastructure

Proposal for owner approval. Phase B is one functional phase. This document defines the decisions and public contracts for that approval.

## Checkout and Phase A baseline

The original checkout at `C:\DEV1\ProjectPD` was clean on `main` at `2655fc0df525b568baae4461fdfdff85901b4498`, the M6 Phase A completion commit. The local `origin/main` tracking ref matched it. Phase A's local matrix records 462 passing cases in each Windows Debug and Release x64/x86 configuration, including eight original diagnostic-frame hash checks. These are recorded results. The Phase B matrix will establish parity against the 462 Phase A identities and assertions. [Phase A architecture](M6PhaseA.md) · [Phase A evidence](../artifacts/m6-phase-a/CompletionReport.md) · [Frame assertions](../tests/PD.Tests/GradientRenderingTests.cs)

## Responsibilities and dependencies

The proposal uses existing assemblies and project references. The Windows application entry point continues to choose the existing Windows backend and Skia CPU renderer independently. `PD.Geometry` keeps `QuantumDynamix.Mathematics` pinned at `[0.1.0-phaseb.1]`. The 0.25 physical-pixel conversion policy remains an acceptance requirement. [Roadmap](../ROADMAP.md) · [Platform architecture](PlatformArchitecture.md) · [Geometry and conversion](VectorFidelityTestPlan.md)

| Assembly | Phase B responsibility and boundary |
| --- | --- |
| `PD.Core` | Typed binding, property layers and edit entry points, animation scheduling, retained snapshot integration. Uses its existing Platform, Geometry and Rendering references. |
| `PD.Layout` | Existing logical layouts and invalidation for supported animated dimensions. Owns neither model access nor time. |
| `PD.Input` | Existing routed keyboard, focus and composition entry points. Supplies the input guarantees used by `PD.Controls`. |
| `PD.Controls` | Validated editor protocols, observable data projections, action routing, shortcut scopes, control transitions and the optional portable application host. Uses its existing Core, Input, Layout, Themes, Platform, Rendering and Geometry references. |
| `PD.Platform` | Additive window creation settings and an optional presentation-activity interface. Continues to own portable dispatcher and native lifetime contracts. |
| `PD.Platform.Windows` | Window placement, icon and presentation-activity implementation. Owns HWNDs, native input, modality, presentation and Windows-specific resources. Its existing opt-in Snap Layout and UI Automation paths and IMM32 bridge stay available. |
| `PD.Rendering` and `PD.Rendering.Skia` | Portable opacity-group recording and CPU replay. Paint stays on demand. Existing frame, clipping and hit-test contracts govern presented input. |
| `PD.Themes` | Existing styles, immutable resource dictionaries and themes. State changes resolve ordinary base values before a control requests a transition. |
| `PD.Geometry` | Existing binary64 geometry, scalar easing, graph semantics and conversion requirements. |
| `PD.Designer` | Authored project/form records, descriptor validation, edit transactions, realization and design samples. References runtime assemblies through its existing edges. |
| `PD.Serialization` | Versioned codecs and deterministic C# generation. Uses the existing `PD.Designer` reference. |
| `PD.Designer.App` | Project tabs, editing UI, file I/O, publication, explicit Build and Run, and Windows desktop verification. Composes the existing designer, codecs, backend and renderer. |

## Typed binding and property ownership

`PD.Core` already tracks authored presence and validates property transactions before publication. The new slots participate in that transaction and its bounded notification drain. Bindings evaluate once per invalidation on the target dispatcher and publish a typed value for ordinary property reads. Rendering and layout read the resulting value. Inspecting a property reads recorded layers and diagnostics. [Typed properties and retained snapshots](M3RetainedVisuals.md) · [Property implementation](../src/PD.Core/Properties.cs) · [Property inspection](../src/PD.Core/PropertyInspection.cs)

The following signatures describe the proposed public additions. Existing constructors, methods and enums retain their signatures and existing numeric values.

```csharp
// PD.Core
public enum BindingMode { OneTime, OneWay, TwoWay, OneWayToSource }
public enum BindingUpdateTrigger { PropertyChanged, EditCommit, FocusLost, Explicit }
public enum BindingEditStage { Change, Commit, FocusLost }
public enum BindingUpdateResult { Applied, Unchanged, Pending, Unavailable, Rejected }
public enum BindingFailureKind {
    Unavailable, SourceRead, SourceWrite, Conversion, TargetValidation, Feedback
}
public sealed record BindingDiagnostic(BindingFailureKind Kind, PropertyDefinition Property,
    string Message, Exception? Exception = null);

public interface IBindingConverter<TSource, TTarget>
{
    bool TryConvert(TSource value, out TTarget result);
    bool TryConvertBack(TTarget value, out TSource result);
}

public sealed class BindingSource<T>
{
    public static BindingSource<T> From<TModel>(TModel model, string propertyName,
        Func<TModel, T> read, Func<TModel, T, bool>? tryWrite = null) where TModel : class;
    public static BindingSource<T> FromProperty(PropertyObject owner, Property<T> property);
    public BindingSource<TNext> Select<TNext>(string propertyName, Func<T, TNext> read,
        Func<T, TNext, bool>? tryWrite = null);
}

public sealed record BindingOptions<T>(BindingMode Mode = BindingMode.OneWay,
    BindingUpdateTrigger UpdateTrigger = BindingUpdateTrigger.PropertyChanged)
{
    public bool HasFallbackValue { get; init; }
    public T? FallbackValue { get; init; }
    public bool HasNullValue { get; init; }
    public T? NullValue { get; init; }
}

public abstract class BindingHandle : IDisposable
{
    internal BindingHandle();
    public BindingDiagnostic? Diagnostic { get; }
    public event EventHandler? DiagnosticChanged;
    public BindingUpdateResult UpdateTarget();
    public BindingUpdateResult UpdateSource();
    public void CancelPendingEdit();
    public void Dispose();
}

public sealed class BindingHandle<TSource> : BindingHandle
{
    public void ReplaceSource(BindingSource<TSource> source);
}

// Additions to PropertyObject. PropertyValueSource gains Binding and Animation.
public BindingHandle<T> Bind<T>(Property<T> property, BindingSource<T> source,
    IPlatformDispatcher dispatcher, BindingOptions<T>? options = null);
public BindingHandle<TSource> Bind<TSource, TTarget>(Property<TTarget> property,
    BindingSource<TSource> source, IPlatformDispatcher dispatcher,
    IBindingConverter<TSource, TTarget> converter, BindingOptions<TTarget>? options = null);
public void ClearBinding(PropertyDefinition property);
public BindingHandle? GetBinding(PropertyDefinition property);
public BindingUpdateResult EditValue<T>(Property<T> property, T value, BindingEditStage stage,
    out string? validationError);

// Additive init properties on PropertyValueInspection. Existing positional fields stay intact.
public bool HasBinding { get; init; }
public PropertyValueLayer Bound { get; init; }
public PropertyValueLayer Animated { get; init; }
```

`From(model, nameof(Model.Value), x => x.Value, ...)` provides compile-time access and explicit notification identity. `Select` composes typed segments and observes the current parent of each segment. A replaced parent drops subscriptions below it and invalidates the cached leaf. A null final value can be successful. A null intermediate or disposed source is unavailable. An empty CLR `PropertyChanged` name invalidates all observed segments on that object. An object without `INotifyPropertyChanged` can use explicit refresh. Typed ProjectPD source properties use `PropertyObject.PropertyChanged`. Phase B uses accessors and `nameof`. String reflection paths, expression-tree translation, and a mandatory view-model base class are deferred. Source setters return `false` for rejection and must leave the model unchanged when rejecting or throwing.

Effective order for a property is **animation → validated bound value → authored local → style → theme → inherited → registered default**. Inheritance follows the parent's unanimated effective value. Editor drafts stay in the editor and can preview locally. They never acquire authored presence. `SetValue` and `ClearValue` always edit the local layer. A masked local write is inspectable and is revealed when the binding and animation release their slots. `GetAuthoredValues` continues to yield authored values, including explicit null and explicit default.

- A structurally invalid attachment, such as a read-only target, wrong owner, unsupported trigger or missing write accessor, is rejected before replacement. A valid replacement changes the subscription and value ownership as one operation. A new binding whose first read is unavailable uses its own valid fallback or the lower layer. Clearing or disposing removes only that handle's slots and subscriptions. Disposal of a superseded handle leaves the replacement intact.
- A successful null passes through an explicit null substitute when present, or through the converter or compatible nullable target. Unavailability uses a valid fallback if specified. After an unavailable or failed update with no valid fallback, an established binding keeps its last valid result. A new source generation starts without the old model's result. Converter and validation failures publish a diagnostic. Conversion is explicit, including binary64-to-other-type conversions. Fallback and null substitutes are never reverse-written automatically.
- `OneTime` latches the first valid source evaluation per source generation, including successful null. A fallback is provisional. `OneWay` observes forward and disallows model edits through the bound control. `TwoWay` starts forward. `OneWayToSource` leaves target reads at the ordinary local/style/theme/inheritance/default layers and writes only after accepted target edits. Attachment performs no initial write to the model. `UpdateTarget()` refreshes eligible forward modes. `UpdateSource()` submits a pending edit and returns `Unchanged` when no candidate exists.
- `EditValue` validates the proposed value against committed, unanimated property state. With no binding it follows local-write semantics. With a writable binding, `PropertyChanged` submits each valid change, `EditCommit` submits the last valid candidate at the editor's commit boundary, `FocusLost` submits after confirmed focus loss, and `Explicit` holds the candidate until `UpdateSource`. Cancellation, source replacement and detachment discard pending edits. Bound numeric parsing and range/snap rules run before this entry point. An unchanged display and an invalid draft invoke no source setter. Text preedit and provisional slider movement stay in editor state until the selected update boundary. For controls without a distinct gesture or focus boundary, the descriptor exposes only triggers the control implements.
- Each write is validated, reverse-converted and submitted once. A synchronous model notification during the write queues one verification read after the setter returns. `TwoWay` accepts the canonical source result, including coercion, as the next forward value. `OneWayToSource` commits the validated target edit locally after accepted write. Rejection retains the last committed target and exposes the diagnostic. When a coerced source value fails target validation, the target retains its prior value and reports the failure. The model owns correction of that input. Forward writes, style changes and animation ticks never act as target edits. The existing drain and a per-handle reentrancy guard bound cascades. Numeric candidates and bound mathematical values preserve binary64 precision and signed zero. The editor distinguishes unchanged formatted text from a real edit. [Phase A numeric behavior](M6PhaseA.md)
- Visual bindings evaluate and subscribe once the visual belongs to the supplied dispatcher's tree. Detach suspends them and drops source subscriptions, pending callbacks and edits. Reattachment on the owning dispatcher re-evaluates live binding modes. Nonvisual targets require explicit lifetime management. Workers may signal CLR changes. One pending dispatcher job per dirty binding batch coalesces signals and verifies the source and attachment generation on delivery. Model getters and setters run on the target dispatcher. Cross-thread models must publish synchronized or immutable readable snapshots, and ProjectPD objects on distinct owning threads need a caller-supplied bridge. An in-flight operation after model disposal becomes unavailable when signaled or discovered by evaluation. The handle does not own the model.

## Observable collection projections

`ListBox` and `ComboBox` already share `ItemsControl` and its drawn rows. `TreeView` uses stable `TreeItem.Id` values, `TabControl` owns content through `TabItem.Id`, and `PropertyGrid` consumes `IPropertyInspectionSource`. Reuse those representations. [Item and selection contracts](M4ControlsAndThemes.md#items-selection-and-dropdowns) · [Workspace controls](M4WorkspaceArchitecture.md)

```csharp
// PD.Controls
public static class ObservableItems
{
    public static IDisposable Attach<T>(ItemsControl control, IPlatformDispatcher dispatcher,
        IEnumerable<T> source, Func<T, string> getId, Func<T, SelectionItem> present);
    public static IDisposable Attach<T>(TreeView control, IPlatformDispatcher dispatcher,
        IEnumerable<T> roots, Func<T, TreeItem> present);
    public static IDisposable Attach<T>(TabControl control, IPlatformDispatcher dispatcher,
        IEnumerable<T> source, Func<T, string> getId, Func<T, TabItem> present);
    public static IDisposable Attach<T>(PropertyGrid control, IPlatformDispatcher dispatcher,
        IEnumerable<T> source, Func<T, PropertyRow> present,
        Func<string, PropertyValueLayer, string?>? tryEdit = null);
}
```

The source must implement `INotifyCollectionChanged`. Enumeration and deltas must be serialized on the supplied dispatcher. Worker producers post edits to a dispatcher-owned collection or publish synchronized snapshots through application code. Delta indices and payloads are checked against the staged projection. Add, Remove, Replace, Move and Reset publish a coherent candidate or retain the previous projection on failure. Invalid IDs or presenter failures use existing error delivery from the dispatcher. Same-ID replacement can refresh presentation. Moves and unrelated changes keep existing rows and tab content. Reset reconciles by stable ID and item identity, with a full validation fallback. Selected IDs survive reorder, insert, and compatible replacement. Removal clears list/tree selection and uses the existing tab fallback. Expansion survives for unchanged tree IDs. Top-level observable trees accept immutable child sets from the projector and validate the entire changed subtree. Recursive observation of each descendant collection is deferred.

Attach installs one exclusive projection per control. The attachment owns subscriptions and projected presentation state. Disposal restores the pre-attachment items or inspection source, unless superseded. Detaching an attached control suspends observation and reattaching reconciles from the current collection. Tab factories create one new content instance for each new or replaced item. The control owns its visual placement and the application owns its data. Flat list/combobox painting uses the existing viewport and visible-row drawing. Rows and tab projection data can still be retained for the whole collection. Measure viewport repaint and scroll separately from projection memory before making virtualization claims. [List and selection implementation](../src/PD.Controls/ItemsControls.cs) · [Tab implementation](../src/PD.Controls/TabControl.cs)

## Commands and shortcut scopes

`ButtonBase.Command` and `CommandParameter`, `IControlCommand`, `KeyGesture`, `CommandBinding`, and `ControlRoot.CommandBindings` already exist. `MenuItem` inherits `ButtonBase`, but the menu leaf path currently calls the command separately. Phase B shares the activation sequence with menu leaves and uses the existing command properties in buttons inside toolbars and popups. Retain the legacy shortcut entry points and their ordinary Ctrl and Ctrl+Shift behavior. .NET 10 exposes `System.Windows.Input.ICommand` in `System.ObjectModel` in the base reference pack. An explicit adapter avoids changing `IControlCommand` or adding a desktop framework reference. [Button activation](../src/PD.Controls/Buttons.cs) · [Menu activation](../src/PD.Controls/Menus.cs) · [Initial shortcut routing](../src/PD.Controls/WorkspacePopups.cs)

```csharp
// PD.Controls
public sealed class DelegateCommand(Action<object?> execute,
    Predicate<object?>? canExecute = null) : IControlCommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter);
    public void Execute(object? parameter);
    public void RaiseCanExecuteChanged();
}

public static class ControlCommands
{
    public static IControlCommand FromCommand(System.Windows.Input.ICommand command);
}

public sealed class CommandRegistry(IPlatformDispatcher dispatcher)
{
    public IDisposable Register(string id, IControlCommand command);
    public IControlCommand GetRequired(string id);
    public bool TryGet(string id, out IControlCommand? command);
}

public enum ShortcutKeyKind { Logical, Physical }
public readonly record struct ShortcutGesture(Key Key, KeyModifiers Modifiers,
    ShortcutKeyKind KeyKind = ShortcutKeyKind.Logical);
public sealed record ShortcutBinding(ShortcutGesture Gesture, IControlCommand Command,
    object? Parameter = null)
{
    public bool AllowRepeat { get; init; }
    public bool AllowInTextEditor { get; init; }
    public bool AllowInModal { get; init; }
}
public enum CommandFailureStage { CanExecute, Execute }
public sealed class CommandFailedEventArgs : EventArgs
{
    public IControlCommand Command { get; }
    public object? Parameter { get; }
    public CommandFailureStage Stage { get; }
    public Exception Exception { get; }
}
public sealed class ShortcutActivatingEventArgs : EventArgs
{
    public ShortcutBinding Binding { get; }
    public bool Cancel { get; set; }
}

// Additions to ControlRoot
public IDisposable RegisterShortcut(ShortcutBinding binding, Visual? scope = null);
public event EventHandler<ShortcutActivatingEventArgs>? ShortcutActivating;
public event EventHandler<CommandFailedEventArgs>? CommandFailed;

// Addition to MenuItem
public string? ShortcutDisplayText { get; set; }
```

- A button or menu leaf checks eligibility, raises cancellable `Activating`, follows its normal control action, rechecks `CanExecute`, invokes the command once, then raises `Activated` after successful activation. Existing event-only controls and code-behind keep their route. The completion event can observe the action. Generated code never calls the same command again from the observer. A menu item with children opens its submenu. A separator cannot activate. Menu actions retain popup ownership checks. A closed menu's legacy shortcut can activate its logical leaf, with one cancellation and completion delivery through the leaf and its owning menu bar. Reentrant activation of the same command during its execution is suppressed by command identity on the dispatcher. Cleanup precedes diagnostic and exception delivery through the existing interaction failure path.
- `CanExecute` participates in existing command-unavailable appearance and accessibility enablement independently of authored `IsEnabled`. Attachments observe `CanExecuteChanged` only while useful and coalesce worker signals to the dispatcher. The application owns shared command objects. A registration lease removes its ID lookup or shortcut and does not dispose the supplied command. Controls already holding a command instance keep it until replacement or teardown.
- A focused control and existing routes can handle the key first. An active popup or IME composition retains exclusive processing. Among remaining matches, use innermost focused scope, its ancestors, the active window's registrations, then its application registrations. A modal window gets its own focused and window scopes and may opt into individual application bindings. Its owner does not participate. Legacy window bindings and legacy menu accelerators retain their relative priority within the window. An exact duplicate in one scope is rejected. If distinct logical and physical registrations match at one scope, the logical match wins. The active root raises `ShortcutActivating` before a new registration invokes its command and rechecks eligibility after cancellation handlers. A matched disabled or cancelled action does not fall through to a lower shortcut scope. Repeats are off by default and run at most once per received repeat message when enabled. Scope leases release registrations, and detached or ineligible scope owners cannot match.
- Gestures store exact Shift, Control, Alt and Meta bits and ignore lock-state bits. The initial Windows execution set is Ctrl or Ctrl+Shift with letters, digits or function keys, and standalone F1–F9/F11/F12. Physical mappings are opt-in and use the existing `KeyInput.PhysicalKey` representation. Win32 leaves system keys, AltGr, native menu access, text-producing keys without command modifiers, and reserved combinations to their existing routes. Windows registrations outside that supported set report a validation error. TextBox and numeric editors handle editing shortcuts first. New shortcuts default to disabled inside text editors, with opt-in for already unhandled supported gestures. A generated menu hint uses `ShortcutDisplayText`, with one registration as the action source. [Keyboard routing](../src/PD.Input/InputManager.Focus.cs) · [Windows translation](../src/PD.Platform.Windows/Win32InputTranslation.cs)

## Animation, transitions, and rendering

Reuse `EasingFunction` and existing invalidation effects. One scheduler is owned by a dispatcher. It uses one deadline timer and at most one queued tick, independent of animation count. A monotonic `TimeProvider` supplies time and a test clock. Each tick stages the current values, publishes compatible writes in one property transaction, and requests on-demand paint through existing invalidation. [Existing easing API](../src/PD.Geometry/Graphs/ScalarFunctions.cs) · [Retained tree update and ownership](M3RetainedVisuals.md) · [Windows presentation](WindowsPresentation.md)

```csharp
// PD.Core
public enum AnimationFill { Release, Hold }
public enum AnimationOutcome { Completed, Cancelled, Superseded, TargetDetached, Faulted }
public sealed record AnimationOptions(TimeSpan Duration)
{
    public TimeSpan Delay { get; init; }
    public EasingFunction? Easing { get; init; }
    public int Iterations { get; init; } = 1;
    public bool AutoReverse { get; init; }
    public AnimationFill Fill { get; init; }
}
public sealed class AnimationPlayback : IDisposable
{
    public Task<AnimationOutcome> Completion { get; }
    public Exception? Failure { get; }
    public void Cancel();
    public void Dispose();
}
public sealed class AnimationScheduler(IPlatformDispatcher dispatcher, TimeProvider? clock = null) : IDisposable
{
    public bool MotionEnabled { get; set; }
    public AnimationPlayback Start<T>(Visual target, Property<T> property, T from, T to,
        AnimationOptions options);
    public void SetSuspended(VisualTree tree, bool suspended);
    public void Dispose();
}

// Addition to PropertyMetadata<T>
public bool IsAnimatable { get; init; }

// Additions to Visual. The four typed descriptors are public static readonly.
public static readonly Property<double> OpacityProperty;
public static readonly Property<Vector2D> TranslationProperty;
public static readonly Property<Vector2D> ScaleProperty;
public static readonly Property<double> RotationRadiansProperty;
public double Opacity { get; set; }
public Vector2D Translation { get; set; }
public Vector2D Scale { get; set; }
public double RotationRadians { get; set; }

// Addition to PD.Rendering.DrawingContext. Balance with the existing Pop().
public void PushOpacity(double opacity);

// PD.Controls
[Flags] public enum TransitionTriggers { Hover = 1, Press = 2, Enabled = 4, Theme = 8 }
public sealed record TransitionOptions(TimeSpan Duration, TransitionTriggers Triggers)
{
    public EasingFunction? Easing { get; init; }
}
public static class ControlTransitions
{
    public static IDisposable Attach<T>(AnimationScheduler scheduler, Control target,
        Property<T> property, TransitionOptions options);
}

// Addition to GraphEditor. Its existing Position accessor uses the typed property.
public static readonly Property<double?> PositionProperty;
```

- Animate registered opt-in properties. Finite double, explicit non-null dimensions, point and vector components interpolate in binary64. Use overflow-safe convex interpolation and publish exact endpoint values. Opacity is bounded to `[0,1]`. Colors use premultiplied sRGB channels and deterministic nearest-even byte rounding. Brush transitions accept two `SolidBrush` endpoints and interpolate their colors. Gradient, nullable automatic-dimension, mixed-brush and arbitrary object values switch immediately in state transitions. Discrete transitions release any prior transition slot before showing the new base value.
- Visual components compose scale, rotation about the local origin, then translation, after the existing local affine transform and before layout translation. Rotation takes the shortest angular path with a positive half-turn tie. Arbitrary affine matrices retain their ordinary property semantics. They do not receive direct interpolation. Scale components must remain strictly positive. Transformed hit testing follows the existing presented snapshot. Identity components preserve the existing transform path.
- Opacity applies to the composited subtree and preserves existing visibility, focus, and hit-test behavior. Unit opacity emits the existing command sequence. Intermediate values use a clipped CPU group with renderer-owned temporary buffers. Graph position, colors and opacity invalidate painting. Transform components also update presented geometry and hit tests. Width and height invalidate layout through their registered effects. If a group cannot replay, the existing rendering recovery retains its last accepted frame.
- Durations and iteration counts are positive and delays nonnegative. Iterations count forward traversals or forward/reverse pairs. Linear easing is the default. Evaluate easing on normalized progress, use exact endpoints at interval boundaries, and constrain finite interior results to the interpolation interval. An invalid sample faults the playback and releases its slot. `Release` reveals the current base at completion. `Hold` keeps the terminal overlay until released, cancelled, superseded or detached and needs no timer. Cancellation releases the overlay and leaves authored and model values as they were. Supersession starts from the currently displayed value for transitions. A direct `Start` has explicit endpoints. Completion is settled after ownership and invalidation are coherent. Reentrant starts or cancellations see the new state. Runtime frames create no Undo entries. An explicit animation owns its target slot ahead of a state transition. Transitions only respond to changes in the unanimated effective property caused by the declared states or theme. Binding and local changes update the underlying value. They never become reverse writes during animation. Edits validate against the underlying committed value.
- Hidden and minimized trees suspend timer work. Elapsed time continues, so showing a window advances directly to the current value or completion. Dispatcher stalls skip expired frames. Detachment cancels affected playbacks and window disposal releases all scheduler work for that tree. The timer disarms when there are no runnable playbacks and no delay deadline. Idle windows stay on demand. `MotionEnabled` gives the application an explicit policy, taking an animation to its terminal behavior without scheduling intermediate frames when disabled. The sample can expose a motion preference. Automatic OS preference mirroring and multi-track authoring are deferred.

## Application host and native windows

Use an optional composition host in `PD.Controls`. The application supplies backend, presenter, CPU renderer, assets, text services and any clipboard factory. The host uses existing retained trees and input managers per window. The Windows entry point can supply a callback to `WindowsRetainedRendering.Attach`, including the existing accessibility option. There is one dispatcher and one animation scheduler per host. `PD.Platform` remains dependency-free. [Current backend lifecycle](PlatformArchitecture.md) · [Dispatcher failure and stop behavior](DispatcherArchitecture.md) · [Existing independent startup](../src/PD.Designer.App/ProjectExporter.cs)

```csharp
// PD.Platform. Additions to WindowOptions have defaults matching current behavior.
public enum WindowStartupPlacement { Default, CenterOwner, CenterScreen }
public sealed class WindowIcon(PixelSize size, ReadOnlySpan<byte> premultipliedBgra)
{
    public PixelSize Size { get; }
    public void CopyPixelsTo(Span<byte> destination);
}
public WindowStartupPlacement StartupPlacement { get; init; }
public WindowIcon? Icon { get; init; }
public interface IPlatformWindowActivity : IPlatformWindow
{
    bool IsPresentationActive { get; }
    event EventHandler? PresentationActivityChanged;
}

// PD.Controls
public enum ApplicationShutdownMode { OnLastWindowClosed, OnMainWindowClosed, Explicit }
public enum WindowCaptionAction { Minimize, ToggleMaximize, Close }
public delegate IDisposable ApplicationWindowPresenter(IPlatformWindow window, VisualTree tree,
    InputManager input, CpuRenderer renderer, ColorRgba32 clearColor);
public sealed record ApplicationHostOptions(ControlTextServices TextServices, ColorRgba32 ClearColor)
{
    public ControlTheme? Theme { get; init; }
    public ResourceDictionary Resources { get; init; } = ResourceDictionary.Empty;
    public Func<IPlatformWindow, ITextClipboard?>? GetClipboard { get; init; }
    public ApplicationShutdownMode ShutdownMode { get; init; }
    public string? PreferencesPath { get; init; }
}
public sealed record ApplicationDiagnostic(string Code, string Message, Exception? Exception = null);
public sealed class ApplicationPreferences
{
    public JsonElement Read();
    public void Write(JsonElement values);
}
public sealed class ApplicationHost(IPlatformBackend backend, CpuRenderer renderer,
    AssetServices assets, ApplicationWindowPresenter present, ApplicationHostOptions options) : IDisposable
{
    public IPlatformDispatcher Dispatcher { get; }
    public AssetServices Assets { get; }
    public ResourceDictionary Resources { get; }
    public CommandRegistry Commands { get; }
    public AnimationScheduler Animations { get; }
    public ApplicationPreferences? Preferences { get; }
    public ApplicationWindow? MainWindow { get; set; }
    public IReadOnlyList<ApplicationWindow> Windows { get; }
    public event Action<ApplicationDiagnostic>? Diagnostic;
    public ApplicationWindow CreateWindow(WindowOptions settings,
        Action<ApplicationWindow> initialize, ApplicationWindow? owner = null, bool modal = false);
    public IDisposable RegisterShortcut(ShortcutBinding binding);
    public void Run();
    public bool RequestShutdown();
    public void Dispose();
}
public sealed class ApplicationWindow : IDisposable
{
    public IPlatformWindow Window { get; }
    public ControlRoot Root { get; }
    public ApplicationWindow? Owner { get; }
    public void Own(IDisposable lifetime);
    public IControlCommand GetCaptionCommand(WindowCaptionAction action);
    public void Show();
    public Task ShowDialogAsync();
    public void Close();
    public void Dispose();
}
```

Construction initializes the supplied new backend and transfers ownership. The host owns the open window set, shortcut registrations and scheduler. `CreateWindow` prepares a hidden native window and root, establishes the correct host ownership, runs initialization once, then attaches presentation. Any partial failure releases created children, root subscriptions, input, presentation and native resources. Form authors and application code choose when windows are shown and closed. An explicitly modal window requires a host-owned parent and uses `ShowDialogAsync`, preserving the existing native disable and focus restoration. An independent or modeless owned window uses `Show`. The low-level `WindowOptions.Owner` path remains available outside the host.

`Run` enters the supplied dispatcher once. The default policy requests stop when the last window closes. `Explicit` requires `RequestShutdown`, while `OnMainWindowClosed` requests closing the remaining windows. A normal request calls cancellable close in descendant-first, reverse creation order, stops on refusal, and returns whether shutdown was accepted. Windows already closed stay closed. Forced disposal performs noncancellable cleanup. Teardown disconnects routing, cancels scheduler work, removes shortcuts and bindings, and releases presentation, input and tree before destroying remaining owned native windows. Native `Closed` reentrancy follows existing backend delivery, with resource cleanup performed once. Dispose the backend last. Resources and appearance are applied to each new `ControlRoot` through existing `Styling` APIs. An explicitly authored form theme replaces the default host theme for that root. Preferences use an application-supplied local path and a bounded, versioned JSON object replaced on explicit save. The developer chooses app-specific preference fields.

The window inspector reuses current title, logical client dimensions, min/max, resize and chrome settings. Add center-on-owner and center-on-screen initial placement where supported. Windows centers the outer frame against the owner's bounds or selected monitor work area at the appropriate scale. The icon is one bounded premultiplied BGRA image, decoded from an authored raster asset by existing `AssetServices`, then converted into backend-owned native variants. Selected icon pixel dimensions are limited to 256 per axis. The backend owns icon handles until replacement during DPI changes or close. `IPlatformWindowActivity` reports effective visibility and minimized state after native changes, including user actions, for scheduler suspension. Backends without that interface can keep driving the optional scheduler through explicit host calls. [Existing window options](../src/PD.Platform/WindowOptions.cs) · [Owned-window behavior](../src/PD.Platform.Windows/Win32PlatformWindow.Ownership.cs) · [DPI](DisplayScaling.md)

## Authored project and format compatibility

`.pdproject` v1 composes `.pdform` files. A form's stable identity is its `DesignDocument.Id`. Project records hold a display name and relative path for that ID. The form window's existing `Name` remains its generated C# type name. Project membership, startup choice, and optional default owner and dialog kind are project decisions. The owner graph is acyclic. The startup form is independent. Owned and modal declarations qualify how an application may open a form. They do not create windows automatically.

```csharp
// PD.Designer
public enum DesignWindowKind { Independent, Owned, Modal }
public enum DesignRuntimeTarget { Windows }
public enum DesignSourceStyle { FullyQualified, Readable }
public sealed record DesignProjectForm(Guid FormId, string DisplayName, string RelativePath,
    DesignWindowKind WindowKind = DesignWindowKind.Independent, Guid? OwnerFormId = null);
public sealed record DesignProjectGeneration(string OutputDirectory, DesignSourceStyle SourceStyle,
    DesignRuntimeTarget RuntimeTarget, string? ExistingProjectPath = null);
public sealed record DesignProjectDocument(Guid Id, string Name, string Namespace, Guid StartupFormId,
    ImmutableArray<DesignProjectForm> Forms, string? SharedLibraryPath,
    DesignProjectGeneration Generation);

public sealed record DesignBindingSourceDescriptor(string Id, string ValueTag, bool CanWrite);
public sealed record DesignConverterDescriptor(string Id, string SourceValueTag, string TargetValueTag,
    bool CanConvertBack);
public sealed record DesignBinding(Guid TargetId, string PropertyId, string SourceId, BindingMode Mode,
    BindingUpdateTrigger UpdateTrigger, string? ConverterId = null, DesignValue? FallbackValue = null,
    DesignValue? NullValue = null, DesignValue? SampleValue = null);
public sealed record DesignCommand(Guid TargetId, string CommandId, DesignValue? Parameter = null);
public sealed record DesignShortcut(Guid? ScopeId, string CommandId, ShortcutGesture Gesture,
    DesignValue? Parameter = null, bool AllowRepeat = false, bool AllowInTextEditor = false);
public sealed record DesignTransition(Guid TargetId, string PropertyId, TransitionOptions Options);
public sealed record DesignInspectionRow(string Id, string Label, DesignValue SampleValue);
public sealed record DesignInspectionConnection(Guid TargetId, string SourceId,
    ImmutableArray<DesignInspectionRow> SampleRows);
public sealed record DesignCaptionButton(Guid TargetId, WindowCaptionAction Action);
public sealed record DesignWorkspace(Guid TargetId, WorkspaceLayout Layout);
public sealed record DesignTreeItem(string Id, string Text, ImmutableArray<DesignTreeItem> Children,
    Guid? IconResourceId = null);
public sealed record DesignTree(Guid TargetId, ImmutableArray<DesignTreeItem> Roots);

public sealed record DesignFormFeatures
{
    public ImmutableArray<DesignBindingSourceDescriptor> Sources { get; init; } = [];
    public ImmutableArray<DesignConverterDescriptor> Converters { get; init; } = [];
    public ImmutableArray<DesignBinding> Bindings { get; init; } = [];
    public ImmutableArray<DesignCommand> Commands { get; init; } = [];
    public ImmutableArray<DesignShortcut> Shortcuts { get; init; } = [];
    public ImmutableArray<DesignTransition> Transitions { get; init; } = [];
    public ImmutableArray<DesignInspectionConnection> Inspections { get; init; } = [];
    public ImmutableArray<DesignCaptionButton> CaptionButtons { get; init; } = [];
    public ImmutableArray<DesignWorkspace> Workspaces { get; init; } = [];
    public ImmutableArray<DesignTree> Trees { get; init; } = [];
    public ImmutableArray<Guid> SharedResourceIds { get; init; } = [];
    public WindowStartupPlacement StartupPlacement { get; init; }
    public Guid? IconResourceId { get; init; }
}

// Additions
// DesignDocument
public DesignFormFeatures Features { get; init; } = new();
// Nested under DesignEdit. Replacement is one undoable, fully validated edit.
public sealed record SetFormFeatures(DesignFormFeatures Features) : DesignEdit;
// DesignerSession overload
public DesignerSession(IPlatformDispatcher dispatcher, DesignControlRegistry registry, DesignDocument document,
    DesignerPreviewServices previewServices, DesignDocument sharedLibrary, int historyCapacity = 100);

// PD.Serialization
public sealed class DesignProjectCodec
{
    public const int CurrentVersion = 1;
    public const string FileExtension = ".pdproject";
    public DesignProjectDocument Read(Stream source);
    public void Write(Stream destination, DesignProjectDocument project);
}

// DesignDocumentFormatVersion gains Version3 = 3. DesignDocumentCodec.CurrentVersion becomes 3.
// Additional DesignDocumentCodec overloads. The library is a resource-only v2 document.
public DesignDocument Read(Stream source, DesignDocument sharedLibrary);
public void Write(Stream destination, DesignDocument document, DesignDocumentFormatVersion version,
    DesignDocument sharedLibrary);
```

The manifest root requires `format` (`projectpd.project`), `version` (`1`), `id`, `name`, `namespace`, `startupFormId`, `forms`, `sharedLibraryPath`, and `generation`. Form entries have `formId`, `displayName`, `relativePath`, `windowKind`, `ownerFormId`. `generation` has `outputDirectory`, `sourceStyle`, `runtimeTarget`, `existingProjectPath`. Optional scalar fields use JSON null. The codec uses stable ordinal member ordering, retains declared form order and rejects unknown, duplicate and missing members. Bound the manifest by 1 MiB and 256 forms and retain current per-form value, geometry, asset and containment budgets.

The `.pdform` v3 grammar is v2 plus required `features` and the newly registered control, property, slot, event and typed-value identifiers in this proposal. `features` contains the camel-case members of `DesignFormFeatures`. Arrays use the listed record fields in camel case, with null for absent optional scalars and optional `DesignValue` envelopes. A typed null remains a present envelope. Durations use integer .NET ticks. Supported easing is encoded using the existing easing value grammar. Shortcut `gesture` uses `key`, `modifiers` and `keyKind`. Workspace `layout` uses `root` and `hiddenPaneIds`. Its nodes use `kind` (`group` or `split`), `id` and their corresponding public node record fields. `SplitDefinition` uses its existing value shape. Structural child and pane order remains explicit. Order-insensitive declarations are canonicalized by owner GUID and then property or symbol ID. Existing resource envelopes and assets retain their v2 meaning. A scoped form permits GUID references to the specified shared-library IDs and their dependency closure. A standalone open without that context reports a missing shared resource. An explicit standalone copy materializes the required resource closure in the copied form. No migration changes source files on open.

Automatic writing uses the lowest version that faithfully represents the form. Existing v1 and v2 readers and canonical writers keep their behavior. Explicit downgrade fails before touching the destination when the form needs new data. Legacy forms can enter a project without a format rewrite. A new feature moves a form to v3 on Save. Missing project membership can be repaired in Designer without changing form identity. Types, scopes and declarations are validated across the project. Shared resources retain GUID identity and are resolved once per shared snapshot. The resource-only file is a v2 `.pdform` with empty content and a self-contained library. Shared resources depend on shared resources only. Form-local resources may reference shared entries. Reject ambiguous IDs, including case-insensitive names or paths where they would collide on Windows, namespaces or C# type collisions, and dangling ownership or resource references. Standalone v1/v2 export continues through the existing generator. [Version 1](PdformV1.md) · [Version 2](PdformV2.md) · [Existing codec](../src/PD.Serialization/DesignDocumentCodec.cs)

Manifest paths are normalized root-relative, slash-delimited paths. Validate both lexical and resolved paths. Reject rooted paths, `.` and `..`, empty or device-name components, alternate streams, Windows aliasing suffixes, reparse points, and paths that resolve outside the chosen root. Forms, shared library and an optional existing `.csproj` must resolve uniquely. Keep project files and generated outputs in separate ownership domains. Developer files are ordinary SDK-project files outside the generated manifests. The project manifest never designates developer files for deletion or replacement. Filesystem validation is repeated at publication, alongside the existing hash checks.

## Multi-document Designer workspace

Reuse `DesignerSession`, `DesignerSurface`, `WorkspaceHost` and the current document tab area. Keep project membership and file operations in `PD.Designer.App`. Each open form retains its document, saved fingerprint, edit history, selection, viewport, mode and uncommitted editor state. Keep inactive sessions' authored state and lazily recreate their realizations when necessary. A form switch must neither discard drafts nor rebuild unrelated active visuals. An idle inactive preview suspends transient subscriptions. The project pane offers New/Open Project, Save Project, Save All, Add, Rename, Duplicate, Remove and Set Startup. Closing a tab leaves membership unchanged. Removal always edits membership first and leaves the form file on disk. A dirty close, removal or project switch offers Save, Discard or Cancel. Renaming the project display name does not rename the file or C# type. Those changes use explicit form editing and file operations. Duplication remaps form, window and child identities and internal references and retains shared GUIDs.

Shared edits prepare candidate resources and validate every affected document, including closed forms loaded for validation. Open editors publish the new resource snapshot only after all affected candidates are ready. Use a project-level history transaction for shared edits and keep independent histories for ordinary form edits. Undoing a shared change revalidates against current membership and form edits. Retain existing full realization as the correctness fallback. Save All preflights fingerprints and stages all changed bytes before writing. Replacement is atomic per file. A project-local journal records expected old and intended new hashes for interruption recovery. Publish the manifest last. Recovery preserves changed files when hashes differ and reports conflicts. [Designer transactions and realization](M5DesignerArchitecture.md) · [Phase A workspace state](M6PhaseA.md)

## Designer catalog and authoring lifecycle

Preserve the original 27 descriptor IDs and their supported v1/v2 meaning. Extend the trusted built-in registry, descriptor mapping, inspector, slot validation, realization and generation in tandem. The menus and workspace editors perform structural and property changes through one validated `DesignEdit.Batch`, which can combine existing child/slot edits with `SetFormFeatures`. Every table row must support creation, editing, interactive Preview, validity checks, save/reopen, and both generated styles before it is exposed in the toolbox. [Current descriptor contracts](../src/PD.Designer/DesignControlRegistry.cs) · [Current catalog](../src/PD.Designer/BuiltInDesignControls.cs) · [Runtime workspace architecture](M4WorkspaceArchitecture.md)

| Descriptor or addition | Authored data and editor | Realization and generated runtime API |
| --- | --- | --- |
| `menu-bar`, `menu-item`, `context-menu` | Ordered `items` slots. A `context-menu` slot on eligible visual owners accepts one `context-menu`. Menu tree supports add, nest, outdent, reorder, delete, labels, vector icons, enabled state, check/radio state, access keys and separators. Command, shortcut and event rows use their ordinary inspectors. | `MenuBar.Items`, `MenuItem.Items`, `ContextMenu.Items`, `ContextMenu.SetMenu`. MenuItem properties map directly. A leaf feature or event maps to its single runtime activation route. |
| `tool-bar`, `status-bar` | Ordered `items` of supported layout elements, orientation, ordinary styles and control commands. | `ToolBar.Items`, `StatusBar.Items`; child controls keep their own appearance and behavior. |
| `window-title-bar` and caption controls | Single `content` slot. `chrome.hit-role` on supported visuals and `captionButtons` entries associate existing buttons with the containing window's operations. `MaximizeButton` remains opt-in. | `WindowTitleBar.Content`, `WindowChrome.SetHitRole`, `ApplicationWindow.GetCaptionCommand`. Eligible native nonclient activation remains distinct from client button activation. |
| `property-grid` | Appearance, layout, a trusted inspection source ID and optional declarative sample rows. | `PropertyGrid.Source` takes an application-provided `IPropertyInspectionSource` at runtime. Designer supplies a local sample implementation. |
| `workspace-host` | An ordered `panes` slot. Slot fields are `header`, `header-template`, `is-closable` and `dock-role`. The Workspace editor maps splits, groups, selected tabs and hidden panes onto existing `WorkspaceLayout`, `DockSplit`, `DockGroup` and `SplitDefinition`. Pane IDs derive from stable child GUIDs. | `WorkspaceHost.SetWorkspace` with authored `DockPane` and `TabItem` objects. Duplicate groups, unknown pane IDs, repeated pane ownership, bad ratios and cyclic definitions are rejected before preview or save. |
| `tab-control`, `split-view`, `grid-splitter` | Existing document tabs gain closable authored tabs, SplitView retains its existing slots and editable proportions, and GridSplitter uses a GridPanel child slot with validated axis and track boundary. | Existing `TabControl.Items`, `TabItem.IsClosable`, `SplitView.Definition`, `GridSplitter.Axis` and `TrackIndex`. Runtime structural children remain owned by their current controls. |
| `tree-view`, `graph-editor`, `tool-tip` attached authoring | Ordered tree sample data with stable item IDs and vector icons. Graph marker binding targets the typed `Position` descriptor. Tooltips author `tool-tip.text` and `tool-tip.delay` on compatible owners. | `TreeView.Items` with `TreeItem` values, `GraphEditor.PositionProperty`, `ToolTipService.SetText` and `SetDelay`. The plot resource's initial marker remains the base value unless explicitly changed. |

The shell composition uses DockPanel or Grid for title, menu, tool and status regions around WorkspaceHost. WorkspaceHost owns the left, right, document and bottom regions. It uses the existing runtime tabs and splitters. Standard and custom native chrome continue through the same window configuration. ComboBox dropdown, context menu and tooltip use their existing popup owners. Arbitrary popups and framework-generated presenters remain outside the toolbox. Menu tree validation rejects parent cycles, repeated element ownership, unsupported children, separator children/actions, and commands on submenu openers. Active menus protect in-flight input; changes stage against a closed or freshly realized menu.

The Properties inspector edits a declared property, supported source and converter symbols, available mode/trigger, and typed null, fallback and sample values. Events adds command ID, supported typed parameter and shortcuts, alongside handwritten handler declarations. Phase B symbols use allowlisted property value tags from the existing codec, with target-specific trigger and conversion checks. Design mode and internal Preview use the safe descriptor registry, local sample rows, and typed value envelopes. They never load project assemblies or invoke handwritten application getters, converters, commands, handlers or callbacks. A sample value affects preview only. The transition editor binds duration and easing to the existing graph viewer and uses a local preview instance for hover, press, enablement, and supported theme changes. Easing uses the authoritative existing definition. Authored transitions are property-specific and bounded to the supported runtime interpolation families.

## Generated C# and existing project integration

Generation resolves declarations by stable form, element, property and resource IDs and emits only public runtime API calls. Code-behind supplies typed registered sources, converters, inspection sources and commands. Names in documents are symbolic data, and compiled handwritten code registers the actual implementations. The runtime uses the public contracts below; it never asks Designer or Serialization to load an authored document. The generator emits both styles with the same ownership, initialization order and behavior. [Current generated initialization and ownership](M5DesignerArchitecture.md#document-lifecycle-and-generated-ownership)

```csharp
// PD.Controls
public sealed class FormConnections
{
    public void AddSource<T>(string id, BindingSource<T> source);
    public BindingSource<T> GetSource<T>(string id);
    public void AddConverter<TSource, TTarget>(string id, IBindingConverter<TSource, TTarget> converter);
    public IBindingConverter<TSource, TTarget> GetConverter<TSource, TTarget>(string id);
    public void AddInspection(string id, IPropertyInspectionSource source);
    public IPropertyInspectionSource GetInspection(string id);
}

// PD.Serialization.CSharp
public sealed record CSharpProjectOutput(ImmutableArray<CSharpOutputFile> Files,
    ImmutableDictionary<Guid, CSharpFormOutput> Forms);
public sealed class CSharpApplicationGenerator(DesignControlRegistry registry)
{
    public CSharpProjectOutput Generate(DesignProjectDocument project,
        IReadOnlyDictionary<Guid, DesignDocument> forms, DesignDocument? sharedLibrary = null);
}

// Existing CSharpFormGenerator retains Generate(document, options) and adds this overload.
public CSharpFormOutput Generate(DesignDocument document, CSharpFormOptions options,
    DesignDocument sharedLibrary);

// Generated ProjectForms, in the authored namespace
public sealed class ProjectForms(ApplicationHost host, FormConnections connections)
{
    public ApplicationWindow CreateStartup(FormConnections? overrides = null);
    // One method for each form type, for example SettingsWindow.
    public ApplicationWindow CreateSettingsWindow(ApplicationWindow? owner = null,
        FormConnections? overrides = null);
}

// Additional generated members on each form partial that uses the new contract.
internal WindowOptions CreateWindowOptions(AssetServices assets);
internal void ConnectApplication(ApplicationHost host, ApplicationWindow window,
    FormConnections connections);
```

Within a generated factory, resolve assets and window options first. Build the window root through the existing `InitializeComponent(ControlRoot, AssetServices)` path, install window events through `ConnectWindowEvents(IPlatformWindow)`, then call `ConnectApplication` for accepted binding, command, inspection, caption, shortcut and transition definitions. `ApplicationWindow.Own` retains disposable runtime registrations until teardown. Bindings perform their first live read after target attachment. Shared immutable generated resources are constructed once per `ProjectForms` instance on its host dispatcher, and form-local definitions initialize per form instance. A form theme GUID is resolved from its local or shared library. Project factories create hidden windows and allow connection overrides per instance. A declared owner is validated against the instance passed by the developer. There is no automatic navigation, owner creation or startup side effect when a factory is instantiated. `CreateStartup` selects and creates the startup form. Startup code chooses the main window and calls `Show` and `Run`.

`FormConnections` rejects duplicate IDs and reports a missing or type-mismatched symbol by ID during initialization. Per-instance registrations overlay project defaults by ID. Commands remain in `ApplicationHost.Commands` and use `GetRequired`. Emitted C# uses the same typed literal and resource construction as authored values. Binding substitutions, command parameters, transition definitions, and structural slot metadata stay deterministic. Display sample values emit no runtime assignments. The existing signatures and `.pdform` v1/v2 single-form export still work. New standalone v3 export uses the same application connections without requiring project membership. For example, a generated numeric binding uses the form's stored source ID, target property and trigger.

```csharp
window.Own(reviewPosition.Bind(
    PD.Controls.RangeControl.ValueProperty,
    connections.GetSource<double>("review.position"),
    host.Dispatcher,
    new PD.Core.BindingOptions<double>(PD.Core.BindingMode.TwoWay,
        PD.Core.BindingUpdateTrigger.EditCommit)));
```

Project export produces form files and project-owned support files under the selected output folder, using stable manifest owners and `_pd/<guid>/` assets. Preserve the installed stem on regeneration. Preflight the entire planned publication, including shared assets and collisions with single-form outputs, before changing files. Perform form-specific regeneration if the shared layout and ownership fingerprint still match. Otherwise require the explicit project-wide export action. Renaming or removing a form leaves developer source untouched. A separately confirmed generated cleanup may retire only files still matching their recorded hashes. A new standalone project can scaffold create-new startup and code-behind. An existing SDK-style project receives generated files and an optional generated MSBuild import for assets. The developer owns including that import and referencing runtime projects or assemblies. Designer displays the required paths and diagnostics. Existing `Program.cs`, project files and handwritten partials remain developer-owned. Compilation and execution remain separate, explicit actions. [Existing file publication safeguards](../src/PD.Designer.App/GeneratedPublication.cs) · [Existing application build and run](../src/PD.Designer.App/ApplicationBuild.cs)

## End-to-end acceptance application

Author three forms through Designer. The welcome form has a title and Start/Open, Settings and Exit actions. The main form uses an authored custom title bar, menu, toolbar and status regions. It has a left hierarchy, a right property inspector, central graphical documents and a bottom graph or timeline workspace. The settings form contains text, numeric, slider, checkbox and combo editors and Apply/Cancel actions. All of these controls and their interface composition come from the authored forms and generated code. Keep the neutral app's handwritten code limited to the model, application commands, observable collection projection, optional modal outcome, and startup/composition.

Bind one binary64 review-position model property to NumericUpDown, Slider and the GraphEditor position marker. Show accepted numeric commits, untouched round trips, invalid draft rejection and shared model updates across windows. Exercise insertion, removal and movement in an observable list. Invoke one shared action from a button, menu leaf and shortcut, including disabled and cancelled cases. Use an authored mathematical easing for a hover or press transition and show that rendering returns to idle. With designer-owned sample placeholders, open and navigate all three forms before the application logic is wired. Capture actual Windows screenshots of Designer, reopened project, running windows and dialog behavior. Record exactly how each screen element was realized. [Phase A comparison sample](../samples/PD.Samples.CurveReview/README.md)

## Verification

### Baseline parity and build matrix

- Snapshot all 462 Phase A test identities from the four baseline TRX files and compare each new run. Preserve the baseline test assertions at source level. Exercise the original eight hashes on x64 and x86 in Debug and Release. Keep the existing sample modes, attach options, platform pilots, and mathematics package checksum.
- Restore and build the solution in Debug and Release. Discover and run MSTest in Debug x64, Debug x86, Release x64 and Release x86 with a genuine test process of each architecture. Record build warnings, errors, skips and any intermittent retry with original evidence. Run existing standalone sample modes in the same matrix. [Build and test commands](../README.md#build-and-test) · [Recorded Phase A matrix](../artifacts/m6-phase-a/verification/matrix-summary.log)

### Runtime, authoring, and ownership regressions

- Verify all binding modes and triggers, explicit null/default provenance, fallback and failure recovery, nested replacement, source coercion, invalid drafts, exact unchanged numerical values, reentrant notifications, binding/animation ordering, detach, subscription disposal and worker-signal coalescing. Test source, exception and callback paths with actual dispatcher ownership rules.
- Cover indexed deltas, Reset, identifier conflicts, selection and focus retention, and containment across list, combo, tree, tab and property grid projections. Assert unrelated visual identity after edits. Test command sharing, cancellation, enablement notices, adapter and disposal behavior, disabled and conflicting shortcuts, editor and popup precedence, modal suppression and repeat.
- Verify elapsed-time scheduling with a fake monotonic clock, including stall, delays, finite iteration and auto-reverse, interruption and completion, hidden and detached windows, hold/release, and no ticks or paints at idle. Compare opacity composition and transform hit paths against expected results. Check application startup, explicit shutdown, owner closure, modal focus restoration, reentrant disposal and cleanup after faults.
- Exercise old and new form formats, project save/reload, unsafe and conflicting paths, ownership cycles, shared resource validation, multi-document Save All and unsaved state, interrupted save, menu ordering and workspace identity. Compare incremental and forced full realizations. For both source styles, generate twice and compare bytes, build the demonstration and a fixture in an independent existing C# project in all four configurations, inspect dependency manifests for absence of the designer and serialization assemblies, and compare handwritten files byte-for-byte after regeneration, rename and removal.

### Actual Windows desktop and platform coverage

Exercise the visible Designer and generated application on Windows. Include menubar and context menu, shortcut routing during text editing, owned windows, modal focus, native caption commands, tab switching and Save All, binding commits, observable changes and animation. Record process architecture, OS build, DPI and whether input came from live desktop interaction, injected native messages or portable test fixtures. Measure native handle cleanup across repeated creation and closure. Report UI Automation and Narrator separately from automated provider checks. Keep Snap Layout opt-in. Report Snap zone selection, genuine mixed DPI, configured IME, accessibility qualification, ARM64 and non-Windows status as observed. Phase A distinguishes synthetic transitions and composition from desktop qualification. [Phase A limitations](../artifacts/m6-phase-a/CompletionReport.md)

### Performance and scalability

Retain the matched 100-, 1,000- and 5,000-element designer fixtures and the full/incremental/recovery paths. Compare the Phase A baseline and Phase B on the same host with the same Release architecture, warmup, resource set, viewport and backing scale. Report sample count, median, p95 where the sample count supports it, maximum, allocated bytes per operation, Gen0 collections and private bytes. For native loops record paint/tick counts and GDI/USER handle deltas before and after cleanup. Separate dispatcher work, paint/replay and startup. Keep broad theme/resource work separate from localized updates so measured regressions remain visible. [Baseline designer workloads](M5DesignerArchitecture.md#incremental-realization) · [Phase A measured fan-out](../artifacts/m6-phase-a/CompletionReport.md#matched-release-x64-performance)

| Workload | Measurement and invariant |
| --- | --- |
| Binding setup, one update, 100/1,000/5,000 notification bursts | Time, managed allocations, getter count, posted callbacks and committed changes. No app-model reads from layout or rendering. |
| Collection add/remove/replace/move/reset, large list viewport scrolling | Projection cost, allocations, reused presentation identity, visible row count and actual viewport paint behavior. Report memory cost of retained source and projection. |
| Command enablement, shortcut lookup and dispatch | Dispatcher jobs, `CanExecute` and execute counts, stable action routing, and per-operation allocations. |
| Animation scheduling, measured paint-only versus layout animation, hide/minimize and idle | Active/idle timer and paint counts, missed or coalesced ticks, property batches, layout/replay time, and native group-buffer cost. Idle has zero recurring animation work. |
| Project load, form switching, resource fan-out, theme replacement, Preview creation | Initial load and cached switch latency, allocations and working set for matched forms, localized versus project-wide publication, and full realization correctness. |

## Deferred functionality and owner decisions

Deferred scope includes Linux/macOS backends, ARM64 qualification, WSL or VM installation, GPU/RHI development, complete rich visual-tree templating, floating and cross-window docking, application-wide OS hotkeys, additional Alt/Meta shortcut policy, recursive collection observation, arbitrary converter execution in Designer, arbitrary affine interpolation, multi-track animation tools, automatic reduced-motion discovery, full IDE facilities, advanced shared-region math, exact spline knot insertion and degree elevation, robust path Booleans, stroke-to-path, and bitmap tracing. Coaster and audio application logic, QuantumDynamixLib changes, and changes to the owner's existing applications are outside Phase B.

Owner approval is requested for the exact public additions, property and lifecycle semantics, CPU group opacity, shortcut policy and native settings, `.pdproject` v1 and `.pdform` v3 grammars, shared-resource scope, generated factories and ownership, and the bounded Designer catalog. The proposal assumes existing assemblies, references and package versions and the established Windows/Skia CPU composition. If implementation would require an additional dependency, substantial public contract change, or format/scope change, bring that decision back for approval. After approval, complete Phase B as one phase and update README, ROADMAP, the designer tutorial, and affected architecture and format docs. Deliver one completion report with the public API, matrix and independent builds, actual desktop screenshots, generated examples, measurements, changed files and outstanding platform limitations. Stop for owner review at the end of Phase B.
