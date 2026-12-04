using PD.Core;
using PD.Geometry;
using PD.Platform;

namespace PD.Input;

public enum PointerChangeReason
{
    Acquired, Released, Transferred, ButtonsReleased, NativeCaptureLost, NativeCanceled,
    WindowDeactivated, ViewportChanged, VisualInvalidated, AttachmentDisposed, TreeDisposed,
    WindowDestroyed, ExplicitCancellation
}

public readonly record struct PointerState(
    PointerSample Sample, Visual? Over, Visual? Captured, Visual? DragSource);

public sealed class PointerEventArgs : RoutedEventArgs
{
    private readonly VisualSnapshot? _snapshot;

    internal PointerEventArgs(PointerPacket packet, VisualSnapshot? snapshot, PointerChangeReason? reason = null)
    {
        Sample = packet.Sample;
        ChangedButton = packet.ChangedButton;
        ClickCount = packet.ClickCount;
        WheelDeltaX = packet.WheelDeltaX;
        WheelDeltaY = packet.WheelDeltaY;
        CancelReason = reason;
        _snapshot = snapshot;
    }

    public PointerSample Sample { get; }
    public Point2D Position => new(Sample.X, Sample.Y);
    public PointerButton ChangedButton { get; }
    public int ClickCount { get; }
    public double WheelDeltaX { get; }
    public double WheelDeltaY { get; }
    public PointerChangeReason? CancelReason { get; }
    internal VisualSnapshot? Snapshot => _snapshot;

    public bool TryGetPosition(Visual? relativeTo, out Point2D point) =>
        InputCoordinates.TryConvert(_snapshot, relativeTo, Position, out point);
}

public sealed class PointerCaptureChangedEventArgs : RoutedEventArgs
{
    internal PointerCaptureChangedEventArgs(PointerId id, Visual? previous, Visual? current, PointerChangeReason reason)
    {
        PointerId = id;
        Previous = previous;
        Current = current;
        Reason = reason;
    }

    public PointerId PointerId { get; }
    public Visual? Previous { get; }
    public Visual? Current { get; }
    public PointerChangeReason Reason { get; }
}

public sealed class KeyEventArgs : RoutedEventArgs
{
    internal KeyEventArgs(KeyInput input, bool isSystemKey = false) => (Input, IsSystemKey) = (input, isSystemKey);
    public KeyInput Input { get; }
    internal bool IsSystemKey { get; }
}

public sealed class TextInputEventArgs : RoutedEventArgs
{
    internal TextInputEventArgs(string text, int repeatCount)
    {
        Text = text;
        RepeatCount = repeatCount;
    }

    public string Text { get; }
    public int RepeatCount { get; }
}

public sealed class FocusChangedEventArgs : RoutedEventArgs
{
    internal FocusChangedEventArgs(Visual? previous, Visual? current)
    {
        Previous = previous;
        Current = current;
    }

    public Visual? Previous { get; }
    public Visual? Current { get; }
}

public sealed class DragEventArgs : RoutedEventArgs
{
    private readonly VisualSnapshot? _snapshot;

    internal DragEventArgs(PointerSample sample, PointerButton button, Point2D start,
        VisualSnapshot? snapshot, PointerChangeReason? reason = null)
    {
        PointerId = sample.Id;
        Button = button;
        StartPosition = start;
        Position = new(sample.X, sample.Y);
        _snapshot = snapshot;
        CancelReason = reason;
        Modifiers = sample.Modifiers;
    }

    public PointerId PointerId { get; }
    public PointerButton Button { get; }
    public Point2D StartPosition { get; }
    public Point2D Position { get; }
    public PointerChangeReason? CancelReason { get; }
    internal KeyModifiers Modifiers { get; }

    public bool TryGetPosition(Visual? relativeTo, out Point2D point) =>
        InputCoordinates.TryConvert(_snapshot, relativeTo, Position, out point);
}

internal static class InputCoordinates
{
    internal static bool TryConvert(VisualSnapshot? snapshot, Visual? relativeTo, Point2D position, out Point2D result)
    {
        if (relativeTo is null)
        {
            result = position;
            return true;
        }

        result = default;
        return snapshot is not null && snapshot.TryConvertPoint(null, relativeTo, position, out result);
    }
}

public static class InputEvents
{
    public static readonly RoutedEvent<PointerEventArgs> PointerEntered = new(nameof(PointerEntered), RoutingStrategy.Direct);
    public static readonly RoutedEvent<PointerEventArgs> PointerExited = new(nameof(PointerExited), RoutingStrategy.Direct);
    public static readonly RoutedEvent<PointerEventArgs> PointerMoved = new(nameof(PointerMoved), RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<PointerEventArgs> PointerPressed = new(nameof(PointerPressed), RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<PointerEventArgs> PointerReleased = new(nameof(PointerReleased), RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<PointerEventArgs> PointerWheel = new(nameof(PointerWheel), RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<PointerEventArgs> PointerCanceled = new(nameof(PointerCanceled), RoutingStrategy.Direct);
    public static readonly RoutedEvent<PointerCaptureChangedEventArgs> PointerCaptureChanged =
        new(nameof(PointerCaptureChanged), RoutingStrategy.Direct);
    public static readonly RoutedEvent<KeyEventArgs> KeyPressed = new(nameof(KeyPressed), RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<KeyEventArgs> KeyReleased = new(nameof(KeyReleased), RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<TextInputEventArgs> TextInput = new(nameof(TextInput), RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<FocusChangedEventArgs> FocusGained = new(nameof(FocusGained), RoutingStrategy.Direct);
    public static readonly RoutedEvent<FocusChangedEventArgs> FocusLost = new(nameof(FocusLost), RoutingStrategy.Direct);
    public static readonly RoutedEvent<DragEventArgs> DragStarted = new(nameof(DragStarted), RoutingStrategy.Direct);
    public static readonly RoutedEvent<DragEventArgs> DragUpdated = new(nameof(DragUpdated), RoutingStrategy.Direct);
    public static readonly RoutedEvent<DragEventArgs> DragCompleted = new(nameof(DragCompleted), RoutingStrategy.Direct);
    public static readonly RoutedEvent<DragEventArgs> DragCanceled = new(nameof(DragCanceled), RoutingStrategy.Direct);
}

