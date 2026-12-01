namespace PD.Core;

internal readonly record struct EffectiveValue(object? Value, PropertyValueSource Source);

internal readonly record struct PropertyEdit(PropertyObject Owner, PropertyDefinition Property, object? Value,
    bool Set = true, bool HasKey = false)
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

    private EffectiveValue ReadEffective(PropertyDefinition property)
    {
        if (ReadLocal(property, out object? value)) { return new(value, PropertyValueSource.Local); }
        Dictionary<PropertyDefinition, EffectiveValue>? layers =
            s_preview is { } batch && batch.PlannedLayers.TryGetValue(this, out var planned) ? planned : _layers;
        return layers is not null && layers.TryGetValue(property, out EffectiveValue result)
            ? result : new(property.DefaultValue, PropertyValueSource.Default);
    }

    private EffectiveValue ReadCommitted(PropertyDefinition property)
    {
        if (ReadCommittedLocal(property, out object? value)) { return new(value, PropertyValueSource.Local); }
        return _layers is not null && _layers.TryGetValue(property, out EffectiveValue result)
            ? result : new(property.DefaultValue, PropertyValueSource.Default);
    }

    private readonly record struct PropertyNotification(PropertyObject Owner, PropertyChange Change, bool AffectsValue);

    internal sealed class PropertyBatch
    {
        private readonly Dictionary<(PropertyObject Owner, PropertyDefinition Property), PropertyEdit> _edits = [];
        private readonly HashSet<Visual> _cascade = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<PropertyObject> _owners = new(ReferenceEqualityComparer.Instance);
        private readonly List<PropertyNotification> _notifications = [];
        private readonly List<Action> _commitActions = [];
        private readonly HashSet<object> _reservations = new(ReferenceEqualityComparer.Instance);
        private Visual? _moving;
        private Visual? _newParent;
        private Visual? _detaching;
        internal Dictionary<PropertyObject, Dictionary<PropertyDefinition, EffectiveValue>?> PlannedLayers { get; } =
            new(ReferenceEqualityComparer.Instance);

        internal bool HasEdits => _edits.Count != 0;
        internal bool Reserve(object instance) => _reservations.Add(instance);
        internal void OnCommit(Action action) => _commitActions.Add(action);

        internal bool EffectiveChanged<T>(PropertyObject owner, Property<T> property) =>
            !property.ValuesEqual(owner.ReadCommitted(property).Value, owner.ReadEffective(property).Value);

        internal static Visual? ParentOf(Visual visual)
        {
            if (s_preview is not { } plan) { return visual.Parent; }
            if (ReferenceEquals(plan._moving, visual)) { return plan._newParent; }
            return ReferenceEquals(plan._detaching, visual) ? null : visual.Parent;
        }
        internal static Visual? StyleParentOf(Visual visual) => visual.StyleParent ?? ParentOf(visual);

        internal bool TryGetEdit(PropertyObject owner, PropertyDefinition property, out PropertyEdit edit) =>
            _edits.TryGetValue((owner, property), out edit);

        internal bool Changed<T>(PropertyObject owner, Property<T> property) =>
            TryGetEdit(owner, property, out _) &&
            !property.ValuesEqual(owner.ReadCommitted(property).Value, owner.ReadEffective(property).Value);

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
            bool hadLocal = owner.ReadCommittedLocal(property, out object? old);
            if (hadLocal == edit.Set && (!edit.Set || property.ValuesEqual(old, edit.Value)))
            {
                _edits.Remove((owner, property));
                return;
            }
            _edits[(owner, property)] = edit;
            _owners.Add(owner);
            if (owner is Visual visual && (property.ValueOptions != PropertyValueOptions.None ||
                visual.AffectsValueCascade(property)))
            {
                AddBranch(visual);
            }
        }

        private void AddBranch(Visual visual)
        {
            var pending = new Stack<Visual>();
            pending.Push(visual);
            while (pending.TryPop(out Visual? node) && node is not null)
            {
                if (!_cascade.Add(node)) { continue; }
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
                    foreach (Visual visual in _cascade) { PrepareEnabled(visual); }
                    foreach (Visual visual in _cascade) { PrepareLayers(visual); }

                    foreach (PropertyEdit edit in _edits.Values)
                    {
                        edit.Property.ValidateFor(edit.Owner, edit.Owner.ReadEffective(edit.Property).Value, true);
                        Record(edit.Owner, edit.Property, checkLocal: true);
                    }
                    foreach (var (owner, layers) in PlannedLayers)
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
                    foreach (PropertyObject owner in _owners)
                    {
                        if (owner.StageEffectiveValues(this) is { } commit) { _commitActions.Add(commit); }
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
            if (PlannedLayers.ContainsKey(visual)) { return; }
            if (StyleParentOf(visual) is { } parent && _cascade.Contains(parent)) { PrepareLayers(parent); }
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
                        EffectiveValue candidate = ((PropertyObject)ancestor).ReadEffective(property);
                        if (candidate.Source == PropertyValueSource.Default) { continue; }
                        resolved = new(candidate.Value, PropertyValueSource.Inherited);
                        break;
                    }
                }
                if (resolved is { } value) { (layers ??= [])[property] = value; }
            }
            PlannedLayers.Add(visual, layers);
        }

        private void RecordLayer(PropertyObject owner, PropertyDefinition property)
        {
            if (!_edits.ContainsKey((owner, property))) { Record(owner, property, checkLocal: false); }
        }

        private void Record(PropertyObject owner, PropertyDefinition property, bool checkLocal)
        {
            EffectiveValue old = owner.ReadCommitted(property);
            EffectiveValue next = owner.ReadEffective(property);
            bool hadLocal = old.Source == PropertyValueSource.Local;
            bool hasLocal = next.Source == PropertyValueSource.Local;
            bool different = !property.ValuesEqual(old.Value, next.Value);
            if (!different && (!checkLocal || hadLocal == hasLocal)) { return; }
            if (different && !checkLocal) { property.ValidateFor(owner, next.Value, true); }
            _notifications.Add(new(owner, new(property, old.Value, next.Value, hadLocal, hasLocal), different));
        }

        internal void Commit(Action? onCommit = null, bool admit = false, Action? beforeNotifications = null)
        {
            if (_edits.Count == 0 && PlannedLayers.Count == 0 && onCommit is null && beforeNotifications is null) { return; }
            CommitNotifications(_notifications, () =>
            {
                foreach (PropertyEdit edit in _edits.Values)
                {
                    if (edit.Set) { (edit.Owner._values ??= [])[edit.Property] = edit.Value; }
                    else { edit.Owner._values!.Remove(edit.Property); }
                }
                foreach (var (owner, layers) in PlannedLayers) { owner._layers = layers; }
                foreach (Action action in _commitActions) { action(); }
                onCommit?.Invoke();
            }, admit, () =>
            {
                foreach (PropertyObject owner in _owners) { owner.PublishInspection(); }
                beforeNotifications?.Invoke();
            });
        }
    }
}
