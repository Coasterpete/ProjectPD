using System.Collections.Immutable;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using PD.Core;
using PD.Platform;

namespace PD.Controls;

public static class ObservableItems
{
    private static readonly ConditionalWeakTable<Control, Lease> Attachments = new();

    public static IDisposable Attach<T>(ItemsControl control, IPlatformDispatcher dispatcher,
        IEnumerable<T> source, Func<T, string> getId, Func<T, SelectionItem> present)
    {
        ArgumentNullException.ThrowIfNull(control);
        var original = control.Items;
        int selectedIndex = control.SelectedIndex;
        return Connect<T, SelectionItem>(control, dispatcher, source, item => new(getId(item), item, present(item)), (previous, next) =>
        {
            int selected = control.SelectedIndex;
            string? id = selected >= 0 && selected < previous.Count ? previous[selected].Id : null;
            int nextIndex = id is null ? -1 : next.FindIndex(entry => entry.Id == id);
            control.SetProjectedItems([.. next.Select(entry => entry.Presentation)], nextIndex);
        }, () => control.SetProjectedItems(original, selectedIndex));
    }

    public static IDisposable Attach<T>(TreeView control, IPlatformDispatcher dispatcher,
        IEnumerable<T> roots, Func<T, TreeItem> present)
    {
        ArgumentNullException.ThrowIfNull(control);
        var original = control.Items;
        return Connect<T, TreeItem>(control, dispatcher, roots, item =>
        {
            TreeItem row = present(item);
            return new(row.Id, item, row);
        }, (_, next) => control.Items = [.. next.Select(entry => entry.Presentation)], () => control.Items = original);
    }

    public static IDisposable Attach<T>(TabControl control, IPlatformDispatcher dispatcher,
        IEnumerable<T> source, Func<T, string> getId, Func<T, TabItem> present)
    {
        ArgumentNullException.ThrowIfNull(control);
        var original = control.Items;
        return Connect<T, TabItem>(control, dispatcher, source, item =>
        {
            string id = getId(item);
            TabItem tab = present(item);
            if (tab.Id != id) { throw new ArgumentException($"The projected tab must use ID '{id}'."); }
            return new(id, item, tab);
        }, (_, next) => control.Items = [.. next.Select(entry => entry.Presentation)], () => control.Items = original);
    }

    public static IDisposable Attach<T>(PropertyGrid control, IPlatformDispatcher dispatcher,
        IEnumerable<T> source, Func<T, PropertyRow> present,
        Func<string, PropertyValueLayer, string?>? tryEdit = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        var original = control.Source;
        var projected = new Inspection(tryEdit);
        return Connect<T, PropertyRow>(control, dispatcher, source, item =>
        {
            PropertyRow row = present(item);
            return new(row.Descriptor.Id, item, row);
        }, (_, next) =>
        {
            projected.Publish([.. next.Select(entry => entry.Presentation)]);
            if (control.Source != projected) { control.Source = projected; }
        }, () => control.Source = original);
    }

    private static IDisposable Connect<T, TPresentation>(Control control, IPlatformDispatcher dispatcher,
        IEnumerable<T> source, Func<T, Entry<T, TPresentation>> project,
        Action<List<Entry<T, TPresentation>>, List<Entry<T, TPresentation>>> publish, Action restore)
        where TPresentation : class
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (!dispatcher.CheckAccess() || !control.CheckAccess() || control.Tree is { } tree && tree.Dispatcher != dispatcher)
        {
            throw new InvalidOperationException("Attach observable items on the owning dispatcher.");
        }
        if (source is not INotifyCollectionChanged observable)
        {
            throw new ArgumentException("The items source must implement INotifyCollectionChanged.", nameof(source));
        }

        List<Entry<T, TPresentation>> accepted = [];
        bool synchronized = false;
        bool subscribed = false;
        bool publishing = false;
        bool dirty = false;
        Attachments.TryGetValue(control, out Lease? previousLease);
        var lease = new Lease(control, previousLease?.Restore ?? restore, Suspend);
        Reconcile();
        previousLease?.Release(restore: false);
        Attachments.Add(control, lease);
        control.RuntimeAttachmentChanged += Attached;
        if (control.Tree is not null) { Subscribe(); }
        return lease;

        void Attached(bool attached)
        {
            if (attached)
            {
                Reconcile();
                Subscribe();
            }
            else { Unsubscribe(); }
        }

        void Subscribe()
        {
            if (subscribed) { return; }
            observable.CollectionChanged += Changed;
            subscribed = true;
        }

        void Unsubscribe()
        {
            if (!subscribed) { return; }
            observable.CollectionChanged -= Changed;
            subscribed = false;
        }

        void Suspend()
        {
            control.RuntimeAttachmentChanged -= Attached;
            Unsubscribe();
        }

        void Changed(object? sender, NotifyCollectionChangedEventArgs arguments)
        {
            if (!dispatcher.CheckAccess())
            {
                dispatcher.Post(() =>
                {
                    synchronized = false;
                    throw new InvalidOperationException("Collection notifications must run on the owning dispatcher. Publish a dispatcher-owned snapshot.");
                });
                return;
            }
            if (publishing) { dirty = true; return; }
            try
            {
                if (!synchronized || arguments.Action == NotifyCollectionChangedAction.Reset) { Reconcile(); }
                else
                {
                    List<Entry<T, TPresentation>> candidate = [.. accepted];
                    int oldIndex = arguments.OldStartingIndex;
                    int newIndex = arguments.NewStartingIndex;
                    int removed = arguments.OldItems?.Count ?? 0;
                    if (arguments.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace or
                        NotifyCollectionChangedAction.Move)
                    {
                        if (oldIndex < 0 || oldIndex > candidate.Count - removed || removed < 1)
                        {
                            throw new ArgumentException("The delta does not identify a current range.");
                        }
                        for (int i = 0; i < removed; i++)
                        {
                            if (!SameItem(candidate[oldIndex + i].Item, (T)arguments.OldItems![i]!))
                            {
                                throw new ArgumentException("The delta's old items do not match the accepted projection.");
                            }
                        }
                        var moving = arguments.Action == NotifyCollectionChangedAction.Move ? candidate.GetRange(oldIndex, removed) : null;
                        candidate.RemoveRange(oldIndex, removed);
                        if (moving is not null) { candidate.InsertRange(newIndex, moving); }
                    }
                    if (arguments.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace)
                    {
                        if (newIndex < 0 || newIndex > candidate.Count || arguments.NewItems is not { Count: > 0 } added)
                        {
                            throw new ArgumentException("The delta does not supply valid new items and insertion index.");
                        }
                        candidate.InsertRange(newIndex, added.Cast<T>().Select(project));
                    }
                    Publish(candidate);
                    if (dirty) { Reconcile(); }
                }
            }
            catch (Exception error)
            {
                synchronized = false;
                throw new InvalidOperationException($"Could not project {arguments.Action} for {control.GetType().Name}. " +
                    "The next collection change will reconcile from the source.", error);
            }
        }

        void Reconcile()
        {
            int attempts = 0;
            do
            {
                if (++attempts > 32) { throw new InvalidOperationException("The items source changed repeatedly during projection."); }
                dirty = false;
                var candidate = new List<Entry<T, TPresentation>>();
                var previous = accepted.ToLookup(entry => entry.Item);
                foreach (T item in source)
                {
                    var entry = previous[item].FirstOrDefault(old => SameItem(old.Item, item));
                    candidate.Add(entry ?? project(item));
                }
                Publish(candidate);
            } while (dirty);
        }

        void Publish(List<Entry<T, TPresentation>> candidate)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in candidate)
            {
                if (string.IsNullOrWhiteSpace(entry.Id) || entry.Presentation is null || !ids.Add(entry.Id))
                {
                    throw new ArgumentException($"Invalid or nonunique item ID '{entry.Id}'.");
                }
            }
            publishing = true;
            try { publish(accepted, candidate); }
            finally { publishing = false; }
            accepted = candidate;
            synchronized = true;
        }
    }

    private static bool SameItem<T>(T first, T second) =>
        typeof(T).IsValueType ? EqualityComparer<T>.Default.Equals(first, second) : ReferenceEquals(first, second);

    private sealed record Entry<T, TPresentation>(string Id, T Item, TPresentation Presentation);

    private sealed class Lease(Control control, Action restore, Action suspend) : IDisposable
    {
        private bool _released;
        internal Action Restore { get; } = restore;
        public void Dispose() => Release(restore: true);
        internal void Release(bool restore)
        {
            control.VerifyAccess();
            if (_released) { return; }
            _released = true;
            Attachments.Remove(control);
            suspend();
            if (restore) { Restore(); }
        }
    }

    private sealed class Inspection(Func<string, PropertyValueLayer, string?>? tryEdit) : IPropertyInspectionSource
    {
        private ImmutableArray<PropertyRow> _properties = [];
        public event EventHandler? Changed;
        public IReadOnlyList<PropertyRow> GetProperties() => _properties;
        public bool TrySetLocalValue(string id, object? value, out string? error) => Edit(id, new(true, value), out error);
        public bool TryClearLocalValue(string id, out string? error) => Edit(id, default, out error);
        internal void Publish(ImmutableArray<PropertyRow> properties)
        {
            _properties = properties;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        private bool Edit(string id, PropertyValueLayer value, out string? error)
        {
            error = tryEdit is null ? "This inspection source is read-only." : tryEdit(id, value);
            return error is null;
        }
    }
}
