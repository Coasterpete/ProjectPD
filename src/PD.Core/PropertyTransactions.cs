namespace PD.Core;

internal readonly record struct EffectiveValue(object? Value, PropertyValueSource Source);

internal readonly record struct PropertyEdit(PropertyObject Owner, PropertyDefinition Property, object? Value,
    bool Set = true, bool HasKey = false, PropertyValueSource Layer = PropertyValueSource.Local)
{
    internal static PropertyEdit Write<T>(PropertyObject owner, Property<T> property, T value) =>
        new(owner, property, value);

    internal static PropertyEdit Write<T>(PropertyObject owner, PropertyKey<T> key, T value) =>
        new(owner, key.Property, value, HasKey: true);
}

public abstract partial class PropertyObject
{
    [ThreadStatic] private static PropertyBatch? s_preview;
    private Dictionary<PropertyDefinition, EffectiveValue>? _layers;
    private Dictionary<PropertyDefinition, object?>? _boundValues;
    private Dictionary<PropertyDefinition, object?>? _animatedValues;

    internal virtual bool NeedsPropertyBatch => false;
    internal virtual void CollectDependentEdits(PropertyBatch batch) { }
    internal virtual Action? StageEffectiveValues(PropertyBatch batch) => null;

    internal static void ApplyEdits(IReadOnlyList<PropertyEdit> edits, Action? onCommit = null)
    {
        VerifyMutationAllowed();
        var batch = new PropertyBatch();
        batch.Prepare(edits);
        batch.Commit(onCommit, admit: batch.HasEdits);
    }

    private bool ReadLocal(PropertyDefinition property, out object? stored)
    {
        if (s_preview is { } batch && batch.TryGetEdit(this, property, out PropertyEdit edit))
        {
            stored = edit.Value;
            return edit.Set;
        }
        return ReadCommittedLocal(property, out stored);
    }

    private bool ReadCommittedLocal(PropertyDefinition property, out object? stored)
    {
        stored = null;
        return _values is not null && _values.TryGetValue(property, out stored);
    }

    internal EffectiveValue ReadUnanimated(PropertyDefinition property) => ReadEffective(property, includeAnimation: false);

    private EffectiveValue ReadEffective(PropertyDefinition property, bool includeAnimation = true)
    {
        if (s_preview is not { } batch) { return ReadCommitted(property, includeAnimation); }
        var validation = batch.ValidationEdit;
        if (validation is { Set: true } validating &&
            ReferenceEquals(this, validating.Owner) && property == validating.Property)
        {
            return new(validating.Value, validating.Layer);
        }
        if (includeAnimation && validation is null &&
            ReadOverlay(property, PropertyValueSource.Animation, out object? animated))
        {
            return new(animated, PropertyValueSource.Animation);
        }
        if (ReadOverlay(property, PropertyValueSource.Binding, out object? bound))
        {
            return new(bound, PropertyValueSource.Binding);
        }
        if (ReadLocal(property, out object? value)) { return new(value, PropertyValueSource.Local); }
        Dictionary<PropertyDefinition, EffectiveValue>? layers =
            batch.ReadLayers(this);
        return layers is not null && layers.TryGetValue(property, out EffectiveValue result)
            ? result : new(property.DefaultValue, PropertyValueSource.Default);
    }

    private EffectiveValue ReadCommitted(PropertyDefinition property, bool includeAnimation = true)
    {
        if (includeAnimation && _animatedValues is { } animations && animations.TryGetValue(property, out var animated))
        {
            return new(animated, PropertyValueSource.Animation);
        }
        if (_boundValues is { } bindings && bindings.TryGetValue(property, out var bound))
        {
            return new(bound, PropertyValueSource.Binding);
        }
        if (ReadCommittedLocal(property, out object? value)) { return new(value, PropertyValueSource.Local); }
        return _layers is not null && _layers.TryGetValue(property, out EffectiveValue result)
            ? result : new(property.DefaultValue, PropertyValueSource.Default);
    }

    private bool ReadOverlay(PropertyDefinition property, PropertyValueSource layer, out object? value)
    {
        if (s_preview is { HasOverlayEdits: true } batch && batch.TryGetEdit(this, property, out var edit, layer))
        {
            value = edit.Value;
            return edit.Set;
        }
        return ReadCommittedLayer(property, layer, out value);
    }

    private bool ReadCommittedLayer(PropertyDefinition property, PropertyValueSource layer, out object? value)
    {
        if (layer == PropertyValueSource.Local) { return ReadCommittedLocal(property, out value); }
        var values = layer == PropertyValueSource.Animation ? _animatedValues : _boundValues;
        value = null;
        return values?.TryGetValue(property, out value) == true;
    }

    internal static bool RuntimeValuesEqual(PropertyDefinition property, object? first, object? second) =>
        first is double a && second is double b
            ? BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b)
            : property.ValuesEqual(first, second);

    private readonly record struct PropertyNotification(PropertyObject Owner, PropertyChange Change, bool AffectsValue);

    internal sealed class PropertyBatch
    {
        private readonly Dictionary<(PropertyObject Owner, PropertyDefinition Property, PropertyValueSource Layer), PropertyEdit> _edits = [];
        private HashSet<(PropertyObject Owner, PropertyDefinition Property)>? _recorded;
        private HashSet<Visual>? _cascade;
        private readonly HashSet<PropertyObject> _owners = new(ReferenceEqualityComparer.Instance);
        private readonly List<PropertyNotification> _notifications = [];
        private List<Action>? _commitActions;
        private HashSet<object>? _reservations;
        private Visual? _moving;
        private Visual? _newParent;
        private Visual? _detaching;
        internal PropertyEdit? ValidationEdit { get; private set; }
        private Dictionary<PropertyObject, Dictionary<PropertyDefinition, EffectiveValue>?>? _plannedLayers;
        internal bool HasOverlayEdits { get; private set; }

        internal bool HasEdits => _edits.Count != 0;
        internal bool Reserve(object instance) => (_reservations ??= new(ReferenceEqualityComparer.Instance)).Add(instance);
        internal void OnCommit(Action action) => (_commitActions ??= []).Add(action);

        internal Dictionary<PropertyDefinition, EffectiveValue>? ReadLayers(PropertyObject owner) =>
            _plannedLayers is { } layers && layers.TryGetValue(owner, out var values) ? values : owner._layers;

        internal bool EffectiveChanged<T>(PropertyObject owner, Property<T> property) =>
            !property.ValuesEqual(owner.ReadCommitted(property).Value, owner.ReadEffective(property).Value);

        internal static Visual? ParentOf(Visual visual)
        {
            if (s_preview is not { } plan) { return visual.Parent; }
            if (ReferenceEquals(plan._moving, visual)) { return plan._newParent; }
            return ReferenceEquals(plan._detaching, visual) ? null : visual.Parent;
        }
        internal static Visual? StyleParentOf(Visual visual) => visual.StyleParent ?? ParentOf(visual);

        internal bool TryGetEdit(PropertyObject owner, PropertyDefinition property, out PropertyEdit edit,
            PropertyValueSource layer = PropertyValueSource.Local) =>
            _edits.TryGetValue((owner, property, layer), out edit);

        internal bool Changed<T>(PropertyObject owner, Property<T> property) =>
            (TryGetEdit(owner, property, out _) || HasOverlayEdits &&
                (TryGetEdit(owner, property, out _, PropertyValueSource.Binding) ||
                 TryGetEdit(owner, property, out _, PropertyValueSource.Animation))) &&
            !RuntimeValuesEqual(property, owner.ReadCommitted(property).Value, owner.ReadEffective(property).Value);

        internal T Previous<T>(PropertyObject owner, Property<T> property) =>
            (T)owner.ReadCommitted(property).Value!;

        internal void Add(PropertyEdit edit)
        {
            PropertyObject owner = edit.Owner;
            PropertyDefinition property = edit.Property;
            owner.VerifyProperty(property);
            if (property.IsReadOnly && !edit.HasKey)
            {
                throw new InvalidOperationException($"Property '{property.Name}' is read-only.");
            }
            bool hadValue = owner.ReadCommittedLayer(property, edit.Layer, out object? old);
            if (hadValue == edit.Set && (!edit.Set || (edit.Layer == PropertyValueSource.Local
                ? property.ValuesEqual(old, edit.Value) : RuntimeValuesEqual(property, old, edit.Value))))
            {
                _edits.Remove((owner, property, edit.Layer));
                return;
            }
            _edits[(owner, property, edit.Layer)] = edit;
            HasOverlayEdits |= edit.Layer != PropertyValueSource.Local;
            _owners.Add(owner);
            if (owner is Visual visual && edit.Layer != PropertyValueSource.Animation &&
                (property.ValueOptions != PropertyValueOptions.None || visual.AffectsValueCascade(property)))
            {
                AddBranch(visual);
            }
        }

        private void AddBranch(Visual visual)
        {
            var cascade = _cascade ??= new(ReferenceEqualityComparer.Instance);
            var pending = new Stack<Visual>();
            pending.Push(visual);
            while (pending.TryPop(out Visual? node) && node is not null)
            {
                if (!cascade.Add(node)) { continue; }
                _owners.Add(node);
                foreach (Visual child in node.ChildNodes) { pending.Push(child); }
                if (node.StyleChild is { } styleChild) { pending.Push(styleChild); }
            }
        }

        internal void Prepare(IReadOnlyList<PropertyEdit> edits, Visual? moving = null, Visual? newParent = null,
            Visual? detaching = null)
        {
            _moving = moving;
            _newParent = newParent;
            _detaching = detaching;
            if (moving is not null) { AddBranch(moving); }
            if (detaching is not null) { AddBranch(detaching); }
            Validate(() =>
            {
                s_preview = this;
                try
                {
                    foreach (PropertyEdit edit in edits) { Add(edit); }
                    foreach (PropertyObject owner in _owners.ToArray()) { owner.CollectDependentEdits(this); }
                    if (_cascade is { } cascade)
                    {
                        _plannedLayers = new(ReferenceEqualityComparer.Instance);
                        foreach (Visual visual in cascade) { PrepareEnabled(visual); }
                        foreach (Visual visual in cascade) { PrepareLayers(visual); }
                    }

                    foreach (PropertyEdit edit in _edits.Values)
                    {
                        ValidationEdit = edit;
                        try
                        {
                            edit.Property.ValidateFor(edit.Owner, edit.Owner.ReadEffective(edit.Property).Value, true);
                        }
                        finally { ValidationEdit = null; }
                        Record(edit.Owner, edit.Property, checkLocal: true);
                    }
                    if (_plannedLayers is { } plannedLayers)
                    {
                        foreach (var (owner, layers) in plannedLayers)
                        {
                            if (layers is not null)
                            {
                                foreach (PropertyDefinition property in layers.Keys) { RecordLayer(owner, property); }
                            }
                            if (owner._layers is not null)
                            {
                                foreach (PropertyDefinition property in owner._layers.Keys)
                                {
                                    if (layers?.ContainsKey(property) != true) { RecordLayer(owner, property); }
                                }
                            }
                        }
                    }
                    foreach (PropertyObject owner in _owners)
                    {
                        if (owner.StageEffectiveValues(this) is { } commit) { OnCommit(commit); }
                    }
                }
                finally { s_preview = null; }
            });
        }

        private void PrepareEnabled(Visual visual)
        {
            bool enabled = visual.IsEnabled;
            for (Visual? parent = ParentOf(visual); enabled && parent is not null; parent = ParentOf(parent))
            {
                enabled = parent.IsEnabled;
            }
            if (enabled != Previous(visual, Visual.IsEffectivelyEnabledProperty))
            {
                Add(Visual.EnabledEdit(visual, enabled));
            }
        }

        private void PrepareLayers(Visual visual)
        {
            var plannedLayers = _plannedLayers!;
            if (plannedLayers.ContainsKey(visual)) { return; }
            if (StyleParentOf(visual) is { } parent && _cascade!.Contains(parent)) { PrepareLayers(parent); }
            Dictionary<PropertyDefinition, EffectiveValue>? layers = null;
            foreach (PropertyDefinition property in PropertyDefinition.GetLayeredProperties(visual.GetType()))
            {
                EffectiveValue? resolved = null;
                if ((property.ValueOptions & PropertyValueOptions.Styleable) != 0)
                {
                    resolved = Visual.ResolveStyle?.Invoke(visual, property);
                }
                if (resolved is null && (property.ValueOptions & PropertyValueOptions.Inherits) != 0)
                {
                    for (Visual? ancestor = StyleParentOf(visual); ancestor is not null; ancestor = StyleParentOf(ancestor))
                    {
                        if (!property.TargetType.IsInstanceOfType(ancestor)) { continue; }
                        EffectiveValue candidate = ancestor.ReadUnanimated(property);
                        if (candidate.Source == PropertyValueSource.Default) { continue; }
                        resolved = new(candidate.Value, PropertyValueSource.Inherited);
                        break;
                    }
                }
                if (resolved is { } value) { (layers ??= [])[property] = value; }
            }
            plannedLayers.Add(visual, layers);
        }

        private void RecordLayer(PropertyObject owner, PropertyDefinition property)
        {
            Record(owner, property, checkLocal: false);
        }

        private void Record(PropertyObject owner, PropertyDefinition property, bool checkLocal)
        {
            // Local-only edits are unique in the edit table. Overlay edits can share a property with another layer.
            if ((_plannedLayers is not null || HasOverlayEdits && _edits.Count > 1) &&
                !(_recorded ??= []).Add((owner, property))) { return; }
            EffectiveValue old = owner.ReadCommitted(property);
            EffectiveValue next = owner.ReadEffective(property);
            bool hadLocal = owner.ReadCommittedLocal(property, out _);
            bool hasLocal = owner.ReadLocal(property, out _);
            bool runtime = old.Source is PropertyValueSource.Binding or PropertyValueSource.Animation ||
                next.Source is PropertyValueSource.Binding or PropertyValueSource.Animation;
            bool different = runtime ? !RuntimeValuesEqual(property, old.Value, next.Value)
                : !property.ValuesEqual(old.Value, next.Value);
            if (!different && (!checkLocal || hadLocal == hasLocal)) { return; }
            if (different && !checkLocal) { property.ValidateFor(owner, next.Value, true); }
            _notifications.Add(new(owner, new(property, old.Value, next.Value, hadLocal, hasLocal), different));
        }

        internal void Commit(Action? onCommit = null, bool admit = false, Action? beforeNotifications = null)
        {
            if (_edits.Count == 0 && _plannedLayers is null && onCommit is null && beforeNotifications is null) { return; }
            CommitNotifications(_notifications, () =>
            {
                foreach (PropertyEdit edit in _edits.Values)
                {
                    ref var values = ref edit.Owner._values;
                    if (edit.Layer == PropertyValueSource.Animation) { values = ref edit.Owner._animatedValues; }
                    if (edit.Layer == PropertyValueSource.Binding) { values = ref edit.Owner._boundValues; }
                    if (edit.Set) { (values ??= [])[edit.Property] = edit.Value; }
                    else { values!.Remove(edit.Property); }
                }
                if (_plannedLayers is { } plannedLayers)
                {
                    foreach (var (owner, layers) in plannedLayers) { owner._layers = layers; }
                }
                if (_commitActions is { } actions)
                {
                    foreach (Action action in actions) { action(); }
                }
                onCommit?.Invoke();
            }, admit, () =>
            {
                foreach (PropertyObject owner in _owners) { owner.PublishInspection(); }
                beforeNotifications?.Invoke();
            });
        }
    }
}
