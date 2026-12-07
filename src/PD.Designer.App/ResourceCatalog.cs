using System.Collections.Immutable;
using PD.Designer;

namespace PD.Designer.App;

/// <summary>
/// Friendly names, categories, and filtering for authored resources. The Resource Manager, the Resources
/// browser pane, and the Resources menu share these definitions so they present the same organization.
/// </summary>
internal static class ResourceCatalog
{
    internal const string AllFilter = "All resources";
    internal const string UnusedFilter = "Unused";
    internal const string SelectionFilter = "Used by selection";
    internal const string LegacyFilter = "Legacy keys";

    internal static readonly ImmutableArray<string> Categories = ["Paint", "Typography", "Artwork", "Styling", "Plots", "Functions"];
    internal static readonly ImmutableArray<string> Filters = [AllFilter, .. Categories, UnusedFilter, SelectionFilter, LegacyFilter];

    /// <summary>Kinds that PD Designer can create from defaults. Images and fonts are imported from files.</summary>
    internal static readonly ImmutableArray<DesignResourceKind> Creatable =
    [
        DesignResourceKind.Color, DesignResourceKind.Brush, DesignResourceKind.Typography, DesignResourceKind.VectorArtwork,
        DesignResourceKind.Icon, DesignResourceKind.Appearance, DesignResourceKind.Style, DesignResourceKind.Theme,
        DesignResourceKind.Graph, DesignResourceKind.Timeline, DesignResourceKind.GridAppearance, DesignResourceKind.Function
    ];

    internal static string Category(DesignResourceKind kind) => kind switch
    {
        DesignResourceKind.Color or DesignResourceKind.Brush => "Paint",
        DesignResourceKind.Font or DesignResourceKind.Typography => "Typography",
        DesignResourceKind.RasterImage or DesignResourceKind.VectorArtwork or DesignResourceKind.Icon => "Artwork",
        DesignResourceKind.Appearance or DesignResourceKind.Style or DesignResourceKind.Theme => "Styling",
        DesignResourceKind.Graph or DesignResourceKind.Timeline or DesignResourceKind.GridAppearance => "Plots",
        DesignResourceKind.Function => "Functions",
        _ => "Other"
    };

    internal static string DisplayName(DesignResourceKind kind) => kind switch
    {
        DesignResourceKind.RasterImage => "Image",
        DesignResourceKind.VectorArtwork => "Vector artwork",
        DesignResourceKind.GridAppearance => "Grid appearance",
        _ => kind.ToString()
    };

    /// <summary>Stable command identifier segment, for example <c>vectorArtwork</c>.</summary>
    internal static string CommandName(DesignResourceKind kind) => char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..];

    internal static string Describe(DesignResourceKind kind) => kind switch
    {
        DesignResourceKind.Color => "A named color. Brushes and plots can link to it, so one edit updates every use.",
        DesignResourceKind.Brush => "A solid or gradient fill for backgrounds, borders, text, and plot strokes.",
        DesignResourceKind.Font => "An imported font face for typography resources and text controls.",
        DesignResourceKind.Typography => "A text format: family, size, weight, and style for labels and text controls.",
        DesignResourceKind.RasterImage => "An imported PNG or JPEG image shown by Image views.",
        DesignResourceKind.VectorArtwork => "Editable vector paths and shapes shown by Vector views.",
        DesignResourceKind.Icon => "Vector artwork for menus, toolbars, and buttons.",
        DesignResourceKind.Appearance => "A control template that changes how a control is drawn.",
        DesignResourceKind.Style => "Property values applied to one control type and its interaction states.",
        DesignResourceKind.Theme => "Styles and resources applied to the whole form.",
        DesignResourceKind.Graph => "Curves and scalar functions shown by a Graph editor control.",
        DesignResourceKind.Timeline => "Keyframed channels and regions shown by a Timeline editor control.",
        DesignResourceKind.GridAppearance => "Grid spacing, marks, and colors for Grid layers and plots.",
        DesignResourceKind.Function => "A reusable mathematical function with exact parameters and a declared domain.",
        _ => ""
    };

    internal sealed record Row(DesignResource? Resource, string? LegacyKey, string Text, int Uses);

    /// <summary>Lists library resources and legacy keys that match a search and a filter from <see cref="Filters"/>.</summary>
    internal static ImmutableArray<Row> Query(DesignDocument document, Func<Guid, ImmutableArray<DesignResourceUse>> uses,
        string? search, string filter, IReadOnlyCollection<Guid> selection)
    {
        string term = search?.Trim() ?? "";
        var rows = ImmutableArray.CreateBuilder<Row>();
        if (filter != LegacyFilter)
        {
            var selected = selection.ToHashSet();
            foreach (var entry in document.ResourceLibrary.Values
                         .OrderBy(entry => Order(entry.Kind)).ThenBy(entry => entry.Kind).ThenBy(entry => entry.Name, StringComparer.Ordinal))
            {
                var references = uses(entry.Id);
                bool include = filter switch
                {
                    AllFilter => true,
                    UnusedFilter => references.IsEmpty,
                    SelectionFilter => references.Any(use => use.OwnerKind is DesignResourceOwnerKind.Element or
                        DesignResourceOwnerKind.ChildSlot or DesignResourceOwnerKind.Window && selected.Contains(use.OwnerId)),
                    _ => Category(entry.Kind) == filter
                };
                string kind = DisplayName(entry.Kind);
                if (!include || term.Length > 0 && !entry.Name.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !kind.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !Category(entry.Kind).Contains(term, StringComparison.OrdinalIgnoreCase)) { continue; }
                rows.Add(new(entry, null, $"{kind} · {entry.Name}{UseText(references.Length)}", references.Length));
            }
        }
        if (filter is AllFilter or LegacyFilter)
        {
            foreach (string key in document.Resources.Keys.Order(StringComparer.Ordinal))
            {
                if (term.Length > 0 && !key.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !"legacy".Contains(term, StringComparison.OrdinalIgnoreCase)) { continue; }
                rows.Add(new(null, key, $"Legacy · {key}", 0));
            }
        }
        return rows.ToImmutable();
    }

    internal static string UseText(int count) => count switch { 0 => " · unused", 1 => " · 1 use", _ => $" · {count} uses" };

    private static int Order(DesignResourceKind kind)
    {
        int index = Categories.IndexOf(Category(kind));
        return index < 0 ? Categories.Length : index;
    }
}
