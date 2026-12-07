using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Input;

namespace PD.Designer.App;

using Key = Avalonia.Input.Key;
using KeyModifiers = Avalonia.Input.KeyModifiers;

internal enum ShortcutScope
{
    Global, Artboard, Hierarchy, Graph, Timeline, Vector, Resources, GeneratedSource, TextEditing, Preview, Toolbox, Inspector, Dialog
}

internal readonly record struct DesignerShortcut(ShortcutScope Scope, Key Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    internal const KeyModifiers SupportedModifiers = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Meta;
    internal KeyGesture Gesture => new(Key, Modifiers);

    internal bool IsValid => Enum.IsDefined(Scope) && Enum.IsDefined(Key) && (Modifiers & ~SupportedModifiers) == 0 &&
        Key is not (Key.None or Key.Tab or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.CapsLock or Key.NumLock or Key.Scroll or
            Key.ImeProcessed or Key.System or Key.DeadCharProcessed) &&
        (Scope != ShortcutScope.TextEditing || !IsReservedForText) &&
        (Scope != ShortcutScope.Preview || HasCommandModifier || Key is >= Key.F1 and <= Key.F24);

    private bool HasCommandModifier => (Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0;
    internal bool IsReservedForText => !HasCommandModifier && Key is not (>= Key.F1 and <= Key.F24) ||
        (Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == (KeyModifiers.Control | KeyModifiers.Alt) ||
        Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or
            Key.Insert or Key.Delete or Key.Back ||
        (Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && Key is Key.A or Key.C or Key.V or Key.X or Key.Y or Key.Z;

    internal static DesignerShortcut Capture(ShortcutScope scope, KeyEventArgs e) =>
        new(scope, e.Key, e.KeyModifiers & SupportedModifiers);
}

internal sealed class AvaloniaDesignerKeymap(SettingsStore store)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private const string BindingsEntry = "bindings";
    private readonly Dictionary<string, ShortcutScope[]> _scopes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DesignerShortcut[]> _defaults = new(StringComparer.Ordinal);
    private Dictionary<string, DesignerShortcut[]> _overrides = new(StringComparer.Ordinal);
    private Dictionary<DesignerShortcut, string> _lookup = [];

    internal void Register(string id, ShortcutScope[] scopes, DesignerShortcut[] defaults)
    {
        _scopes.Add(id, scopes);
        _defaults.Add(id, defaults);
    }

    internal IReadOnlyList<ShortcutScope> Scopes(string id) => _scopes[id];
    internal IReadOnlyList<DesignerShortcut> Bindings(string id) => Effective(_overrides, id);
    internal bool Customized(string id) => _overrides.ContainsKey(id);
    internal string? Resolve(DesignerShortcut shortcut) => _lookup.GetValueOrDefault(shortcut);
    internal string? Conflict(string id, DesignerShortcut shortcut) => Resolve(shortcut) is { } owner && owner != id ? owner : null;

    internal void Load()
    {
        _lookup = Validate(_overrides);
        if (!store.TryGet(BindingsEntry, out var value)) { return; }
        try
        {
            var candidate = ReadBindings(value);
            _lookup = Validate(candidate);
            _overrides = candidate;
        }
        catch (Exception error) when (SettingsStore.IsReadFailure(error))
        {
            store.Diagnostics.Add($"Loaded default shortcuts. {error.Message}");
        }
    }

    internal void Assign(string id, DesignerShortcut shortcut, bool reassign)
    {
        var candidate = Copy();
        if (Conflict(id, shortcut) is { } owner && reassign)
        {
            candidate[owner] = [.. Bindings(owner).Where(binding => binding != shortcut)];
        }
        if (!Bindings(id).Contains(shortcut)) { candidate[id] = [.. Bindings(id), shortcut]; }
        Commit(candidate);
    }

    internal void Remove(string id, DesignerShortcut shortcut)
    {
        var candidate = Copy();
        candidate[id] = [.. Bindings(id).Where(binding => binding != shortcut)];
        Commit(candidate);
    }

    internal void Restore(string id, bool reassign)
    {
        var candidate = Copy();
        candidate.Remove(id);
        if (reassign)
        {
            foreach (var binding in _defaults[id])
            {
                if (Conflict(id, binding) is { } owner)
                {
                    candidate[owner] = [.. Effective(candidate, owner).Where(value => value != binding)];
                }
            }
        }
        Commit(candidate);
    }

    internal IEnumerable<string> RestoreConflicts(string id) =>
        _defaults[id].Select(binding => Conflict(id, binding)).OfType<string>().Distinct();

    internal void RestoreAll() => Commit(new(StringComparer.Ordinal));

    internal void Import(string path)
    {
        var entries = store.ReadImport(path);
        Commit(ReadBindings(entries[BindingsEntry]));
    }

    internal void Export(string path) => store.Export(path, new()
    {
        [BindingsEntry] = JsonSerializer.SerializeToNode(_defaults.Keys.Order(StringComparer.Ordinal)
            .ToDictionary(id => id, id => Effective(_overrides, id)), Json)
    });

    private Dictionary<string, DesignerShortcut[]> Copy() => new(_overrides, StringComparer.Ordinal);
    private DesignerShortcut[] Effective(Dictionary<string, DesignerShortcut[]> settings, string id) =>
        settings.TryGetValue(id, out var bindings) ? bindings : _defaults[id];

    private static Dictionary<string, DesignerShortcut[]> ReadBindings(JsonNode? node) =>
        node.Deserialize<Dictionary<string, DesignerShortcut[]>>(Json) ?? throw new FormatException("Expected keymap bindings.");

    private Dictionary<DesignerShortcut, string> Validate(Dictionary<string, DesignerShortcut[]> candidate)
    {
        foreach (string id in candidate.Keys)
        {
            if (!_defaults.ContainsKey(id)) { throw new FormatException($"Unknown Designer command '{id}'."); }
        }
        var lookup = new Dictionary<DesignerShortcut, string>();
        foreach (string id in _defaults.Keys)
        {
            if (Effective(candidate, id) is not { Length: <= 32 } bindings)
            {
                throw new FormatException($"{id} must have a list of up to 32 shortcuts.");
            }
            foreach (var shortcut in bindings)
            {
                if (!shortcut.IsValid || !_scopes[id].Contains(shortcut.Scope))
                {
                    throw new FormatException($"Invalid shortcut or scope for {id}.");
                }
                if (!lookup.TryAdd(shortcut, id))
                {
                    throw new FormatException($"{shortcut.Gesture} in {shortcut.Scope} is already assigned to {lookup[shortcut]}.");
                }
            }
        }
        return lookup;
    }

    private void Commit(Dictionary<string, DesignerShortcut[]> candidate)
    {
        var lookup = Validate(candidate);
        foreach (string id in candidate.Keys.Where(id => candidate[id].SequenceEqual(_defaults[id])).ToArray())
        {
            candidate.Remove(id);
        }
        if (store.ReadOnly) { throw new IOException("Designer shortcuts are read-only for this session."); }
        store.Put(BindingsEntry, JsonSerializer.SerializeToNode(candidate, Json));
        store.Save();
        if (store.ReadOnly) { throw new IOException("Designer shortcuts are read-only for this session."); }
        _overrides = candidate;
        _lookup = lookup;
    }
}
