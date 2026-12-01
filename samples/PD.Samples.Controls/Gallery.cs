using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;

namespace PD.Samples.Controls;

internal sealed class Gallery
{
    internal const int Width = 1016;
    internal const int Height = 674;
    private static readonly ResourceKey<DrawingBrush?> SurfaceKey = new("Surface");
    private readonly ControlTheme _light;
    private readonly ControlTheme _contrast;
    private readonly TextBlock _themeLabel;
    private int _activations;
    private bool _secondTheme;

    internal readonly ControlRoot Root;
    internal readonly Button ActionButton;
    internal readonly Button ThemeButton;
    internal readonly TextBox Editor;
    internal readonly TextBox Multiline;
    internal readonly NumericUpDown Number;
    internal readonly Slider Slider;
    internal readonly ScrollViewer Scroller;
    internal readonly ListBox List;
    internal readonly ComboBox Combo;
    internal event Action? StateChanged;

    internal Gallery()
    {
        AssetServices assets = SkiaAssetServices.Create();
        FontFace regular = Load(assets, "NotoSans-Regular");
        FontFace bold = Load(assets, "NotoSans-Bold");
        FontFace[] fallback = [Load(assets, "NotoSansHebrew-Regular"), Load(assets, "NotoSansArabic-Regular")];
        string[] families = fallback.Select(face => face.Family).ToArray();
        var text = new ControlTextServices(assets.Text, assets.CreateFontCollection([regular, bold, .. fallback]),
            new(new(regular, 13), families));
        _light = CreateTheme(false);
        _contrast = CreateTheme(true);
        Root = new() { TextServices = text, Padding = new(20, 14, 20, 14), AccessibleName = "Control gallery" };

        var board = new GridPanel
        {
            Rows = [Fixed(60), Fixed(1), Fixed(17), Star(), Fixed(36)],
            Columns = [Star(), Fixed(23), Star(), Fixed(23), Star()]
        };
        Root.Content = board;
        var heading = new StackPanel { Spacing = 3 };
        heading.AddChild(Label("ProjectPD Control Gallery", new(new(bold, 25))));
        heading.AddChild(Label("Retained controls, typography and drawing"));
        GridPanel.SetColumnSpan(heading, 3);
        Put(board, heading, 0, 0);
        var switchTheme = ThemeButton = MakeButton("Switch appearance", 36);
        switchTheme.HorizontalAlignment = LayoutAlignment.End;
        switchTheme.Width = 174;
        switchTheme.AddHandler(ButtonBase.ActivatedEvent, (_, _) => SwitchTheme());
        Put(board, switchTheme, 0, 4);
        for (int column = 0; column < 5; column++)
        {
            Put(board, new Separator(), 1, column);
        }
        var left = new StackPanel { Spacing = 8 };
        var middle = new StackPanel { Spacing = 8 };
        var right = new StackPanel { Spacing = 8 };
        Put(board, left, 3, 0);
        Put(board, middle, 3, 2);
        Put(board, right, 3, 4);
        var section = new TextFormat(new(bold, 16));

        var status = Label("Command runs: 0");
        ActionButton = MakeButton("Run command", 34);
        ActionButton.Command = new ActionCommand(() =>
        {
            status.Text = $"Command runs: {++_activations}";
            StateChanged?.Invoke();
        });
        left.AddChild(Label("Activation and options", section));
        left.AddChild(ActionButton);
        left.AddChild(status);
        left.AddChild(new ToggleButton { Height = 32, Content = Label("Show guides"), IsChecked = true });
        left.AddChild(new CheckBox { Height = 32, Content = Label("Snap to increments") });
        var group = new RadioGroup();
        var primary = new RadioButton { Height = 31, Group = group, Content = Label("Primary mode") };
        _ = primary.TrySetChecked(true);
        left.AddChild(primary);
        left.AddChild(new RadioButton { Height = 31, Group = group, Content = Label("Alternate mode") });
        var disabled = MakeButton("Unavailable action", 32);
        disabled.IsEnabled = false;
        left.AddChild(disabled);
        left.AddChild(new Separator { Height = 12 });
        left.AddChild(Label("Custom vector control", section));
        var curve = new CurveControl { Height = 100, AccessibleName = "Weighted spline preview" };
        left.AddChild(curve);

        middle.AddChild(Label("Text and numbers", section));
        middle.AddChild(Label("Single line"));
        Editor = new() { Height = 34, Text = "Edit this text", AccessibleName = "Single-line sample" };
        middle.AddChild(Editor);
        middle.AddChild(Label("Multiline and bidirectional"));
        Multiline = new() { Height = 106, IsMultiline = true, Text = "Latin  אבג  العربية\nChange this text.\nThird line.",
            AccessibleName = "Multiline sample" };
        middle.AddChild(Multiline);
        middle.AddChild(Label("Binary64 value"));
        Number = new() { Height = 36, Step = 0.125, Value = 37.125, AccessibleName = "Numeric sample" };
        middle.AddChild(Number);
        var level = Label("Slider 36 / 100");
        middle.AddChild(level);
        Slider = new() { Height = 27, Value = 36, Step = 2, SnapToStep = true, AccessibleName = "Progress setting" };
        middle.AddChild(Slider);
        var progress = new ProgressBar { Height = 14, Value = Slider.Value, AccessibleName = "Progress display" };
        middle.AddChild(progress);
        Slider.ValueChanged += (_, e) =>
        {
            progress.Value = e.NewValue;
            level.Text = $"Slider {e.NewValue.ToString("G", CultureInfo.InvariantCulture)} / 100";
            StateChanged?.Invoke();
        };
        middle.AddChild(Label("Standalone scrollbar"));
        middle.AddChild(new ScrollBar { Height = 19, Orientation = Orientation.Horizontal, ViewportSize = 25,
            Value = 24, AccessibleName = "Standalone scrollbar" });

        right.AddChild(Label("Selection and scrolling", section));
        var items = ImmutableArray.Create(new SelectionItem("Aluminum"), new SelectionItem("Graphite"),
            new SelectionItem("Copper"), new SelectionItem("Ceramic"), new SelectionItem("Glass"));
        List = new() { Items = items, SelectedIndex = 1, Height = 122, AccessibleName = "Material list" };
        right.AddChild(List);
        Combo = new() { Items = items, SelectedIndex = 0, Height = 34, AccessibleName = "Material dropdown" };
        right.AddChild(Combo);
        var scrollContent = new StackPanel { Spacing = 5 };
        for (int index = 1; index <= 18; index++)
        {
            scrollContent.AddChild(Label($"Scrollable row {index:D2}   ·   logical coordinates"));
        }
        Scroller = new() { Content = scrollContent, Height = 112, AccessibleName = "Scrollable rows" };
        right.AddChild(Scroller);
        right.AddChild(Label("Raster and editable SVG", section));
        var imagery = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        imagery.AddChild(new ImageView
        {
            Source = assets.Images.Decode(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAADAAAAAaCAIAAAB+V0iAAAAAXklEQVR4nGPQCCrCimzru7Ciq0tCsaJnDy9hRaSazzDqoFEHUeqggbIYl/mjDhp1EMUOGiiLcZk/6qBRB1HsoIGyGJf5ow4adRDFDhooi3GZP+qgUQdR7KCBshiX+QDTAdz6ey0haQAAAABJRU5ErkJggg==")),
            Width = 86, Height = 48, AccessibleName = "Raster color swatches"
        });
        var vector = new VectorView { Source = Icon(false), Width = 50, Height = 48, AccessibleName = "Editable SVG path" };
        imagery.AddChild(vector);
        right.AddChild(imagery);
        var editIcon = MakeButton("Edit vector", 31);
        bool alternate = false;
        editIcon.AddHandler(ButtonBase.ActivatedEvent, (_, _) => vector.Source = Icon(alternate = !alternate));
        right.AddChild(editIcon);

        _themeLabel = Label("Appearance: light outline");
        Put(board, _themeLabel, 4, 0);
        Put(board, Label("Tab moves focus. Escape dismisses a dropdown."), 4, 4);
        Styling.SetTheme(Root, _light);
        Editor.TextChanged += (_, _) => StateChanged?.Invoke();
        Editor.SelectionChanged += (_, _) => StateChanged?.Invoke();
        Number.ValueChanged += (_, _) => StateChanged?.Invoke();
        List.SelectionChanged += (_, _) => StateChanged?.Invoke();
        Combo.SelectionChanged += (_, _) => StateChanged?.Invoke();
        Combo.DropDownChanged += (_, _) => StateChanged?.Invoke();
        Scroller.ScrollChanged += (_, _) => StateChanged?.Invoke();
    }

    internal string VerificationState =>
        $"theme={(_secondTheme ? 2 : 1)} action={_activations} text={Editor.Text.Replace(' ', '_')} " +
        $"selection={Editor.Selection.Range.Length} focus={(Root.Tree is { } tree ? PD.Input.InputManager.GetForTree(tree)?.FocusedVisual is Control control ? control.GetAccessibility().Name?.Replace(' ', '_') : "-" : "-")} " +
        $"list={List.SelectedIndex} combo={Combo.SelectedIndex}/{(Combo.IsDropDownOpen ? 1 : 0)} " +
        FormattableString.Invariant($"slider={Slider.Value} number={Number.Value} scroll={Scroller.Metrics.Offset.Y}");

    internal void SwitchTheme()
    {
        _secondTheme = !_secondTheme;
        Styling.SetTheme(Root, _secondTheme ? _contrast : _light);
        _themeLabel.Text = _secondTheme ? "Appearance: graphite accent" : "Appearance: light outline";
        StateChanged?.Invoke();
    }

    internal string VerificationPositions(VisualSnapshot? snapshot)
    {
        if (snapshot is null) { return ""; }
        return " points=" + string.Join('|', new[]
        {
            Point(ActionButton), Point(Editor), Point(Number, 0.35), Point(Slider, 0.2), Point(Slider, 0.85),
            Point(List), Point(Scroller), Point(Combo), Point(ThemeButton)
        });

        string Point(Visual visual, double fraction = 0.5)
        {
            if (!snapshot.TryGetPlacement(visual, out VisualPlacement placement)) { return "0,0"; }
            Point2D local = new(placement.LocalBounds.Width * fraction, placement.LocalBounds.Height / 2);
            Point2D point = placement.LocalToViewport.Transform(local);
            return FormattableString.Invariant($"{point.X:0},{point.Y:0}");
        }
    }

    internal static ControlTheme CreateTheme(bool dark)
    {
        var page = Brush(dark ? 33 : 241, dark ? 38 : 243, dark ? 45 : 245);
        var ink = Brush(dark ? 234 : 33, dark ? 237 : 47, dark ? 240 : 58);
        var focus = Brush(dark ? 123 : 31, dark ? 210 : 95, dark ? 234 : 142);
        var line = Brush(dark ? 99 : 157, dark ? 114 : 168, dark ? 129 : 177);
        var solid = Brush(dark ? 47 : 254, dark ? 54 : 254, dark ? 64 : 254);
        var hover = Brush(dark ? 62 : 222, dark ? 77 : 236, dark ? 93 : 246);
        var pressed = Brush(dark ? 55 : 184, dark ? 99 : 212, dark ? 117 : 231);
        var muted = Brush(dark ? 127 : 99, dark ? 139 : 110, dark ? 147 : 120);
        var selection = Brush(dark ? 57 : 202, dark ? 83 : 225, dark ? 105 : 242);
        DrawingBrush surface = dark ? new LinearGradientBrush(new(0, 0), new(0, 41),
            [new(0, new(67, 78, 94)), new(1, new(45, 51, 60))]) : solid;
        var custom = new ControlTemplate(_ => new CurveButtonAppearance(dark, line, focus));
        var resources = ResourceDictionary.Empty.With(SurfaceKey, surface);
        return new(resources, new StyleSheet(
            Rule<Control>(Set(Control.ForegroundProperty, ink), Set(Control.IndicatorBrushProperty, focus)),
            Rule<ControlRoot>(Set(Control.BackgroundProperty, page)),
            Rule<Separator>(Set(Control.ForegroundProperty, line)),
            Rule<ButtonBase>(StyleSetter.FromResource(Control.BackgroundProperty, SurfaceKey),
                Set(Control.BorderBrushProperty, line), Set(Control.BorderThicknessProperty, 1d),
                Set(Control.FocusBrushProperty, focus), Set(Control.FocusThicknessProperty, 2d),
                Set(LayoutElement.PaddingProperty, new Thickness(3))),
            State<ButtonBase>(StyleStates.Hovered, Set(Control.BackgroundProperty, hover)),
            State<ButtonBase>(StyleStates.Pressed, Set(Control.BackgroundProperty, pressed)),
            State<Control>(StyleStates.Disabled, Set(Control.ForegroundProperty, muted), Set(Control.IndicatorBrushProperty, muted)),
            Class<Button>("curve-chrome", Set(Control.TemplateProperty, custom)),
            Rule<TextBox>(Set(Control.BackgroundProperty, solid), Set(Control.BorderBrushProperty, line),
                Set(Control.BorderThicknessProperty, 1d), Set(Control.FocusBrushProperty, focus),
                Set(Control.FocusThicknessProperty, 2d), Set(LayoutElement.PaddingProperty, new Thickness(6, 3, 6, 3)),
                Set(TextBox.CaretBrushProperty, focus), Set(TextBox.SelectionBrushProperty, selection)),
            Rule<Slider>(Set(Slider.TrackBrushProperty, line), Set(Slider.ThumbBrushProperty, focus),
                Set(Control.FocusThicknessProperty, 2d), Set(Control.FocusBrushProperty, focus)),
            Rule<ProgressBar>(Set(Control.BackgroundProperty, line)),
            Rule<ScrollBar>(Set(ScrollBar.TrackBrushProperty, line), Set(ScrollBar.ThumbBrushProperty, focus),
                Set(Control.FocusThicknessProperty, 2d), Set(Control.FocusBrushProperty, focus)),
            Rule<ScrollViewer>(Set(Control.BackgroundProperty, solid), Set(Control.BorderThicknessProperty, 1d),
                Set(Control.BorderBrushProperty, line), Set(Control.FocusBrushProperty, focus),
                Set(Control.FocusThicknessProperty, 2d), Set(LayoutElement.PaddingProperty, new Thickness(4))),
            Rule<ItemsControl>(Set(Control.BackgroundProperty, solid), Set(Control.BorderThicknessProperty, 1d),
                Set(Control.BorderBrushProperty, line), Set(Control.FocusBrushProperty, focus),
                Set(Control.FocusThicknessProperty, 2d), Set(ItemsControl.SelectionBrushProperty, selection),
                Set(ItemsControl.ActiveItemBrushProperty, hover))));
    }

    private static T LabelText<T>(T block, string name) where T : ButtonBase
    {
        block.Content = Label(name);
        return block;
    }

    private static Button MakeButton(string name, double height)
    {
        var button = LabelText(new Button { Height = height }, name);
        if (name == "Run command") { Styling.SetClasses(button, ["curve-chrome"]); }
        return button;
    }

    private static TextBlock Label(string text, TextFormat? format = null) =>
        new() { Text = text, TextFormat = format, VerticalAlignment = LayoutAlignment.Center };
    private static GridTrack Star() => new(GridUnit.Star, 1);
    private static GridTrack Fixed(double width) => new(GridUnit.Fixed, width);
    private static SolidBrush Brush(int r, int g, int b) => new(new((byte)r, (byte)g, (byte)b));
    private static StyleSetter Set<T>(Property<T> property, T value) => StyleSetter.Value(property, value);
    private static Style Rule<T>(params StyleSetter[] setters) where T : Visual => new(new(typeof(T)), setters);
    private static Style State<T>(StyleStates state, params StyleSetter[] setters) where T : Visual =>
        new(new(typeof(T), requiredStates: state), setters);
    private static Style Class<T>(string @class, params StyleSetter[] setters) where T : Visual =>
        new(new(typeof(T), @class), setters);

    private static void Put(GridPanel grid, LayoutElement element, int row, int column)
    {
        GridPanel.SetRow(element, row);
        GridPanel.SetColumn(element, column);
        grid.AddChild(element);
    }

    private static FontFace Load(AssetServices assets, string name)
    {
        using Stream stream = typeof(Gallery).Assembly.GetManifestResourceStream($"ProjectPD.Fonts.{name}.ttf")!;
        return assets.Fonts.Load(stream);
    }

    private static VectorAsset Icon(bool edited)
    {
        string curve = edited ? "M4 46 C16 50 23 4 46 21" : "M4 46 C12 4 31 36 46 8";
        string svg = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 50 52'><path d='{curve}' fill='none' stroke='#4695ae' stroke-width='4'/></svg>";
        return SvgAssetCodec.Import(Encoding.UTF8.GetBytes(svg));
    }

    private sealed class ActionCommand(Action invoke) : IControlCommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => invoke();
    }

    private sealed class CurveButtonAppearance(bool dark, DrawingBrush outline, DrawingBrush focus) : ControlAppearance
    {
        public override Thickness GetContentInsets(Control owner) => new(8, 3, 10, 4);

        public override void DrawBackground(DrawingContext context, Control owner, Rect2D bounds, Rect2D contentBounds)
        {
            if (bounds.Width < 16 || bounds.Height < 10) { return; }
            AnalysisShape(context, owner, bounds);
        }

        private void AnalysisShape(DrawingContext context, Control owner, Rect2D bounds)
        {
            double x = bounds.X + 2, y = bounds.Y + 2, w = bounds.Right - 2, h = bounds.Bottom - 2;
            var path = new Path2D([new(new(x, y), [new LinePathSegment2D(new(w - (dark ? 9 : 4), y)),
                new CubicBezierSegment2D(new(w, y), new(w - 5, y + 7), new(w, y + 8)),
                new LinePathSegment2D(new(w, h)), new LinePathSegment2D(new(x, h))], true)]);
            if (owner.Background is { } fill) { context.FillPath(path, fill); }
            context.StrokePath(path, owner.IsFocused ? focus : outline, new(owner.IsFocused ? 2 : 1));
        }
    }

    private sealed class CurveControl : Control
    {
        private static readonly Path2D Curve = new([new(new(0, 42), [new CurvePathSegment2D(new SplineCurve2D(
            new SplineDefinition(3, [0, 0, 0, 0, 0.55, 1, 1, 1, 1], [1, 1, 0.85, 1.45, 1]),
            [new(0, 42), new(24, 5), new(55, 72), new(75, 6), new(105, 32)]))])]);
        protected override Size2D MeasureContent(LayoutConstraint available) => new(105, 72);

        protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
        {
            if (IndicatorBrush is not { } brush || bounds.Width == 0 || bounds.Height == 0) { return; }
            context.PushClip(bounds);
            context.PushTransform(Affine2D.CreateScale(bounds.Width / 110, bounds.Height / 76)
                .Then(Affine2D.CreateTranslation(bounds.X + 1, bounds.Y + 2)));
            context.StrokePath(Curve, brush, new(1.4));
            context.Pop();
            context.Pop();
        }
    }
}
