namespace PD.Core;

public enum RoutingStrategy { Direct, Tunnel, Bubble, TunnelAndBubble }

[Flags]
public enum RoutingPhase { None = 0, Direct = 1, Tunnel = 2, Bubble = 4 }

public abstract class RoutedEvent
{
    internal RoutedEvent(string name, RoutingStrategy strategy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Enum.IsDefined(strategy)) { throw new ArgumentOutOfRangeException(nameof(strategy)); }
        Name = name;
        Strategy = strategy;
    }

    public string Name { get; }
    public RoutingStrategy Strategy { get; }

    internal RoutingPhase Phases => Strategy switch
    {
        RoutingStrategy.Direct => RoutingPhase.Direct,
        RoutingStrategy.Tunnel => RoutingPhase.Tunnel,
        RoutingStrategy.Bubble => RoutingPhase.Bubble,
        _ => RoutingPhase.Tunnel | RoutingPhase.Bubble
    };
}

public sealed class RoutedEvent<TArgs>(string name, RoutingStrategy strategy)
    : RoutedEvent(name, strategy) where TArgs : RoutedEventArgs;

public abstract class RoutedEventArgs : EventArgs
{
    protected RoutedEventArgs() { }

    public RoutedEvent? Event { get; private set; }
    public Visual? Source { get; private set; }
    public Visual? OriginalSource { get; private set; }
    public Visual? CurrentTarget { get; internal set; }
    public RoutingPhase Phase { get; internal set; }
    public bool Handled { get; set; }

    internal void VerifyUnused()
    {
        if (Event is not null) { throw new InvalidOperationException("Routed event arguments can only be used once."); }
    }

    internal void Reserve(RoutedEvent routedEvent, Visual source, Visual originalSource)
    {
        VerifyUnused();
        Event = routedEvent;
        Source = source;
        OriginalSource = originalSource;
    }
}

