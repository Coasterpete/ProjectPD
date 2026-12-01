using PD.Core;

namespace PD.Controls;

internal static class WorkspaceEditing
{
    internal static EditTransaction<T> Begin<T>(string description, T value, Func<T> read, Action<T> write,
        IEditSink? sink, IEqualityComparer<T>? comparer = null)
    {
        comparer ??= EqualityComparer<T>.Default;
        T expected = value;
        return new(description, value, next =>
        {
            if (!comparer.Equals(read(), expected))
            {
                throw new InvalidOperationException("The target of this edit has changed.");
            }
            try { write(next); }
            catch (Exception failure) when (comparer.Equals(read(), next))
            {
                // Existing property and ownership APIs may deliver synchronous observers.
                InteractionDispatch.Current.Record(failure);
            }
            expected = next;
        }, sink, comparer);
    }

    internal static void Notify<T>(EventHandler<ValueChangedEventArgs<T>>? handler, object sender, T oldValue, T newValue)
    {
        if (handler is null || EqualityComparer<T>.Default.Equals(oldValue, newValue)) { return; }
        InteractionDispatch.Current.Enqueue(() => ControlEvents.Notify(handler, sender, oldValue, newValue));
    }
}

