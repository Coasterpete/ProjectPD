using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Platform;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed class Win32Accessibility : IDisposable
{
    internal const int Unavailable = unchecked((int)0x80040201);
    internal const int Disabled = unchecked((int)0x80040200);
    internal const int InvalidAction = unchecked((int)0x80131509);
    internal const int TimedOut = unchecked((int)0x80131505);
    private readonly ConcurrentDictionary<int, UiaProvider> _providers = new();
    private readonly InputManager _input;
    private readonly IPlatformDispatcher _dispatcher;
    private readonly Dictionary<int, (Visual Visual, string? Item)> _actions = [];
    private Dictionary<(Visual Visual, string? Item), int> _ids = [];
    private volatile ReadTree _read = ReadTree.Empty;
    private VisualSnapshot? _presented;
    private double _scale;
    private nint _hwnd;
    private int _nextId;
    private bool _active;

    internal Win32Accessibility(nint hwnd, InputManager input)
    {
        _hwnd = hwnd;
        _input = input;
        _dispatcher = input.Tree.Dispatcher;
        input.Tree.InputFocusChanged += FocusChanged;
    }

    internal nint Handle => Volatile.Read(ref _hwnd);
    internal ReadTree Read => _read;
    internal UiaProvider Provider(int id) => _providers.GetOrAdd(id, key => new UiaProvider(this, key));

    internal nint GetObject(nuint wParam, nint lParam)
    {
        Activate();
        nint provider = Provider(0).Query<IUiaSimple>();
        try { return NativeMethods.UiaReturnRawElementProvider(Handle, wParam, lParam, provider); }
        finally { UiaProvider.Release(provider); }
    }

    internal void Activate()
    {
        if (_active) { return; }
        _active = true;
        Publish();
    }

    internal void Present(VisualSnapshot? frame, double scale)
    {
        _presented = frame;
        _scale = scale;
        Publish();
    }

    internal void NativeStateChanged() => Publish();

    private void FocusChanged(Visual? focused)
    {
        // Focus callbacks can be raised inside control activation and layout transactions.
        InteractionDispatch.Current.Enqueue(() => { if (Handle != 0) { Publish(); } });
    }

    private void Publish()
    {
        if (!_active || Handle == 0) { return; }
        Point origin = default;
        bool visible = NativeMethods.IsWindowVisible(Handle) != 0 && NativeMethods.IsIconic(Handle) == 0 &&
            NativeMethods.ClientToScreen(Handle, ref origin) != 0;
        bool windowEnabled = NativeMethods.IsWindowEnabled(Handle) != 0;
        var previous = Read;
        var nodes = new Dictionary<int, Node>();
        var links = new Dictionary<int, List<int>>();
        var ids = new Dictionary<(Visual, string?), int>();
        _actions.Clear();
        int focused = -1;
        var rootBounds = visible && NativeMethods.GetClientRect(Handle, out var rect) != 0
            ? new UiaRect(origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top) : default;
        nodes.Add(0, new(-1, -1, new(SemanticRole.Group, null, Enabled: windowEnabled), rootBounds, false, []));
        if (visible && _presented is { } frame)
        {
            var tree = _input.Tree;
            var parents = new int[frame.NodeCount];
            var snapshots = frame.Nodes;
            for (int index = 0; index < snapshots.Length; index++)
            {
                var snapshot = snapshots[index];
                int parent = snapshot.Parent < 0 ? 0 : parents[snapshot.Parent];
                parents[index] = parent;
                Visual visual = snapshot.Visual;
                if (!snapshot.Placement.IsVisible || !frame.IsCurrentInputPath(visual, tree)) { continue; }
                if (_input.FocusedVisual == visual) { focused = parent; }
                if (snapshot.Parent < 0 || visual is not IAccessibleVisual accessible) { continue; }
                SemanticControl data = accessible.ReadAccessibility();
                if (data.Role == SemanticRole.TabItem) { continue; } // Logical tab items provide the selection pattern.
                int id = Add(visual, null, parent, -1, data, snapshot.Placement.LocalBounds, false);
                parents[index] = id;
                if (_input.FocusedVisual == visual) { focused = id; }

                if (data.Items.IsDefaultOrEmpty) { continue; }
                var entries = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var item in data.Items)
                {
                    int holder = item.ParentId is { } key ? entries.GetValueOrDefault(key, id) : id;
                    var detail = new SemanticControl(item.Role, item.Name, SemanticPatterns.Item, true, data.Enabled);
                    entries[item.Id] = Add(visual, item.Id, holder, id, detail, item.Bounds, item.Selected);
                }
                if (data.Role == SemanticRole.Tabs && _input.FocusedVisual is { } focus &&
                    frame.Find(focus)?.Placement is { } focusPlacement)
                {
                    double x = origin.X + focusPlacement.LocalToViewport.OffsetX * _scale;
                    double y = origin.Y + focusPlacement.LocalToViewport.OffsetY * _scale;
                    foreach (int item in entries.Values)
                    {
                        if (nodes[item].Bounds.Contains(x + 1, y + 1)) { focused = item; break; }
                    }
                }
            }

            int Add(Visual visual, string? item, int parent, int container, SemanticControl data, Rect2D? local, bool selected)
            {
                var key = (visual, item);
                if (!_ids.TryGetValue(key, out int id)) { id = checked(++_nextId); }
                _actions[id] = key;
                ids[key] = id;
                UiaRect bounds = default;
                if (local is { } area)
                {
                    try
                    {
                        var clipped = frame.GetClippedBounds(visual, area);
                        if (clipped.Width > 0 && clipped.Height > 0)
                        {
                            bounds = new(origin.X + clipped.X * _scale, origin.Y + clipped.Y * _scale,
                                clipped.Width * _scale, clipped.Height * _scale);
                        }
                    }
                    catch (ArithmeticException) { }
                }
                nodes.Add(id, new(parent, container, data with { Enabled = windowEnabled && data.Enabled, Items = default }, bounds, selected, []));
                if (!links.TryGetValue(parent, out var children)) { links[parent] = children = []; }
                children.Add(id);
                return id;
            }
        }
        foreach (var (id, children) in links) { nodes[id] = nodes[id] with { Children = [.. children] }; }
        _ids = ids;
        _read = new(nodes, focused);
        foreach (int id in _providers.Keys)
        {
            if (!nodes.ContainsKey(id)) { _providers.TryRemove(id, out _); }
        }
        if (NativeMethods.UiaClientsAreListening() != 0) { NotifyChanges(previous, _read); }
    }

    internal int Perform(int id, SemanticAction action, object? value)
    {
        if (Handle == 0) { return Unavailable; }
        if (_dispatcher.CheckAccess()) { return Execute(); }
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _dispatcher.Post(() =>
            {
                if (!completion.Task.IsCompleted) { completion.TrySetResult(Execute()); }
            });
        }
        catch (InvalidOperationException) { return Unavailable; }
        if (completion.Task.Wait(750)) { return completion.Task.Result; }
        completion.TrySetResult(TimedOut);
        return TimedOut;

        int Execute()
        {
            try
            {
                if (Handle == 0 || !_actions.TryGetValue(id, out var target) || _input.PresentedSnapshot is not { } frame ||
                    !frame.IsCurrentInputPath(target.Visual, _input.Tree) || target.Visual is not IAccessibleVisual accessible)
                {
                    return Unavailable;
                }
                if (NativeMethods.IsWindowEnabled(Handle) == 0 || !target.Visual.IsEffectivelyEnabled) { return Disabled; }
                if (action == SemanticAction.Focus && NativeMethods.GetFocus() != Handle) { NativeMethods.SetFocus(Handle); }
                return accessible.PerformAccessibilityAction(action, target.Item, value) ? 0 : InvalidAction;
            }
            catch (ArgumentException) { return unchecked((int)0x80070057); }
            catch (InvalidOperationException) { return InvalidAction; }
        }
    }

    private void NotifyChanges(ReadTree previous, ReadTree next)
    {
        if (next.Focus >= 0 && previous.Focus != next.Focus) { Raise(next.Focus, 20005); }
        foreach (var (id, current) in next.Nodes)
        {
            if (!previous.Nodes.TryGetValue(id, out var old)) { continue; }
            if (current.Selected && !old.Selected) { Raise(id, 20012); }
            if (current.Data.Enabled != old.Data.Enabled) { Property(id, 30010, old.Data.Enabled, current.Data.Enabled, 11); }
            if (current.Selected != old.Selected) { Property(id, 30079, old.Selected, current.Selected, 11); }
            if (current.Data.Checked != old.Data.Checked) { Property(id, 30086, old.Data.Checked, current.Data.Checked, 3); }
            if (current.Data.Text != old.Data.Text) { QueueProperty(id, 30045, old.Data.Text, current.Data.Text); }
            if (current.Data.Range?.Value != old.Data.Range?.Value) { QueueProperty(id, 30047, old.Data.Range?.Value, current.Data.Range?.Value); }
        }

        void Raise(int id, int kind)
        {
            var provider = Provider(id);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                nint pointer = provider.Query<IUiaSimple>();
                try { if (Handle != 0 && Read.Nodes.ContainsKey(id)) { NativeMethods.UiaRaiseAutomationEvent(pointer, kind); } }
                finally { UiaProvider.Release(pointer); }
            });
        }

        void Property(int id, int property, bool before, bool after, ushort type) =>
            QueueProperty(id, property, type == 11 ? before : (object)(before ? 1 : 0),
                type == 11 ? after : (object)(after ? 1 : 0));

        void QueueProperty(int id, int property, object? before, object? after)
        {
            var provider = Provider(id);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                nint pointer = provider.Query<IUiaSimple>();
                try
                {
                    if (Handle != 0 && Read.Nodes.ContainsKey(id)) { RaiseProperty(pointer, property, before, after); }
                }
                finally { UiaProvider.Release(pointer); }
            });
        }
    }

    private static unsafe void RaiseProperty(nint provider, int id, object? before, object? after)
    {
        if (!OperatingSystem.IsWindows()) { return; }
        UiaVariant oldValue = default, newValue = default;
        try
        {
            Marshal.GetNativeVariantForObject(before, (nint)(&oldValue));
            Marshal.GetNativeVariantForObject(after, (nint)(&newValue));
            NativeMethods.UiaRaiseAutomationPropertyChangedEvent(provider, id, oldValue, newValue);
        }
        finally
        {
            NativeMethods.VariantClear((nint)(&oldValue));
            NativeMethods.VariantClear((nint)(&newValue));
        }
    }

    public void Dispose()
    {
        nint hwnd = Interlocked.Exchange(ref _hwnd, 0);
        if (hwnd == 0) { return; }
        _input.Tree.InputFocusChanged -= FocusChanged;
        _read = ReadTree.Empty;
        _actions.Clear();
        _ids.Clear();
        _presented = null;
        NativeMethods.UiaReturnRawElementProvider(hwnd, 0, 0, 0);
        if (_providers.TryGetValue(0, out var root))
        {
            nint provider = root.Query<IUiaSimple>();
            try { NativeMethods.UiaDisconnectProvider(provider); }
            finally { UiaProvider.Release(provider); }
        }
        _providers.Clear();
    }

    internal sealed record Node(int Parent, int Container, SemanticControl Data, UiaRect Bounds, bool Selected, ImmutableArray<int> Children);
    internal sealed record ReadTree(IReadOnlyDictionary<int, Node> Nodes, int Focus)
    {
        internal static readonly ReadTree Empty = new(ImmutableDictionary<int, Node>.Empty, -1);
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("oleaut32.dll")] internal static partial int VariantClear(nint value);
}
