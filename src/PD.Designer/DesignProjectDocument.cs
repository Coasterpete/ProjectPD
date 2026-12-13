using System.Collections.Immutable;
using PD.Controls;

namespace PD.Designer;

public enum DesignWindowKind { Independent, Owned, Modal }
public enum DesignRuntimeTarget { Windows }
public enum DesignSourceStyle { FullyQualified, Readable }
public enum DesignViewKind { Window, Page, Component }
public enum DesignInstanceLifetime { Transient, Persistent }
public enum DesignShutdownPolicy { LastWindowClosed, MainWindowClosed, Explicit }
public enum DesignNavigationAction { Navigate, Back, Forward, OpenWindow, CloseWindow, ApplicationCommand, Shutdown }
public enum DesignNavigationTransition { None, Fade, Slide }
public sealed record DesignProjectForm(Guid FormId, string DisplayName, string RelativePath,
    DesignWindowKind WindowKind = DesignWindowKind.Independent, Guid? OwnerFormId = null)
{
    public DesignViewKind ViewKind { get; init; }
    public DesignInstanceLifetime Lifetime { get; init; }
}
public sealed record DesignNavigation(Guid SourceFormId, Guid TriggerId, DesignNavigationAction Action,
    Guid? DestinationId = null, Guid? HostId = null, DesignNavigationTransition Transition = DesignNavigationTransition.None,
    double DurationMilliseconds = 200, bool ShareDataContext = false, string? Command = null);
public sealed record DesignComponentOverride(Guid TargetId, string? Text = null, bool? IsChecked = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? Number { get; init; }
}

/// <summary>Instance fields are declared by the unbound value controls in a component definition.</summary>
internal static class ComponentFields
{
    internal const string Declaration = "studio.componentField";
    internal static string? Property(DesignDocument doc, DesignElement element, bool includePrivate = false)
    {
        if (!includePrivate && element.Metadata.GetValueOrDefault(Declaration) == "-") { return null; }
        string? name = element.TypeId switch
        {
            "pd.text-box" or "pd.text-block" => "text",
            "pd.check-box" or "pd.toggle-button" => "is-checked",
            "pd.slider" or "pd.progress-bar" => "value",
            _ => null
        };
        return doc.Features.Bindings.Any(b => b.TargetId == element.Id && b.PropertyId == name) ? null : name;
    }
}
public sealed record DesignComponentInstance(Guid FormId, Guid HostId, Guid DefinitionId)
{
    public ImmutableArray<DesignComponentOverride> Overrides { get; init; } = [];
}
public sealed record DesignProjectGeneration(string OutputDirectory, DesignSourceStyle SourceStyle,
    DesignRuntimeTarget RuntimeTarget, string? ExistingProjectPath = null);
public sealed record DesignProjectDocument(Guid Id, string Name, string Namespace, Guid StartupFormId,
    ImmutableArray<DesignProjectForm> Forms, string? SharedLibraryPath, DesignProjectGeneration Generation)
{
    public DesignShutdownPolicy ShutdownPolicy { get; init; }
    public string? StartupHandler { get; init; }
    public string? ExitHandler { get; init; }
    public ImmutableArray<DesignNavigation> Navigation { get; init; } = [];
    public ImmutableArray<DesignComponentInstance> Components { get; init; } = [];
    public bool RequiresVersion2 => StartupHandler != null || ExitHandler != null ||
        ShutdownPolicy != DesignShutdownPolicy.LastWindowClosed || !Navigation.IsEmpty ||
        !Components.IsEmpty || Forms.Any(f => f.ViewKind != DesignViewKind.Window || f.Lifetime != DesignInstanceLifetime.Transient);
}

public sealed record DesignBindingSourceDescriptor(string Id, string ValueTag, bool CanWrite);
public sealed record DesignConverterDescriptor(string Id, string SourceValueTag, string TargetValueTag, bool CanConvertBack);
public sealed record DesignBinding(Guid TargetId, string PropertyId, string SourceId, BindingMode Mode,
    BindingUpdateTrigger UpdateTrigger, string? ConverterId = null, DesignValue? FallbackValue = null,
    DesignValue? NullValue = null, DesignValue? SampleValue = null);
public sealed record DesignCommand(Guid TargetId, string CommandId, DesignValue? Parameter = null);
public sealed record DesignShortcut(Guid? ScopeId, string CommandId, ShortcutGesture Gesture,
    DesignValue? Parameter = null, bool AllowRepeat = false, bool AllowInTextEditor = false);
public sealed record DesignTransition(Guid TargetId, string PropertyId, TransitionOptions Options)
{
    public DesignScalarFunction? Function { get; init; }
}
public sealed record DesignInspectionRow(string Id, string Label, DesignValue SampleValue);
public sealed record DesignInspectionConnection(Guid TargetId, string SourceId, ImmutableArray<DesignInspectionRow> SampleRows);
public sealed record DesignCaptionButton(Guid TargetId, WindowCaptionAction Action);
public sealed record DesignWorkspace(Guid TargetId, WorkspaceLayout Layout);
public sealed record DesignTreeItem(string Id, string Text, ImmutableArray<DesignTreeItem> Children, Guid? IconResourceId = null);
public sealed record DesignTree(Guid TargetId, ImmutableArray<DesignTreeItem> Roots);

public sealed record DesignFormFeatures
{
    public ImmutableArray<DesignBindingSourceDescriptor> Sources { get; init; } = [];
    public ImmutableArray<DesignConverterDescriptor> Converters { get; init; } = [];
    public ImmutableArray<DesignBinding> Bindings { get; init; } = [];
    public ImmutableArray<DesignCommand> Commands { get; init; } = [];
    public ImmutableArray<DesignShortcut> Shortcuts { get; init; } = [];
    public ImmutableArray<DesignTransition> Transitions { get; init; } = [];
    public ImmutableArray<DesignInspectionConnection> Inspections { get; init; } = [];
    public ImmutableArray<DesignCaptionButton> CaptionButtons { get; init; } = [];
    public ImmutableArray<DesignWorkspace> Workspaces { get; init; } = [];
    public ImmutableArray<DesignTree> Trees { get; init; } = [];
    public ImmutableArray<Guid> SharedResourceIds { get; init; } = [];
    public WindowStartupPlacement StartupPlacement { get; init; }
    public Guid? IconResourceId { get; init; }

    internal bool IsEmpty => Sources.IsEmpty && Converters.IsEmpty && Bindings.IsEmpty && Commands.IsEmpty &&
        Shortcuts.IsEmpty && Transitions.IsEmpty && Inspections.IsEmpty && CaptionButtons.IsEmpty &&
        Workspaces.IsEmpty && Trees.IsEmpty && SharedResourceIds.IsEmpty && StartupPlacement == WindowStartupPlacement.Default &&
        IconResourceId is null;
}
