using System.Runtime.CompilerServices;

namespace PD.Rendering.Skia;

internal readonly record struct ResourceCacheStatistics(
    long Hits, long Misses, long Created, long Evicted, int Live, long BudgetUsed);

internal readonly struct BorrowedResource<T>(T value, bool owned) : IDisposable where T : IDisposable
{
    internal T Value { get; } = value;
    public void Dispose()
    {
        if (owned) { Value.Dispose(); }
    }
}

// Shared by thread-confined replay resources. Entries are evicted in insertion
// order. Weight can be exact payload bytes or a conservative residency charge.
internal sealed class ReplayResourceCache<TKey, T>(int capacity, long budget) : IDisposable
    where TKey : notnull where T : IDisposable
{
    private readonly Dictionary<TKey, (T Value, long Weight)> _entries = [];
    private readonly Queue<TKey> _order = new(capacity);
    private long _hits, _misses, _created, _evicted, _used;

    internal ResourceCacheStatistics Statistics => new(_hits, _misses, _created, _evicted, _entries.Count, _used);

    internal bool TryGet(TKey key, out BorrowedResource<T> resource)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            _hits++;
            resource = new(entry.Value, owned: false);
            return true;
        }

        _misses++;
        resource = default;
        return false;
    }

    internal BorrowedResource<T> Add(TKey key, T value, long weight)
    {
        _created++;
        if (weight > budget)
        {
            return new(value, owned: true);
        }

        try
        {
            while (_entries.Count == capacity || weight > budget - _used)
            {
                _entries.Remove(_order.Dequeue(), out var entry);
                _used -= entry.Weight;
                _evicted++;
                entry.Value.Dispose();
            }
            _entries.Add(key, (value, weight));
            _order.Enqueue(key);
            _used += weight;
            return new(value, owned: false);
        }
        catch
        {
            value.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var entry in _entries.Values) { entry.Value.Dispose(); }
        _entries.Clear();
        _order.Clear();
        _used = 0;
    }
}

// Lookup keys carry a strong reference for the duration of the lookup.
// Stored keys keep only a weak reference and can still be removed after collection.
internal readonly struct ReplayIdentity<T> : IEquatable<ReplayIdentity<T>> where T : class
{
    private readonly object _reference;
    private readonly int _hash;

    internal ReplayIdentity(T source) : this(source, RuntimeHelpers.GetHashCode(source)) { }
    private ReplayIdentity(object reference, int hash) => (_reference, _hash) = (reference, hash);

    internal ReplayIdentity<T> Weaken() => new(new WeakReference<T>((T)_reference), _hash);

    private T? Target => _reference is WeakReference<T> weak
        ? weak.TryGetTarget(out T? target) ? target : null
        : (T)_reference;

    public bool Equals(ReplayIdentity<T> other) => ReferenceEquals(_reference, other._reference) ||
        (Target is T source && ReferenceEquals(source, other.Target));
    public override bool Equals(object? obj) => obj is ReplayIdentity<T> other && Equals(other);
    public override int GetHashCode() => _hash;
}
