# M4 Phase B controls, styling, and themes

> Historical native design. See the [preserved checkout](https://github.com/Coasterpete/ProjectPD/tree/pd-native-final) and [current Avalonia architecture](AvaloniaArchitecture.md).

Phase B adds desktop controls, typed styling and themes, and the standalone control gallery. The API excerpts show the additions to the Phase A baseline at commit `c2f54eb`. [M3 retained visuals](M3RetainedVisuals.md) · [M4 Phase A input](M4InputInfrastructure.md)

## Dependency directions

| Assembly | Responsibility and dependencies |
| --- | --- |
| `PD.Core` | Keep the typed property store, visual ownership, and snapshot publication. Add layered effective values, live input eligibility, and the internal transactions needed to update a subtree coherently. Existing references suffice. |
| `PD.Layout` | Keep measure and arrange, and opt `Padding` and `StackPanel.Spacing` into styling. Give the dropdown layer internal access to staged layout placements. Existing references suffice. |
| `PD.Input` | Keep routed input, focus, pointer capture, and presented-snapshot targeting. Apply live enabled eligibility and publish hover across the hit ancestry. Expose manager lookup by tree. Existing references suffice. |
| `PD.Themes` | Add a reference to `PD.Core`. Own typed setters, scoped resource dictionaries, selectors, and immutable themes. Selectors match portable visual types and named states. |
| `PD.Controls` | Reference `PD.Core`, `PD.Layout`, `PD.Input`, `PD.Themes`, `PD.Platform`, `PD.Rendering`, and `PD.Geometry`. Own control behavior, layout, drawing templates, selection, and editing. |
| `PD.Rendering` and `PD.Geometry` | Keep portable drawing, shaping, image, SVG, and mathematical path contracts. Add caret and selection geometry to `PD.Rendering`. Continue to use existing geometry and renderer conversion. |
| `PD.Platform` and `PD.Platform.Windows` | Add a platform-independent text clipboard contract and implement it with the existing Win32 window. Keep native ownership and calls inside `PD.Platform.Windows`. |
| `PD.Samples.Controls` | Compose the portable controls, Windows window, and the existing Skia CPU renderer and asset services. Supply two opt-in neutral reference themes. |

The project graph stays acyclic. `PD.Core` accepts validated value layers through an internal integration point. `PD.Themes` supplies those layers and `PD.Controls` supplies control state. Windows and the renderer know about the retained tree and its drawing commands. Control authoring is the same for applications, custom controls, and future generated C#. Use the pinned dependencies already in the solution, including `QuantumDynamix.Mathematics` `[0.1.0-phaseb.1]`. [Rendering foundation](RenderingFoundation.md) · [Phase D caches and fidelity](PhaseDRendering.md)

## Typed properties, styles, and resources

Effective value priority runs from highest to lowest.

| Priority | Phase B behavior |
| --- | --- |
| Animation | Reserved at the existing documented priority. |
| Local literal or binding result | Local literals are implemented. An explicit local `null` or a local equal to the registration default takes priority. Binding is reserved at this level. |
| Application style | The last matching setter in the nearest applicable style scope with a resolved value wins. |
| Theme | The last matching setter with a resolved value in the active theme wins. |
| Inherited | A property marked `Inherits` can take the nearest applicable ancestor's effective value when its source is above `Default`. The search crosses intervening panels. |
| Default | Use the registered default. |

The existing three-parameter `PropertyMetadata<T>` constructor, `PropertyChange`, `TryGetLocalValue`, and `GetAuthoredValues` retain their signatures. `PropertyChange` continues to report effective values and local presence. `GetValueSource` exposes the winning layer for inspection.

```csharp
[Flags]
public enum PropertyValueOptions { None = 0, Styleable = 1, Inherits = 2 }
public enum PropertyValueSource { Default, Inherited, Theme, Style, Local }

// Additions to existing types
public sealed partial class PropertyMetadata<T>
{
    public PropertyMetadata(T defaultValue, PropertyEffects effects, Func<T, bool>? validate,
        PropertyValueOptions valueOptions);
    public PropertyValueOptions ValueOptions { get; }
}
public abstract partial class PropertyDefinition
{
    public PropertyValueOptions ValueOptions { get; }
}
public abstract partial class PropertyObject
{
    public PropertyValueSource GetValueSource(PropertyDefinition property);
}
```

These are the public `PD.Themes` contracts. Resource keys have reference identity and a display name. A dictionary contains immutable values of the key's type. `With` returns a new dictionary. It accepts explicit null where valid and makes resource changes suitable for scope or theme replacement.

```csharp
[Flags]
public enum StyleStates
{
    None = 0, Disabled = 1, Hovered = 2, Pressed = 4, Focused = 8, Selected = 16,
    Checked = 32, ReadOnly = 64, Expanded = 128, CommandUnavailable = 256
}

public sealed class ResourceKey<T>
{
    public ResourceKey(string name);
    public string Name { get; }
}
public sealed class ResourceDictionary
{
    public static ResourceDictionary Empty { get; }
    public ResourceDictionary With<T>(ResourceKey<T> key, T value);
    public ResourceDictionary Without<T>(ResourceKey<T> key);
    public bool TryGet<T>(ResourceKey<T> key, [MaybeNullWhen(false)] out T value);
}
public sealed class StyleSelector
{
    public StyleSelector(Type targetType, string? styleClass = null,
        StyleStates requiredStates = StyleStates.None, StyleStates excludedStates = StyleStates.None);
    public Type TargetType { get; }
    public string? StyleClass { get; }
    public StyleStates RequiredStates { get; }
    public StyleStates ExcludedStates { get; }
}
public sealed class StyleSetter
{
    public PropertyDefinition Property { get; }
    public static StyleSetter Value<T>(Property<T> property, T value);
    public static StyleSetter FromResource<T>(Property<T> property, ResourceKey<T> key);
}
public sealed class Style
{
    public Style(StyleSelector selector, params StyleSetter[] setters);
    public StyleSelector Selector { get; }
    public IReadOnlyList<StyleSetter> Setters { get; }
}
public sealed class StyleSheet
{
    public StyleSheet(params Style[] styles);
    public IReadOnlyList<Style> Styles { get; }
}
public sealed class ControlTheme
{
    public ControlTheme(ResourceDictionary resources, StyleSheet styles);
    public ResourceDictionary Resources { get; }
    public StyleSheet Styles { get; }
}
public static class Styling
{
    public static readonly Property<ImmutableArray<string>> ClassesProperty;
    public static readonly Property<StyleSheet?> StyleSheetProperty;
    public static readonly Property<ResourceDictionary?> ResourcesProperty;
    public static readonly Property<ControlTheme?> ThemeProperty;
    public static ImmutableArray<string> GetClasses(Visual visual);
    public static void SetClasses(Visual visual, ImmutableArray<string> classes);
    public static StyleSheet? GetStyleSheet(Visual visual);
    public static void SetStyleSheet(Visual visual, StyleSheet? styleSheet);
    public static ResourceDictionary? GetResources(Visual visual);
    public static void SetResources(Visual visual, ResourceDictionary? resources);
    public static ControlTheme? GetTheme(Visual visual);
    public static void SetTheme(Visual visual, ControlTheme? theme);
    public static StyleStates GetStates(Visual visual);
    public static bool TryFindResource<T>(Visual visual, ResourceKey<T> key,
        [MaybeNullWhen(false)] out T value);
}
```

- Selectors use type assignability, one optional class token with ordinal matching, and required or excluded state flags. The declaration order decides equal-scope priority. A stylesheet applies to its scope visual and descendants. The nearest theme declaration supplies the active theme for the branch. Passing null to a scope setter clears that scope declaration. Resources resolve from the requesting visual outward through scoped dictionaries, then the active theme dictionary. An absent key lets the cascade try the next setter. A present key with a valid null value wins. A popup uses its owner as the styling and resource ancestry boundary.
- `Styleable` is explicit. Setters verify the descriptor, value, and applicable selector target. A read-only descriptor or a descriptor without `Styleable` rejects a setter. Selectors cannot target the properties that feed selector matching, and Phase B keeps behavioral values and cross-property constraints out of styling. Typography, brushes, thickness, spacing, and other listed appearance descriptors take part. Inherited settings and appearance descriptors are visible through the same property inspection APIs as other M3 values.
- Scope replacement, reparenting, and state changes recompute affected descriptors before delivering effective-value notifications. Prospective effective values and template instances are validated before replacing a user-authored style or theme. A rejected replacement preserves the prior scope, appearance instances, and dirty state. Inputs and resolved values commit before invalidation and notification, so reentrant getters see coherent state. Rules with state tests can change paint properties. Geometry, layout, and template selection remain stable during pointer-state transitions.
- Compare effective values before applying measure, arrange, render, and hit effects. Changing only a value's source updates inspection without invalidating layout or drawing. Publish local-presence notifications as M3 does. A single subtree update can cover more than 256 nodes. Preserve the existing limit on reentrant edits while traversing and notifying a committed batch. Unstyled visuals retain the short path. Index rules by applicable type and state inputs, and reuse resolved results until their inputs change.

## Controls, ownership, and appearance

`IsEffectivelyEnabled` is the conjunction of `IsEnabled` on the visual and its live ancestors. `IsPointerOver` aggregates eligible pointer hits including descendant hits. Direct Phase A pointer enter and exit continue to describe the leaf. The existing focus and capture manager applies effective enabled state to ordinary delivery, tab candidates, focus retention, capture, and gesture cancellation. A disabled top hit blocks pointer activation behind it. Geometric `VisualSnapshot.HitTest` continues to report captured appearance and hit geometry for inspection. Manager lookup takes place on the tree thread.

```csharp
// Additions to existing types
public partial class Visual
{
    public static readonly Property<bool> IsEnabledProperty;
    public static readonly Property<bool> IsEffectivelyEnabledProperty;
    public static readonly Property<bool> IsPointerOverProperty;
    public bool IsEnabled { get; set; }
    public bool IsEffectivelyEnabled { get; }
    public bool IsPointerOver { get; }
}
public sealed partial class InputManager
{
    public static InputManager? GetForTree(VisualTree tree);
}
```

`IsEnabled` defaults to true. Interactive controls opt into baseline focus and tab traversal through the existing `Visual` properties. The tab policy for grouped radios is computed relative to those authored properties. Composite controls keep their focusable surface or editor stable across theme replacement.

Unless marked read-only, the typed attributes listed here are `public` get/set properties and expose `public static readonly Property<T> <Name>Property`. Read-only entries have public getters and the same descriptor form, with private or framework-owned write keys. The code blocks include public composition and relationship APIs.

| Declaring type | Typed attribute | Access and styling |
| --- | --- | --- |
| `Control` | `DrawingBrush? Background`, `Foreground`, `BorderBrush`, `FocusBrush`, `IndicatorBrush` | Styleable. `Foreground` also inherits. |
| `Control` | `double BorderThickness`, `CornerRadius`, `FocusThickness` | Styleable, finite nonnegative. A single radius applies to all corners and is clamped when painted to fit the bounds. |
| `Control` | `TextFormat? TextFormat` | Styleable and inherited. |
| `Control` | `ControlTextServices? TextServices` | Inherited. Set the service at a control ancestor or explicitly on a text control. |
| `Control` | `ControlTemplate? Template` | Styleable. A null value selects the library's basic property-driven appearance. |
| `Control` | `string? AccessibleName`, `AccessibleRole? AccessibleRoleOverride` | Authored semantics. |
| `Control` | `bool IsFocused`, `IsPressed`, `IsSelected` | Read-only. Toggle and selection APIs below write their corresponding behavior state. |

```csharp
public sealed class ControlTextServices
{
    public ControlTextServices(TextLayoutEngine engine, FontCollection fonts, TextFormat defaultFormat);
    public TextLayoutEngine Engine { get; }
    public FontCollection Fonts { get; }
    public TextFormat DefaultFormat { get; }
}
public enum AccessibleRole
{
    Custom, Group, Text, Button, ToggleButton, CheckBox, RadioButton, TextBox, SpinButton,
    Slider, ProgressBar, ScrollBar, ScrollViewer, ListBox, ComboBox, Separator, Image
}
public readonly record struct ControlAccessibility(
    AccessibleRole Role, string? Name, StyleStates States, bool IsFocusable);

public abstract class Control : LayoutElement
{
    protected Control();
    public virtual bool TryFocus();
    public ControlAccessibility GetAccessibility();
    protected virtual AccessibleRole DefaultAccessibleRole { get; }
    protected virtual string? GetDefaultAccessibleName();
    protected void SetPressed(bool value);
    protected void SetSelected(bool value);
    protected void SetCheckedState(bool value);
    protected sealed override Size2D MeasureOverride(LayoutConstraint available);
    protected sealed override void ArrangeOverride(Rect2D contentBounds);
    protected sealed override void OnRender(DrawingContext context, Rect2D localBounds);
    protected virtual Size2D MeasureContent(LayoutConstraint available);
    protected virtual void ArrangeContent(Rect2D bounds);
    protected virtual void OnRenderContent(DrawingContext context, Rect2D bounds);
}
public abstract class ContentControl : Control
{
    protected ContentControl();
    public LayoutElement? Content { get; set; }
}
public sealed class ControlRoot : ContentControl
{
    public ControlRoot();
    public ITextClipboard? Clipboard { get; set; }
}
public sealed class ControlTemplate
{
    public ControlTemplate(Func<Control, ControlAppearance> createAppearance);
}
public abstract class ControlAppearance
{
    protected ControlAppearance();
    public virtual Thickness GetContentInsets(Control owner);
    public virtual void DrawBackground(DrawingContext context, Control owner, Rect2D bounds, Rect2D contentBounds);
    public virtual void DrawForeground(DrawingContext context, Control owner, Rect2D bounds, Rect2D contentBounds);
}
```

`Content` owns one layout child within a clipped presenter. Replacement validates the new parent, creating thread, and cycle constraints before changing ownership. The old content is detached as a subtree. `Content` remains a structural relationship that applications can inspect via the public getter and visual tree. Framework-owned presenters, number editor parts, and popup slots reject direct mutation through inherited child APIs, including removal and reparenting. Internal edits use the retained tree's ownership transaction and lifecycle callbacks. A custom `Control` can host authored children under the existing layout rules and can use the existing routed events and input manager.

A template definition can be shared. Its factory returns a fresh managed appearance per control and per application of that template. A factory returning a previously used appearance or attempting tree mutation is rejected. Replacing a template releases the old instance and retains the authored content instance, focus, and control behavior. New insets can change the next layout. The control owns the appearance reference. Retained snapshots hold finished command lists and the renderer's immutable drawing inputs for their normal lifetimes.

Reference values stored in properties and resources follow M3's immutable-value contract. Authors replace values to publish edits. A template or item renderer may close over application state. The application owns that state and the callback's thread affinity, lifetime, and behavior. Publish immutable drawing inputs and invalidate the control explicitly when external drawing state changes. Delegate captures have no built-in persistence or determinism guarantee. Keep native resources and subscriptions out of appearance instances and use composition or control lifecycle APIs to manage them.

`LayoutElement.Padding` remains part of layout. Control appearance insets are applied inside it, and built-in drawing uses the resulting content bounds. The null-template appearance uses the typed brushes, border, and a dedicated focus band outside the clipped content slot. Custom templates supply decoration and focus drawing through the portable context, with the `Focused` state available independently of template structure. `OnRenderContent` draws behavior-owned visuals such as text and selections. A replacement can suppress built-in drawing with brush values and use the public state and geometry to draw alternative indicators. Focus, pressed state, capture, and hit geometry remain live behavior or retained visual settings independently of chrome. An application can use a `Path2D` containing Bézier, B-spline, or NURBS segments, and can separately set `HitGeometry` with `HitTestMode.Geometry`. [Drawing API](DrawingApiProposal.md) · [Mathematical geometry](QuantumDynamixLibMathematicsReviewProposal.md)

`GetAccessibility` provides inspectable roles, names, state flags, and focusability. An explicit name takes precedence. Text and plain text content supply fallback names for text displays and buttons. Icon-only interactive controls need an authored name. An editor's text and a range's value are separate from their names. This data and the keyboard contracts below are the foundation for a future native provider. Windows UI Automation also needs provider discovery, fragment navigation, events, and control patterns such as Invoke, Selection, RangeValue, and Text. Implementing and verifying those providers is outside this phase. [Microsoft provider integration](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-serversideprovider) · [Microsoft UI Automation patterns](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-controlpatternsoverview)

## Buttons, passive displays, and grouping

```csharp
public enum ActivationOrigin { Pointer, Keyboard, Programmatic }
public class ActivationEventArgs : RoutedEventArgs
{
    public ActivationOrigin Origin { get; }
}
public sealed class ActivatingEventArgs : ActivationEventArgs
{
    public bool Cancel { get; set; }
}
public sealed class ValueChangedEventArgs<T> : EventArgs
{
    public T OldValue { get; }
    public T NewValue { get; }
}
public interface IControlCommand
{
    event EventHandler? CanExecuteChanged;
    bool CanExecute(object? parameter);
    void Execute(object? parameter);
}
public abstract class ButtonBase : ContentControl
{
    protected ButtonBase();
    public static readonly RoutedEvent<ActivatingEventArgs> ActivatingEvent;
    public static readonly RoutedEvent<ActivationEventArgs> ActivatedEvent;
    public IControlCommand? Command { get; set; }
    public object? CommandParameter { get; set; }
    public bool CanActivate();
    public void RequestActivation();
    protected virtual void OnActivate(ActivationOrigin origin);
}
public sealed class Button : ButtonBase { public Button(); }
public class ToggleButton : ButtonBase
{
    public ToggleButton();
    public event EventHandler<ValueChangedEventArgs<bool>>? CheckedChanged;
}
public sealed class CheckBox : ToggleButton { public CheckBox(); }
public sealed class RadioButton : ButtonBase
{
    public RadioButton();
    public RadioGroup? Group { get; set; }
    public bool TrySetChecked(bool value);
    public event EventHandler<ValueChangedEventArgs<bool>>? CheckedChanged;
}
public sealed class RadioGroup
{
    public RadioGroup();
    public RadioButton? SelectedButton { get; }
    public void ClearSelection();
    public event EventHandler<ValueChangedEventArgs<RadioButton?>>? SelectionChanged;
}

public sealed class TextBlock : Control { public TextBlock(); }
public sealed class Separator : Control { public Separator(); }
public sealed class ImageView : Control { public ImageView(); }
public sealed class VectorView : Control { public VectorView(); }
```

| Declaring type | Typed attribute | Access and styling |
| --- | --- | --- |
| `ToggleButton` | `bool IsChecked` | Writable, default false. `CheckBox` uses the same two-state behavior. |
| `RadioButton` | `bool IsChecked` | Read-only. `TrySetChecked` and group operations coordinate changes. |
| `TextBlock` | `string Text`, `TextWrap Wrap` | `Text` is writable and defaults to empty. `Wrap` is styleable and defaults to `None`. |
| `Separator` | `Orientation Orientation`, `double LineThickness` | Shared layout orientation and finite nonnegative thickness. Thickness is styleable. |
| `ImageView` | `RasterImage? Source`, `VectorFit Fit`, `ImageFilter Filter` | The source is an immutable decoded image. Fit and filter are styleable. |
| `VectorView` | `VectorAsset? Source`, `VectorFit Fit` | The source can be authored in C# or loaded with `SvgAssetCodec`. Fit is styleable. |

Buttons capture on an eligible primary press and activate on matching release over the originating control within the applicable presented hit region. Pointer movement while captured updates the armed appearance. Nested interactive controls get their own gestures. Space arms on the initial key press and activates on release. Enter activates on the initial key press. Escape, lost focus, lost capture, disable, and detach cancel pending gestures. Pointer and key repeats cannot produce a second activation from the same gesture. The public activation request works for an enabled detached control, including commands, through the same dispatcher transaction as attached activation.

Activation raises cancellable tunnel-and-bubble `ActivatingEvent`, checks live applicability and `CanExecute` again, commits behavior via `OnActivate`, invokes the command, and emits bubble `ActivatedEvent` on a successful action. Treat `Cancel` or an application exception during `Activating` as a veto. A thrown command reports through the existing callback path and committed control state remains coherent. Nested requests enter the existing FIFO, using live eligibility and attachment stamps at execution. `CanActivate()` checks both effective enabled state and the current command. While attached, the control also listens for `CanExecuteChanged` to update appearance. Commands signal changes on the control thread. Command unavailability suppresses activation and has its own style flag while the button can still receive keyboard focus.

`RadioGroup` membership is the explicit `RadioButton.Group` relationship. The group belongs to its creating thread. Both old and new checked values commit before change notifications. A checked radio stays checked on ordinary activation. Programmatic selection can set or clear a member. A checked radio moved into a group with an existing selection adopts the group's existing selection. Groups can be prepared off-tree. Arrow traversal selects and focuses eligible members of the same group in the current tree in tab-index and authored order. A group contributes one tab stop through its eligible selected member or first eligible member. Ungrouped radios are independent. Passive displays are excluded from default tab traversal. Controls can retain and inspect text off-tree. Glyph presentation begins when text services are supplied.

## Committed Unicode text editing

These are the additions to `PD.Rendering.Text`. `TextCaretMap` is built only for editing or applications that request it. Existing text layout, glyph positions, shaping calls, render recordings, and asset fidelity remain compatible.

```csharp
public enum TextAffinity { Downstream, Upstream }
public readonly record struct TextCaret(int Utf16Index, TextAffinity Affinity = TextAffinity.Downstream);

// Additions to existing types
public sealed partial class TextLayoutEngine
{
    public static IReadOnlyList<TextRange> GetGraphemeClusters(string text);
}
public sealed partial class TextLayout
{
    public TextCaretMap CreateCaretMap();
}

public sealed class TextCaretMap
{
    public TextCaret HitTest(Point2D point);
    public Rect2D GetCaretBounds(TextCaret caret);
    public TextCaret MoveHorizontal(TextCaret caret, int steps);
    public TextCaret MoveVertical(TextCaret caret, int lines, double preferredX);
    public TextCaret GetLineBoundary(TextCaret caret, bool end);
    public IReadOnlyList<Rect2D> GetSelectionBounds(TextRange range);
}
```

Model indices and selections use UTF-16 offsets. Caret stops and deletion use the same Unicode grapheme segmentation as shaping input. Shaping clusters can span multiple graphemes. The map uses visual line and run order, bidi levels, and glyph pen positions. Affinity distinguishes the preceding and following logical neighbors at a bidi boundary or wrap. Position internal grapheme stops proportionally within a ligature's advance as a documented approximation. Selection maps its logical range into disjoint visual rectangles, including line break treatment. Empty lines and zero-advance clusters still support valid logical stops. Hit testing clamps to the nearest line and resolves coincident stops deterministically. `GetLineBoundary` uses the line's paragraph direction for its start and end. Vertical movement preserves the preferred visual x across repeated moves. The map also supports wrapped `TextLayout` instances used outside `TextBox`.

```csharp
// PD.Controls
public readonly record struct TextSelection(int AnchorIndex, TextCaret Caret)
{
    public TextRange Range { get; }
}
public sealed class TextBox : Control
{
    public TextBox();
    public ITextClipboard? Clipboard { get; set; }
    public void Select(int anchorIndex, int caretIndex);
    public void Select(int anchorIndex, TextCaret caret);
    public void SelectAll();
    public bool Copy();
    public bool Cut();
    public bool Paste();
    public bool Undo();
    public bool Redo();
    public bool ScrollTo(double horizontalOffset, double verticalOffset);
    public event EventHandler<ValueChangedEventArgs<string>>? TextChanged;
    public event EventHandler<ValueChangedEventArgs<TextSelection>>? SelectionChanged;
}

// PD.Platform
public interface ITextClipboard
{
    bool TryReadText([NotNullWhen(true)] out string? text);
    bool TryWriteText(string text);
}

// Addition to PD.Platform.Windows.WindowsPlatform
public static ITextClipboard GetClipboard(IPlatformWindow window);
```

| Declaring type | Typed attribute | Access and styling |
| --- | --- | --- |
| `TextBox` | `string Text`, `bool IsMultiline`, `bool IsReadOnly`, `int MaxLength` | Writable. Default to empty, single-line, editable, and 65,536 UTF-16 code units. |
| `TextBox` | `TextSelection Selection`, `bool CanUndo`, `bool CanRedo` | Read-only. The publicly inspectable selection holds anchor, caret, and affinity. |
| `TextBox` | `double HorizontalOffset`, `double VerticalOffset` | Read-only logical viewport offsets. |
| `TextBox` | `DrawingBrush? SelectionBrush`, `CaretBrush` | Styleable. |

The initial editor contains committed text and uses unwrapped single-line or multiline layout with two-axis scrolling. Validate well-formed UTF-16, exclude embedded NUL, enforce the length limit and the existing shaper's 4,096 logical-line bound, and reject invalid authored assignments before mutation. Programmatic values preserve their text exactly. A single-line value must contain no paragraph separators. Turning off multiline with existing paragraphs or lowering `MaxLength` beneath the current length is rejected. On input, normalize line separators to LF in multiline fields and to spaces on single-line paste. Enter inserts LF only in multiline mode. A complete edit that exceeds the limits is rejected as a unit.

Left and Right follow visual stops while Backspace and Delete remove the preceding or following logical grapheme. Up and Down move between multiline rows. Home and End use line boundaries, with Ctrl+Home and Ctrl+End for document endpoints. Shift extends the selection from its anchor. Pointer press places the caret or extends selection with Shift. Capture supports selection dragging and scrolling when moving outside the viewport. Ctrl+A/C/X/V/Z/Y and Ctrl+Shift+Z invoke selection, clipboard, and history operations. Committed AltGr text follows the translated text route. Shortcut matching excludes Alt and Meta. Read-only editors retain focus, navigation, selection, scrolling, and copy. Disabled editors leave ordinary input routing and terminate gestures. Programmatic `Text` assignment remains available in both cases.

Cache the shaped layout and caret map by text and typography. Selection-only changes invalidate drawing, and text changes invalidate measure as needed. Clip the glyphs, selection, and caret to the editor viewport. Scroll to keep the active caret visible after edits and keyboard navigation. Pointer placement uses the caret map, transform, and scroll position recorded for the presented frame and validates the edit version. An obsolete presented editor layout cannot apply indices to newer text. Undo and Redo restore document and selection together at the granularity of a committed edit. Bound history to 128 entries and 1,048,576 retained UTF-16 code units across both stacks. A new edit drops the redo branch. A programmatic replacement resets history and clamps the selection to valid grapheme stops. `TextChanged` and `SelectionChanged` report committed transitions through the reentrancy rules below.

An explicit `TextBox.Clipboard` takes priority over its `ControlRoot.Clipboard`. A headless application can inject a deterministic implementation. The Windows factory returns a UI-thread service tied to the lifetime of the supplied ProjectPD window. It reads and writes NUL-terminated `CF_UNICODETEXT` with a 1 MiB bound, translates outgoing line endings to CRLF, and releases the clipboard and any locked memory on every path. Windows takes ownership of the written memory after a successful transfer. Clipboard busy, unavailable text, and malformed payloads return false. Cut writes first and rechecks the edit version and effective state before deletion. Paste similarly rechecks state after reading. Clipboard writes are a platform side effect and can outlive a subsequent canceled edit. [Win32 clipboard operation and ownership](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-operations) · [Win32 clipboard formats](https://learn.microsoft.com/en-us/windows/win32/dataxchg/standard-clipboard-formats) · [SetClipboardData](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setclipboarddata)

Phase A supplies committed Unicode characters. Native IME integration also needs a composition lifetime, transient text and selection, display attributes, and caret geometry for candidate positioning. A future Windows TSF adapter can use a portable composition contract and validate commit and cancellation through the same edit transaction. Full IME composition, exact font ligature caret positions, word navigation tailored by locale, and screen-reader text ranges remain deferred. [Existing input path](M4InputInfrastructure.md#focus-capture-and-windows-messages) · [Microsoft TSF compositions](https://learn.microsoft.com/en-us/windows/win32/tsf/compositions)

## Numeric controls and scrolling

```csharp
public abstract class RangeControl : Control
{
    protected RangeControl();
    public void SetRange(double minimum, double maximum);
    public event EventHandler<ValueChangedEventArgs<double>>? ValueChanged;
}
public sealed class Slider : RangeControl
{
    public Slider();
    public Rect2D GetTrackBounds(Rect2D contentBounds);
    public Rect2D GetThumbBounds(Rect2D contentBounds);
}
public sealed class ProgressBar : RangeControl
{
    public ProgressBar();
    public Rect2D GetIndicatorBounds(Rect2D contentBounds);
}
public sealed class ScrollBar : RangeControl
{
    public ScrollBar();
    public Rect2D GetTrackBounds(Rect2D contentBounds);
    public Rect2D GetThumbBounds(Rect2D contentBounds);
}
public enum NumericInputStatus { Valid, Incomplete, Invalid, OutOfRange }
public sealed class NumericUpDown : RangeControl
{
    public NumericUpDown();
    public override bool TryFocus();
    public bool CommitEdit();
    public void CancelEdit();
}
public enum ScrollBarVisibility { Disabled, Auto, Always }
public readonly record struct ScrollMetrics(Size2D Extent, Size2D Viewport, Vector2D Offset);
public sealed class ScrollViewer : ContentControl
{
    public ScrollViewer();
    public bool ScrollTo(double horizontalOffset, double verticalOffset);
    public event EventHandler<ValueChangedEventArgs<ScrollMetrics>>? ScrollChanged;
}
```

| Declaring type | Typed attribute | Access and styling |
| --- | --- | --- |
| `RangeControl` | `double Minimum`, `Maximum`, `Value`, `Step`, `LargeStep`, `bool SnapToStep`, `IsReadOnly` | Writable behavior. Defaults are 0, 100, 0, 1, 10, false, and false respectively. |
| `Slider` | `Orientation Orientation`, `double TrackThickness`, `ThumbLength`, `DrawingBrush? TrackBrush`, `ThumbBrush` | Orientation is authored. Finite nonnegative sizes and brushes are styleable. |
| `ProgressBar` | `Orientation Orientation` | Authored orientation. Uses `IndicatorBrush` for its determinate fill. |
| `ScrollBar` | `Orientation Orientation`, `double ViewportSize`, `MinimumThumbLength`, `DrawingBrush? TrackBrush`, `ThumbBrush` | Viewport size and minimum thumb length are finite nonnegative. Minimum thumb length and brushes are styleable. |
| `NumericUpDown` | `string? CultureName`, `NumericInputStatus InputStatus` | The culture name is writable and null selects invariant culture. Status is read-only. |
| `ScrollViewer` | `ScrollBarVisibility HorizontalScrollBarVisibility`, `VerticalScrollBarVisibility`, `double ScrollBarThickness`, `ScrollMetrics Metrics` | Bars default to `Auto`. Thickness is styleable. Metrics is read-only. |

Ranges use binary64 end to end. Endpoints and their span are finite, `Minimum <= Maximum`, the current value lies within the interval, and both steps are finite and positive. Individual authored writes that would break the combination fail before commit. `SetRange` atomically changes both bounds and clamps the previous value into the new interval. Fixed ranges behave as an inert single value. Keyboard and pointer gestures can snap to the nearest step anchored at minimum, including reachable endpoints. Direct authored values retain their precision without gesture snapping. Validate arithmetic against overflow and loss of progress, including steps smaller than the local binary64 spacing.

Slider arrows, Page Up and Down, and Home and End adjust the value. A primary track press and captured thumb drag use the presented control geometry. Escape, focus or capture loss, disable, detach, and viewport cancellation restore the initial drag value. An intervening authored value or range edit takes ownership of the value and supersedes the gesture. Scrollbars map thumb position proportionally to viewport and extent, share drag cancellation, and page toward a track press. The progress bar is passive, with a clamped determinate fill. Vertical sliders increase upward, vertical scrollbars increase downward, and horizontal axes increase rightward.

`NumericUpDown` owns a single-line `TextBox` and two step buttons. The editor owns the tab stop and the enclosing spinner reports focus while its editor is focused. The step buttons share the range operation, remain reachable through Up and Down, and preserve focus on the editor. Enter and ordinary focus loss commit valid text. Escape, invalid text on focus loss, or loss of eligibility restores the committed display. Explicit `CommitEdit` reports failure while keeping invalid text available for correction. Parse finite values with the configured culture, floating-point notation, and no group separators. Format committed values with round-trip precision. Status exposes an incomplete, invalid, or out-of-range edit independently of the committed `Value`. Read-only behavior preserves navigation and copy. Switching styles leaves the edit intact.

`ScrollViewer` measures content unbounded on scrollable axes, clips it to the arranged viewport, and clamps offsets to `max(0, extent - viewport)` per axis. Two behavior-owned scrollbars share the same committed metrics. Resolve the dependency between automatic bars and viewport in a bounded pass over the two axes before committing layout. A disabled axis uses finite viewport measure and has offset zero. `ScrollTo` uses finite logical offsets and returns whether any offset changed. The viewer supports arrows, Home, End, page keys, wheel, scrollbar thumb capture, and unhandled scrolling from focused descendants. Wheel input propagates to outer viewers at the edge when nothing was consumed. Scrolling alone can reuse content measurement. Extent, viewport, offset, and bar ranges are committed coherently before callbacks observe a successful layout update.

## Items, selection, and dropdowns

```csharp
public sealed record SelectionItem(string Text, string? AccessibleName = null);
public readonly record struct ItemRenderState(int Index, bool IsSelected, bool IsActive, bool IsEnabled);
public delegate void ItemRenderer(DrawingContext context, ItemsControl owner, SelectionItem item,
    Rect2D bounds, ItemRenderState state);

public abstract class ItemsControl : Control
{
    protected ItemsControl();
    public event EventHandler<ValueChangedEventArgs<int>>? SelectionChanged;
    protected virtual void DrawItem(DrawingContext context, SelectionItem item, Rect2D bounds, ItemRenderState state);
}
public sealed class ListBox : ItemsControl
{
    public ListBox();
    public void ScrollIntoView(int index);
}
public sealed class ComboBox : ItemsControl
{
    public ComboBox();
    public bool TryOpenDropDown();
    public bool CloseDropDown();
    public event EventHandler<ValueChangedEventArgs<bool>>? DropDownChanged;
}
```

| Declaring type | Typed attribute | Access and styling |
| --- | --- | --- |
| `ItemsControl` | `ImmutableArray<SelectionItem> Items`, `int SelectedIndex`, `SelectionItem? SelectedItem` | `Items` and `SelectedIndex` are writable. Defaults are empty and `-1`. `SelectedItem` is read-only. |
| `ItemsControl` | `double ItemHeight`, `ItemSpacing`, `DrawingBrush? SelectionBrush`, `ActiveItemBrush`, `ItemRenderer? ItemRenderer` | Styleable. Height is finite positive and spacing finite nonnegative. A null renderer uses ordinary item text and indicator drawing. |
| `ListBox` | `double VerticalOffset` | Read-only. |
| `ComboBox` | `double MaxDropDownHeight`, `bool IsDropDownOpen` | Height is finite positive and styleable. Open state is read-only. |

`ItemsControl` holds an immutable indexed sequence and one committed selection. An out-of-range selected index is rejected. Replacing items clears the selection and invalidates the previous item generation. Duplicate labels remain distinct by index. Lists, dropdowns, and radio groups share the index traversal logic and use transactional change notifications. Standard presenters draw only rows intersecting their viewport and cache their text layouts with bounded retention. A list supports click, wheel and scrollbar movement, Up and Down, Home and End, and Page Up and Down. The selected row is kept visible on keyboard movement. A collapsed combo supports arrow selection and opens with Space, Enter, F4, Alt+Down, or primary click. The open combo keeps a separate active row that arrows and page keys move. Enter, Space, or a matched row click commits it. Escape, Tab, or an outside press discards the preview. Tab then follows the normal Phase A traversal.

Dropdown ownership is defined at `ControlRoot`, which must be the root of the owner's `VisualTree`. A dropdown opens only for an attached, visible, enabled anchor with a compatible presented placement and active keyboard focus. A pointer opener requests focus first, and a programmatic caller can use `TryFocus`. The root owns exactly one non-native dropdown layer above its content. Opening a second closes the first. The popup takes its style and accessible selection owner from the combo. Keyboard focus stays on the combo and popup rows and its scrollbar do not enter tab traversal.

The layout stage arranges the content before positioning the dropdown. It anchors to the current candidate's transformed combo bounds and keeps the popup axis-aligned in root coordinates. The anchor center must lie within the viewport and each relevant ancestor clip under the existing geometry queries. The layer uses space below if it fits or is the larger space, otherwise opens above. It clamps the result to the client viewport and limits height to `MaxDropDownHeight`. Anchor-local clipping affects visibility of the anchor. The popup itself is clipped by the root viewport and its own scroll viewport. Render-only changes to relevant transforms and clips also refresh the staged popup placement. A singular transform, fully unavailable anchor, or zero usable viewport suppresses the popup in the candidate and schedules guarded dismissal outside preparation. No popup frame or hit is published independently of the normal retained frame.

An internal Phase A input hook examines the presented top hit before an ordinary primary press while a popup is active, including blank space and disabled content. An outside press and its matching release are consumed. A hit on the owner can toggle the dropdown. A row hit must belong to the same presented popup generation. The input manager retains its existing policy for unusable or stale spatial snapshots. Dismiss on focus loss, deactivation, owner disable, hide, detach, lost compatible viewport, root close, or attachment teardown. Remove the active popup and release its capture before delivering `DropDownChanged`, so reentrant reopen cannot inherit stale rows or capture. Phase B exposes this behavior through `ComboBox` and `ControlRoot`. General-purpose owned windows and modal focus scopes are separate future work. [Presented snapshots and input cleanup](M4InputInfrastructure.md#coordinates-and-presented-snapshots)

## Transactions and invalidation

- Control-driven edits and notification cascades share the UI-thread FIFO and failure handling established by Core and Input. Commit the complete new ownership, selection, gesture, or edit state before calling observers. Notifications carry the old and new values for that commit even when later edits have already been queued. Observer failures propagate through the managed or Win32 callback path after remaining eligible observers and mandatory cleanup. Event exceptions do not roll back a committed edit.
- Compound range updates, radio transitions, text edits, and items replacement validate and stage dependent state before changing anything. Retained preparation continues to stage layout and drawing together. Offset or extent notifications originating in layout are queued only after accepting a snapshot. User callbacks may request changes through ordinary public APIs within the existing preparation, lifecycle, and reentrancy rules.
- Measure only for size-affecting changes, arrange on placement changes, and rerecord only when the visual's effective drawing input changes. State-only edits that do not alter drawing inputs can preserve recordings. Use the current per-surface caches and logical-to-device conversion with the certified 0.25 physical-pixel policy. An older snapshot remains a valid record of what it captured. Native coordinate actions additionally check that their control-specific edit or popup version still matches. [M3 recording reuse](M3RetainedVisuals.md#drawing-hit-testing-and-native-paint) · [Conversion and resource ownership](PhaseDRendering.md#conversion-and-resource-ownership)

## Gallery and verification

The standalone `PD.Samples.Controls` gallery switches the same controls between a light outline palette and a graphite accent palette. The gallery shows command activation, binary toggles and grouped radios, single-line and multiline text, numeric input, horizontal and vertical movement, scrollbars, list and combo selection, and keyboard focus. It includes raster color swatches, an editable SVG path, a custom button outline, and an application-defined control that draws an authored weighted spline. The sample supplies its assets and typography. Theme and artwork decisions for a permanent ProjectPD identity stay with the owner. [Gallery guide](https://github.com/Coasterpete/ProjectPD/blob/pd-native-final/samples/PD.Samples.Controls/README.md)

The following composition uses the proposed APIs with the existing retained host. The gallery would supply its own `ControlTextServices`, brushes, and activation handler.

```csharp
var surface = new ResourceKey<DrawingBrush?>("Button surface");
var resources = ResourceDictionary.Empty.With(surface, normalBrush);
var theme = new ControlTheme(resources, new StyleSheet(
    new Style(new StyleSelector(typeof(Button)), StyleSetter.FromResource(Control.BackgroundProperty, surface)),
    new Style(new StyleSelector(typeof(Button), requiredStates: StyleStates.Hovered),
        StyleSetter.Value(Control.BackgroundProperty, hoverBrush))));

var button = new Button { Content = new TextBlock { Text = "Activate" } };
button.AddHandler(ButtonBase.ActivatedEvent, onActivated);
var root = new ControlRoot { Content = button, TextServices = textServices,
    Clipboard = WindowsPlatform.GetClipboard(window) };
Styling.SetTheme(root, theme);

using var tree = new VisualTree(backend.Dispatcher) { Root = root };
using var input = new InputManager(tree);
using var host = WindowsRetainedRendering.Attach(window, tree, renderer, clearColor, input);
```

Verification includes the following checks.

- Capture a clean Phase A discovery list and verify all 353 test identities and the eight original diagnostic SHA-256 fixtures in every matrix cell. Check the pinned mathematics package hash `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`. Keep the windowing sample and all existing rendering, retained layout, and input modes runnable. [Phase A evidence](M4InputInfrastructure.md#verification-and-performance) · [Frame fixtures](VectorFidelityTestPlan.md#m2-phase-a-verification)
- Run solution restore, Debug and Release builds, and architecture-specific build, discovery, and execution on Windows. Build `PD.Tests`, the two existing samples, and the gallery in Debug x64, Debug x86, Release x64, and Release x86. Report totals, test identity differences, skipped cases, warnings, and errors per configuration. Continue the existing presentation, resource teardown, and client-pixel probes. [Build and test commands](../README.md#build-and-test)
- Add focused tests for lifecycle and rejected ownership, authored versus effective values, inheritance and resource scope, immutable theme replacement, templates, layout effects, accessible semantics, interaction states, focus and capture, disabled native and synthetic targeting, and reentrant events. Cover text input and selection across grapheme, ligature, and bidi boundaries, multiline layout and scrolling, stale snapshot behavior, clipboard failure and reentry, history, numeric extremes and cancellation, scroll clamping and nested wheel routing, selection and popup placement and dismissal, rendering compatibility, and teardown.
- Exercise the gallery on an interactive Windows desktop with OS input-queue mouse and keyboard events or direct desktop interaction. Check button activation, focus traversal, drag and cancellation, scroll, clipboard text exchange with a separate process or native peer window, and popup clipping and outside dismissal. Capture actual presented screenshots of both styles, including a focused or open state, and record the desktop and DPI conditions. Report headless and synchronous native-message tests separately. Record genuine mixed-DPI, ARM64, non-Windows execution, alternate layouts, dead keys, AltGr, and native IME individually as verified or unverified.

### Performance measurement

Release x64 and x86 ran on an Intel Core i7-14700KF with Windows build 26300 and .NET 10.0.15. The processes used affinity mask `0x1` with tiered compilation disabled. Each workload used a first measurement after setup, then 30 warm-ups and 150 measured operations. The gallery's offscreen viewport was 1016 × 674 at scale 1. Times are CPU-side p50 / p95 / p99 wall-clock milliseconds. The raw CSVs include first observations and full precision. [x64 gallery benchmark](../artifacts/m4-controls/release-x64-controls.csv) · [x86 gallery benchmark](../artifacts/m4-controls/release-x86-controls.csv)

| Workload | x64 ms | x86 ms | Managed bytes/op x64 / x86 |
| --- | ---: | ---: | ---: |
| Create button | 0.0040 / 0.0131 / 0.0567 | 0.0023 / 0.0026 / 0.0026 | 7,408 / 4,316 |
| Activate button | 0.0009 / 0.0034 / 0.0052 | 0.0011 / 0.0015 / 0.0016 | 2,760 / 1,588 |
| Resolve gallery theme replacement | 0.8453 / 1.0663 / 1.2774 | 0.8620 / 1.1569 / 2.5053 | 99,256 / 60,524 |
| Prepare gallery layout and snapshot | 0.0555 / 0.0652 / 0.2477 | 0.0416 / 0.0555 / 0.2965 | 90,344 / 75,072 |
| Replay cached gallery frame | 1.7407 / 2.2330 / 2.3893 | 1.5185 / 1.8051 / 1.9533 | 607,246 / 359,754 |
| Replace theme, prepare, and replay | 3.4359 / 3.9394 / 4.1074 | 3.4724 / 3.9724 / 4.4577 | 956,464 / 608,562 |
| Text replace and Undo | 0.0055 / 0.0057 / 0.0108 | 0.0056 / 0.0061 / 0.0142 | 8,240 / 5,040 |
| Mixed-script edit and Undo with preparation | 1.0291 / 1.3505 / 2.6828 | 0.8738 / 1.1697 / 1.3041 | 328,036 / 266,524 |
| Captured slider drag, eight packets with preparation | 2.0749 / 3.6772 / 4.1016 | 4.0604 / 4.7058 / 5.0319 | 1,065,018 / 843,667 |
| Scroll and prepare | 0.0725 / 0.1461 / 0.3089 | 0.0560 / 0.0658 / 0.1681 | 108,388 / 88,386 |
| Change list selection | 0.0011 / 0.0016 / 0.0017 | 0.0011 / 0.0014 / 0.0015 | 1,608 / 872 |
| Open dropdown, prepare, move preview, and dismiss | 0.1986 / 0.3912 / 1.6737 | 0.1710 / 0.2259 / 0.3418 | 227,471 / 178,957 |
| Replace theme for 1,000 buttons in 10 scopes | 9.4291 / 14.4689 / 24.3619 | 9.5792 / 13.3014 / 13.8687 | 2,787,145 / 1,719,879 |
| Prepare 1,000-button tree | 1.1015 / 16.3776 / 18.0633 | 0.9392 / 6.2739 / 8.4714 | 1,792,391 / 1,521,007 |
| Select, scroll, and prepare a 10,000-item list | 1.3732 / 1.8083 / 2.3473 | 2.2223 / 2.5657 / 3.5198 | 123,261 / 86,636 |

The 1,000-control theme and preparation workloads account for the largest allocations. Gallery replay and repeated snapshot preparation account for much of the measured cost during continuous interaction. Across the stable and alternating gallery replays, the surface recorded 1,082 path hits and 366 creations, 890 gradient hits and 10 creations, 361 raster-image hits and one creation, and 18,590 text-blob hits and 234 creations on each architecture. The recorded gallery caches had zero evictions in this run.

The Phase A mathematical diagnostic was rerun with its original offscreen and native workloads. Managed allocations for continuous control-point drag with snapshot construction rose from 101,454 to 101,950 bytes/op on x64 and from 78,866 to 79,218 on x86. Native spline edit and paint stayed within 0.07% of the prior allocations, at 646,621 bytes/op x64 and 419,344 x86. The matched native spline edit and paint medians were 5.797 ms x64 and 3.832 ms x86. The stable spline replay again recorded 1,980 path hits and 11 creations. Dynamic geometry and replay remain the largest costs in those workloads. The measurements end at CPU-side presentation. [Matched Phase A comparison](../artifacts/m4-controls/phase-a-allocation-comparison.csv) · [Phase A baseline](M4InputInfrastructure.md#release-measurements)

### Test and desktop results

Solution restore, both solution builds, and all test and sample RID builds completed with zero build warnings and errors. The full MSTest runs preserved all 353 Phase A test identities. All eight `DiagnosticFramesMatchPreMigrationBytes` cases matched their original SHA-256 fixtures in every configuration. The pinned package SHA-256 was `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`. The geometry tolerance remains 0.25 physical pixel. [Baseline and hash comparison](../artifacts/m4-controls/baseline-verification.log)

| Windows configuration | Baseline | Added | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: | ---: |
| Debug x64 | 353 | 30 | 383 | 0 | 0 |
| Debug x86 | 353 | 30 | 383 | 0 | 0 |
| Release x64 | 353 | 30 | 383 | 0 | 0 |
| Release x86 | 353 | 30 | 383 | 0 | 0 |

The four matrix cells also passed the control gallery's two-frame smoke check and the rendering sample's `--offscreen` and `--retained-check` modes. The new tests exercise subtree style commits, template replacement, accessibility semantics, state and activation, stale presented layouts and dropdowns, clipboard failure and reentry, range extremes, gesture cancellation, scrolling, selection, clipping, and CPU surface teardown. [Release x64 results](../artifacts/m4-controls/tests-Release-x64.trx) · [Release x86 results](../artifacts/m4-controls/tests-Release-x86.trx)

The original rendering and windowing samples passed native launch, resize, minimize and restore, client pixel, and close checks across the four configurations. Release x86 separately passed the advanced curve, zoomed curve, graph, and asset client pixel probes. The Release x64 native interactive diagnostic passed transformed-handle editing, panning, cancellation, traversal, translated text, viewport-change cancellation, and release beyond the client. [Standalone sample matrix](../artifacts/m4-controls/legacy-standalone.log) · [Rendering diagnostics](../artifacts/m4-controls/legacy-client-pixels.log) · [Phase A desktop rerun](../artifacts/m4-controls/legacy-desktop-input.log)

Separate Release x64 and x86 desktop runs sent mouse and keyboard input through the Windows input queue. They verified mouse and Space activation, Tab focus, translated text and selection, native clipboard exchange with PowerShell, cut and Undo, numeric increment, a captured slider drag, list navigation, wheel scrolling, dropdown selection and outside-press consumption, runtime theme replacement, Escape, and clean Alt+F4 closure. Both used a single 96-DPI desktop and keyboard layout `0x04090409` (US English). The images are screenshots of the presented client. [x64 desktop log](../artifacts/m4-controls/x64-gallery-desktop.log) · [x86 desktop log](../artifacts/m4-controls/x86-gallery-desktop.log) · [Light outline](../artifacts/m4-controls/x64-light.png) · [Graphite with dropdown open](../artifacts/m4-controls/x64-contrast-popup.png)

| Qualification | Result |
| --- | --- |
| Genuine mixed-DPI monitor transitions | Unverified on the single-monitor desktop. |
| Windows ARM64 | Unverified. |
| Runtime on non-Windows systems | Unverified. |
| Alternate keyboard layouts | Unverified. |
| Native dead-key input | Unverified. |
| Native AltGr input | Unverified. |
| Native IME composition | Deferred. |
| Windows UI Automation and screen readers | Native providers and end-to-end qualification are deferred. |

### Changed files

The change inventory includes the portable properties, control and theme packages, layout and input integration, Unicode caret mapping, the Windows clipboard service, the gallery, tests, and documentation. [File inventory](../artifacts/m4-controls/changed-files.txt)

## Phase boundaries

The drawing template leaves room for richer designer-authored visual-tree templates. Complex menus, docking, tree and property editors, production GraphEditor and TimelineEditor, workspaces, custom window chrome, the visual designer, deterministic C# generation, and additional platform backends remain future work subject to owner review.
