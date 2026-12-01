using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;

namespace PD.Controls;

public enum GridResizeAxis { Columns, Rows }
public enum SplitPane { None, First, Second }

public readonly record struct SplitDefinition(Orientation Orientation, GridTrack FirstTrack,
    GridTrack SecondTrack, SplitPane CollapsedPane = SplitPane.None);

public sealed class GridSplitter : Control
{
    public static readonly Property<GridResizeAxis> AxisProperty = Property<GridResizeAxis>.Register<GridSplitter>(
        nameof(Axis), new(GridResizeAxis.Columns, PropertyEffects.Measure, Enum.IsDefined));
    public static readonly Property<int> TrackIndexProperty = Property<int>.Register<GridSplitter>(
        nameof(TrackIndex), new(0, validate: value => value >= 0));
    public static readonly Property<double> KeyboardStepProperty = Appearance<GridSplitter, double>(
        nameof(KeyboardStep), 8, PropertyEffects.None, IsPositive);

    private Gesture? _gesture;

    public GridSplitter()
    {
        Focusable = true;
        AccessibleName = "Resize panels";
        Cursor = CursorShape.ResizeHorizontal;
        AddHandler(InputEvents.PointerPressed, Press);
        AddHandler(InputEvents.DragUpdated, (_, e) => Move(e.Position));
        AddHandler(InputEvents.DragCompleted, (_, e) => { Move(e.Position); Finish(commit: true); });
        AddHandler(InputEvents.DragCanceled, (_, _) => Finish(commit: false));
        AddHandler(InputEvents.KeyPressed, KeyPressed);
    }

    public GridResizeAxis Axis { get => GetValue(AxisProperty); set => SetValue(AxisProperty, value); }
    public int TrackIndex { get => GetValue(TrackIndexProperty); set => SetValue(TrackIndexProperty, value); }
    public double KeyboardStep { get => GetValue(KeyboardStepProperty); set => SetValue(KeyboardStepProperty, value); }
    public IEditSink? EditSink { get; set; }
    public event EventHandler? ResizeCommitted;

    internal int FollowingOffset { get; set; } = 1;
    internal Action<ImmutableArray<GridTrack>>? ApplyTracks { get; set; }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Splitter;
    protected override Size2D MeasureContent(LayoutConstraint available) =>
        Axis == GridResizeAxis.Columns ? new(6, 0) : new(0, 6);
    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (IndicatorBrush is { } brush)
        {
            Rect2D grip = new(bounds.X + bounds.Width / 3, bounds.Y + bounds.Height / 3,
                bounds.Width / 3, bounds.Height / 3);
            context.FillRectangle(grip, brush);
        }
    }

    protected override void OnAttachedToTree(VisualTree tree)
    {
        base.OnAttachedToTree(tree);
        if (Parent is GridPanel grid) { grid.EnableTrackRecording(); }
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        try { Finish(commit: false); }
        finally { base.OnDetachedFromTree(tree); }
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AxisProperty)
        {
            Cursor = Axis == GridResizeAxis.Columns ? CursorShape.ResizeHorizontal : CursorShape.ResizeVertical;
        }
        if (change.Property == AxisProperty || change.Property == TrackIndexProperty) { CancelGesture(); }
    }

    private void Press(object? sender, PointerEventArgs e)
    {
        if (_gesture is not null || e.ChangedButton != PointerButton.Primary || Input is not { } input ||
            !TryCreate(e.Snapshot, new(e.Sample.X, e.Sample.Y), e.Sample.Id, out Gesture? gesture)) { return; }
        if (!input.TryBeginDrag(e.Sample.Id, this, e.ChangedButton)) { gesture!.Edit.Dispose(); return; }
        _gesture = gesture;
        _ = TryFocus();
        e.Handled = true;
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (e.Input.LogicalKey == Key.Escape && _gesture is not null)
        {
            CancelGesture();
            e.Handled = true;
            return;
        }
        double step = KeyboardStep * ((e.Input.Modifiers & KeyModifiers.Shift) != 0 ? 4 : 1);
        double? delta = e.Input.LogicalKey switch
        {
            Key.Left when Axis == GridResizeAxis.Columns => -step,
            Key.Right when Axis == GridResizeAxis.Columns => step,
            Key.Up when Axis == GridResizeAxis.Rows => -step,
            Key.Down when Axis == GridResizeAxis.Rows => step,
            Key.Home => double.NegativeInfinity,
            Key.End => double.PositiveInfinity,
            _ => null
        };
        if (delta is not double amount || !TryCreate(Input?.PresentedSnapshot, default, default, out Gesture? gesture))
        {
            return;
        }
        e.Handled = true;
        using var edit = gesture!.Edit;
        Resize(gesture, amount);
        Publish(edit.Commit());
    }

    internal void CancelGesture()
    {
        if (_gesture is not { } gesture) { return; }
        Finish(commit: false);
        _ = Input?.CancelDrag(gesture.Pointer, this);
    }

    private bool TryCreate(VisualSnapshot? snapshot, Point2D viewport, PointerId pointer, out Gesture? gesture)
    {
        gesture = null;
        if (Parent is not GridPanel grid || snapshot?.Find(grid) is not { InteractionState: GridPanel.TrackFrame frame,
            Inverse: { } inverse }) { return false; }
        bool columns = Axis == GridResizeAxis.Columns;
        ImmutableArray<GridTrack> tracks = columns ? frame.Columns : frame.Rows;
        double[] sizes = columns ? frame.Widths : frame.Heights;
        int first = TrackIndex;
        if (first >= tracks.Length - FollowingOffset || tracks != (columns ? grid.Columns : grid.Rows)) { return false; }
        int second = first + FollowingOffset;
        Point2D start = inverse.Transform(viewport);
        ImmutableArray<GridTrack> Read() => columns ? grid.Columns : grid.Rows;
        void Write(ImmutableArray<GridTrack> value)
        {
            if (ApplyTracks is { } apply) { apply(value); }
            else if (columns) { grid.Columns = value; }
            else { grid.Rows = value; }
        }
        var edit = WorkspaceEditing.Begin("Resize panels", tracks, Read, Write, EditSink);
        gesture = new(pointer, inverse, columns, columns ? start.X : start.Y, first, second,
            sizes[first], sizes[second], edit, Read);
        return true;
    }

    private void Move(Point2D viewport)
    {
        if (_gesture is not { } gesture) { return; }
        if (gesture.Read() != gesture.Edit.Current)
        {
            _gesture = null;
            _ = Input?.CancelDrag(gesture.Pointer, this);
            return;
        }
        Point2D local = gesture.Inverse.Transform(viewport);
        Resize(gesture, (gesture.Columns ? local.X : local.Y) - gesture.Start);
    }

    private static void Resize(Gesture gesture, double delta)
    {
        var tracks = gesture.Edit.Original;
        GridTrack a = tracks[gesture.First], b = tracks[gesture.Second];
        double first = gesture.FirstSize, second = gesture.SecondSize;
        double low = Math.Max(a.Min - first, second - (b.Max ?? double.MaxValue));
        double high = Math.Min((a.Max ?? double.MaxValue) - first, second - b.Min);
        if (low > high) { return; }
        double offset = Math.Clamp(delta, low, high);
        if (offset == 0)
        {
            gesture.Edit.Update(tracks);
            return;
        }
        if (a.Unit == GridUnit.Star && b.Unit == GridUnit.Star)
        {
            double total = first + second;
            if (!double.IsFinite(total) || total <= 0) { return; }
            double ratio = Math.Clamp((first + offset) / total, double.Epsilon, 1 - 1e-15);
            double weight = a.Value + b.Value;
            if (!double.IsFinite(weight)) { weight = double.MaxValue; }
            a = new(GridUnit.Star, Math.Max(double.Epsilon, weight * ratio), a.Min, a.Max);
            b = new(GridUnit.Star, Math.Max(double.Epsilon, weight * (1 - ratio)), b.Min, b.Max);
        }
        else
        {
            if (a.Unit != GridUnit.Star) { a = new(GridUnit.Fixed, first + offset, a.Min, a.Max); }
            if (b.Unit != GridUnit.Star) { b = new(GridUnit.Fixed, second - offset, b.Min, b.Max); }
        }
        if (gesture.Edit.Current[gesture.First] != a || gesture.Edit.Current[gesture.Second] != b)
        {
            gesture.Edit.Update(tracks.SetItem(gesture.First, a).SetItem(gesture.Second, b));
        }
    }

    private void Finish(bool commit)
    {
        if (_gesture is not { } gesture) { return; }
        _gesture = null;
        if (gesture.Read() != gesture.Edit.Current) { return; }
        if (commit) { Publish(gesture.Edit.Commit()); }
        else { gesture.Edit.Cancel(); }
    }

    private void Publish(bool changed)
    {
        if (changed && ResizeCommitted is { } handler)
        {
            InteractionDispatch.Current.Enqueue(() => handler(this, EventArgs.Empty));
        }
    }

    private sealed record Gesture(PointerId Pointer, Affine2D Inverse, bool Columns, double Start, int First,
        int Second, double FirstSize, double SecondSize, EditTransaction<ImmutableArray<GridTrack>> Edit,
        Func<ImmutableArray<GridTrack>> Read);
}

public sealed class SplitView : Control
{
    private static readonly GridTrack DefaultTrack = new(GridUnit.Star, 1);
    public static readonly Property<SplitDefinition> DefinitionProperty = Property<SplitDefinition>.Register<SplitView>(
        nameof(Definition), new(new(Orientation.Horizontal, DefaultTrack, DefaultTrack), PropertyEffects.Measure,
            value => Enum.IsDefined(value.Orientation) && Enum.IsDefined(value.CollapsedPane)));
    public static readonly Property<double> SplitterThicknessProperty = Appearance<SplitView, double>(
        nameof(SplitterThickness), 6, PropertyEffects.Measure, IsPositive);

    private readonly GridPanel _grid = new();
    private readonly ContentPresenter _first = new();
    private readonly ContentPresenter _second = new();
    private readonly GridSplitter _splitter = new() { FollowingOffset = 2 };
    private bool _resizing;

    public SplitView()
    {
        ProtectChildren = true;
        _grid.AddChild(_first);
        _grid.AddChild(_splitter);
        _grid.AddChild(_second);
        AddFrameworkChild(_grid);
        _splitter.ApplyTracks = tracks =>
        {
            _resizing = true;
            try
            {
                if (Definition.Orientation == Orientation.Horizontal) { _grid.Columns = tracks; }
                else { _grid.Rows = tracks; }
                Definition = Definition with { FirstTrack = tracks[0], SecondTrack = tracks[2] };
            }
            finally { _resizing = false; }
        };
        UpdateTracks();
    }

    public LayoutElement? FirstContent { get => _first.Content; set => _first.ReplaceSingleChild(value); }
    public LayoutElement? SecondContent { get => _second.Content; set => _second.ReplaceSingleChild(value); }
    public SplitDefinition Definition { get => GetValue(DefinitionProperty); set => SetValue(DefinitionProperty, value); }
    public double SplitterThickness { get => GetValue(SplitterThicknessProperty); set => SetValue(SplitterThicknessProperty, value); }
    public IEditSink? EditSink { get => _splitter.EditSink; set => _splitter.EditSink = value; }
    public event EventHandler<ValueChangedEventArgs<SplitDefinition>>? DefinitionChanged;

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DefinitionProperty || change.Property == SplitterThicknessProperty)
        {
            if (!_resizing) { _splitter.CancelGesture(); }
            UpdateTracks();
        }
        if (change.Property == DefinitionProperty)
        {
            WorkspaceEditing.Notify(DefinitionChanged, this, (SplitDefinition)change.OldValue!, (SplitDefinition)change.NewValue!);
        }
    }

    private void UpdateTracks()
    {
        SplitDefinition split = Definition;
        bool horizontal = split.Orientation == Orientation.Horizontal;
        _splitter.Axis = horizontal ? GridResizeAxis.Columns : GridResizeAxis.Rows;
        _first.Visibility = split.CollapsedPane == SplitPane.First ? Visibility.Collapsed : Visibility.Visible;
        _second.Visibility = split.CollapsedPane == SplitPane.Second ? Visibility.Collapsed : Visibility.Visible;
        _splitter.Visibility = split.CollapsedPane == SplitPane.None ? Visibility.Visible : Visibility.Collapsed;
        GridTrack zero = new(GridUnit.Fixed, 0);
        ImmutableArray<GridTrack> tracks = split.CollapsedPane switch
        {
            SplitPane.First => [zero, zero, DefaultTrack],
            SplitPane.Second => [DefaultTrack, zero, zero],
            _ => [split.FirstTrack, new(GridUnit.Fixed, SplitterThickness), split.SecondTrack]
        };
        if (horizontal)
        {
            if (!_grid.Columns.SequenceEqual(tracks)) { _grid.Columns = tracks; }
            if (!_grid.Rows.IsEmpty) { _grid.Rows = []; }
        }
        else
        {
            if (!_grid.Rows.SequenceEqual(tracks)) { _grid.Rows = tracks; }
            if (!_grid.Columns.IsEmpty) { _grid.Columns = []; }
        }
        GridPanel.SetColumn(_splitter, horizontal ? 1 : 0);
        GridPanel.SetColumn(_second, horizontal ? 2 : 0);
        GridPanel.SetRow(_splitter, horizontal ? 0 : 1);
        GridPanel.SetRow(_second, horizontal ? 0 : 2);
    }
}

