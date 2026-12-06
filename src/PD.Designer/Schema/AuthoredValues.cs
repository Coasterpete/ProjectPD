using System.Collections.Immutable;
using PD.Geometry;
using PD.Rendering.Images;
using PD.Rendering.Vector;

// The .pdform schema vocabulary.
//
// These immutable values are what authored documents store. They were defined by the legacy ProjectPD runtime
// (PD.Layout, PD.Platform, PD.Input, PD.Core and PD.Controls) and keep their member names, constructor shapes
// and validation, so .pdform versions 1 to 6 decode unchanged. They carry no runtime behavior. Realization and
// C# generation translate them to Avalonia values; see AvaloniaValues and the generator.
namespace PD.Designer;

public readonly record struct Thickness
{
    public Thickness(double uniform) : this(uniform, uniform, uniform, uniform) { }

    public Thickness(double left, double top, double right, double bottom)
    {
        if (!Extent(left)) { throw new ArgumentOutOfRangeException(nameof(left)); }
        if (!Extent(top)) { throw new ArgumentOutOfRangeException(nameof(top)); }
        if (!Extent(right)) { throw new ArgumentOutOfRangeException(nameof(right)); }
        if (!Extent(bottom)) { throw new ArgumentOutOfRangeException(nameof(bottom)); }
        (Left, Top, Right, Bottom) = (left, top, right, bottom);
    }

    public double Left { get; }
    public double Top { get; }
    public double Right { get; }
    public double Bottom { get; }

    internal static bool Extent(double value) => double.IsFinite(value) && value >= 0;
}

public enum LayoutAlignment { Stretch, Start, Center, End }
public enum Orientation { Horizontal, Vertical }
public enum Visibility { Visible, Hidden, Collapsed }
public enum GridUnit { Auto, Fixed, Star }
public enum DockSide { Left, Top, Right, Bottom }
public enum ScrollBarVisibility { Disabled, Auto, Always }
public enum GridResizeAxis { Columns, Rows }
public enum SplitPane { None, First, Second }

public readonly record struct GridTrack
{
    public GridTrack(GridUnit unit, double value, double min = 0, double? max = null)
    {
        if (!Enum.IsDefined(unit)) { throw new ArgumentOutOfRangeException(nameof(unit)); }
        if (!Thickness.Extent(value) || (unit == GridUnit.Star && value == 0) || (unit == GridUnit.Auto && value != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
        if (!Thickness.Extent(min)) { throw new ArgumentOutOfRangeException(nameof(min)); }
        if (max is double limit && (!Thickness.Extent(limit) || limit < min)) { throw new ArgumentOutOfRangeException(nameof(max)); }
        (Unit, Value, Min, Max) = (unit, value, min, max);
    }

    public GridUnit Unit { get; }
    public double Value { get; }
    public double Min { get; }
    public double? Max { get; }
}

public readonly record struct SplitDefinition(Orientation Orientation, GridTrack FirstTrack,
    GridTrack SecondTrack, SplitPane CollapsedPane = SplitPane.None);

/// <summary>A finite, nonnegative size in device-independent units.</summary>
public readonly record struct WindowSize
{
    public WindowSize(double width, double height)
    {
        if (!Thickness.Extent(width)) { throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be finite and nonnegative."); }
        if (!Thickness.Extent(height)) { throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be finite and nonnegative."); }
        (Width, Height) = (width, height);
    }

    public double Width { get; }
    public double Height { get; }
}

public enum CursorShape
{
    Arrow, Hand, Text, Crosshair, ResizeHorizontal, ResizeVertical,
    ResizeNorthwestSoutheast, ResizeNortheastSouthwest, Move
}

public enum WindowChromeMode { Standard, Custom }
public enum WindowChromeHitRole { Default, Drag, Client, MaximizeButton }
public enum WindowStartupPlacement { Default, CenterOwner, CenterScreen }
public enum WindowCaptionAction { Minimize, ToggleMaximize, Close }

[Flags]
public enum KeyModifiers
{
    None = 0, Shift = 1, Control = 2, Alt = 4, Meta = 8,
    CapsLock = 16, NumLock = 32, ScrollLock = 64
}

public enum Key
{
    Unknown,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    Digit0, Digit1, Digit2, Digit3, Digit4, Digit5, Digit6, Digit7, Digit8, Digit9,
    Escape, Tab, Enter, Space, Backspace, Insert, Delete, Home, End,
    PageUp, PageDown, Left, Up, Right, Down,
    Shift, Control, Alt, LeftShift, RightShift, LeftControl, RightControl,
    LeftAlt, RightAlt, LeftMeta, RightMeta, CapsLock, NumLock, ScrollLock,
    PrintScreen, Pause, ContextMenu,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24,
    Numpad0, Numpad1, Numpad2, Numpad3, Numpad4,
    Numpad5, Numpad6, Numpad7, Numpad8, Numpad9,
    NumpadAdd, NumpadSubtract, NumpadMultiply, NumpadDivide,
    NumpadDecimal, NumpadSeparator, NumpadEnter, NumpadEqual, NumpadClear,
    Oem1, Oem2, Oem3, Oem4, Oem5, Oem6, Oem7, Oem8, Oem102,
    OemPlus, OemMinus, OemComma, OemPeriod
}

public enum ShortcutKeyKind { Logical, Physical }
public readonly record struct ShortcutGesture(Key Key, KeyModifiers Modifiers, ShortcutKeyKind KeyKind = ShortcutKeyKind.Logical);

public sealed record SelectionItem(string Text, string? AccessibleName = null);
public enum MenuItemKind { Command, Check, Radio, Separator }

public abstract record ControlIcon;
public sealed record RasterControlIcon(RasterImage Source) : ControlIcon;
public sealed record VectorControlIcon(VectorAsset Source) : ControlIcon;

public enum DockRole { Document, Tool }
public abstract record DockNode(string Id);
public sealed record DockGroup(string Id, DockRole Role, ImmutableArray<string> PaneIds, string? SelectedPaneId = null) : DockNode(Id);
public sealed record DockSplit(string Id, SplitDefinition Definition, DockNode First, DockNode Second) : DockNode(Id);
public sealed record WorkspaceLayout(DockNode Root, ImmutableArray<string> HiddenPaneIds);

public sealed record TreeItem(string Id, string Text, ImmutableArray<TreeItem> Children = default, ControlIcon? Icon = null)
{
    public ImmutableArray<TreeItem> Children { get; init; } = Children.IsDefault ? [] : Children;
}

[Flags]
public enum StyleStates
{
    None = 0, Disabled = 1, Hovered = 2, Pressed = 4, Focused = 8, Selected = 16,
    Checked = 32, ReadOnly = 64, Expanded = 128, CommandUnavailable = 256
}

public enum AppearanceSlot { Background, Foreground, Focus }
public enum AppearanceTarget { ControlBounds, ContentBounds }
public enum AppearanceScale { Fixed, Proportional, Stretch }

public sealed record AppearanceLayer(
    AppearanceSlot Slot, VectorAsset Artwork, AppearanceTarget Target, AppearanceScale Scale,
    LayoutAlignment HorizontalAnchor, LayoutAlignment VerticalAnchor, bool ClipToTarget = true);

public sealed record AppearanceVariant(StyleStates Required, StyleStates Excluded, ImmutableArray<AppearanceLayer> Layers);

public sealed record ControlAppearanceDefinition(
    Thickness ContentInsets, ImmutableArray<AppearanceVariant> Variants,
    bool ReplaceDefaultBackground = true, bool ReplaceDefaultFocus = false);

/// <summary>
/// A declarative vector appearance authored in legacy documents: state-dependent artwork layers. Avalonia has no
/// equivalent, so the definition is preserved and round-trips, and realization reports it as not applied.
/// </summary>
public sealed class ControlTemplate
{
    private ControlTemplate(ControlAppearanceDefinition definition) => Definition = definition;

    public ControlAppearanceDefinition Definition { get; }

    public static ControlTemplate FromDefinition(ControlAppearanceDefinition definition)
    {
        Validate(definition);
        return new(definition);
    }

    internal static void Validate(ControlAppearanceDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Variants.IsDefault) { throw new ArgumentException("Initialize appearance variants.", nameof(definition)); }
        const StyleStates states = StyleStates.Disabled | StyleStates.Hovered | StyleStates.Pressed |
            StyleStates.Focused | StyleStates.Selected | StyleStates.Checked | StyleStates.ReadOnly |
            StyleStates.Expanded | StyleStates.CommandUnavailable;
        foreach (var variant in definition.Variants)
        {
            if (variant is null || ((variant.Required | variant.Excluded) & ~states) != 0 ||
                (variant.Required & variant.Excluded) != 0 || variant.Layers.IsDefault)
            {
                throw new ArgumentException("An appearance variant needs valid, noncontradictory state flags and layers.", nameof(definition));
            }
            foreach (var layer in variant.Layers)
            {
                if (layer is null || layer.Artwork is null || !Enum.IsDefined(layer.Slot) ||
                    !Enum.IsDefined(layer.Target) || !Enum.IsDefined(layer.Scale) ||
                    !Enum.IsDefined(layer.HorizontalAnchor) || !Enum.IsDefined(layer.VerticalAnchor))
                {
                    throw new ArgumentException("Invalid artwork, bounds, scale, or anchor in an appearance layer.", nameof(definition));
                }
            }
        }
    }
}

public enum BindingMode { OneTime, OneWay, TwoWay, OneWayToSource }
public enum BindingUpdateTrigger { PropertyChanged, EditCommit, FocusLost, Explicit }

[Flags] public enum TransitionTriggers { Hover = 1, Press = 2, Enabled = 4, Theme = 8, Focus = 16, Selection = 32, Expanded = 64 }

public sealed record TransitionOptions(TimeSpan Duration, TransitionTriggers Triggers)
{
    public EasingFunction? Easing { get; init; }
}
