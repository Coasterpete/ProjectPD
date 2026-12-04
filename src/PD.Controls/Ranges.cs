using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Themes;

namespace PD.Controls;

public abstract class RangeControl : Control
{
    public static readonly Property<double> MinimumProperty = Property<double>.Register<RangeControl>(
        nameof(Minimum), new(0, PropertyEffects.Render, double.IsFinite));
    public static readonly Property<double> MaximumProperty = Property<double>.Register<RangeControl>(
        nameof(Maximum), new(100, PropertyEffects.Render, double.IsFinite));
    public static readonly Property<double> ValueProperty = Property<double>.Register<RangeControl>(
        nameof(Value), new(0, PropertyEffects.Render, double.IsFinite));
    public static readonly Property<double> StepProperty = Property<double>.Register<RangeControl>(
        nameof(Step), new(1, validate: IsPositive));
    public static readonly Property<double> LargeStepProperty = Property<double>.Register<RangeControl>(
        nameof(LargeStep), new(10, validate: IsPositive));
    public static readonly Property<bool> SnapToStepProperty =
        Property<bool>.Register<RangeControl>(nameof(SnapToStep), new(false));
    public static readonly Property<bool> IsReadOnlyProperty =
        Property<bool>.Register<RangeControl>(nameof(IsReadOnly), new(false));

    private Gesture? _gesture;
    private bool _gestureEdit;
    private ulong _programmaticVersion;
    private TrackFrame? _recorded;
    private double? _boundPreview;

    protected RangeControl() { }
    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public double LargeStep { get => GetValue(LargeStepProperty); set => SetValue(LargeStepProperty, value); }
    public bool SnapToStep { get => GetValue(SnapToStepProperty); set => SetValue(SnapToStepProperty, value); }
    public bool IsReadOnly { get => GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }

    public event EventHandler<ValueChangedEventArgs<double>>? ValueChanged;

    public void SetRange(double minimum, double maximum)
    {
        ValidateRange(minimum, maximum);
        ApplyEdits(RangeEdits(minimum, maximum, Math.Clamp(Value, minimum, maximum)));
    }

    internal PropertyEdit[] RangeEdits(double minimum, double maximum, double value) =>
        [PropertyEdit.Write(this, MinimumProperty, minimum), PropertyEdit.Write(this, MaximumProperty, maximum),
            PropertyEdit.Write(this, ValueProperty, value)];

    internal override StyleStates ControlStates =>
        base.ControlStates | (IsReadOnly ? StyleStates.ReadOnly : StyleStates.None);
    internal override bool AffectsValueCascade(PropertyDefinition property) =>
        property == IsReadOnlyProperty || base.AffectsValueCascade(property);

    protected override void ValidatePropertyValue<T>(Property<T> property, T value)
    {
        base.ValidatePropertyValue(property, value);
        if (!ReferenceEquals(property, MinimumProperty) && !ReferenceEquals(property, MaximumProperty) &&
            !ReferenceEquals(property, ValueProperty)) { return; }
        ValidateRange(Minimum, Maximum);
        if (Value < Minimum || Value > Maximum || !double.IsFinite(Value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "The value must lie within the range.");
        }
    }

    private static void ValidateRange(double minimum, double maximum)
    {
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum > maximum ||
            !double.IsFinite(maximum - minimum))
        {
            throw new ArgumentOutOfRangeException(nameof(maximum), "The ordered endpoints and span must be finite.");
        }
    }

    internal override void CollectDependentEdits(PropertyBatch batch)
    {
        base.CollectDependentEdits(batch);
        if (!_gestureEdit && (batch.Changed(this, ValueProperty) || batch.Changed(this, MinimumProperty) ||
            batch.Changed(this, MaximumProperty)))
        {
            batch.OnCommit(() => _programmaticVersion++);
        }
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (_gesture is { } gesture && gesture.Version != _programmaticVersion)
        {
            FinishGesture(restore: false, release: true);
        }
        if (change.Property == IsReadOnlyProperty && IsReadOnly) { FinishGesture(restore: true, release: true); }
        if (change.Property == ValueProperty)
        {
            _boundPreview = null;
            ValueCommitted();
            ControlEvents.Notify(ValueChanged, this, (double)change.OldValue!, (double)change.NewValue!);
        }
    }

    internal virtual void ValueCommitted() { }
    internal bool CanAdjust => IsEffectivelyEnabled && !IsReadOnly;
    internal double Fraction => Maximum == Minimum ? 0 : ((_boundPreview ?? Value) - Minimum) / (Maximum - Minimum);

    internal bool Adjust(double delta)
    {
        if (!CanAdjust) { return false; }
        double next = Math.Clamp(Value + delta, Minimum, Maximum);
        return next != Value && SetGestureValue(next, snap: true);
    }

    internal bool SetGestureValue(double value, bool snap, BindingEditStage stage = BindingEditStage.Commit)
    {
        double bounded = Math.Clamp(value, Minimum, Maximum);
        if (snap && SnapToStep && bounded > Minimum && bounded < Maximum)
        {
            double residual = Math.IEEERemainder(bounded - Minimum, Step);
            double rounded = Math.Clamp(bounded - residual, Minimum, Maximum);
            bounded = Maximum - bounded < Math.Abs(rounded - bounded) ? Maximum : rounded;
        }
        BindingHandle? binding = GetBinding(ValueProperty);
        if (binding is null && bounded == Value) { return false; }
        _gestureEdit = true;
        try
        {
            if (binding is not null)
            {
                if (_gesture is not null && stage == BindingEditStage.Change)
                {
                    SetBoundPreview(bounded);
                    return true;
                }
                BindingUpdateResult result = EditValue(ValueProperty, bounded, stage, out _);
                SetBoundPreview(result == BindingUpdateResult.Pending ? bounded : null);
                return result is BindingUpdateResult.Applied or BindingUpdateResult.Pending;
            }
            ApplyEdits([PropertyEdit.Write(this, ValueProperty, bounded)], () => _gestureEdit = false);
            return true;
        }
        finally { _gestureEdit = false; }
    }

    internal void UseTrackInteraction(bool scrollBar)
    {
        Focusable = true;
        AddHandler(InputEvents.PointerPressed, (_, e) => TrackPress(e, scrollBar));
        AddHandler(InputEvents.PointerMoved, (_, e) =>
        {
            if (_gesture is { } gesture && gesture.Pointer == e.Sample.Id && CanAdjust &&
                e.TryGetPosition(this, out Point2D point))
            {
                e.Handled = true;
                SetFromCoordinate(gesture, Axis(point, gesture.Frame.Orientation));
            }
        });
        AddHandler(InputEvents.PointerReleased, (_, e) =>
        {
            if (_gesture?.Pointer == e.Sample.Id && e.ChangedButton == PointerButton.Primary)
            {
                e.Handled = true;
                FinishGesture(restore: false, release: e.Sample.Buttons != PointerButtons.None);
            }
        });
        AddHandler(InputEvents.PointerCanceled, (_, e) =>
        {
            if (_gesture?.Pointer == e.Sample.Id) { FinishGesture(restore: true, release: false); }
        }, handledEventsToo: true);
        AddHandler(InputEvents.PointerCaptureChanged, (_, e) =>
        {
            if (_gesture?.Pointer == e.PointerId && e.Current != this) { FinishGesture(restore: true, release: false); }
        }, handledEventsToo: true);
        AddHandler(InputEvents.FocusLost, (_, _) =>
        {
            FinishGesture(restore: true, release: true);
            if (_boundPreview is double candidate) { _ = SetGestureValue(candidate, false, BindingEditStage.FocusLost); }
        }, handledEventsToo: true);
        AddHandler(InputEvents.KeyPressed, (_, e) => TrackKey(e, scrollBar));
    }

    internal void RecordTrack(Orientation orientation, Rect2D axis, Rect2D thumb, bool reversed)
    {
        _recorded = new(orientation, axis, thumb, reversed, _programmaticVersion);
    }

    internal override object? CaptureInteractionState() => _recorded;

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        try { FinishGesture(restore: true, release: false); }
        finally { base.OnDetachedFromTree(tree); }
    }

    private void TrackPress(PointerEventArgs e, bool scrollBar)
    {
        if (!CanAdjust || Minimum == Maximum || _gesture is not null || e.ChangedButton != PointerButton.Primary ||
            e.Snapshot?.Find(this)?.InteractionState is not TrackFrame frame || frame.Version != _programmaticVersion ||
            !e.TryGetPosition(this, out Point2D point) || Input is not { } input) { return; }
        double coordinate = Axis(point, frame.Orientation);
        double thumbStart = Start(frame.Thumb, frame.Orientation);
        double thumbLength = Length(frame.Thumb, frame.Orientation);
        _ = TryFocus();
        if (scrollBar && (coordinate < thumbStart || coordinate >= thumbStart + thumbLength))
        {
            e.Handled = true;
            _ = Adjust(coordinate < thumbStart ? -LargeStep : LargeStep);
            return;
        }
        if (!input.TryCapturePointer(e.Sample.Id, this)) { return; }
        bool thumb = coordinate >= thumbStart && coordinate < thumbStart + thumbLength;
        Gesture gesture = new(e.Sample.Id, Value, _programmaticVersion, frame,
            thumb ? coordinate - thumbStart : thumbLength / 2);
        _gesture = gesture;
        e.Handled = true;
        SetPressed(true);
        if (!thumb) { SetFromCoordinate(gesture, coordinate); }
    }

    private void SetFromCoordinate(Gesture gesture, double coordinate)
    {
        if (!ReferenceEquals(_gesture, gesture) || gesture.Version != _programmaticVersion) { return; }
        Orientation orientation = gesture.Frame.Orientation;
        double travel = Length(gesture.Frame.Axis, orientation) - Length(gesture.Frame.Thumb, orientation);
        if (travel <= 0) { return; }
        double fraction = Math.Clamp((coordinate - Start(gesture.Frame.Axis, orientation) - gesture.Grab) / travel, 0, 1);
        if (gesture.Frame.Reversed) { fraction = 1 - fraction; }
        double value = fraction == 1 ? Maximum : Minimum + (Maximum - Minimum) * fraction;
        _ = SetGestureValue(value, snap: true, BindingEditStage.Change);
    }

    private void FinishGesture(bool restore, bool release)
    {
        Gesture? gesture = _gesture;
        if (gesture is null) { return; }
        _gesture = null;
        Exception? failure = null;
        try { SetPressed(false); }
        catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        try
        {
            if (GetBinding(ValueProperty) is { } binding)
            {
                if (!restore && gesture.Version == _programmaticVersion && _boundPreview is double candidate)
                {
                    _ = SetGestureValue(candidate, snap: false);
                }
                else
                {
                    binding.CancelPendingEdit();
                    SetBoundPreview(null);
                }
            }
            else if (restore && gesture.Version == _programmaticVersion)
            {
                _ = SetGestureValue(gesture.Start, snap: false);
            }
        }
        catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        try
        {
            if (release && Input?.GetPointerState(gesture.Pointer)?.Captured == this)
            {
                _ = Input.ReleasePointerCapture(gesture.Pointer, this);
            }
        }
        catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        CallbackFailures.Throw(failure);
    }

    internal void SetBoundPreview(double? value)
    {
        if (_boundPreview == value) { return; }
        _boundPreview = value;
        InvalidateRender();
    }

    private void TrackKey(KeyEventArgs e, bool scrollBar)
    {
        if (e.Input.LogicalKey == Key.Escape && _gesture is not null)
        {
            e.Handled = true;
            FinishGesture(restore: true, release: true);
            return;
        }
        if (!CanAdjust || (e.Input.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
        {
            return;
        }
        double delta = e.Input.LogicalKey switch
        {
            Key.Left => -Step, Key.Right => Step, Key.Up => scrollBar ? -Step : Step,
            Key.Down => scrollBar ? Step : -Step, Key.PageUp => scrollBar ? -LargeStep : LargeStep,
            Key.PageDown => scrollBar ? LargeStep : -LargeStep, _ => 0
        };
        if (delta != 0) { _ = Adjust(delta); }
        else if (e.Input.LogicalKey == Key.Home) { _ = SetGestureValue(Minimum, snap: false); }
        else if (e.Input.LogicalKey == Key.End) { _ = SetGestureValue(Maximum, snap: false); }
        else { return; }
        e.Handled = true;
    }

    internal static double Length(Rect2D bounds, Orientation orientation) =>
        orientation == Orientation.Horizontal ? bounds.Width : bounds.Height;
    internal static double Start(Rect2D bounds, Orientation orientation) =>
        orientation == Orientation.Horizontal ? bounds.X : bounds.Y;
    internal static Rect2D Slice(Rect2D bounds, Orientation orientation, double offset, double length) =>
        orientation == Orientation.Horizontal ? new(bounds.X + offset, bounds.Y, length, bounds.Height) :
            new(bounds.X, bounds.Y + offset, bounds.Width, length);
    private static double Axis(Point2D point, Orientation orientation) =>
        orientation == Orientation.Horizontal ? point.X : point.Y;
    internal static Property<Orientation> OrientationFor<TOwner>(Orientation initial)
        where TOwner : RangeControl => Property<Orientation>.Register<TOwner>("Orientation",
            new(initial, PropertyEffects.Measure | PropertyEffects.Render, Enum.IsDefined));

    private sealed record TrackFrame(Orientation Orientation, Rect2D Axis, Rect2D Thumb, bool Reversed, ulong Version);
    private sealed record Gesture(PointerId Pointer, double Start, ulong Version, TrackFrame Frame, double Grab);
}

public sealed class Slider : RangeControl
{
    public static readonly Property<Orientation> OrientationProperty = OrientationFor<Slider>(Orientation.Horizontal);
    public static readonly Property<double> TrackThicknessProperty =
        Appearance<Slider, double>(nameof(TrackThickness), 3, PropertyEffects.Measure | PropertyEffects.Render, IsExtent);
    public static readonly Property<double> ThumbLengthProperty =
        Appearance<Slider, double>(nameof(ThumbLength), 12, PropertyEffects.Measure | PropertyEffects.Render, IsExtent);
    public static readonly Property<DrawingBrush?> TrackBrushProperty = Appearance<Slider, DrawingBrush?>(nameof(TrackBrush), null);
    public static readonly Property<DrawingBrush?> ThumbBrushProperty = Appearance<Slider, DrawingBrush?>(nameof(ThumbBrush), null);

    public Slider() => UseTrackInteraction(scrollBar: false);
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public double TrackThickness { get => GetValue(TrackThicknessProperty); set => SetValue(TrackThicknessProperty, value); }
    public double ThumbLength { get => GetValue(ThumbLengthProperty); set => SetValue(ThumbLengthProperty, value); }
    public DrawingBrush? TrackBrush { get => GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public DrawingBrush? ThumbBrush { get => GetValue(ThumbBrushProperty); set => SetValue(ThumbBrushProperty, value); }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Slider;
    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        double breadth = Math.Max(TrackThickness, ThumbLength);
        return Orientation == Orientation.Horizontal ? new(ThumbLength, breadth) : new(breadth, ThumbLength);
    }

    public Rect2D GetTrackBounds(Rect2D contentBounds)
    {
        bool horizontal = Orientation == Orientation.Horizontal;
        double cross = horizontal ? contentBounds.Height : contentBounds.Width;
        double thickness = Math.Min(cross, TrackThickness);
        return Slice(contentBounds, horizontal ? Orientation.Vertical : Orientation.Horizontal, (cross - thickness) / 2, thickness);
    }

    public Rect2D GetThumbBounds(Rect2D contentBounds)
    {
        double axis = Length(contentBounds, Orientation);
        double length = Math.Min(axis, ThumbLength);
        double fraction = Orientation == Orientation.Horizontal ? Fraction : 1 - Fraction;
        return Slice(contentBounds, Orientation, (axis - length) * fraction, length);
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        Rect2D thumb = GetThumbBounds(bounds);
        RecordTrack(Orientation, bounds, thumb, Orientation == Orientation.Vertical);
        if (TrackBrush is { } track) { RangePaint.Fill(context, GetTrackBounds(bounds), track, CornerRadius); }
        if (ThumbBrush is { } brush)
        {
            if (CornerRadius > 0)
            {
                double size = Math.Min(thumb.Width, thumb.Height);
                if (size > 0)
                {
                    var knob = new Rect2D(thumb.X + (thumb.Width - size) / 2, thumb.Y + (thumb.Height - size) / 2, size, size);
                    context.FillEllipse(new(knob), brush);
                }
            }
            else { context.FillRectangle(thumb, brush); }
        }
    }
}

public sealed class ProgressBar : RangeControl
{
    public static readonly Property<Orientation> OrientationProperty = OrientationFor<ProgressBar>(Orientation.Horizontal);
    public ProgressBar() { }
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.ProgressBar;
    protected override Size2D MeasureContent(LayoutConstraint available) => new(8, 8);

    public Rect2D GetIndicatorBounds(Rect2D contentBounds)
    {
        double length = Length(contentBounds, Orientation);
        double filled = length * Fraction;
        return Slice(contentBounds, Orientation, Orientation == Orientation.Vertical ? length - filled : 0, filled);
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (IndicatorBrush is { } brush) { RangePaint.Fill(context, GetIndicatorBounds(bounds), brush, CornerRadius); }
    }
}

public sealed class ScrollBar : RangeControl
{
    public static readonly Property<Orientation> OrientationProperty = OrientationFor<ScrollBar>(Orientation.Vertical);
    public static readonly Property<double> ViewportSizeProperty = Property<double>.Register<ScrollBar>(nameof(ViewportSize),
        new(0, PropertyEffects.Render, IsExtent));
    public static readonly Property<double> MinimumThumbLengthProperty =
        Appearance<ScrollBar, double>(nameof(MinimumThumbLength), 12, validate: IsExtent);
    public static readonly Property<DrawingBrush?> TrackBrushProperty = Appearance<ScrollBar, DrawingBrush?>(nameof(TrackBrush), null);
    public static readonly Property<DrawingBrush?> ThumbBrushProperty = Appearance<ScrollBar, DrawingBrush?>(nameof(ThumbBrush), null);
    private ViewportRange? _candidateRange;

    public ScrollBar() => UseTrackInteraction(scrollBar: true);
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public double ViewportSize { get => GetValue(ViewportSizeProperty); set => SetValue(ViewportSizeProperty, value); }
    public double MinimumThumbLength { get => GetValue(MinimumThumbLengthProperty); set => SetValue(MinimumThumbLengthProperty, value); }
    public DrawingBrush? TrackBrush { get => GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public DrawingBrush? ThumbBrush { get => GetValue(ThumbBrushProperty); set => SetValue(ThumbBrushProperty, value); }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.ScrollBar;
    protected override Size2D MeasureContent(LayoutConstraint available) => new(12, 12);
    public Rect2D GetTrackBounds(Rect2D contentBounds) => contentBounds;

    public Rect2D GetThumbBounds(Rect2D contentBounds)
    {
        double span = _candidateRange?.Maximum ?? (Maximum - Minimum);
        double viewport = _candidateRange?.Viewport ?? ViewportSize;
        double ratio = span == 0 ? 1 : viewport >= span ? 1 / (1 + span / viewport) :
            (viewport / span) / (1 + viewport / span);
        double axis = Length(contentBounds, Orientation);
        double length = Math.Min(axis, Math.Max(MinimumThumbLength, axis * ratio));
        double fraction = _candidateRange is { } range
            ? (range.Maximum == 0 ? 0 : range.Value / range.Maximum) : Fraction;
        return Slice(contentBounds, Orientation, (axis - length) * fraction, length);
    }

    internal void StageViewport(double viewport, double maximum, double value)
    {
        var candidate = new ViewportRange(viewport, maximum, value);
        if (candidate != (_candidateRange ?? new(ViewportSize, Maximum, Value))) { RefreshArrangedRecording(); }
        _candidateRange = candidate;
    }

    internal void ClearStagedViewport() => _candidateRange = null;

    internal void AddViewportEdits(List<PropertyEdit> edits, double viewport, double maximum, double value)
    {
        edits.AddRange(RangeEdits(0, maximum, value));
        edits.Add(PropertyEdit.Write(this, ViewportSizeProperty, viewport));
        edits.Add(PropertyEdit.Write(this, LargeStepProperty, Math.Max(1, viewport)));
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        Rect2D thumb = GetThumbBounds(bounds);
        RecordTrack(Orientation, bounds, thumb, reversed: false);
        if (TrackBrush is { } track) { RangePaint.Fill(context, bounds, track, CornerRadius); }
        if (ThumbBrush is { } brush) { RangePaint.Fill(context, thumb, brush, CornerRadius); }
    }

    private readonly record struct ViewportRange(double Viewport, double Maximum, double Value);
}

internal static class RangePaint
{
    internal static void Fill(DrawingContext context, Rect2D bounds, DrawingBrush brush, double radius)
    {
        radius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        if (radius > 0) { context.FillRoundedRectangle(new(bounds, new(radius, radius)), brush); }
        else { context.FillRectangle(bounds, brush); }
    }
}
