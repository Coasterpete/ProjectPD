using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using PD.Designer;

namespace PD.Serialization;

public sealed partial class DesignProjectCodec
{
    private sealed record View(Guid Id, DesignViewKind Kind, DesignInstanceLifetime Lifetime);
    private sealed record Structure(DesignShutdownPolicy Shutdown, string? StartupHandler, string? ExitHandler,
        ImmutableArray<View> Views, ImmutableArray<DesignNavigation> Navigation, ImmutableArray<DesignComponentInstance> Components);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private static void WriteStructure(Utf8JsonWriter writer, DesignProjectDocument project)
    {
        writer.WritePropertyName("structure");
        JsonSerializer.Serialize(writer, new Structure(project.ShutdownPolicy, project.StartupHandler, project.ExitHandler,
            [.. project.Forms.Select(f => new View(f.FormId, f.ViewKind, f.Lifetime))], project.Navigation, project.Components), Options);
    }

    private static DesignProjectDocument ReadStructure(JsonElement json, DesignProjectDocument project)
    {
        var data = json.Deserialize<Structure>(Options) ?? throw Invalid("Missing application structure.");
        if (data.Views.Length != project.Forms.Length || data.Views.Any(v => v is null)) { throw Invalid("Expected one view per member."); }
        var views = data.Views.ToDictionary(v => v.Id);
        return project with
        {
            ShutdownPolicy = data.Shutdown, StartupHandler = data.StartupHandler, ExitHandler = data.ExitHandler,
            Forms = [.. project.Forms.Select(f => views.TryGetValue(f.FormId, out var v)
                ? f with { ViewKind = v.Kind, Lifetime = v.Lifetime } : throw Invalid("Missing view identity."))],
            Navigation = data.Navigation, Components = data.Components
        };
    }

    private static DesignAuthoringException Invalid(string message) => FormatRules.Fail("PD1104", "$.structure", message);

    private static void ValidateStructure(DesignProjectDocument p, Dictionary<Guid, DesignProjectForm> forms)
    {
        if (!Enum.IsDefined(p.ShutdownPolicy) || p.Navigation.IsDefault || p.Components.IsDefault ||
            forms[p.StartupFormId].ViewKind != DesignViewKind.Window ||
            new[] { p.StartupHandler, p.ExitHandler }.Any(h => h != null && (!DesignValues.IsIdentifier(h) || h is "ProjectForms" or "CreateStartup")))
        { throw Invalid("Choose a startup window, valid shutdown policy and C# handler names."); }
        foreach (var f in p.Forms)
        {
            if (!Enum.IsDefined(f.ViewKind) || !Enum.IsDefined(f.Lifetime) ||
                f.ViewKind != DesignViewKind.Page && f.Lifetime != DesignInstanceLifetime.Transient ||
                f.OwnerFormId is Guid owner && (f.ViewKind != DesignViewKind.Window || forms[owner].ViewKind != DesignViewKind.Window))
            { throw Invalid($"Check view lifetime and ownership for {f.DisplayName}."); }
        }
        var triggers = new HashSet<(Guid, Guid)>();
        var hosts = new HashSet<(Guid, Guid)>();
        foreach (var n in p.Navigation)
        {
            if (n is null || !forms.TryGetValue(n.SourceFormId, out var source) || n.TriggerId == Guid.Empty ||
                !triggers.Add((n.SourceFormId, n.TriggerId)) || !Enum.IsDefined(n.Action) || !Enum.IsDefined(n.Transition) ||
                !double.IsFinite(n.DurationMilliseconds) || n.DurationMilliseconds is < .0001 or > 60000 ||
                n.Command is string cmd && !DesignValues.IsIdentifier(cmd))
            { throw Invalid("Check navigation trigger, command name and duration (0.0001–60000 ms)."); }
            bool page = n.Action is DesignNavigationAction.Navigate or DesignNavigationAction.Back or DesignNavigationAction.Forward;
            bool opens = n.Action is DesignNavigationAction.Navigate or DesignNavigationAction.OpenWindow;
            if (page != n.HostId.HasValue || n.HostId == Guid.Empty || opens != n.DestinationId.HasValue ||
                !page && n.Transition != DesignNavigationTransition.None ||
                n.Action is DesignNavigationAction.CloseWindow or DesignNavigationAction.OpenWindow && source.ViewKind != DesignViewKind.Window ||
                n.Action == DesignNavigationAction.ApplicationCommand && n.Command == null ||
                !opens && n.ShareDataContext ||
                n.DestinationId is Guid id && (!forms.TryGetValue(id, out var dest) ||
                    dest.ViewKind != (page ? DesignViewKind.Page : DesignViewKind.Window) ||
                    dest.OwnerFormId is Guid parent && parent != source.FormId))
            { throw Invalid($"Invalid navigation destination, host or owner for {source.DisplayName}."); }
            if (n.HostId is Guid host) { hosts.Add((n.SourceFormId, host)); }
        }
        foreach (var group in p.Navigation.Where(n => n.Command != null).GroupBy(n => (n.SourceFormId, n.Command)))
        {
            if (group.Any(r => (r with { TriggerId = group.First().TriggerId }) != group.First()))
            { throw Invalid("Triggers sharing a command in one view must use the same destination and settings."); }
        }
        foreach (var group in p.Navigation.Where(n => n.Action == DesignNavigationAction.Navigate)
                     .GroupBy(n => (n.SourceFormId, n.HostId, n.DestinationId)))
        {
            if (group.Select(r => r.ShareDataContext).Distinct().Count() > 1) { throw Invalid("Use one state policy per destination and host."); }
        }
        foreach (var c in p.Components)
        {
            if (c is null || !forms.ContainsKey(c.FormId) || c.HostId == Guid.Empty || !hosts.Add((c.FormId, c.HostId)) ||
                !forms.TryGetValue(c.DefinitionId, out var definition) || definition.ViewKind != DesignViewKind.Component ||
                c.Overrides.IsDefault)
            { throw Invalid("Use a dedicated, empty Border for each component and a valid component definition."); }
            var targets = new HashSet<Guid>();
            foreach (var value in c.Overrides)
            {
                if (value == null || value.TargetId == Guid.Empty || !targets.Add(value.TargetId) ||
                    (value.Text == null ? 0 : 1) + (value.IsChecked == null ? 0 : 1) + (value.Number == null ? 0 : 1) != 1 ||
                    value.Number is double number && !double.IsFinite(number))
                { throw Invalid("Choose one text, numeric or checked value per component field."); }
                if (value.Text != null) { FormatRules.CheckText(value.Text, "$.structure.components"); }
            }
        }
        var edges = p.Components.ToLookup(c => c.FormId);
        var visiting = new HashSet<Guid>();
        var costs = new Dictionary<Guid, int>();
        int Cost(Guid id)
        {
            if (costs.TryGetValue(id, out int cost)) { return cost; }
            if (!visiting.Add(id)) { throw Invalid($"Circular component dependency at {forms[id].DisplayName}."); }
            cost = 1;
            foreach (var link in edges[id])
            {
                cost += Cost(link.DefinitionId);
                if (cost > 10000) { throw Invalid("Too many expanded component instances."); }
            }
            visiting.Remove(id);
            return costs[id] = cost;
        }
        foreach (var form in forms.Keys) { Cost(form); }
    }

    internal static void ValidateLinks(DesignProjectDocument p, IReadOnlyDictionary<Guid, DesignDocument> documents)
    {
        Validate(p);
        if (!p.RequiresVersion2) { return; }
        if (!p.Navigation.IsEmpty && documents.Values.Any(d => d.Window.Name == "PageHistory"))
        { throw Invalid("PageHistory is reserved for project navigation. Choose a different class name."); }
        var reserved = documents.Values.Select(d => "Create" + d.Window.Name)
            .Concat(p.Navigation.Where(n => n.Action == DesignNavigationAction.ApplicationCommand)
                .Select(n => "Execute" + n.Command)).ToHashSet(StringComparer.Ordinal);
        if (new[] { p.StartupHandler, p.ExitHandler }.OfType<string>().Any(reserved.Contains))
        { throw Invalid("Choose application handler names distinct from generated factories and command handlers."); }
        var maps = new Dictionary<Guid, Dictionary<Guid, DesignElement>>();
        DesignElement Find(Guid form, Guid id)
        {
            if (!maps.TryGetValue(form, out var map))
            {
                maps[form] = map = [];
                void Visit(DesignElement element)
                {
                    map.Add(element.Id, element);
                    foreach (var child in element.Children) { Visit(child.Element); }
                }
                if (documents.TryGetValue(form, out var doc) && doc.Window.Content != null) { Visit(doc.Window.Content); }
            }
            return map.GetValueOrDefault(id) ?? throw Invalid($"Missing linked control {id} in {form}. Remove its connection first.");
        }
        foreach (var member in p.Forms.Where(f => f.ViewKind != DesignViewKind.Window))
        {
            if (!documents.TryGetValue(member.FormId, out var d) || d.Window.EventHandlers.Keys.Any(k => k is not ("opened" or "closed")) ||
                !d.Features.CaptionButtons.IsEmpty || d.Features.IconResourceId != null || d.Features.StartupPlacement != WindowStartupPlacement.Default)
            { throw Invalid("Pages and components support Opened (Loaded) and Closed (Unloaded) without window chrome settings."); }
        }
        foreach (var n in p.Navigation)
        {
            var t = Find(n.SourceFormId, n.TriggerId);
            if (t.TypeId is not ("pd.button" or "pd.menu-item") ||
                t.TypeId == "pd.menu-item" && (!t.Children.IsEmpty || DesignApplicationFeatures.Read(t.Properties, "kind", MenuItemKind.Command) == MenuItemKind.Separator) ||
                documents[n.SourceFormId].Features.Commands.Any(c => c.TargetId == t.Id) ||
                documents[n.SourceFormId].Features.CaptionButtons.Any(c => c.TargetId == t.Id))
            { throw Invalid("Use a button or actionable menu leaf without a second command."); }
            if (n.HostId is Guid host && Find(n.SourceFormId, host) is not { TypeId: "pd.border" or "pd.tab-control", Children.IsEmpty: true })
            { throw Invalid("Navigation needs an empty Border or TabControl."); }
        }
        foreach (var c in p.Components)
        {
            if (Find(c.FormId, c.HostId) is not { TypeId: "pd.border", Children.IsEmpty: true })
            { throw Invalid("Each component needs an empty Border."); }
            foreach (var value in c.Overrides)
            {
                var target = Find(c.DefinitionId, value.TargetId);
                string property = value.Text != null ? "text" : value.Number != null ? "value" : "is-checked";
                if (ComponentFields.Property(documents[c.DefinitionId], target) != property)
                { throw Invalid($"Check the unbound {property} field for {target.Name ?? target.TypeId}."); }
                if (value.Number is double x)
                {
                    double Limit(string key, double fallback) => target.Properties.TryGetValue(key, out var v)
                        ? v is DesignLiteral<double> literal ? literal.Value : throw Invalid("Use literal component range limits.")
                        : fallback;
                    if (x < Limit("minimum", 0) || x > Limit("maximum", 100)) { throw Invalid("Component value is outside its range."); }
                }
            }
        }
    }
}
