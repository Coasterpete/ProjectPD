using PD.Platform;

namespace PD.Core;

public abstract partial class PropertyObject
{
    private Dictionary<PropertyDefinition, BindingHandle>? _bindings;

    public BindingHandle<T> Bind<T>(Property<T> property, BindingSource<T> source,
        IPlatformDispatcher dispatcher, BindingOptions<T>? options = null) =>
        AttachBinding(property, source, dispatcher, null, options ?? new());

    public BindingHandle<TSource> Bind<TSource, TTarget>(Property<TTarget> property,
        BindingSource<TSource> source, IPlatformDispatcher dispatcher,
        IBindingConverter<TSource, TTarget> converter, BindingOptions<TTarget>? options = null)
    {
        ArgumentNullException.ThrowIfNull(converter);
        return AttachBinding(property, source, dispatcher, converter, options ?? new());
    }

    public void ClearBinding(PropertyDefinition property)
    {
        VerifyProperty(property);
        GetBinding(property)?.Dispose();
    }

    public BindingHandle? GetBinding(PropertyDefinition property)
    {
        VerifyProperty(property);
        return _bindings?.GetValueOrDefault(property);
    }

    public BindingUpdateResult EditValue<T>(Property<T> property, T value, BindingEditStage stage,
        out string? validationError)
    {
        VerifyProperty(property);
        VerifyMutationAllowed();
        if (!Enum.IsDefined(stage)) { throw new ArgumentOutOfRangeException(nameof(stage)); }
        if (property.IsReadOnly)
        {
            validationError = "The property is read-only.";
            return BindingUpdateResult.Rejected;
        }
        if (_bindings?.GetValueOrDefault(property) is { } binding)
        {
            return binding.Edit(property, value, stage, out validationError);
        }
        if (!TrySetLocalValue(property, value, out validationError)) { return BindingUpdateResult.Rejected; }
        return BindingUpdateResult.Applied;
    }

    internal bool TryPrepareBindingEdit(PropertyDefinition property, object? value, out string? error) =>
        TryPrepare(new(this, property, value, Layer: PropertyValueSource.Binding), out _, out error);

    internal bool TrySetBoundValue(PropertyDefinition property, object? value, out string? error)
    {
        if (!TryPrepare(new(this, property, value, Layer: PropertyValueSource.Binding), out var batch, out error))
        {
            return false;
        }
        batch.Commit(admit: batch.HasEdits);
        return true;
    }

    internal void ClearBoundValue(PropertyDefinition property)
    {
        ApplyEdits([new(this, property, null, Set: false, Layer: PropertyValueSource.Binding)]);
    }

    internal void ReleaseBinding(BindingHandle handle)
    {
        VerifyMutationAllowed();
        if (_bindings?.GetValueOrDefault(handle.Property) != handle) { return; }
        var batch = new PropertyBatch();
        batch.Prepare([new(this, handle.Property, null, Set: false, Layer: PropertyValueSource.Binding)]);
        try { batch.Commit(() => _bindings.Remove(handle.Property), admit: batch.HasEdits); }
        finally
        {
            if (_bindings.GetValueOrDefault(handle.Property) != handle) { handle.Terminate(); }
        }
    }

    internal void UpdateBindingAttachment(bool attached)
    {
        if (_bindings is null) { return; }
        Exception? failure = null;
        foreach (BindingHandle binding in _bindings.Values.ToArray())
        {
            try
            {
                if (attached) { binding.Resume(); }
                else { binding.Suspend(); }
            }
            catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
        }
        CallbackFailures.Throw(failure);
    }

    private static bool TryPrepare(PropertyEdit edit, out PropertyBatch batch, out string? error)
    {
        batch = new();
        try { batch.Prepare([edit]); }
        catch (ArgumentException exception) { error = exception.Message; return false; }
        error = null;
        return true;
    }

    private BindingHandle<TSource> AttachBinding<TSource, TTarget>(Property<TTarget> property,
        BindingSource<TSource> source, IPlatformDispatcher dispatcher,
        IBindingConverter<TSource, TTarget>? converter, BindingOptions<TTarget> options)
    {
        VerifyProperty(property);
        VerifyMutationAllowed();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (!dispatcher.CheckAccess() || this is Visual { Tree: { } tree } && tree.Dispatcher != dispatcher)
        {
            throw new InvalidOperationException("Use the property's owning dispatcher.");
        }
        if (!Enum.IsDefined(options.Mode) || !Enum.IsDefined(options.UpdateTrigger) || property.IsReadOnly ||
            (options.Mode is BindingMode.TwoWay or BindingMode.OneWayToSource) && !source.CanWrite)
        {
            throw new ArgumentException("The property or binding options are incompatible with the source.", nameof(options));
        }

        var handle = new BindingHandle<TSource>(this, property, dispatcher, source,
            options.Mode, options.UpdateTrigger, Read, Write);
        BindingHandle? previous = GetBinding(property);
        (_bindings ??= [])[property] = handle;
        previous?.Terminate();
        if (options.Mode == BindingMode.OneWayToSource || this is Visual { Tree: null })
        {
            ClearBoundValue(property);
        }
        handle.Resume();
        if (previous is not null && !handle.OwnsValue && _bindings.GetValueOrDefault(property) == handle)
        {
            ClearBoundValue(property);
        }
        PublishInspection();
        return handle;

        (BindingUpdateResult, bool) Read(BindingHandle<TSource> binding, BindingObservation observation)
        {
            BindingSource<TSource>.Reading reading;
            try { reading = binding.Read(observation); }
            catch (ObjectDisposedException exception)
            {
                return Failure(BindingFailureKind.Unavailable, "The binding source is disposed.", exception);
            }
            catch (Exception exception)
            {
                return Failure(BindingFailureKind.SourceRead, "The binding source could not be read.", exception);
            }
            if (!reading.Available) { return Failure(BindingFailureKind.Unavailable, "The binding source is unavailable."); }

            TTarget? value;
            try
            {
                if (reading.Value is null && options.HasNullValue) { value = options.NullValue; }
                else if (converter is null) { value = (TTarget)(object?)reading.Value!; }
                else if (!converter.TryConvert(reading.Value, out value))
                {
                    return Failure(BindingFailureKind.Conversion, "The converter rejected the source value.");
                }
            }
            catch (Exception error)
            {
                return Failure(BindingFailureKind.Conversion, "The source value could not be converted.", error);
            }
            if (!binding.IsCurrent(observation)) { return (BindingUpdateResult.Unavailable, false); }
            if (!binding.TryPublish(observation, value, out string? validation))
            {
                return Failure(BindingFailureKind.TargetValidation, validation!);
            }
            binding.SetDiagnostic(null);
            return (BindingUpdateResult.Applied, true);

            (BindingUpdateResult, bool) Failure(BindingFailureKind kind, string message, Exception? error = null)
            {
                if (!binding.IsCurrent(observation)) { return (BindingUpdateResult.Unavailable, false); }
                if (options.HasFallbackValue) { _ = binding.TryPublish(observation, options.FallbackValue, out _); }
                return (binding.Fail(kind, message, BindingUpdateResult.Unavailable, error), false);
            }
        }

        BindingUpdateResult Write(BindingHandle<TSource> binding, BindingObservation observation, object? target)
        {
            TSource? value;
            try
            {
                if (converter is null) { value = (TSource)target!; }
                else if (!converter.TryConvertBack((TTarget)target!, out value))
                {
                    return binding.Fail(BindingFailureKind.Conversion,
                        "The converter rejected the edited value.", BindingUpdateResult.Rejected);
                }
            }
            catch (Exception error)
            {
                return binding.Fail(BindingFailureKind.Conversion,
                    "The edited value could not be converted.", BindingUpdateResult.Rejected, error);
            }

            try
            {
                var reading = binding.Read(observation);
                if (!binding.IsCurrent(observation)) { return BindingUpdateResult.Unavailable; }
                if (reading.Write is null)
                {
                    return binding.Fail(BindingFailureKind.Unavailable,
                        "The binding source has no available writer.", BindingUpdateResult.Unavailable);
                }
                if (!reading.Write(value))
                {
                    return binding.Fail(BindingFailureKind.SourceWrite,
                        "The model rejected the edited value.", BindingUpdateResult.Rejected);
                }
            }
            catch (ObjectDisposedException error)
            {
                return binding.Fail(BindingFailureKind.Unavailable,
                    "The binding source is disposed.", BindingUpdateResult.Unavailable, error);
            }
            catch (Exception error)
            {
                return binding.Fail(BindingFailureKind.SourceWrite,
                    "The model could not accept the edited value.", BindingUpdateResult.Rejected, error);
            }
            binding.SetDiagnostic(null);
            return BindingUpdateResult.Applied;
        }
    }
}
