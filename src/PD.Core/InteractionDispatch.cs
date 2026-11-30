namespace PD.Core;

// A thread can own multiple trees. Use one drain so a callback cannot recurse through another tree.
internal sealed class InteractionDispatch
{
    private const int Limit = 256;
    [ThreadStatic] private static InteractionDispatch? s_current;

    private readonly Queue<Action> _pending = new();
    private int _protectedDepth;
    private int _admitted;
    private bool _draining;
    private Exception? _failure;

    internal static InteractionDispatch Current => s_current ??= new();

    internal void Admit()
    {
        if (_admitted == Limit)
        {
            throw new InvalidOperationException("The interaction cascade exceeded 256 operations.");
        }
        _admitted++;
    }

    internal void Enqueue(Action work)
    {
        _pending.Enqueue(work);
        Exception? failure = null;
        Drain(ref failure);
        CallbackFailures.Throw(failure);
    }

    internal void Enter() => _protectedDepth++;

    internal void Exit(ref Exception? failure)
    {
        _protectedDepth--;
        Drain(ref failure);
    }

    internal void Run(Action action)
    {
        Enter();
        Exception? failure = null;
        try { action(); }
        catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
        finally { Exit(ref failure); }
        CallbackFailures.Throw(failure);
    }

    internal void Record(Exception exception) => CallbackFailures.Record(ref _failure, exception);

    private void Drain(ref Exception? failure)
    {
        if (_draining || _protectedDepth != 0) { return; }

        _draining = true;
        try
        {
            while (_pending.TryDequeue(out Action? work))
            {
                try { work(); }
                catch (Exception exception) { Record(exception); }
            }
        }
        finally
        {
            _draining = false;
            _admitted = 0;
            if (_failure is { } exception) { CallbackFailures.Record(ref failure, exception); }
            _failure = null;
        }
    }
}

