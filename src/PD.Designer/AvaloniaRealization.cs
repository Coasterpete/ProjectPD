using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using A = Avalonia.Controls;
using AvaloniaControl = Avalonia.Controls.Control;
using AThickness = Avalonia.Thickness;
using AOrientation = Avalonia.Layout.Orientation;
using AScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility;
using GradientStop = PD.Rendering.GradientStop;
using LinearGradientBrush = PD.Rendering.LinearGradientBrush;
using RadialGradientBrush = PD.Rendering.RadialGradientBrush;
using SolidBrush = PD.Rendering.SolidBrush;
using DrawingBrush = PD.Rendering.DrawingBrush;
using AKey = Avalonia.Input.Key;
using AKeyModifiers = Avalonia.Input.KeyModifiers;

namespace PD.Designer;

/// <summary>
/// The single mapping from authored .pdform values to Avalonia. Design realization, Preview and the C# generator all
/// follow it, so the designer shows what the generated application builds.
/// </summary>
internal static class AvaloniaRealization
{
    private static readonly ConditionalWeakTable<AvaloniaControl, string[]> AuthoredClasses = new();

    /// <summary>Whether <paramref name="property"/> can be realized on <paramref name="runtime"/>.</summary>
    internal static bool CanTarget(Type runtime, DesignPropertyDescriptor property) => property.Target switch
    {
        DesignPropertyTarget.Member member => FindMember(runtime, member.Name) is { CanWrite: true, SetMethod.IsPublic: true },
        DesignPropertyTarget.Attached attached => FindSetter(attached) is not null,
        DesignPropertyTarget.Composite composite => composite.Kind switch
        {
            "snap" => typeof(A.Slider).IsAssignableFrom(runtime),
            "multiline" => typeof(A.TextBox).IsAssignableFrom(runtime),
            "items" => typeof(A.ItemsControl).IsAssignableFrom(runtime),
            "rows" or "columns" or "split" => typeof(A.Grid).IsAssignableFrom(runtime),
            "font" => FindMember(runtime, "FontFamily") is { CanWrite: true },
            "image-filter" => typeof(A.Image).IsAssignableFrom(runtime),
            "icon" or "menu-kind" or "access-key" => typeof(A.MenuItem).IsAssignableFrom(runtime),
            "separator" => false,
            _ => true
        },
        _ => true
    };

    internal static PropertyInfo? FindMember(Type type, string name) =>
        type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);

    internal static MethodInfo? FindSetter(DesignPropertyTarget.Attached attached) =>
        attached.Owner.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(method =>
            method.Name == "Set" + attached.Name && method.GetParameters().Length == 2);

    /// <summary>The Avalonia value type that receives an authored value.</summary>
    internal static Type? TargetType(Type runtime, DesignPropertyDescriptor property) => property.Target switch
    {
        DesignPropertyTarget.Member member => FindMember(runtime, member.Name)?.PropertyType,
        DesignPropertyTarget.Attached attached => FindSetter(attached)?.GetParameters()[1].ParameterType,
        _ => null
    };

    /// <summary>
    /// Applies every realized property of an element. Absent properties are cleared to their Avalonia defaults, so the
    /// same call serves full realization and incremental updates.
    /// </summary>
    internal static void Apply(AvaloniaControl control, DesignControlDescriptor descriptor, IEnumerable<DesignPropertyDescriptor> properties,
        IReadOnlyDictionary<string, object?> values)
    {
        var composites = new List<string>();
        var list = properties as IReadOnlyCollection<DesignPropertyDescriptor> ?? [.. properties];
        // Item collections and grid tracks come first so that a selected index or a cell assignment applies to them.
        foreach (var property in list)
        {
            if (property.Target is DesignPropertyTarget.Composite { Kind: "items" or "rows" or "columns" or "split" } early &&
                !composites.Contains(early.Kind))
            {
                composites.Add(early.Kind);
                ApplyComposite(control, early.Kind, values);
            }
        }
        int applied = composites.Count;
        foreach (var property in list)
        {
            bool present = values.TryGetValue(property.Id, out object? value);
            if (!present && property.RealizeDefault) { (present, value) = (true, property.DefaultValue); }
            switch (property.Target)
            {
                case DesignPropertyTarget.Member member:
                    SetMember(control, member.Name, present, value);
                    break;
                case DesignPropertyTarget.Attached attached:
                    SetAttached(control, attached, present, value);
                    break;
                case DesignPropertyTarget.Composite composite when !composites.Contains(composite.Kind):
                    composites.Add(composite.Kind);
                    break;
            }
        }
        foreach (string kind in composites.Skip(applied)) { ApplyComposite(control, kind, values); }
    }

    /// <summary>
    /// The Avalonia style setters that realize one authored style value. Composite and preserved properties without a
    /// single-property equivalent yield nothing; the authored value stays in the document.
    /// </summary>
    internal static IEnumerable<Avalonia.Styling.Setter> StyleSetters(Type target, DesignPropertyDescriptor property, object? value)
    {
        switch (property.Target)
        {
            case DesignPropertyTarget.Member member when FindAvaloniaProperty(target, member.Name) is { } avalonia:
                yield return new(avalonia, Convert(value, avalonia.PropertyType, member.Name));
                break;
            case DesignPropertyTarget.Attached attached when FindAvaloniaProperty(attached.Owner, attached.Name) is { } avalonia:
                yield return new(avalonia, Convert(value, avalonia.PropertyType, attached.Name));
                break;
            case DesignPropertyTarget.Composite { Kind: "visibility" }:
                yield return new(Visual.IsVisibleProperty, value is not Visibility hidden || hidden == Visibility.Visible);
                break;
            case DesignPropertyTarget.Composite { Kind: "font" } when value is TextFormat format:
                foreach (var (name, setting) in FontValues(format))
                {
                    if (FindAvaloniaProperty(target, name) is { } avalonia) { yield return new(avalonia, setting); }
                }
                break;
        }
    }

    /// <summary>The Avalonia resource value of a theme palette entry.</summary>
    internal static object Resource(object value) => value switch
    {
        DrawingBrush brush => Brush(brush)!,
        ColorRgba32 color => ToColor(color),
        FontFace face => new FontFamily(face.Family),
        FontDescription font => new FontFamily(font.Family),
        RasterImage image => Bitmap(image),
        _ => value
    };

    /// <summary>The Avalonia keyboard gesture of an authored shortcut, or null when Avalonia has no equivalent.</summary>
    internal static (Avalonia.Input.PhysicalKey Key, AKeyModifiers Modifiers)? PhysicalGesture(ShortcutGesture gesture)
    {
        // Physical locations are independent of the text produced by the keyboard layout.
        if (Gesture(gesture with { Key = Key.A }) is not { } modifiers) { return null; }
        string location = gesture.Key switch
        {
            Key.Left or Key.Right or Key.Up or Key.Down => "Arrow" + gesture.Key,
            Key.LeftControl or Key.Control => "ControlLeft", Key.RightControl => "ControlRight",
            Key.LeftAlt or Key.Alt => "AltLeft", Key.RightAlt => "AltRight",
            Key.LeftShift or Key.Shift => "ShiftLeft", Key.RightShift => "ShiftRight",
            Key.LeftMeta => "MetaLeft", Key.RightMeta => "MetaRight",
            Key.NumpadSeparator => "NumPadComma",
            Key.Oem1 => "Semicolon", Key.Oem2 => "Slash", Key.Oem3 => "Backquote",
            Key.Oem4 => "BracketLeft", Key.Oem5 => "Backslash", Key.Oem6 => "BracketRight",
            Key.Oem7 => "Quote", Key.Oem102 => "IntlBackslash", Key.OemPlus => "Equal",
            Key.OemMinus => "Minus", Key.OemComma => "Comma", Key.OemPeriod => "Period",
            _ => gesture.Key.ToString()
        };
        return Enum.TryParse<Avalonia.Input.PhysicalKey>(location, true, out var key)
            ? (key, modifiers.KeyModifiers) : null;
    }

    internal static Avalonia.Input.KeyGesture? Gesture(ShortcutGesture gesture)
    {
        if (ToKey(gesture.Key) is not { } key ||
            (gesture.Modifiers & (KeyModifiers.CapsLock | KeyModifiers.NumLock | KeyModifiers.ScrollLock)) != 0) { return null; }
        var modifiers = AKeyModifiers.None;
        if (gesture.Modifiers.HasFlag(KeyModifiers.Shift)) { modifiers |= AKeyModifiers.Shift; }
        if (gesture.Modifiers.HasFlag(KeyModifiers.Control)) { modifiers |= AKeyModifiers.Control; }
        if (gesture.Modifiers.HasFlag(KeyModifiers.Alt)) { modifiers |= AKeyModifiers.Alt; }
        if (gesture.Modifiers.HasFlag(KeyModifiers.Meta)) { modifiers |= AKeyModifiers.Meta; }
        return new(key, modifiers);
    }

    /// <summary>Maps an authored key to the Avalonia key with the same meaning.</summary>
    internal static AKey? ToKey(Key key) => key switch
    {
        Key.Unknown => null,
        >= Key.Digit0 and <= Key.Digit9 => AKey.D0 + (key - Key.Digit0),
        >= Key.Numpad0 and <= Key.Numpad9 => AKey.NumPad0 + (key - Key.Numpad0),
        Key.NumpadAdd => AKey.Add,
        Key.NumpadSubtract => AKey.Subtract,
        Key.NumpadMultiply => AKey.Multiply,
        Key.NumpadDivide => AKey.Divide,
        Key.NumpadDecimal => AKey.Decimal,
        Key.NumpadSeparator => AKey.Separator,
        Key.NumpadEnter => AKey.Enter,
        Key.NumpadClear => AKey.Clear,
        Key.NumpadEqual => null,
        Key.Backspace => AKey.Back,
        Key.Shift => AKey.LeftShift,
        Key.Control or Key.LeftControl => AKey.LeftCtrl,
        Key.RightControl => AKey.RightCtrl,
        Key.Alt => AKey.LeftAlt,
        Key.LeftMeta => AKey.LWin,
        Key.RightMeta => AKey.RWin,
        Key.ScrollLock => AKey.Scroll,
        Key.ContextMenu => AKey.Apps,
        _ => Enum.TryParse(key.ToString(), out AKey parsed) ? parsed : null
    };

    private static void SetMember(AvaloniaControl control, string name, bool present, object? value)
    {
        var info = FindMember(control.GetType(), name)!;
        if (!present)
        {
            if (FindAvaloniaProperty(control.GetType(), name) is { } property) { control.ClearValue(property); }
            return;
        }
        info.SetValue(control, Convert(value, info.PropertyType, name));
    }

    private static void SetAttached(AvaloniaControl control, DesignPropertyTarget.Attached attached, bool present, object? value)
    {
        if (!present)
        {
            if (FindAvaloniaProperty(attached.Owner, attached.Name) is { } property) { control.ClearValue(property); }
            return;
        }
        var setter = FindSetter(attached)!;
        setter.Invoke(null, [control, Convert(value, setter.GetParameters()[1].ParameterType, attached.Name)]);
    }

    internal static AvaloniaProperty? FindAvaloniaProperty(Type type, string name) =>
        type.GetField(name + "Property", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as AvaloniaProperty;

    private static T Read<T>(IReadOnlyDictionary<string, object?> values, string id, T fallback) =>
        values.TryGetValue(id, out var value) && value is T typed ? typed : fallback;

    private static void ApplyComposite(AvaloniaControl control, string kind, IReadOnlyDictionary<string, object?> values)
    {
        switch (kind)
        {
            case "visibility":
                control.IsVisible = Read(values, "visibility", Visibility.Visible) == Visibility.Visible;
                break;
            case "transform":
                var matrix = TransformOf(Read(values, "local-transform", Affine2D.Identity), Read(values, "scale", new Vector2D(1, 1)),
                    Read(values, "translation", default(Vector2D)), Read(values, "rotation-radians", 0d));
                if (matrix == Affine2D.Identity) { control.ClearValue(Visual.RenderTransformProperty); control.ClearValue(Visual.RenderTransformOriginProperty); }
                else
                {
                    control.RenderTransform = new MatrixTransform(ToMatrix(matrix));
                    control.RenderTransformOrigin = RelativePoint.TopLeft;
                }
                break;
            case "classes":
                var classes = Read(values, "classes", ImmutableArray<string>.Empty);
                if (AuthoredClasses.TryGetValue(control, out var previous)) { control.Classes.RemoveAll(previous); }
                control.Classes.AddRange(classes);
                AuthoredClasses.AddOrUpdate(control, [.. classes]);
                break;
            case "font":
                if (values.TryGetValue("text-format", out var format) && format is TextFormat text) { ApplyFont(control, text); }
                else
                {
                    foreach (var name in new[] { "FontFamily", "FontSize", "FontWeight", "FontStyle", "FontStretch" })
                    {
                        if (FindAvaloniaProperty(control.GetType(), name) is { } property) { control.ClearValue(property); }
                    }
                }
                break;
            case "snap":
                var slider = (A.Slider)control;
                slider.IsSnapToTickEnabled = Read(values, "snap-to-step", false);
                slider.TickFrequency = Read(values, "step", 1d);
                break;
            case "multiline":
                var box = (A.TextBox)control;
                bool multiline = Read(values, "is-multiline", false);
                box.AcceptsReturn = multiline;
                box.TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;
                break;
            case "items":
                var items = ((A.ItemsControl)control).Items;
                items.Clear();
                foreach (var item in Read(values, "items", ImmutableArray<SelectionItem>.Empty)) { items.Add(ItemContent(control, item)); }
                break;
            case "rows":
                var grid = (A.Grid)control;
                grid.RowDefinitions.Clear();
                foreach (var track in Read(values, "rows", ImmutableArray<GridTrack>.Empty))
                {
                    var row = new A.RowDefinition(Length(track)) { MinHeight = track.Min };
                    if (track.Max is double max) { row.MaxHeight = max; }
                    grid.RowDefinitions.Add(row);
                }
                break;
            case "columns":
                var columns = (A.Grid)control;
                columns.ColumnDefinitions.Clear();
                foreach (var track in Read(values, "columns", ImmutableArray<GridTrack>.Empty))
                {
                    var column = new A.ColumnDefinition(Length(track)) { MinWidth = track.Min };
                    if (track.Max is double max) { column.MaxWidth = max; }
                    columns.ColumnDefinitions.Add(column);
                }
                break;
            case "split":
                SplitLayout.Configure((A.Grid)control, Read(values, "definition", SplitLayout.DefaultDefinition),
                    Read(values, "splitter-thickness", 6d));
                break;
            case "image-filter":
                RenderOptions.SetBitmapInterpolationMode(control, Read(values, "filter", ImageFilter.Linear) == ImageFilter.Nearest
                    ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality);
                break;
            case "icon":
                ((A.MenuItem)control).Icon = IconContent(Read<ControlIcon?>(values, "icon", null));
                break;
            case "menu-kind":
                var menu = (A.MenuItem)control;
                var menuKind = Read(values, "kind", MenuItemKind.Command);
                menu.ToggleType = menuKind switch
                {
                    MenuItemKind.Check => A.MenuItemToggleType.CheckBox,
                    MenuItemKind.Radio => A.MenuItemToggleType.Radio,
                    _ => A.MenuItemToggleType.None
                };
                if (menuKind == MenuItemKind.Separator) { menu.Header = "-"; }
                break;
            case "access-key":
                var accessible = (A.MenuItem)control;
                if (Read(values, "kind", MenuItemKind.Command) != MenuItemKind.Separator)
                {
                    accessible.Header = HeaderWithAccessKey(Read(values, "header", ""), Read<Key?>(values, "access-key", null));
                }
                break;
        }
    }

    /// <summary>The control that shows an authored icon: a vector view for vector artwork, an image for raster images.</summary>
    internal static AvaloniaControl? IconContent(ControlIcon? icon) => icon switch
    {
        VectorControlIcon vector => new VectorView { Source = vector.Source },
        RasterControlIcon raster => new A.Image { Source = Bitmap(raster.Source) },
        _ => null
    };

    /// <summary>The header of a tree item: its text, preceded by its icon when it has one.</summary>
    internal static object TreeHeader(string text, ControlIcon? icon) => IconContent(icon) is { } image
        ? new A.StackPanel
        {
            Orientation = AOrientation.Horizontal, Spacing = 4,
            Children = { image, new A.TextBlock { Text = text } }
        }
        : text;

    internal static string HeaderWithAccessKey(string header, Key? key)
    {
        string escaped = header.Replace("_", "__", StringComparison.Ordinal);
        if (key is not { } access || access < Key.A || access > Key.Z) { return escaped; }
        int index = escaped.IndexOf(access.ToString(), StringComparison.OrdinalIgnoreCase);
        return index < 0 ? escaped : escaped.Insert(index, "_");
    }

    private static object ItemContent(AvaloniaControl owner, SelectionItem item)
    {
        if (item.AccessibleName is not { } name) { return item.Text; }
        AvaloniaControl container = owner is A.ComboBox ? new A.ComboBoxItem { Content = item.Text } : new A.ListBoxItem { Content = item.Text };
        AutomationProperties.SetName(container, name);
        return container;
    }

    internal static A.GridLength Length(GridTrack track) => track.Unit switch
    {
        GridUnit.Auto => A.GridLength.Auto,
        GridUnit.Fixed => new(track.Value, A.GridUnitType.Pixel),
        _ => new(track.Value, A.GridUnitType.Star)
    };

    /// <summary>Composes the legacy local transform with scale, rotation and translation, in that order.</summary>
    internal static Affine2D TransformOf(Affine2D local, Vector2D scale, Vector2D translation, double rotation)
    {
        var result = local;
        if (scale != new Vector2D(1, 1)) { result = result.Then(new Affine2D(scale.X, 0, 0, scale.Y, 0, 0)); }
        if (rotation != 0)
        {
            double cos = Math.Cos(rotation), sin = Math.Sin(rotation);
            result = result.Then(new Affine2D(cos, -sin, sin, cos, 0, 0));
        }
        if (translation != default) { result = result.Then(new Affine2D(1, 0, 0, 1, translation.X, translation.Y)); }
        return result;
    }

    /// <summary>Converts x' = M11 x + M12 y + OffsetX to Avalonia's row-vector matrix.</summary>
    internal static Matrix ToMatrix(Affine2D a) => new(a.M11, a.M21, a.M12, a.M22, a.OffsetX, a.OffsetY);

    private static void ApplyFont(AvaloniaControl control, TextFormat format)
    {
        var type = control.GetType();
        foreach (var (name, value) in FontValues(format)) { FindMember(type, name)?.SetValue(control, value); }
    }

    /// <summary>The Avalonia font members that realize an authored text format.</summary>
    internal static IEnumerable<(string Name, object Value)> FontValues(TextFormat format)
    {
        var font = format.Font;
        yield return ("FontFamily", new FontFamily(font.Family));
        yield return ("FontSize", font.Size);
        yield return ("FontWeight", (FontWeight)font.Style.Weight);
        yield return ("FontStyle", font.Style.Slant switch
        {
            FontSlant.Italic => Avalonia.Media.FontStyle.Italic,
            FontSlant.Oblique => Avalonia.Media.FontStyle.Oblique,
            _ => Avalonia.Media.FontStyle.Normal
        });
        yield return ("FontStretch", (Avalonia.Media.FontStretch)(int)font.Style.Stretch);
    }

    /// <summary>Converts an authored value to the Avalonia type of the receiving member.</summary>
    internal static object? Convert(object? value, Type target, string member = "")
    {
        Type raw = Nullable.GetUnderlyingType(target) ?? target;
        switch (value)
        {
            case null:
                if (raw == typeof(double))
                {
                    return member is "MaxWidth" or "MaxHeight" ? double.PositiveInfinity : double.NaN;
                }
                return null;
            case Thickness t when raw == typeof(AThickness): return new AThickness(t.Left, t.Top, t.Right, t.Bottom);
            case double d when raw == typeof(AThickness): return new AThickness(d);
            case double d when raw == typeof(CornerRadius): return new CornerRadius(d);
            case LayoutAlignment a when raw == typeof(HorizontalAlignment): return a switch
            {
                LayoutAlignment.Start => HorizontalAlignment.Left,
                LayoutAlignment.Center => HorizontalAlignment.Center,
                LayoutAlignment.End => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Stretch
            };
            case LayoutAlignment a when raw == typeof(VerticalAlignment): return a switch
            {
                LayoutAlignment.Start => VerticalAlignment.Top,
                LayoutAlignment.Center => VerticalAlignment.Center,
                LayoutAlignment.End => VerticalAlignment.Bottom,
                _ => VerticalAlignment.Stretch
            };
            case Orientation o when raw == typeof(AOrientation): return o == Orientation.Vertical ? AOrientation.Vertical : AOrientation.Horizontal;
            case DockSide side when raw == typeof(A.Dock): return side switch
            {
                DockSide.Top => A.Dock.Top, DockSide.Right => A.Dock.Right, DockSide.Bottom => A.Dock.Bottom, _ => A.Dock.Left
            };
            case ScrollBarVisibility v when raw == typeof(AScrollBarVisibility): return v switch
            {
                ScrollBarVisibility.Disabled => AScrollBarVisibility.Disabled,
                ScrollBarVisibility.Always => AScrollBarVisibility.Visible,
                _ => AScrollBarVisibility.Auto
            };
            case CursorShape shape when raw == typeof(Avalonia.Input.Cursor): return new Avalonia.Input.Cursor(Cursor(shape));
            case DrawingBrush brush when raw == typeof(IBrush): return Brush(brush);
            case ColorRgba32 color when raw == typeof(Color): return Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
            case ColorRgba32 color when raw == typeof(IBrush): return new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
            case TextWrap wrap when raw == typeof(TextWrapping): return wrap switch
            {
                TextWrap.Word => TextWrapping.Wrap,
                TextWrap.WordOrGrapheme => TextWrapping.Wrap,
                _ => TextWrapping.NoWrap
            };
            case VectorFit fit when raw == typeof(Stretch): return fit == VectorFit.Stretch ? Stretch.Fill : Stretch.Uniform;
            case GridResizeAxis axis when raw == typeof(A.GridResizeDirection):
                return axis == GridResizeAxis.Rows ? A.GridResizeDirection.Rows : A.GridResizeDirection.Columns;
            case TimeSpan span when raw == typeof(int): return (int)Math.Clamp(Math.Round(span.TotalMilliseconds), 0, int.MaxValue);
            case RasterImage image when raw.IsAssignableFrom(typeof(Bitmap)): return Bitmap(image);
            case bool flag when raw == typeof(bool): return flag;
            case int number when raw == typeof(int): return number;
        }
        if (target.IsInstanceOfType(value) || raw.IsInstanceOfType(value)) { return value; }
        throw new DesignRejection($"Cannot realize {value.GetType().Name} as {raw.Name}.");
    }

    internal static Avalonia.Input.StandardCursorType Cursor(CursorShape shape) => shape switch
    {
        CursorShape.Hand => Avalonia.Input.StandardCursorType.Hand,
        CursorShape.Text => Avalonia.Input.StandardCursorType.Ibeam,
        CursorShape.Crosshair => Avalonia.Input.StandardCursorType.Cross,
        CursorShape.ResizeHorizontal => Avalonia.Input.StandardCursorType.SizeWestEast,
        CursorShape.ResizeVertical => Avalonia.Input.StandardCursorType.SizeNorthSouth,
        CursorShape.ResizeNorthwestSoutheast => Avalonia.Input.StandardCursorType.TopLeftCorner,
        CursorShape.ResizeNortheastSouthwest => Avalonia.Input.StandardCursorType.TopRightCorner,
        CursorShape.Move => Avalonia.Input.StandardCursorType.SizeAll,
        _ => Avalonia.Input.StandardCursorType.Arrow
    };

    internal static IBrush? Brush(DrawingBrush? brush) => brush switch
    {
        null => null,
        SolidBrush solid => new SolidColorBrush(ToColor(solid.Color)),
        LinearGradientBrush linear => new Avalonia.Media.LinearGradientBrush
        {
            StartPoint = new RelativePoint(linear.Start.X, linear.Start.Y, RelativeUnit.Absolute),
            EndPoint = new RelativePoint(linear.End.X, linear.End.Y, RelativeUnit.Absolute),
            GradientStops = Stops(linear.Stops)
        },
        RadialGradientBrush radial => new Avalonia.Media.RadialGradientBrush
        {
            Center = new RelativePoint(radial.Center.X, radial.Center.Y, RelativeUnit.Absolute),
            GradientOrigin = new RelativePoint(radial.Center.X, radial.Center.Y, RelativeUnit.Absolute),
            RadiusX = new RelativeScalar(radial.Radius, RelativeUnit.Absolute),
            RadiusY = new RelativeScalar(radial.Radius, RelativeUnit.Absolute),
            GradientStops = Stops(radial.Stops)
        },
        _ => throw new DesignRejection($"Unsupported brush {brush.GetType().Name}.")
    };

    private static GradientStops Stops(IReadOnlyList<GradientStop> stops)
    {
        var result = new GradientStops();
        foreach (var stop in stops) { result.Add(new Avalonia.Media.GradientStop(ToColor(stop.Color), stop.Offset)); }
        return result;
    }

    internal static Color ToColor(ColorRgba32 color) => Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);

    internal static Bitmap Bitmap(RasterImage image) => new(new MemoryStream(image.EncodedSource.ToArray(), writable: false));
}

/// <summary>Realizes the legacy split view as an Avalonia grid with a splitter between two panes.</summary>
internal static class SplitLayout
{
    internal static SplitDefinition DefaultDefinition { get; } =
        new(Orientation.Horizontal, new(GridUnit.Star, 1), new(GridUnit.Star, 1));

    private static readonly ConditionalWeakTable<A.Grid, Box> States = new();

    private sealed class Box
    {
        internal Orientation Orientation;
        internal AvaloniaControl? First, Second;
        internal A.GridSplitter Splitter = new() { Background = Brushes.Transparent };
    }

    internal static A.Grid Create()
    {
        var grid = new A.Grid();
        var state = States.GetValue(grid, _ => new());
        grid.Children.Add(state.Splitter);
        Configure(grid, DefaultDefinition, 6);
        return grid;
    }

    internal static void Configure(A.Grid grid, SplitDefinition definition, double thickness)
    {
        var state = States.GetValue(grid, _ => new());
        state.Orientation = definition.Orientation;
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        bool horizontal = definition.Orientation == Orientation.Horizontal;
        var first = AvaloniaRealization.Length(definition.FirstTrack);
        var second = AvaloniaRealization.Length(definition.SecondTrack);
        if (definition.CollapsedPane == SplitPane.First) { first = new(0, A.GridUnitType.Pixel); }
        if (definition.CollapsedPane == SplitPane.Second) { second = new(0, A.GridUnitType.Pixel); }
        if (horizontal)
        {
            grid.ColumnDefinitions.AddRange([new(first), new(thickness, A.GridUnitType.Pixel), new(second)]);
            state.Splitter.ResizeDirection = A.GridResizeDirection.Columns;
        }
        else
        {
            grid.RowDefinitions.AddRange([new(first), new(thickness, A.GridUnitType.Pixel), new(second)]);
            state.Splitter.ResizeDirection = A.GridResizeDirection.Rows;
        }
        Place(state.Splitter, 1, horizontal);
        if (state.First is { } a) { Place(a, 0, horizontal); }
        if (state.Second is { } b) { Place(b, 2, horizontal); }
    }

    internal static void SetPane(A.Grid grid, AvaloniaControl? child, bool first)
    {
        var state = States.GetValue(grid, _ => new());
        if ((first ? state.First : state.Second) is { } previous) { grid.Children.Remove(previous); }
        if (first) { state.First = child; } else { state.Second = child; }
        if (child is null) { return; }
        Place(child, first ? 0 : 2, state.Orientation == Orientation.Horizontal);
        grid.Children.Add(child);
    }

    private static void Place(AvaloniaControl control, int index, bool horizontal)
    {
        A.Grid.SetColumn(control, horizontal ? index : 0);
        A.Grid.SetRow(control, horizontal ? 0 : index);
    }
}
