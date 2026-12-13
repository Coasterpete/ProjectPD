using System.Collections.Immutable;
using PD.Geometry;

namespace PD.Designer;

public abstract record DesignValue
{
    private protected DesignValue() { }
    internal virtual Type? LiteralType => null;
    internal virtual object? LiteralValue => null;
}

public sealed record DesignLiteral<T>(T Value) : DesignValue
{
    internal override Type LiteralType => typeof(T);
    internal override object? LiteralValue => Value;

    public bool Equals(DesignLiteral<T>? other) => other is not null &&
        (Value is double first && other.Value is double second
            ? BitConverter.DoubleToInt64Bits(first) == BitConverter.DoubleToInt64Bits(second)
            : EqualityComparer<T>.Default.Equals(Value, other.Value));

    public override int GetHashCode() => Value is double number
        ? BitConverter.DoubleToInt64Bits(number).GetHashCode() : EqualityComparer<T>.Default.GetHashCode(Value!);
}

public sealed record DesignResourceReference(string Key) : DesignValue;

public sealed record DesignDocument(
    Guid Id, DesignWindow Window, ImmutableDictionary<string, DesignValue> Resources)
{
    public ImmutableDictionary<Guid, DesignResource> ResourceLibrary { get; init; } = ImmutableDictionary<Guid, DesignResource>.Empty;
    public Guid? ThemeId { get; init; }
    public DesignFormFeatures Features { get; init; } = new();

    public ImmutableDictionary<string, DesignAssetLicense> AssetLicenses { get; init; } =
        ImmutableDictionary<string, DesignAssetLicense>.Empty;
}

public sealed record DesignAssetLicense(string Notice, bool AllowRedistribution);

public sealed record DesignWindow(
    Guid Id, string Name, WindowSize ClientSize, DesignElement? Content,
    ImmutableDictionary<string, DesignValue> Properties)
{
    public ImmutableDictionary<string, string> EventHandlers { get; init; } =
        ImmutableDictionary<string, string>.Empty;
}

public sealed record DesignElement(
    Guid Id, string TypeId, string? Name,
    ImmutableArray<DesignChild> Children,
    ImmutableDictionary<string, DesignValue> Properties,
    ImmutableDictionary<string, string> EventHandlers,
    ImmutableDictionary<string, string> Metadata)
{
    public Guid? PlotResourceId { get; init; }
}

public sealed record DesignChild(
    string SlotId, DesignElement Element, ImmutableDictionary<string, DesignValue> Properties);

public readonly record struct DesignChildSite(Guid ParentId, string SlotId, int Index);

public abstract record DesignEdit
{
    private protected DesignEdit() { }

    public sealed record Place(
        string TypeId, DesignChildSite Site, ImmutableDictionary<string, DesignValue> InitialProperties,
        bool ReplaceOccupied = false) : DesignEdit;

    public sealed record Delete(ImmutableArray<Guid> Ids) : DesignEdit;
    internal sealed record InsertFragment(ImmutableArray<(DesignChildSite Site, DesignChild Child)> Children) : DesignEdit;
    public sealed record Duplicate(ImmutableArray<Guid> Ids) : DesignEdit
    {
        internal ImmutableDictionary<Guid, Point2D>? CanvasPositions { get; init; }
    }
    public sealed record Rename(Guid Id, string? Name) : DesignEdit;
    public sealed record SetMetadata(Guid Id, string Key, string? Value) : DesignEdit;

    public sealed record MoveTo(
        Guid Id, DesignChildSite Site, bool ReplaceOccupied = false) : DesignEdit;

    public sealed record SetProperty(Guid Id, string PropertyId, DesignValue? Value) : DesignEdit;
    public sealed record SetSlotProperty(Guid Id, string PropertyId, DesignValue? Value) : DesignEdit;
    public sealed record SetWindowSize(WindowSize ClientSize) : DesignEdit;
    public sealed record SetResource(string Key, DesignValue? Value) : DesignEdit;
    public sealed record SetResourceEntry(DesignResource Resource) : DesignEdit;
    public sealed record RemoveResourceEntry(Guid Id, Guid? ReplacementId = null) : DesignEdit;
    public sealed record DuplicateResourceEntry(Guid Id, Guid NewId, string Name) : DesignEdit;
    public sealed record PromoteResource(string LegacyKey, Guid Id, string Name) : DesignEdit;
    public sealed record SetTheme(Guid? ThemeId) : DesignEdit;
    public sealed record SetPlotResource(Guid ElementId, Guid? ResourceId) : DesignEdit;
    public sealed record SetAssetLicense(string Sha256, DesignAssetLicense? License) : DesignEdit;
    public sealed record SetEventHandler(Guid Id, string EventId, string? HandlerName) : DesignEdit;
    public sealed record SetFormFeatures(DesignFormFeatures Features) : DesignEdit;
    public sealed record Batch(string Description, ImmutableArray<DesignEdit> Edits) : DesignEdit;
}
