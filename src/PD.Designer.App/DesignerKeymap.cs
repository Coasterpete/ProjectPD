using System.Text.Json;
using System.Text.Json.Nodes;
using PD.Controls;
using PD.Platform;

namespace PD.Designer.App;

internal enum DesignerCommandContext { Global, Artboard, Hierarchy, Plot }

internal readonly record struct DesignerBinding(string Gesture, DesignerCommandContext Context,
    ShortcutKeyKind Kind = ShortcutKeyKind.Logical)
{
    internal const KeyModifiers ModifierMask = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta;

    internal bool TryGesture(out ShortcutGesture gesture)
    {
        gesture = default;
        if (!Enum.IsDefined(Context) || !Enum.IsDefined(Kind) || string.IsNullOrWhiteSpace(Gesture)) { return false; }
        string[] parts = Gesture.Split('+', StringSplitOptions.TrimEntries);
        string name = parts[^1] switch
        {
            "=" => nameof(Key.OemPlus), "-" => nameof(Key.OemMinus), "," => nameof(Key.OemComma),
            { Length: 1 } digit when char.IsAsciiDigit(digit[0]) => "Digit" + digit,
            var value => value
        };
        if (!Enum.TryParse(name, ignoreCase: true, out Key key) || !Enum.IsDefined(key) ||
            !char.IsAsciiLetter(name[0]) || key is Key.Unknown or Key.Tab or Key.Escape or Key.F10 or Key.ContextMenu ||
            key is >= Key.Shift and <= Key.ScrollLock) { return false; }
        KeyModifiers modifiers = KeyModifiers.None;
        foreach (string part in parts.AsSpan(0, parts.Length - 1))
        {
            var bit = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => KeyModifiers.Control,
                "SHIFT" => KeyModifiers.Shift,
                _ => KeyModifiers.None
            };
            if (bit == KeyModifiers.None || (modifiers & bit) != 0) { return false; }
            modifiers |= bit;
        }
        if (Context == DesignerCommandContext.Global && !modifiers.HasFlag(KeyModifiers.Control) &&
            key is not (>= Key.F1 and <= Key.F12)) { return false; }
        gesture = new(key, modifiers, Kind);
        return true;
    }

    internal static string Format(Key key, KeyModifiers modifiers)
    {
        string name = key switch
        {
            Key.OemPlus => "=", Key.OemMinus => "-", Key.OemComma => ",",
            >= Key.Digit0 and <= Key.Digit9 => ((int)key - (int)Key.Digit0).ToString(),
            _ => key.ToString()
        };
        return ((modifiers & KeyModifiers.Control) != 0 ? "Ctrl+" : "") +
            ((modifiers & KeyModifiers.Shift) != 0 ? "Shift+" : "") + name;
    }
}

internal sealed class DesignerKeymap(SettingsStore? store)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private readonly Dictionary<string, DesignerBinding[]> _defaults = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DesignerBinding[]> _overrides = new(StringComparer.Ordinal);
    private JsonObject? _imported;
    internal SettingsStore? Store => store;
    internal IEnumerable<string> Inactive => store?.Entries().Select(item => item.Key).Where(id => !_defaults.ContainsKey(id)) ?? [];
    internal bool IsOverridden(string id) => _overrides.ContainsKey(id);

    internal void Register(string id, DesignerBinding[] bindings) => _defaults.Add(id, bindings);

    internal void Load()
    {
        if (store is null) { return; }
        foreach (var (id, _) in _defaults)
        {
            if (!store.TryGet(id, out var raw) || raw is null) { continue; }
            try
            {
                var entries = raw.Deserialize<DesignerBinding[]>(Json) ?? throw new FormatException("Expected shortcut entries.");
                _ = Gestures(entries);
                _overrides.Add(id, entries);
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error))
            {
                store.Diagnostics.Add($"Ignored keybindings for {id}. {error.Message}");
            }
        }
        bool removed;
        do
        {
            removed = false;
            foreach (var (id, entries) in _overrides.ToArray())
            {
                try { Replace(id, entries, persist: false); }
                catch (FormatException error)
                {
                    _overrides.Remove(id);
                    store.Diagnostics.Add($"Ignored keybindings for {id}. {error.Message}");
                    removed = true;
                }
            }
        }
        while (removed);
    }

    internal DesignerBinding[] Bindings(string id) => _overrides.GetValueOrDefault(id) ?? _defaults[id];

    internal DesignerKeymap Draft()
    {
        var result = new DesignerKeymap(null);
        foreach (var (id, bindings) in _defaults) { result._defaults.Add(id, bindings); }
        foreach (var (id, bindings) in _overrides) { result._overrides.Add(id, bindings); }
        return result;
    }

    internal bool Commit(DesignerKeymap draft)
    {
        bool changed = false;
        foreach (string id in _defaults.Keys)
        {
            bool had = _overrides.TryGetValue(id, out var before);
            bool has = draft._overrides.TryGetValue(id, out var after);
            if (had == has && (!had || before!.SequenceEqual(after!))) { continue; }
            if (has) { _overrides[id] = after!; }
            else { _overrides.Remove(id); }
            if (has) { store?.Put(id, JsonSerializer.SerializeToNode(after, Json)); }
            else { store?.Remove(id); }
            changed = true;
        }
        if (draft._imported is { } imported)
        {
            foreach (var (id, raw) in imported)
            {
                if (!_defaults.ContainsKey(id)) { changed |= store?.Put(id, raw) == true; }
            }
            draft._imported = null;
        }
        return changed;
    }

    internal void Replace(string id, DesignerBinding[]? bindings, bool persist = true)
    {
        var next = bindings ?? _defaults[id];
        var occupied = Gestures(next);
        foreach (string other in _defaults.Keys)
        {
            if (other == id) { continue; }
            foreach (var binding in Bindings(other))
            {
                if (binding.TryGesture(out var gesture) && occupied.Contains((binding.Context, gesture)))
                {
                    throw new FormatException($"{binding.Gesture} in {binding.Context} is already assigned to {other}.");
                }
            }
        }
        if (bindings is null) { _overrides.Remove(id); }
        else { _overrides[id] = bindings; }
        if (persist && bindings is null) { store?.Remove(id); }
        else if (persist) { store?.Put(id, JsonSerializer.SerializeToNode(bindings, Json)); }
    }

    private static HashSet<(DesignerCommandContext Context, ShortcutGesture Gesture)> Gestures(DesignerBinding[] bindings)
    {
        if (bindings.Length > 16) { throw new FormatException("A command can have up to 16 shortcuts."); }
        var occupied = new HashSet<(DesignerCommandContext Context, ShortcutGesture Gesture)>();
        foreach (var binding in bindings)
        {
            if (!binding.TryGesture(out var gesture) || !occupied.Add((binding.Context, gesture)))
            {
                throw new FormatException($"Invalid or duplicate shortcut: {binding.Gesture}.");
            }
        }
        return occupied;
    }

    internal void ResetAll()
    {
        foreach (string id in _overrides.Keys) { store?.Remove(id); }
        _overrides.Clear();
    }

    internal void Import(JsonObject raw)
    {
        var candidate = new DesignerKeymap(null);
        foreach (var (id, defaults) in _defaults) { candidate.Register(id, defaults); }
        // Install all overrides before validating, so two commands can exchange gestures.
        foreach (var (id, value) in raw)
        {
            if (_defaults.ContainsKey(id) && value is not null)
            {
                candidate._overrides.Add(id, value.Deserialize<DesignerBinding[]>(Json) ?? throw new FormatException("Expected shortcut entries."));
            }
        }
        foreach (var (id, bindings) in candidate._overrides.ToArray()) { candidate.Replace(id, bindings, persist: false); }
        ResetAll();
        foreach (var (id, bindings) in candidate._overrides) { _overrides.Add(id, bindings); }
        _imported = raw;
    }

    internal bool Matches(string id, DesignerCommandContext context, KeyInput input) => Bindings(id).Any(binding =>
        binding.Context == context && binding.TryGesture(out var gesture) &&
        gesture.Modifiers == (input.Modifiers & DesignerBinding.ModifierMask) &&
        gesture.Key == (gesture.KeyKind == ShortcutKeyKind.Physical ? input.PhysicalKey : input.LogicalKey));
}
