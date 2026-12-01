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

public readonly record struct GridTrackLayout(
    Rect2D ContentBounds, ImmutableArray<double> RowHeights, ImmutableArray<double> ColumnWidths);

public sealed class GridPanel : LayoutElement
{
    private const int MaximumSizingRounds = 8;
    private static readonly ImmutableArray<GridTrack> DefaultTracks = [new(GridUnit.Star, 1)];
    private TrackFrame? _trackFrame;
    internal bool TrackRecordingEnabled { get; private set; }

    internal void EnableTrackRecording()
    {
        if (TrackRecordingEnabled) { return; }
        TrackRecordingEnabled = true;
        InvalidateArrange();
    }

    private bool _captureTrackLayout;

    public bool CaptureTrackLayout
    {
        get { VerifyAccess(); return _captureTrackLayout; }
        set
        {
            VerifyAccess();
            VerifyMutationAllowed();
            if (_captureTrackLayout == value) { return; }
            _captureTrackLayout = value;
            InvalidateArrange();
        }
    }

    public bool TryGetTrackLayout(VisualSnapshot snapshot, out GridTrackLayout layout)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        VerifyAccess();
        if (_captureTrackLayout && Tree is { } tree && snapshot.IsCurrentInputPath(this, tree) &&
            snapshot.Find(this)?.InteractionState is TrackFrame { Layout: { } captured } frame &&
            frame.Rows == Rows && frame.Columns == Columns)
        {
            layout = captured;
            return true;
        }

        layout = default;
        return false;
    }

    internal sealed record TrackFrame(ImmutableArray<GridTrack> Rows, ImmutableArray<GridTrack> Columns,
        double[] Heights, double[] Widths, GridTrackLayout? Layout);

    internal override object? CaptureInteractionState() => _trackFrame;

    public static readonly Property<ImmutableArray<GridTrack>> RowsProperty = Property<ImmutableArray<GridTrack>>
        .Register<GridPanel>(nameof(Rows), new([], PropertyEffects.Measure, value => !value.IsDefault));
    public static readonly Property<ImmutableArray<GridTrack>> ColumnsProperty = Property<ImmutableArray<GridTrack>>
        .Register<GridPanel>(nameof(Columns), new([], PropertyEffects.Measure, value => !value.IsDefault));
    public static readonly Property<int> RowProperty = Property<int>.RegisterAttached<GridPanel, LayoutElement>(
        "Row", new(0, PropertyEffects.Measure, value => value >= 0));
    public static readonly Property<int> ColumnProperty = Property<int>.RegisterAttached<GridPanel, LayoutElement>(
        "Column", new(0, PropertyEffects.Measure, value => value >= 0));

    public static readonly Property<int> RowSpanProperty = Property<int>.RegisterAttached<GridPanel, LayoutElement>(
        "RowSpan", new(1, PropertyEffects.Measure, value => value > 0));
    public static readonly Property<int> ColumnSpanProperty = Property<int>.RegisterAttached<GridPanel, LayoutElement>(
        "ColumnSpan", new(1, PropertyEffects.Measure, value => value > 0));

    public GridPanel() { }

    public static int GetRowSpan(LayoutElement child) =>
        (child ?? throw new ArgumentNullException(nameof(child))).GetValue(RowSpanProperty);
    public static void SetRowSpan(LayoutElement child, int value) =>
        (child ?? throw new ArgumentNullException(nameof(child))).SetValue(RowSpanProperty, value);
    public static int GetColumnSpan(LayoutElement child) =>
        (child ?? throw new ArgumentNullException(nameof(child))).GetValue(ColumnSpanProperty);
    public static void SetColumnSpan(LayoutElement child, int value) =>
        (child ?? throw new ArgumentNullException(nameof(child))).SetValue(ColumnSpanProperty, value);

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
                    CellConstraint(columns, widths, cell.Column, cell.ColumnSpan, available.Width),
                    CellConstraint(rows, heights, cell.Row, cell.RowSpan, available.Height)));
                Accumulate(cell, desired, columns, rows, widthDemand, heightDemand);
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
            Accumulate(cell, GetChildDesiredSize(cell.Child), columns, rows, widthDemand, heightDemand);
        }

        double[] widths = ResolveTracks(columns, widthDemand, contentBounds.Width);
        double[] heights = ResolveTracks(rows, heightDemand, contentBounds.Height);
        if (TrackRecordingEnabled || _captureTrackLayout || _trackFrame is not null)
        {
            _trackFrame = TrackRecordingEnabled || _captureTrackLayout
                ? new(Rows, Columns, heights, widths, _captureTrackLayout
                    ? new GridTrackLayout(contentBounds, [.. heights], [.. widths]) : null)
                : null;
            RefreshArrangedRecording();
        }
        double[] offsetsX = Offsets(widths, contentBounds.X);
        double[] offsetsY = Offsets(heights, contentBounds.Y);
        foreach (Cell cell in cells)
        {
            ArrangeChild(cell.Child, new(offsetsX[cell.Column], offsetsY[cell.Row],
                Sum(widths, cell.Column, cell.ColumnSpan), Sum(heights, cell.Row, cell.RowSpan)));
        }
    }

    private List<Cell> GetCells(int columns, int rows)
    {
        List<Cell> cells = [];
        foreach (Visual visual in ChildNodes)
        {
            if (visual is LayoutElement child && child.Visibility != Visibility.Collapsed)
            {
                int column = Math.Min(GetColumn(child), columns - 1);
                int row = Math.Min(GetRow(child), rows - 1);
                cells.Add(new(child, column, row, Math.Min(GetColumnSpan(child), columns - column),
                    Math.Min(GetRowSpan(child), rows - row)));
            }
        }
        if (cells.Any(cell => cell.ColumnSpan != 1 || cell.RowSpan != 1))
        {
            // Establish single-track demands before allocating a shared deficit.
            cells = cells.OrderBy(cell => (long)cell.ColumnSpan + cell.RowSpan).ToList();
        }
        return cells;
    }

    private static ImmutableArray<GridTrack> EffectiveTracks(ImmutableArray<GridTrack> tracks) =>
        tracks.IsEmpty ? DefaultTracks : tracks;

    private static double? CellConstraint(ImmutableArray<GridTrack> tracks, double[] sizes, int first,
        int count, double? available)
    {
        for (int index = first; index < first + count; index++)
        {
            if (tracks[index].Unit == GridUnit.Auto || (tracks[index].Unit == GridUnit.Star && available is null))
            {
                return null;
            }
        }
        return Sum(sizes, first, count);
    }

    private static double Sum(double[] sizes, int first, int count)
    {
        double amount = 0;
        for (int index = first; index < first + count; index++) { amount = LayoutMath.Add(amount, sizes[index]); }
        return amount;
    }

    private static void Accumulate(Cell cell, Size2D size, ImmutableArray<GridTrack> columns,
        ImmutableArray<GridTrack> rows, double[] widths, double[] heights)
    {
        Demand(columns, widths, cell.Column, cell.ColumnSpan, size.Width);
        Demand(rows, heights, cell.Row, cell.RowSpan, size.Height);
    }

    private static void Demand(ImmutableArray<GridTrack> tracks, double[] demand, int first, int count, double size)
    {
        if (count == 1) { demand[first] = Math.Max(demand[first], size); return; }

        List<int> open = [];
        for (int index = first; index < first + count; index++)
        {
            GridTrack track = tracks[index];
            double extent = track.Unit == GridUnit.Fixed
                ? LayoutMath.Clamp(track.Value, track.Min, track.Max)
                : LayoutMath.Clamp(demand[index], track.Min, track.Max);
            size = LayoutMath.Remaining(size, extent);
            if (track.Unit != GridUnit.Fixed && extent < (track.Max ?? double.MaxValue)) { open.Add(index); }
        }
        while (size > 0 && open.Count > 0)
        {
            double share = size / open.Count;
            double remainder = size;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                int index = open[i];
                GridTrack track = tracks[index];
                double current = LayoutMath.Clamp(demand[index], track.Min, track.Max);
                double growth = Math.Min(share, (track.Max ?? double.MaxValue) - current);
                demand[index] = LayoutMath.Add(current, growth);
                remainder = LayoutMath.Remaining(remainder, demand[index] - current);
                if (growth < share || demand[index] == current) { open.RemoveAt(i); }
            }
            if (remainder >= size) { break; }
            size = remainder;
        }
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

    private readonly record struct Cell(LayoutElement Child, int Column, int Row, int ColumnSpan, int RowSpan);
}
