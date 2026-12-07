using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PD.Controls;

/// <summary>A labeled row of a <see cref="PropertyGrid"/>.</summary>
public sealed record PropertyGridRow(string Id, string Label, string Value);

/// <summary>A read-only two-column list of labeled values, such as the inspected state of an application object.</summary>
public sealed class PropertyGrid : UserControl
{
    public static readonly StyledProperty<ImmutableArray<PropertyGridRow>> RowsProperty =
        AvaloniaProperty.Register<PropertyGrid, ImmutableArray<PropertyGridRow>>(nameof(Rows), [],
            validate: rows => !rows.IsDefault && rows.All(row => row is not null));

    private readonly Grid _table = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(4) };

    public PropertyGrid() => Content = new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

    public ImmutableArray<PropertyGridRow> Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != RowsProperty) { return; }
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        int index = 0;
        foreach (var row in Rows)
        {
            _table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = row.Label, Margin = new Thickness(0, 2, 12, 2), Opacity = .75, VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { Text = row.Value, Margin = new Thickness(0, 2), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(label, index);
            Grid.SetRow(value, index);
            Grid.SetColumn(value, 1);
            _table.Children.Add(label);
            _table.Children.Add(value);
            index++;
        }
    }
}
