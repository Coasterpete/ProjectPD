using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using PD.Controls;
using PD.Rendering;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private bool GridDark => _customAppearance is { } theme ? theme.Base != "Light" : _dark;
    private static string GridTitle(GridSpace space) => space == GridSpace.Artboard ? "Artboard and Grid" : space + " Editor";
    private GridPreferences GridValue(GridSpace space) => _settings.Get(GridPreferences.Setting(space));

    private void ApplyArtboard(GridPreferences value)
    {
        _gridButton.Content = value.Visible ? "Grid ✓" : "Grid –";
        _snapButton.Content = value.Snap ? "Snap ✓" : "Snap –";
        _surface.ArtboardGrid = value.Appearance(GridDark, value);
        _surface.InteractionOptions = _surface.InteractionOptions with
        {
            VerticalSpacing = value.SnapY, Origin = new(value.OriginX, value.OriginY),
            AttractionPixels = value.Radius, Direction = value.Direction
        };
        _surface.Options = _surface.Options with { ShowGrid = value.Visible, SnapToGrid = value.Snap,
            SnapToAlignment = value.Snap && value.Landmarks, AlignmentThresholdPixels = value.Radius, GridSpacing = value.SnapX };
    }

    private void SaveGrid(GridSpace space, GridPreferences value)
    {
        var setting = GridPreferences.Setting(space);
        var before = GridValue(space);
        _settings.Set(setting, value);
        try
        {
            _settings.Save();
            if (_settings.ReadOnly) { throw new IOException("Designer settings are read-only."); }
        }
        catch { _settings.Set(setting, before); throw; }
    }

    private void ToggleGrid(GridSpace space, bool snap, Action<GridPreferences>? preview = null)
    {
        var value = GridValue(space);
        value = snap ? value with { Snap = !value.Snap } : value with { Visible = !value.Visible };
        try
        {
            SaveGrid(space, value);
            (preview ?? ApplyArtboard)(value);
            Report($"{GridTitle(space)}   Grid {(value.Visible ? "on" : "off")}   Snap {(value.Snap ? "on" : "off")}");
        }
        catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
    }

    private Task GridDialog(GridSpace space, Action<GridPreferences>? preview = null) =>
        Preferences(GridTitle(space), space, preview);

    private Action GridPage(Window dialog, StackPanel panel, GridSpace space, Action<GridPreferences>? preview)
    {
        var original = GridValue(space);
        bool plot = space is GridSpace.Graph or GridSpace.Timeline;
        if (space == GridSpace.Artboard) { preview = ApplyArtboard; }
        var sample = new GridLayer { Height = 84 };
        PdControl? plotSample = space switch
        {
            GridSpace.Graph => new GraphEditor { Viewport = new(new(-2, 8), new(-1, 1)) },
            GridSpace.Timeline => new TimelineEditor { Viewport = new(new(-1, 4), new(-1, 1)) },
            _ => null
        };
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 14 };
        var first = new StackPanel { Spacing = 5 };
        var second = new StackPanel { Spacing = 5 };
        Add(fields, first, 0, 0);
        Add(fields, second, 1, 0);
        var column = first;
        var feedback = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var buttons = new WrapPanel { ItemSpacing = 8 };
        var readers = new List<Func<GridPreferences, GridPreferences>>();
        GridPreferences draft = original;
        bool loading = false;
        var apply = new Button { Content = "Apply" };
        apply.Click += (_, _) => Commit();
        buttons.Children.Add(apply);
        buttons.Children.Add(ActionButton("Restore defaults", () => Build(GridPreferences.Setting(space).Default)));
        buttons.Children.Add(DialogCommand(dialog, "dialog.cancel", "Cancel", dialog.Close));
        sample.Background = _palette[space == GridSpace.Artboard ? "Artboard" : "VectorBackground"];
        if (plotSample != null)
        {
            ConfigurePlot(plotSample);
            plotSample.Height = 155;
            panel.Children.Add(plotSample);
        }
        else { panel.Children.Add(sample); }
        panel.Children.Add(buttons);
        panel.Children.Add(feedback);
        panel.Children.Add(new ScrollViewer { Content = fields, MaxHeight = 430 });
        Build(original);
        return () => { loading = true; preview?.Invoke(GridValue(space)); };

        void Commit()
        {
            RefreshDraft();
            if (!apply.IsEnabled) { return; }
            try { SaveGrid(space, draft); dialog.Close(); }
            catch (Exception error) when (Recoverable(error)) { feedback.Text = error.Message; }
        }

        void RefreshDraft()
        {
            if (loading) { return; }
            try
            {
                var value = readers.Aggregate(draft, (current, read) => read(current));
                if (!value.Valid) { throw new FormatException("Check the color, positive intervals, opacity (0–1), subdivisions (1–64) and precision (1–17)."); }
                var grid = value.Appearance(GridDark, GridValue(GridSpace.Artboard));
                if (plotSample != null) { ApplyPlotGrid(plotSample, value); }
                else { sample.GridAppearance = grid with { Pattern = value.Visible ? grid.Pattern : GridPattern.None }; }
                preview?.Invoke(value);
                draft = value;
                apply.IsEnabled = true;
                feedback.Text = plot ? "Wheel to zoom the sample • Middle-drag to pan" : "";
            }
            catch (Exception error) when (error is FormatException or ArgumentException or OverflowException)
            {
                feedback.Text = error.Message;
                apply.IsEnabled = false;
            }
        }

        void Row(string label, Control control)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,132") };
            Avalonia.Automation.AutomationProperties.SetName(control, label);
            Add(row, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap }, 0, 0);
            Add(row, control, 1, 0);
            column.Children.Add(row);
        }

        void Check(string label, bool initial, Func<GridPreferences, bool, GridPreferences> update)
        {
            var box = new CheckBox { Content = label, IsChecked = initial };
            column.Children.Add(box);
            readers.Add(p => update(p, box.IsChecked == true));
            box.IsCheckedChanged += (_, _) => RefreshDraft();
        }

        void Choice<T>(string label, T initial, T[] choices, Func<GridPreferences, T, GridPreferences> update) where T : struct
        {
            var box = new ComboBox { ItemsSource = choices, SelectedItem = initial, HorizontalAlignment = HorizontalAlignment.Stretch };
            Row(label, box);
            readers.Add(p => update(p, box.SelectedItem is T selected ? selected : initial));
            box.SelectionChanged += (_, _) => RefreshDraft();
        }

        void Field(string label, object initial, Func<GridPreferences, string, GridPreferences> update)
        {
            var box = new TextBox { Text = Convert.ToString(initial, CultureInfo.CurrentCulture) };
            Row(label, label.StartsWith("Color") ? ColorField(box, false) : box);
            readers.Add(p => update(p, box.Text ?? ""));
            box.TextChanged += (_, _) => RefreshDraft();
        }

        static double Number(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.CurrentCulture);
        void Build(GridPreferences v)
        {
            loading = true;
            draft = v;
            readers.Clear();
            first.Children.Clear();
            second.Children.Clear();
            column = first;
            column.Children.Add(Heading("Appearance"));
            Check("Show grid", v.Visible, (p, x) => p with { Visible = x });
            if (space != GridSpace.Artboard)
            {
                Check("Use shared artboard appearance", v.Shared, (p, x) => p with { Shared = x });
            }
            Choice("Local pattern", v.Pattern, [GridPattern.Lines, GridPattern.Dots, GridPattern.Crosses], (p, x) => p with { Pattern = x });
            Field("Color #RRGGBB (blank follows theme)", v.ColorHex, (p, x) => p with { ColorHex = x.Trim() });
            Field("Opacity (0–1)", v.Opacity, (p, x) => p with { Opacity = Number(x) });
            Field("Dot diameter", v.Dot, (p, x) => p with { Dot = Number(x) });
            Field("Line thickness", v.Stroke, (p, x) => p with { Stroke = Number(x) });
            Field("Minimum spacing (physical px)", v.Minimum, (p, x) => p with { Minimum = Number(x) });
            column.Children.Add(Heading("Snapping and movement"));
            Check("Enable snapping • hold Shift to bypass", v.Snap, (p, x) => p with { Snap = x });
            Check(space == GridSpace.Artboard ? "Align edges and centers" : "Include landmarks and zero", v.Landmarks, (p, x) => p with { Landmarks = x });
            Field("Attraction (physical px)", v.Radius, (p, x) => p with { Radius = Number(x) });
            Choice("Drag direction", v.Direction, Enum.GetValues<DragDirection>(), (p, x) => p with { Direction = x });
            if (space == GridSpace.Timeline)
            {
                Field("Frames per time unit (0 uses X step)", v.Frames, (p, x) => p with { Frames = Number(x) });
            }
            if (plot)
            {
                Check("Show labels", v.Labels, (p, x) => p with { Labels = x });
                Check("Show tick marks", v.Ticks, (p, x) => p with { Ticks = x });
                Check("Highlight zero axes", v.Zero, (p, x) => p with { Zero = x });
            }
            column = second;
            foreach (bool h in new[] { true, false })
            {
                column.Children.Add(Heading(h ? "Horizontal • X" : "Vertical • Y"));
                if (plot)
                {
                    Check("Automatic interval", h ? v.AutoX : v.AutoY, (p, x) => h ? p with { AutoX = x } : p with { AutoY = x });
                    Field("Axis label", h ? v.TitleX : v.TitleY, (p, x) => h ? p with { TitleX = x } : p with { TitleY = x });
                    Field("Unit", h ? v.UnitX : v.UnitY, (p, x) => h ? p with { UnitX = x } : p with { UnitY = x });
                    Field("Significant digits", h ? v.PrecisionX : v.PrecisionY, (p, x) => h ? p with { PrecisionX = int.Parse(x) } : p with { PrecisionY = int.Parse(x) });
                }
                Field("Origin", h ? v.OriginX : v.OriginY, (p, x) => h ? p with { OriginX = Number(x) } : p with { OriginY = Number(x) });
                Field("Base spacing", h ? v.X : v.Y, (p, x) => h ? p with { X = Number(x) } : p with { Y = Number(x) });
                Field("Major every (1–256)", h ? v.MajorX : v.MajorY, (p, x) => h ? p with { MajorX = int.Parse(x) } : p with { MajorY = int.Parse(x) });
                Field("Subdivisions (1–64)", h ? v.MinorX : v.MinorY, (p, x) => h ? p with { MinorX = int.Parse(x) } : p with { MinorY = int.Parse(x) });
                Field("Snap step", h ? v.SnapX : v.SnapY, (p, x) => h ? p with { SnapX = Number(x) } : p with { SnapY = Number(x) });
            }
            loading = false;
            RefreshDraft();
        }
    }
}
