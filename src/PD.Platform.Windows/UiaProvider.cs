using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using PD.Core;
using static PD.Platform.Windows.Win32Accessibility;

namespace PD.Platform.Windows;

[GeneratedComClass]
internal sealed partial class UiaProvider(Win32Accessibility owner, int id) :
    IUiaSimple, IUiaFragment, IUiaRoot, IUiaInvoke, IUiaToggle, IUiaSelection, IUiaSelectionItem, IUiaValue, IUiaRange
{
    private static readonly StrategyBasedComWrappers Com = new();
    private readonly WeakReference<Win32Accessibility> _owner = new(owner);

    internal nint Query<T>() where T : class
    {
        nint unknown = Com.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);
        try
        {
            Guid iid = typeof(T).GUID;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out nint typed));
            return typed;
        }
        finally { Release(unknown); }
    }

    internal static void Release(nint pointer)
    {
        if (pointer != 0) { Marshal.Release(pointer); }
    }

    private Win32Accessibility? Live => _owner.TryGetTarget(out var target) && target.Handle != 0 ? target : null;
    private Node? Current => Live?.Read.Nodes.GetValueOrDefault(id);

    public int Options(out int options)
    {
        options = 2; // Server-side provider. Calls may arrive on arbitrary UIA client threads.
        return 0;
    }

    public int Pattern(int pattern, out nint provider)
    {
        provider = 0;
        if (Current is not { } row) { return Unavailable; }
        var patterns = row.Data.Patterns;
        provider = pattern switch
        {
            10000 when patterns.HasFlag(SemanticPatterns.Invoke) => Query<IUiaInvoke>(),
            10001 when patterns.HasFlag(SemanticPatterns.Selection) => Query<IUiaSelection>(),
            10002 when patterns.HasFlag(SemanticPatterns.Text) => Query<IUiaValue>(),
            10003 when patterns.HasFlag(SemanticPatterns.Range) => Query<IUiaRange>(),
            10010 when patterns.HasFlag(SemanticPatterns.Item) => Query<IUiaSelectionItem>(),
            10015 when patterns.HasFlag(SemanticPatterns.Toggle) => Query<IUiaToggle>(),
            _ => 0
        };
        return 0;
    }

    public int Property(int property, nint variant)
    {
        Marshal.WriteInt16(variant, 0);
        var state = Live?.Read;
        if (state is null || !state.Nodes.TryGetValue(id, out var row)) { return Unavailable; }
        var data = row.Data;
        object? value = property switch
        {
            30002 => Environment.ProcessId,
            30003 => id == 0 ? 50032 : ControlType(data.Role),
            30005 => data.Name,
            30008 => state.Focus == id,
            30009 => data.Focusable,
            30010 => data.Enabled,
            30011 when id != 0 => id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            30016 or 30017 => true,
            30022 => row.Bounds.Width <= 0 || row.Bounds.Height <= 0,
            30024 => "ProjectPD",
            30031 => data.Patterns.HasFlag(SemanticPatterns.Invoke),
            30033 => data.Patterns.HasFlag(SemanticPatterns.Range),
            30036 => data.Patterns.HasFlag(SemanticPatterns.Item),
            30037 => data.Patterns.HasFlag(SemanticPatterns.Selection),
            30041 => data.Patterns.HasFlag(SemanticPatterns.Toggle),
            30043 => data.Patterns.HasFlag(SemanticPatterns.Text),
            30045 => data.Text,
            30046 when data.Patterns.HasFlag(SemanticPatterns.Text) => data.ReadOnly,
            30047 => data.Range?.Value,
            30048 when data.Range is not null => data.ReadOnly,
            30049 => data.Range?.Minimum,
            30050 => data.Range?.Maximum,
            30051 => data.Range?.LargeStep,
            30052 => data.Range?.Step,
            30079 when row.Container >= 0 => row.Selected,
            30086 when data.Patterns.HasFlag(SemanticPatterns.Toggle) => data.Checked ? 1 : 0,
            _ => null
        };
        if (value is not null && OperatingSystem.IsWindows()) { Marshal.GetNativeVariantForObject(value, variant); }
        return 0;
    }

    public int Host(out nint provider)
    {
        provider = 0;
        nint hwnd = Live?.Handle ?? 0;
        if (hwnd == 0) { return Unavailable; }
        return id == 0 ? NativeMethods.UiaHostProviderFromHwnd(hwnd, out provider) : 0;
    }

    public int Navigate(int direction, out nint provider)
    {
        provider = 0;
        if (Live is not { } target) { return Unavailable; }
        var tree = target.Read;
        if (!tree.Nodes.TryGetValue(id, out var row)) { return Unavailable; }
        int next = -1;
        switch (direction)
        {
            case 0: next = row.Parent; break;
            case 1 or 2 when tree.Nodes.TryGetValue(row.Parent, out var parent):
                int index = parent.Children.IndexOf(id) + (direction == 1 ? 1 : -1);
                if ((uint)index < (uint)parent.Children.Length) { next = parent.Children[index]; }
                break;
            case 3 when !row.Children.IsEmpty: next = row.Children[0]; break;
            case 4 when !row.Children.IsEmpty: next = row.Children[^1]; break;
        }
        if (next >= 0) { provider = target.Provider(next).Query<IUiaFragment>(); }
        return 0;
    }

    public int RuntimeId(out nint array)
    {
        array = 0;
        if (Current is null) { return Unavailable; }
        if (id == 0) { return 0; }
        int status = ArrayData(3, 2, out array, out nint data);
        if (status != 0) { return status; }
        Marshal.WriteInt32(data, 0, 3); // UiaAppendRuntimeId
        Marshal.WriteInt32(data, 4, id);
        return NativeMethods.SafeArrayUnaccessData(array);
    }

    public int Bounds(out UiaRect bounds)
    {
        var row = Current;
        bounds = row?.Bounds ?? default;
        return row is null ? Unavailable : 0;
    }

    public int EmbeddedRoots(out nint roots)
    {
        roots = 0;
        return Current is null ? Unavailable : 0;
    }

    public int SetFocus() => Act(SemanticAction.Focus);
    public int Root(out nint provider)
    {
        provider = 0;
        if (Live is not { } target || !target.Read.Nodes.ContainsKey(id)) { return Unavailable; }
        provider = target.Provider(0).Query<IUiaRoot>();
        return 0;
    }

    public int FromPoint(double x, double y, out nint provider)
    {
        provider = 0;
        if (id != 0 || Live is not { } target) { return Unavailable; }
        var nodes = target.Read.Nodes;
        if (!nodes.TryGetValue(0, out var root) || !root.Bounds.Contains(x, y)) { return 0; }
        int hit = Find(0);
        provider = target.Provider(hit).Query<IUiaFragment>();
        return 0;

        int Find(int node)
        {
            var children = nodes[node].Children;
            for (int index = children.Length - 1; index >= 0; index--)
            {
                int child = children[index];
                if (nodes[child].Bounds.Contains(x, y)) { return Find(child); }
            }
            return node;
        }
    }

    public int Focused(out nint provider)
    {
        provider = 0;
        if (id != 0 || Live is not { } target) { return Unavailable; }
        if (target.Read.Focus is int focus && focus >= 0) { provider = target.Provider(focus).Query<IUiaFragment>(); }
        return 0;
    }

    public int Invoke() => Act(SemanticAction.Invoke);
    public int Toggle() => Act(SemanticAction.Toggle);
    public int ToggleState(out int state)
    {
        var row = Current;
        state = row?.Data.Checked == true ? 1 : 0;
        return row is null ? Unavailable : 0;
    }

    public int Selected(out nint items)
    {
        items = 0;
        if (Live is not { } target) { return Unavailable; }
        var tree = target.Read;
        if (!tree.Nodes.ContainsKey(id)) { return Unavailable; }
        int[] selected = [.. tree.Nodes.Where(pair => pair.Value.Container == id && pair.Value.Selected).Select(pair => pair.Key)];
        if (selected.Length == 0)
        {
            items = NativeMethods.SafeArrayCreateVector(13, 0, 0);
            return items == 0 ? unchecked((int)0x8007000E) : 0;
        }
        int status = ArrayData(13, selected.Length, out items, out nint data);
        if (status != 0) { return status; }
        for (int index = 0; index < selected.Length; index++)
        {
            Marshal.WriteIntPtr(data, index * IntPtr.Size, target.Provider(selected[index]).Query<IUiaSimple>());
        }
        return NativeMethods.SafeArrayUnaccessData(items);
    }

    public int Multiple(out int enabled)
    {
        enabled = 0;
        return Current is null ? Unavailable : 0;
    }

    public int Required(out int required)
    {
        var row = Current;
        required = row?.Data.RequiresSelection == true ? 1 : 0;
        return row is null ? Unavailable : 0;
    }

    public int Select() => Act(SemanticAction.Select);
    public int Add() => Act(SemanticAction.AddSelection);
    public int Remove() => Act(SemanticAction.RemoveSelection);
    public int IsSelected(out int selected)
    {
        var row = Current;
        selected = row?.Selected == true ? 1 : 0;
        return row is null ? Unavailable : 0;
    }

    public int Container(out nint provider)
    {
        provider = 0;
        if (Live is not { } target || !target.Read.Nodes.TryGetValue(id, out var row)) { return Unavailable; }
        if (row.Container >= 0) { provider = target.Provider(row.Container).Query<IUiaSimple>(); }
        return 0;
    }

    public int SetValue(nint value) => value == 0 ? unchecked((int)0x80070057) : Act(SemanticAction.SetText, Marshal.PtrToStringUni(value));
    public int Value(out nint value)
    {
        var row = Current;
        value = row?.Data.Text is { } text ? Marshal.StringToBSTR(text) : 0;
        return row is null ? Unavailable : 0;
    }

    public int ReadOnly(out int readOnly)
    {
        var row = Current;
        readOnly = row?.Data.ReadOnly == true ? 1 : 0;
        return row is null ? Unavailable : 0;
    }

    public int SetValue(double value) => Act(SemanticAction.SetNumber, value);
    public int Value(out double value) => Number(static range => range.Value, out value);
    public int Maximum(out double value) => Number(static range => range.Maximum, out value);
    public int Minimum(out double value) => Number(static range => range.Minimum, out value);
    public int LargeChange(out double value) => Number(static range => range.LargeStep, out value);
    public int SmallChange(out double value) => Number(static range => range.Step, out value);

    private int Number(Func<SemanticRange, double> read, out double number)
    {
        var range = Current?.Data.Range;
        number = range is null ? 0 : read(range);
        return range is null ? Unavailable : 0;
    }

    private int Act(SemanticAction action, object? value = null) => Live?.Perform(id, action, value) ?? Unavailable;

    private static int ArrayData(ushort kind, int count, out nint array, out nint data)
    {
        array = NativeMethods.SafeArrayCreateVector(kind, 0, (uint)count);
        data = 0;
        if (array == 0) { return unchecked((int)0x8007000E); }
        int status = NativeMethods.SafeArrayAccessData(array, out data);
        if (status != 0) { NativeMethods.SafeArrayDestroy(array); array = 0; }
        return status;
    }

    private static int ControlType(SemanticRole role) => role switch
    {
        SemanticRole.Button => 50000, SemanticRole.Check => 50002, SemanticRole.Combo => 50003, SemanticRole.Edit => 50004,
        SemanticRole.Image => 50006, SemanticRole.ListItem => 50007, SemanticRole.List => 50008, SemanticRole.Menu => 50009,
        SemanticRole.MenuBar => 50010, SemanticRole.MenuItem => 50011, SemanticRole.Progress => 50012, SemanticRole.Radio => 50013,
        SemanticRole.ScrollBar => 50014, SemanticRole.Slider => 50015, SemanticRole.Spinner => 50016, SemanticRole.StatusBar => 50017,
        SemanticRole.Tabs => 50018, SemanticRole.TabItem => 50019, SemanticRole.Text => 50020, SemanticRole.ToolBar => 50021,
        SemanticRole.Tree => 50023, SemanticRole.TreeItem => 50024, SemanticRole.Grid => 50028, SemanticRole.TitleBar => 50037,
        SemanticRole.Separator => 50038, _ => 50026
    };
}
