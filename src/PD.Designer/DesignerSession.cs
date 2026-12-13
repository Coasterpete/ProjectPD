using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Avalonia.Styling;
using Avalonia.Threading;
using PD.Controls;
using AvaloniaControl = Avalonia.Controls.Control;

namespace PD.Designer;

/// <summary>The services of design-time realization: text for ProjectPD controls and the requested theme variant.</summary>
public sealed record DesignerPreviewServices(ControlTextServices TextServices, ThemeVariant? Variant = null)
{
    public static DesignerPreviewServices Default { get; } = new(ControlTextServices.Default);
}

public sealed class DesignerSession : IDisposable
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly EditHistory _history;
    internal Func<DesignResourceKind, DesignResource?>? PlotFactory { get; set; }
    internal Action? EditRecorded { get; set; }
    internal Action<DesignDocument, DesignRealization, DesignDocument?, bool>? ComposeProject { get; set; }

    private sealed class SessionSink(DesignerSession session) : IEditSink
    {
        public void Record(EditAction action)
        {
            session._history.Record(action);
            session.EditRecorded?.Invoke();
        }
    }
    private readonly ConditionalWeakTable<AvaloniaControl, object> _created = new();
    private DesignState _state;
    private DesignRealization _realization;
    private EventHandler? _changed;
    private Exception? _cleanupError;
    private Exception? _recoveryError;
    internal bool ForceFullRealization { get; set; }
    internal string? LastRealizationPath { get; private set; }
    private long _revision;
    private long _inspectionVersion;
    private bool _busy;
    private bool _disposed;
    private DesignDocument? _sharedLibrary;
    private DesignEditGesture? _gesture;

    public DesignerSession(Dispatcher dispatcher, DesignControlRegistry registry, DesignDocument document,
        DesignerPreviewServices previewServices, int historyCapacity = 100)
        : this(dispatcher, registry, document, previewServices, historyCapacity, null) { }

    public DesignerSession(Dispatcher dispatcher, DesignControlRegistry registry, DesignDocument document,
        DesignerPreviewServices previewServices, DesignDocument sharedLibrary, int historyCapacity = 100)
        : this(dispatcher, registry, document, previewServices, historyCapacity,
            sharedLibrary ?? throw new ArgumentNullException(nameof(sharedLibrary))) { }

    private DesignerSession(Dispatcher dispatcher, DesignControlRegistry registry, DesignDocument document,
        DesignerPreviewServices previewServices, int historyCapacity, DesignDocument? sharedLibrary)
    {
        Dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        VerifyAccess();
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        Services = previewServices ?? throw new ArgumentNullException(nameof(previewServices));
        ArgumentNullException.ThrowIfNull(Services.TextServices);
        ArgumentNullException.ThrowIfNull(document);
        _sharedLibrary = sharedLibrary;
        _history = new(historyCapacity);
        try
        {
            _state = new(DesignDraft.Normalize(document), []);
            _realization = Build(_state.Document);
        }
        catch (Exception error)
        {
            throw new ArgumentException("The initial design could not be realized.", nameof(document), error);
        }
    }

    public DesignDocument Document { get { VerifyLive(); return _state.Document; } }
    public long DocumentRevision { get { VerifyLive(); return _revision; } }
    public ImmutableArray<Guid> SelectedIds { get { VerifyLive(); return _state.Selection; } }
    public bool CanUndo { get { VerifyLive(); return _history.CanUndo; } }
    public bool CanRedo { get { VerifyLive(); return _history.CanRedo; } }
    public event EventHandler? Changed
    {
        add { VerifyLive(); _changed += value; }
        remove { VerifyAccess(); _changed -= value; }
    }

    internal Dispatcher Dispatcher { get; }
    internal DesignControlRegistry Registry { get; }
    internal DesignerPreviewServices Services { get; }
    internal DesignRealization Realization
    {
        get
        {
            VerifyLive();
            if (_recoveryError is { } error) { throw new InvalidOperationException("The design realization needs recovery.", error); }
            return _realization;
        }
    }
    internal long InspectionVersion { get { VerifyLive(); return _inspectionVersion; } }
    internal bool IsDisposed => _disposed;

    public bool TrySelect(ImmutableArray<Guid> ids)
    {
        VerifyEditable();
        if (ids.IsDefault || ids.Distinct().Count() != ids.Length ||
            ids.Any(id => !_realization.Model.Contains(id, _state.Document.Window.Id) || _realization.Blocked(id)) ||
            ids.Length > 1 && ids.Contains(_state.Document.Window.Id)) { return false; }
        if (_state.Selection.AsSpan().SequenceEqual(ids.AsSpan())) { return true; }
        CompleteGesture();
        _state = _state with { Selection = ids };
        _inspectionVersion++;
        _busy = true;
        try { Publish(); }
        finally { _busy = false; }
        return true;
    }

    public ImmutableArray<DesignResourceUse> GetResourceUses(Guid resourceId)
    {
        VerifyLive();
        return _realization.Model.Resources.Uses.TryGetValue(resourceId, out var uses) ? uses : [];
    }

    public IDesignInspection Inspect(Guid id)
    {
        VerifyLive();
        if (!_realization.Model.Contains(id, Document.Window.Id))
        {
            throw new ArgumentException("The element is outside this document.", nameof(id));
        }
        return new DesignInspection(this, id, _inspectionVersion);
    }

    public bool TryApply(DesignEdit edit, out string? error)
    {
        ArgumentNullException.ThrowIfNull(edit);
        VerifyEditable();
        CompleteGesture();
        _busy = true;
        try
        {
            if (!TryRecover(out error)) { return false; }
            var draft = new DesignDraft(_state, Registry) { PlotFactory = PlotFactory };
            long before = _revision;
            bool changed;
            try
            {
                draft.Apply(edit);
                draft.PruneRemovedAssetLicenses();
                if (DesignDraft.SameDocument(_state.Document, draft.Document))
                {
                    error = null;
                    return true;
                }
                using var transaction = new EditTransaction<DesignState>(
                    Description(edit), _state, Install, new SessionSink(this));
                try { transaction.Update(new(draft.Document, draft.Selection)); }
                catch (Exception observerFailure) when (ReferenceEquals(_state.Document, draft.Document))
                {
                    RememberPublicationError(observerFailure);
                }
                changed = transaction.Commit();
            }
            catch (Exception failure) when (_revision == before)
            {
                error = failure.Message;
                return false;
            }
            error = null;
            if (changed) { Publish(); }
            return true;
        }
        finally { _busy = false; }
    }

    public bool TryUndo(out string? error) => Replay(undo: true, out error);
    public bool TryRedo(out string? error) => Replay(undo: false, out error);

    private bool Replay(bool undo, out string? error)
    {
        VerifyEditable();
        CompleteGesture();
        _busy = true;
        try
        {
            if (!TryRecover(out error)) { return false; }
            bool changed;
            long before = _revision;
            try { changed = undo ? _history.Undo() : _history.Redo(); }
            catch (Exception observerFailure) when (_revision != before)
            {
                RememberPublicationError(observerFailure);
                changed = true;
            }
            catch (DesignRejection failure)
            {
                error = failure.Message;
                return false;
            }
            error = null;
            if (changed) { Publish(); }
            return changed;
        }
        finally { _busy = false; }
    }

    /// <summary>
    /// Begins a live editing gesture, such as dragging a color picker. Each update replaces the gesture's previous preview
    /// in the published document. Commit records one history entry for the whole gesture, and Cancel restores the
    /// document from before the gesture. Another edit, an Undo or Redo, or a selection change completes a pending gesture first.
    /// </summary>
    internal DesignEditGesture BeginEditGesture(string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        VerifyEditable();
        CompleteGesture();
        return _gesture = new(this, description);
    }

    private void CompleteGesture()
    {
        if (_gesture is { } pending) { EndGesture(pending, commit: true); }
    }

    private bool UpdateGesture(DesignEditGesture gesture, DesignEdit edit, out string? error)
    {
        ArgumentNullException.ThrowIfNull(edit);
        VerifyEditable();
        if (!ReferenceEquals(_gesture, gesture))
        {
            error = "The editing gesture has ended.";
            return false;
        }
        _busy = true;
        try
        {
            if (!TryRecover(out error)) { return false; }
            // Every preview starts from the state before the gesture, so updates replace one another.
            var draft = new DesignDraft(gesture.Transaction?.Original ?? _state, Registry);
            long before = _revision;
            bool changed = false;
            try
            {
                draft.Apply(edit);
                draft.PruneRemovedAssetLicenses();
                if (!DesignDraft.SameDocument(_state.Document, draft.Document))
                {
                    gesture.Transaction ??= new(gesture.Description, _state, Install, new SessionSink(this));
                    DesignState next = new(draft.Document, draft.Selection);
                    try { changed = gesture.Transaction.Update(next); }
                    catch (Exception observerFailure) when (ReferenceEquals(_state.Document, draft.Document))
                    {
                        RememberPublicationError(observerFailure);
                        changed = true;
                    }
                }
            }
            catch (Exception failure) when (_revision == before)
            {
                error = failure.Message;
                return false;
            }
            error = null;
            if (changed) { Publish(); }
            return true;
        }
        finally { _busy = false; }
    }

    private bool EndGesture(DesignEditGesture gesture, bool commit)
    {
        VerifyEditable();
        if (!ReferenceEquals(_gesture, gesture)) { return false; }
        _gesture = null;
        if (gesture.Transaction is not { IsActive: true } transaction) { return false; }
        _busy = true;
        try
        {
            bool recorded = false;
            if (commit && !DesignDraft.SameDocument(transaction.Original.Document, transaction.Current.Document))
            {
                recorded = transaction.Commit();
            }
            else
            {
                // A gesture that ends where it started restores the original document without a history entry.
                try { transaction.Cancel(); }
                catch (Exception observerFailure) when (ReferenceEquals(_state.Document, transaction.Original.Document))
                {
                    RememberPublicationError(observerFailure);
                }
                catch (DesignRejection failure) { RememberPublicationError(failure); }
            }
            Publish();
            return recorded;
        }
        finally { _busy = false; }
    }

    /// <summary>A live editing gesture created by <see cref="BeginEditGesture"/>.</summary>
    internal sealed class DesignEditGesture
    {
        private readonly DesignerSession _session;

        internal DesignEditGesture(DesignerSession session, string description)
        {
            _session = session;
            Description = description;
        }

        internal string Description { get; }
        internal EditTransaction<DesignState>? Transaction { get; set; }
        internal bool IsActive => !_session._disposed && ReferenceEquals(_session._gesture, this);

        /// <summary>Previews an edit relative to the document before the gesture.</summary>
        internal bool TryUpdate(DesignEdit edit, out string? error) => _session.UpdateGesture(this, edit, out error);

        /// <summary>Ends the gesture. Returns true when one history entry was recorded.</summary>
        internal bool Commit() => _session.EndGesture(this, commit: true);

        /// <summary>Ends the gesture and restores the document from before it.</summary>
        internal void Cancel() => _session.EndGesture(this, commit: false);
    }

    private void Install(DesignState state)
    {
        long nextRevision = checked(_revision + 1);
        var previous = _realization;
        DesignRealization next;
        try
        {
            if (!ForceFullRealization && ComposeProject == null && _sharedLibrary is null && state.Document.Features.IsEmpty &&
                _state.Document.Features.IsEmpty && previous.TryPatch(_state.Document, state.Document, Registry, out string? patch))
            {
                next = previous;
                LastRealizationPath = patch;
            }
            else
            {
                if (RealizationDiagnostics.Current is { } work) { work.FullCandidates++; }
                next = Build(state.Document);
                LastRealizationPath = "full";
            }
        }
        catch (IncrementalRealizationFailure error)
        {
            _recoveryError = error;
            if (TryRecover(out string? recovery))
            {
                throw new DesignRejection($"The edit was rejected and the previous design was restored. {error.InnerException!.Message}");
            }
            throw new DesignRejection(recovery!);
        }
        var selection = state.Selection.Where(id => next.Model.Contains(id, state.Document.Window.Id) && !next.Blocked(id)).ToImmutableArray();
        _realization = next;
        _state = state with { Selection = selection };
        _revision = nextRevision;
        _inspectionVersion++;
        if (!ReferenceEquals(previous, next))
        {
            try { previous.Dispose(); }
            catch (Exception error) { RememberPublicationError(error); }
        }
    }

    private bool TryRecover(out string? error)
    {
        error = null;
        if (_recoveryError is null) { return true; }
        try
        {
            if (RealizationDiagnostics.Current is { } work)
            {
                work.Recoveries++;
                work.Probe?.Invoke("recovery");
            }
            var recovery = Build(_state.Document);
            var abandoned = _realization;
            _realization = recovery;
            _recoveryError = null;
            try { abandoned.Dispose(); }
            catch (Exception cleanup) { RememberPublicationError(cleanup); }
            return true;
        }
        catch (Exception recovery)
        {
            _recoveryError = recovery;
            error = $"The previous design could not be prepared. Retry the edit to attempt recovery. {recovery.Message}";
            return false;
        }
    }

    internal DesignRealization BuildPreview()
    {
        VerifyLive();
        return Prepare(_state.Document, _sharedLibrary, true);
    }

    internal DesignRealization PrepareSharedLibrary(DesignDocument? library)
    {
        VerifyEditable();
        return Prepare(_state.Document, library, false);
    }

    internal void InstallSharedLibrary(DesignDocument? library, DesignRealization candidate)
    {
        VerifyEditable();
        var previous = _realization;
        _sharedLibrary = library;
        _realization = candidate;
        _revision++;
        _inspectionVersion++;
        try { previous.Dispose(); }
        catch (Exception error) { RememberPublicationError(error); }
    }

    internal void PublishSharedLibrary()
    {
        VerifyEditable();
        _busy = true;
        try { Publish(); }
        finally { _busy = false; }
    }

    private DesignRealization Prepare(DesignDocument doc, DesignDocument? library, bool preview)
    {
        var candidate = DesignRealization.Build(doc, Registry, Services, _created, library, !preview);
        try { ComposeProject?.Invoke(doc, candidate, library, preview); return candidate; }
        catch { candidate.Dispose(); throw; }
    }

    private DesignRealization Build(DesignDocument document)
    {
        try { return Prepare(document, _sharedLibrary, false); }
        catch (DesignRejection) { throw; }
        catch (Exception error)
        {
            throw new DesignRejection($"The design could not be realized. {error.GetBaseException().Message}");
        }
    }

    private void RememberPublicationError(Exception error) =>
        _cleanupError = _cleanupError is { } previous ? new AggregateException(previous, error) : error;

    private void Publish()
    {
        List<Exception>? errors = null;
        if (_cleanupError is { } failure)
        {
            errors = [failure];
            _cleanupError = null;
        }

        if (_changed is { } handlers)
        {
            foreach (var handler in Delegate.EnumerateInvocationList(handlers))
            {
                try { handler(this, EventArgs.Empty); }
                catch (Exception error) { (errors ??= []).Add(error); }
            }
        }
        if (errors is [var only]) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(only); }
        if (errors is not null) { throw new AggregateException(errors); }
    }

    public void Dispose()
    {
        VerifyAccess();
        if (_disposed) { return; }
        if (_busy) { throw new InvalidOperationException("The designer is publishing an edit."); }
        _disposed = true;
        _gesture = null;
        _changed = null;
        _history.Clear();
        _realization.Dispose();
    }

    internal void VerifyLive()
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private void VerifyAccess()
    {
        if (Thread.CurrentThread != _owner || !Dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("The design session belongs to another dispatcher thread.");
        }
    }

    private void VerifyEditable()
    {
        VerifyLive();
        if (_busy) { throw new InvalidOperationException("The design session is applying or publishing an edit."); }
    }

    private static string Description(DesignEdit edit) => edit switch
    {
        DesignEdit.Place => "Place control",
        DesignEdit.Delete => "Delete controls",
        DesignEdit.Duplicate => "Duplicate controls",
        DesignEdit.Rename => "Rename element",
        DesignEdit.MoveTo => "Move element",
        DesignEdit.SetProperty property => $"Edit {property.PropertyId}",
        DesignEdit.SetSlotProperty property => $"Edit {property.PropertyId}",
        DesignEdit.SetWindowSize => "Resize window",
        DesignEdit.SetResource or DesignEdit.SetResourceEntry => "Edit resource",
        DesignEdit.RemoveResourceEntry => "Remove resource",
        DesignEdit.DuplicateResourceEntry => "Duplicate resource",
        DesignEdit.PromoteResource => "Promote resource",
        DesignEdit.SetTheme => "Apply theme",
        DesignEdit.SetPlotResource => "Connect plot resource",
        DesignEdit.SetAssetLicense => "Edit asset license",
        DesignEdit.SetEventHandler => "Edit handler declaration",
        DesignEdit.Batch batch => batch.Description,
        _ => "Edit design"
    };
}
