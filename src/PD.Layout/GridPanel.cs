using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;

namespace PD.Layout;

public enum GridUnit { Auto, Fixed, Star }

public readonly record struct GridTrack
{
    public GridTrack(GridUnit unit, double value, double min = 0, double? max = null)
    {
        if (!Enum.IsDefined(unit)) { throw new ArgumentOutOfRangeException(nameof(unit)); }
        if (!LayoutMath.Extent(value) || (unit == GridUnit.Star && value == 0) ||
            (unit == GridUnit.Auto && value != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
        if (!LayoutMath.Extent(min)) { throw new ArgumentOutOfRangeException(nameof(min)); }
        if (!LayoutMath.OptionalExtent(max) || max < min) { throw new ArgumentOutOfRangeException(nameof(max)); }

        Unit = unit;
        Value = value;
        Min = min;
        Max = max;
    }

    public GridUnit Unit { get; }
    public double Value { get; }
    public double Min { get; }
    public double? Max { get; }
}

public sealed class GridPanel : LayoutElement
{
    private const int MaximumSizingRounds = 8;
    private static readonly ImmutableArray<GridTrack> DefaultTracks = [new(GridUnit.Star, 1)];

    public static readonly Property<ImmutableArray<GridTrack>> RowsProperty = Property<ImmutableArray<GridTrack>>
        .Register<GridPanel>(nameof(Rows), new([], PropertyEffects.Measure, value => !value.IsDefault));
    public static readonly Property<ImmutableArray<GridTrack>> ColumnsProperty = Property<ImmutableArray<GridTrack>>
        .Register<GridPanel>(nameof(Columns), new([], PropertyEffects.Measure, value => !value.IsDefault));
    public static readonly Property<int> RowProperty = Property<int>.RegisterAttached<GridPanel, LayoutElement>(
        "Row", new(0, PropertyEffects.Measure, value => value >= 0));
    public static readonly Property<int> ColumnProperty = Property<int>.RegisterAttached<GridPanel, LayoutElement>(
        "Column", new(0, PropertyEffects.Measure, value => value >= 0));

    public GridPanel() { }

    public ImmutableArray<GridTrack> Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public ImmutableArray<GridTrack> Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }

    public static int GetRow(LayoutElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        return child.GetValue(RowProperty);
    }

    public static void SetRow(LayoutElement child, int value)
    {
        ArgumentNullException.ThrowIfNull(child);
        child.SetValue(RowProperty, value);
    }

    public static int GetColumn(LayoutElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        return child.GetValue(ColumnProperty);
    }

    public static void SetColumn(LayoutElement child, int value)
    {
        ArgumentNullException.ThrowIfNull(child);
        child.SetValue(ColumnProperty, value);
    }

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        ImmutableArray<GridTrack> columns = EffectiveTracks(Columns);
        ImmutableArray<GridTrack> rows = EffectiveTracks(Rows);
        List<Cell> cells = GetCells(columns.Length, rows.Length);
        var widthDemand = new double[columns.Length];
        var heightDemand = new double[rows.Length];
        double[] widths = ResolveTracks(columns, widthDemand, available.Width);
        double[] heights = ResolveTracks(rows, heightDemand, available.Height);

        for (int round = 0; round < MaximumSizingRounds; round++)
        {
            Array.Clear(widthDemand);
            Array.Clear(heightDemand);
            foreach (Cell cell in cells)
            {
                Size2D desired = MeasureChild(cell.Child, new(
                    CellConstraint(columns[cell.Column], widths[cell.Column], available.Width),
                    CellConstraint(rows[cell.Row], heights[cell.Row], available.Height)));
                Accumulate(cell, desired, widthDemand, heightDemand);
            }

            double[] nextWidths = ResolveTracks(columns, widthDemand, available.Width);
            double[] nextHeights = ResolveTracks(rows, heightDemand, available.Height);
            if (widths.AsSpan().SequenceEqual(nextWidths) && heights.AsSpan().SequenceEqual(nextHeights))
            {
                return new(DesiredLength(columns, widths, widthDemand, available.Width),
                    DesiredLength(rows, heights, heightDemand, available.Height));
            }
            widths = nextWidths;
            heights = nextHeights;
        }

        throw new InvalidOperationException("Grid tracks did not converge after eight sizing rounds.");
    }

    protected override void ArrangeOverride(Rect2D contentBounds)
    {
        ImmutableArray<GridTrack> columns = EffectiveTracks(Columns);
        ImmutableArray<GridTrack> rows = EffectiveTracks(Rows);
        List<Cell> cells = GetCells(columns.Length, rows.Length);
        var widthDemand = new double[columns.Length];
        var heightDemand = new double[rows.Length];
        foreach (Cell cell in cells)
        {
            Accumulate(cell, GetChildDesiredSize(cell.Child), widthDemand, heightDemand);
        }

        double[] widths = ResolveTracks(columns, widthDemand, contentBounds.Width);
        double[] heights = ResolveTracks(rows, heightDemand, contentBounds.Height);
        double[] offsetsX = Offsets(widths, contentBounds.X);
        double[] offsetsY = Offsets(heights, contentBounds.Y);
        foreach (Cell cell in cells)
        {
            ArrangeChild(cell.Child, new(offsetsX[cell.Column], offsetsY[cell.Row],
                widths[cell.Column], heights[cell.Row]));
        }
    }

    private List<Cell> GetCells(int columns, int rows)
    {
        List<Cell> cells = [];
        foreach (Visual visual in ChildNodes)
        {
            if (visual is LayoutElement child && child.Visibility != Visibility.Collapsed)
            {
                cells.Add(new(child, Math.Min(GetColumn(child), columns - 1), Math.Min(GetRow(child), rows - 1)));
            }
        }
        return cells;
    }

    private static ImmutableArray<GridTrack> EffectiveTracks(ImmutableArray<GridTrack> tracks) =>
        tracks.IsEmpty ? DefaultTracks : tracks;

    private static double? CellConstraint(GridTrack track, double resolved, double? available) => track.Unit switch
    {
        GridUnit.Fixed => resolved,
        GridUnit.Star when available.HasValue => resolved,
        _ => null
    };

    private static void Accumulate(Cell cell, Size2D size, double[] widths, double[] heights)
    {
        widths[cell.Column] = Math.Max(widths[cell.Column], size.Width);
        heights[cell.Row] = Math.Max(heights[cell.Row], size.Height);
    }

    private static double DesiredLength(ImmutableArray<GridTrack> tracks, double[] sizes, double[] demand,
        double? available)
    {
        double length = 0;
        for (int index = 0; index < tracks.Length; index++)
        {
            GridTrack track = tracks[index];
            double size = track.Unit == GridUnit.Star && available.HasValue
                ? LayoutMath.Clamp(demand[index], track.Min, sizes[index]) : sizes[index];
            length = LayoutMath.Add(length, size);
        }
        return length;
    }

    private static double[] ResolveTracks(ImmutableArray<GridTrack> tracks, double[] demand, double? available)
    {
        var sizes = new double[tracks.Length];
        List<int> stars = [];
        double occupied = 0;
        for (int index = 0; index < tracks.Length; index++)
        {
            GridTrack track = tracks[index];
            if (track.Unit == GridUnit.Star && available.HasValue)
            {
                sizes[index] = track.Min;
                stars.Add(index);
                continue;
            }

            sizes[index] = LayoutMath.Clamp(track.Unit == GridUnit.Fixed ? track.Value : demand[index],
                track.Min, track.Max);
            occupied = LayoutMath.Add(occupied, sizes[index]);
        }

        if (available is double limit && stars.Count > 0)
        {
            DistributeStars(tracks, stars, sizes, LayoutMath.Remaining(limit, occupied));
        }
        return sizes;
    }

    private static void DistributeStars(ImmutableArray<GridTrack> tracks, List<int> active, double[] sizes,
        double available)
    {
        double minimum = 0;
        foreach (int index in active) { minimum = LayoutMath.Add(minimum, tracks[index].Min); }
        if (minimum >= available) { return; }

        while (active.Count > 0)
        {
            double largest = 0;
            foreach (int index in active) { largest = Math.Max(largest, tracks[index].Value); }
            double weights = 0;
            foreach (int index in active) { weights += tracks[index].Value / largest; }

            double total = 0;
            foreach (int index in active)
            {
                GridTrack track = tracks[index];
                double share = Share(available, track, largest, weights);
                sizes[index] = LayoutMath.Clamp(share, track.Min, track.Max);
                // A sum above binary64 still means that the clamped allocation exceeds the budget.
                total += sizes[index];
            }

            bool freezeMinimums = total > available;
            if (total == available) { return; }

            int write = 0;
            double retained = 0;
            for (int read = 0; read < active.Count; read++)
            {
                int index = active[read];
                GridTrack track = tracks[index];
                double share = Share(available, track, largest, weights);
                bool pin = freezeMinimums ? share < track.Min : share > track.Max;
                if (pin) { retained = LayoutMath.Add(retained, sizes[index]); }
                else { active[write++] = index; }
            }
            if (write == active.Count) { return; }

            active.RemoveRange(write, active.Count - write);
            available = LayoutMath.Remaining(available, retained);
        }
    }

    private static double Share(double available, GridTrack track, double largest, double totalWeight)
    {
        double ratio = track.Value / largest;
        if (ratio >= 2.2250738585072014e-308 || available == 0)
        {
            return (available * ratio) / totalWeight;
        }

        // Keep a tiny weight representable when the remaining space is large.
        int weightExponent = Math.ILogB(track.Value);
        int availableExponent = Math.ILogB(available);
        int largestExponent = Math.ILogB(largest);
        double scaled = Math.ScaleB(track.Value, -weightExponent) *
            Math.ScaleB(available, -availableExponent) / Math.ScaleB(largest, -largestExponent) / totalWeight;
        return Math.ScaleB(scaled, weightExponent + availableExponent - largestExponent);
    }


    private static double[] Offsets(double[] sizes, double origin)
    {
        var offsets = new double[sizes.Length];
        for (int index = 0; index < sizes.Length; index++)
        {
            offsets[index] = origin;
            origin = LayoutMath.Add(origin, sizes[index]);
        }
        return offsets;
    }

    private readonly record struct Cell(LayoutElement Child, int Column, int Row);
}
