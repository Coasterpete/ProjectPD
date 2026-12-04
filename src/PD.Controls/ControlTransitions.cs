using PD.Core;
using PD.Geometry;
using PD.Rendering;
using PD.Themes;

namespace PD.Controls;

[Flags] public enum TransitionTriggers { Hover = 1, Press = 2, Enabled = 4, Theme = 8, Focus = 16, Selection = 32, Expanded = 64 }
public sealed record TransitionOptions(TimeSpan Duration, TransitionTriggers Triggers)
{
    public EasingFunction? Easing { get; init; }
}

public static class ControlTransitions
{
    private const TransitionTriggers Supported = TransitionTriggers.Hover | TransitionTriggers.Press |
        TransitionTriggers.Enabled | TransitionTriggers.Theme | TransitionTriggers.Focus | TransitionTriggers.Selection |
        TransitionTriggers.Expanded;

    public static IDisposable Attach<T>(AnimationScheduler scheduler, Control target, Property<T> property,
        TransitionOptions options)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(options);
        target.VerifyAccess();
        if (!property.Metadata.IsAnimatable || !property.TargetType.IsInstanceOfType(target) ||
            options.Duration <= TimeSpan.Zero || options.Triggers == 0 || (options.Triggers & ~Supported) != 0)
        {
            throw new ArgumentException("Use an animatable control property and valid duration and trigger.", nameof(options));
        }
        EffectiveValue previous = target.ReadUnanimated(property);
        StyleStates states = Styling.GetStates(target);
        AnimationPlayback? active = null;
        bool running = false;
        target.InspectionChanged += Changed;
        return new Registration(() =>
        {
            target.VerifyAccess();
            target.InspectionChanged -= Changed;
            active?.Dispose();
        });

        void Changed(object? sender, EventArgs args)
        {
            if (running) { return; }
            EffectiveValue next = target.ReadUnanimated(property);
            StyleStates newStates = Styling.GetStates(target);
            StyleStates difference = states ^ newStates;
            states = newStates;
            if (PropertyObject.RuntimeValuesEqual(property, previous.Value, next.Value)) { previous = next; return; }

            bool eligible = next.Source is PropertyValueSource.Theme or PropertyValueSource.Style ||
                previous.Source is PropertyValueSource.Theme or PropertyValueSource.Style;
            bool changed = (difference & StyleStates.Hovered) != 0 && options.Triggers.HasFlag(TransitionTriggers.Hover) ||
                (difference & StyleStates.Pressed) != 0 && options.Triggers.HasFlag(TransitionTriggers.Press) ||
                (difference & StyleStates.Disabled) != 0 && options.Triggers.HasFlag(TransitionTriggers.Enabled) ||
                (difference & StyleStates.Focused) != 0 && options.Triggers.HasFlag(TransitionTriggers.Focus) ||
                (difference & (StyleStates.Selected | StyleStates.Checked)) != 0 && options.Triggers.HasFlag(TransitionTriggers.Selection) ||
                (difference & StyleStates.Expanded) != 0 && options.Triggers.HasFlag(TransitionTriggers.Expanded) ||
                difference == 0 && options.Triggers.HasFlag(TransitionTriggers.Theme);
            T from = active?.Completion.IsCompleted == false ? target.GetValue(property) : (T)previous.Value!;
            T to = (T)next.Value!;
            previous = next;
            if (!eligible || !changed || next.Source is PropertyValueSource.Local or PropertyValueSource.Binding ||
                target.Tree is null || from is null || to is null || from is DrawingBrush && (from is not SolidBrush || to is not SolidBrush))
            {
                active?.Cancel();
                return;
            }
            running = true;
            try
            {
                active = scheduler.Start(target, property, from, to,
                    new(options.Duration) { Easing = options.Easing }, transition: true);
            }
            finally { running = false; }
        }
    }
}
