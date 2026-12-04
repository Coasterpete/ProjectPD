using PD.Core;

namespace PD.Controls;

public sealed class FormConnections
{
    private readonly Dictionary<string, object> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _converters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _inspections = new(StringComparer.Ordinal);

    public void AddSource<T>(string id, BindingSource<T> source) => Add(_sources, id, source);
    public BindingSource<T> GetSource<T>(string id) => Get<BindingSource<T>>(_sources, id);
    public void AddConverter<TSource, TTarget>(string id, IBindingConverter<TSource, TTarget> converter) =>
        Add(_converters, id, converter);
    public IBindingConverter<TSource, TTarget> GetConverter<TSource, TTarget>(string id) =>
        Get<IBindingConverter<TSource, TTarget>>(_converters, id);
    public void AddInspection(string id, IPropertyInspectionSource source) => Add(_inspections, id, source);
    public IPropertyInspectionSource GetInspection(string id) => Get<IPropertyInspectionSource>(_inspections, id);

    private static void Add(Dictionary<string, object> entries, string id, object value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(value);
        if (!entries.TryAdd(id, value)) { throw new ArgumentException($"Connection '{id}' is already registered.", nameof(id)); }
    }

    private static T Get<T>(Dictionary<string, object> entries, string id)
    {
        if (!entries.TryGetValue(id, out var value)) { throw new KeyNotFoundException($"Connection '{id}' is not registered."); }
        return value is T typed ? typed :
            throw new InvalidOperationException($"Connection '{id}' requires a registered {typeof(T)}.");
    }
}
