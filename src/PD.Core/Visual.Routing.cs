using PD.Platform;

namespace PD.Core;

public partial class Visual
{
    public static readonly Property<bool> FocusableProperty = Property<bool>.Register<Visual>(
        nameof(Focusable), new(false));
    public static readonly Property<bool> IsTabStopProperty = Property<bool>.Register<Visual>(
        nameof(IsTabStop), new(true));
    public static readonly Property<int> TabIndexProperty = Property<int>.Register<Visual>(
        nameof(TabIndex), new(0, validate: value => value >= 0));
    public static readonly Property<CursorShape?> CursorProperty = Property<CursorShape?>.Register<Visual>(
        nameof(Cursor), new(null, validate: value => value is null || Enum.IsDefined(value.Value)));

    public bool Focusable { get => GetValue(FocusableProperty); set => SetValue(FocusableProperty, value); }
    public bool IsTabStop { get => GetValue(IsTabStopProperty); set => SetValue(IsTabStopProperty, value); }
    public int TabIndex { get => GetValue(TabIndexProperty); set => SetValue(TabIndexProperty, value); }
    public CursorShape? Cursor { get => GetValue(CursorProperty); set => SetValue(CursorProperty, value); }

    private Dictionary<RoutedEvent, Handler[]>? _handlers;
    internal ulong TopologyVersion { get; private set; }

    public void AddHandler<TArgs>(RoutedEvent<TArgs> routedEvent, EventHandler<TArgs> handler,
        RoutingPhase? phases = null, bool handledEventsToo = false) where TArgs : RoutedEventArgs
    {
        VerifyAccess();
        VerifyMutationAllowed();
        ArgumentNullException.ThrowIfNull(routedEvent);
        ArgumentNullException.ThrowIfNull(handler);
        RoutingPhase selected = phases ?? (routedEvent.Strategy == RoutingStrategy.TunnelAndBubble
            ? RoutingPhase.Bubble : routedEvent.Phases);
        if (selected == RoutingPhase.None || (selected & ~routedEvent.Phases) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(phases));
        }

        _handlers ??= new();
        // Copy on write makes the captured handler arrays safe to use during callback edits.
        _handlers.TryGetValue(routedEvent, out Handler[]? previous);
        Handler[] updated = (previous ?? []).Append(new Handler(handler, selected, handledEventsToo)).ToArray();
        _handlers[routedEvent] = updated;
    }

    public void RemoveHandler<TArgs>(RoutedEvent<TArgs> routedEvent, EventHandler<TArgs> handler)
        where TArgs : RoutedEventArgs
    {
        VerifyAccess();
        VerifyMutationAllowed();
        ArgumentNullException.ThrowIfNull(routedEvent);
        ArgumentNullException.ThrowIfNull(handler);
        if (_handlers is null || !_handlers.TryGetValue(routedEvent, out Handler[]? previous)) { return; }
        int index = Array.FindLastIndex(previous, item => item.Callback.Equals(handler));
        if (index < 0) { return; }
        if (previous.Length == 1) { _handlers.Remove(routedEvent); }
        else { _handlers[routedEvent] = [.. previous.AsSpan(0, index), .. previous.AsSpan(index + 1)]; }
    }

    public void RaiseEvent<TArgs>(RoutedEvent<TArgs> routedEvent, TArgs args, Visual? originalSource = null)
        where TArgs : RoutedEventArgs
    {
        VerifyAccess();
        VerifyMutationAllowed();
        ArgumentNullException.ThrowIfNull(routedEvent);
        ArgumentNullException.ThrowIfNull(args);
        args.VerifyUnused();
        Visual original = originalSource ?? this;
        original.VerifyAccess();
        if (!IsAncestorOf(original))
        {
            throw new ArgumentException("The original source must be this visual or a descendant.", nameof(originalSource));
        }

        InteractionDispatch dispatch = InteractionDispatch.Current;
        dispatch.Admit();
        args.Reserve(routedEvent, this, original);
        AttachmentStamp source = new(this);
        AttachmentStamp origin = new(original);
        dispatch.Enqueue(() =>
        {
            if (source.IsCurrent && origin.IsCurrent && IsAncestorOf(original))
            {
                DeliverRouted(routedEvent, args, false);
            }
        });
    }

    internal bool IsVisibleIn(VisualTree tree)
    {
        if (!ReferenceEquals(_tree, tree)) { return false; }
        for (Visual? current = this; current is not null; current = current._parent)
        {
            if (current.Visibility != Visibility.Visible) { return false; }
        }
        return true;
    }

    internal bool DeliverInput<TArgs>(RoutedEvent<TArgs> routedEvent, TArgs args,
        bool requireVisible = true, Func<bool>? stillEligible = null) where TArgs : RoutedEventArgs
    {
        args.Reserve(routedEvent, this, this);
        return DeliverRouted(routedEvent, args, requireVisible, stillEligible);
    }

    private bool DeliverRouted<TArgs>(RoutedEvent<TArgs> routedEvent, TArgs args,
        bool requireVisible, Func<bool>? stillEligible = null) where TArgs : RoutedEventArgs
    {
        List<RouteEntry> route = [];
        for (Visual? node = this; node is not null; node = node._parent)
        {
            node.AddRouteEntry(routedEvent, route);
            if (routedEvent.Strategy == RoutingStrategy.Direct) { break; }
        }
        List<AttachmentStamp>? originBranch = null;
        if (!ReferenceEquals(args.OriginalSource, this))
        {
            originBranch = [];
            for (Visual? node = args.OriginalSource; node is not null && !ReferenceEquals(node, this); node = node._parent)
            {
                originBranch.Add(new(node));
            }
        }

        Exception? failure = null;
        try
        {
            if ((routedEvent.Phases & RoutingPhase.Tunnel) != 0)
            {
                for (int index = route.Count - 1; index >= 0; index--)
                {
                    if (!Deliver(route[index], RoutingPhase.Tunnel)) { return false; }
                }
            }
            RoutingPhase forward = routedEvent.Phases & (RoutingPhase.Direct | RoutingPhase.Bubble);
            if (forward != RoutingPhase.None)
            {
                foreach (RouteEntry entry in route)
                {
                    if (!Deliver(entry, forward)) { return false; }
                }
            }
            return IsCurrent();
        }
        finally
        {
            args.CurrentTarget = null;
            args.Phase = RoutingPhase.None;
            CallbackFailures.Throw(failure);
        }

        bool IsCurrent() => IsRouteCurrent(route, originBranch, requireVisible) &&
            (stillEligible is null || stillEligible());

        bool Deliver(RouteEntry entry, RoutingPhase phase)
        {
            if (entry.Handlers is null) { return true; }
            foreach (Handler handler in entry.Handlers)
            {
                if ((handler.Phases & phase) == 0 || (args.Handled && !handler.HandledEventsToo)) { continue; }
                foreach (Delegate callback in Delegate.EnumerateInvocationList(handler.Callback))
                {
                    if (!IsCurrent()) { return false; }
                    if (args.Handled && !handler.HandledEventsToo) { break; }
                    args.CurrentTarget = entry.Stamp.Visual;
                    args.Phase = phase;
                    try { ((EventHandler<TArgs>)callback)(entry.Stamp.Visual, args); }
                    catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                }
            }
            return true;
        }
    }

    private void AddRouteEntry(RoutedEvent routedEvent, List<RouteEntry> route)
    {
        Handler[]? handlers = null;
        _handlers?.TryGetValue(routedEvent, out handlers);
        route.Add(new(new(this), handlers));
    }

    private bool IsRouteCurrent(List<RouteEntry> route, List<AttachmentStamp>? originBranch, bool requireVisible)
    {
        foreach (RouteEntry entry in route)
        {
            if (!entry.Stamp.IsCurrent) { return false; }
        }
        if (originBranch is not null)
        {
            foreach (AttachmentStamp stamp in originBranch)
            {
                if (!stamp.IsCurrent) { return false; }
            }
        }
        return !requireVisible || (_tree is { } tree && IsInputEligible(tree));
    }

    private bool IsAncestorOf(Visual visual)
    {
        for (Visual? node = visual; node is not null; node = node._parent)
        {
            if (ReferenceEquals(node, this)) { return true; }
        }
        return false;
    }

    private readonly record struct Handler(Delegate Callback, RoutingPhase Phases, bool HandledEventsToo);
    private readonly record struct RouteEntry(AttachmentStamp Stamp, Handler[]? Handlers);
}

internal readonly record struct AttachmentStamp(Visual Visual, ulong Version)
{
    internal AttachmentStamp(Visual visual) : this(visual, visual.TopologyVersion) { }
    internal bool IsCurrent => Visual.TopologyVersion == Version;
}

