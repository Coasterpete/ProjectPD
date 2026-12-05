using System.Text.Json;
using System.Text.Json.Nodes;
using PD.Controls;
using PD.Rendering;

namespace PD.Designer.App;

internal sealed class DesignerSettings(string path)
{
    private const string WorkspacePrefix = "workspace.";
    private static readonly JsonSerializerOptions Json = new(WorkspacePreferences.Json)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private static readonly WorkspacePreferences Defaults = new();
    private static readonly JsonObject DefaultFields = Encode(Defaults);
    private JsonObject _localBaseline = Encode(Defaults);
    internal SettingsStore Store { get; } = new(path);

    internal WorkspacePreferences Load(string legacy)
    {
        WorkspacePreferences values;
        if (Store.HasData || Store.ReadOnly)
        {
            values = Decode(Store.Entries(), Store.Diagnostics);
        }
        else
        {
            values = Defaults;
            if (File.Exists(legacy))
            {
                try
                {
                    using var file = File.OpenRead(legacy);
                    if (file.Length > 64 * 1024 || JsonNode.Parse(file, documentOptions: new() { MaxDepth = 24 }) is not JsonObject data ||
                        data["Version"] is JsonValue version && (!version.TryGetValue<int>(out int number) || number != 1))
                    {
                        throw new FormatException("Expected a version 1 workspace file.");
                    }
                    values = Decode(data, Store.Diagnostics, WorkspacePreferences.Json);
                    values = values with
                    {
                        ArtboardGrid = values.ArtboardGrid ?? GridAppearance.Artboard with
                        {
                            HorizontalSpacing = values.GridSpacing,
                            VerticalSpacing = values.GridSpacing,
                            HorizontalMajorInterval = values.MajorGridInterval,
                            VerticalMajorInterval = values.MajorGridInterval,
                            ShowMinor = values.MinorGrid
                        }
                    };
                    foreach (var (key, value) in Encode(values)) { Store.Seed(key, value); }
                }
                catch (Exception error) when (SettingsStore.IsReadFailure(error))
                {
                    Store.Diagnostics.Add("Could not migrate workspace.json. " + error.Message);
                }
            }
        }
        _localBaseline = Encode(values);
        return values;
    }

    internal bool Repair(string id, WorkspacePreferences values)
    {
        if (!Store.Diagnostics.Contains($"Invalid Designer setting: {id}.")) { return false; }
        if (!Encode(values).TryGetPropertyValue(id, out var value)) { return false; }
        return Store.Put(id, value);
    }

    internal void Save(WorkspacePreferences values)
    {
        var next = Encode(values);
        foreach (var (key, value) in next)
        {
            if (!SettingsStore.Equal(_localBaseline[key], value)) { Store.Put(key, value); }
        }
        _localBaseline = next;
        Store.Save();
    }

    internal IEnumerable<string> WorkspaceNames => Store.Entries().Select(item => item.Key)
        .Where(key => key.StartsWith(WorkspacePrefix, StringComparison.Ordinal) &&
            Store.TryGet(key, out var value) && value is not null)
        .Select(key => key[WorkspacePrefix.Length..]).Order(StringComparer.OrdinalIgnoreCase);

    internal SavedWorkspace? ReadWorkspace(string name) =>
        Store.Get(new SettingDefinition<SavedWorkspace?>(WorkspacePrefix + name, "Workspace", name, "", null,
            value => value is null || value.Layout is not null, Codec: Json));

    internal void WriteWorkspace(string name, SavedWorkspace? layout) =>
        Store.Set(new SettingDefinition<SavedWorkspace?>(WorkspacePrefix + name, "Workspace", name, "", null,
            value => value is null || value.Layout is not null, Codec: Json), layout);

    internal static WorkspacePreferences Decode(JsonObject entries, List<string> diagnostics, JsonSerializerOptions? options = null)
    {
        options ??= Json;
        var values = (JsonObject)DefaultFields.DeepClone();
        foreach (var (name, _) in DefaultFields)
        {
            if (!entries.TryGetPropertyValue(name, out var entry)) { continue; }
            var old = values[name];
            values[name] = entry?.DeepClone();
            try
            {
                var candidate = values.Deserialize<WorkspacePreferences>(options)!;
                if (Valid(name, candidate)) { continue; }
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error)) { }
            string warning = $"Invalid Designer setting: {name}.";
            if (!diagnostics.Contains(warning)) { diagnostics.Add(warning); }
            values[name] = old;
        }
        return values.Deserialize<WorkspacePreferences>(options)!;
    }

    private static JsonObject Encode(WorkspacePreferences values)
    {
        var fields = (JsonObject)JsonSerializer.SerializeToNode(values, Json)!;
        fields.Remove(nameof(WorkspacePreferences.Version));
        return fields;
    }

    private static bool Valid(string id, WorkspacePreferences value) => id switch
    {
        nameof(value.NumberFormat) => NumericUpDown.IsDisplayFormat(value.NumberFormat),
        nameof(value.NumberCulture) => NumericUpDown.IsCultureName(value.NumberCulture),
        nameof(value.ArtboardGrid) => value.ArtboardGrid is null or { IsValid: true },
        nameof(value.GridSpacing) => InRange(value.GridSpacing, 1, 256),
        nameof(value.MajorGridInterval) => value.MajorGridInterval is >= 2 and <= 20,
        nameof(value.InterfaceScale) => InRange(value.InterfaceScale, .75, 2),
        nameof(value.InterfaceFont) => value.InterfaceFont is null or { IsValid: true },
        nameof(value.HeadingFont) => value.HeadingFont is null or { IsValid: true },
        nameof(value.CodeFont) => value.CodeFont is null or { IsValid: true },
        nameof(value.AppearanceMode) => value.AppearanceMode is null or "System" or "Light" or "Dark" or "High contrast",
        nameof(value.AccentSource) => value.AccentSource is "Theme" or "System" or "Custom",
        nameof(value.AccentColor) => value.AccentColor is null || ShellTheme.TryColor(value.AccentColor, out _),
        nameof(value.ArtboardColor) => value.ArtboardColor is null || ShellTheme.TryColor(value.ArtboardColor, out _),
        nameof(value.RecentColors) => value.RecentColors is null or { Length: <= 12 },
        nameof(value.RecentFiles) => value.RecentFiles is null || value.RecentFiles.Length <= 30 &&
            value.RecentFiles.All(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)),
        nameof(value.RecentLimit) => value.RecentLimit is >= 0 and <= 30,
        nameof(value.SnapY) => value.SnapY is null || InRange(value.SnapY.Value, 1, 256),
        nameof(value.SnapOriginX) => double.IsFinite(value.SnapOriginX),
        nameof(value.SnapOriginY) => double.IsFinite(value.SnapOriginY),
        nameof(value.AlignThreshold) => InRange(value.AlignThreshold, 1, 24),
        nameof(value.NudgeSmall) => InRange(value.NudgeSmall, .000001, 10_000),
        nameof(value.NudgeLarge) => InRange(value.NudgeLarge, .000001, 10_000),
        nameof(value.WheelStep) => InRange(value.WheelStep, 1.01, 4),
        nameof(value.PlotWheelStep) => InRange(value.PlotWheelStep, 1.01, 4),
        nameof(value.FramePadding) => InRange(value.FramePadding, 0, .5),
        nameof(value.GraphSnap) => value.GraphSnap is "Off" or "Grid" or "Interval",
        nameof(value.GraphSnapX) => InRange(value.GraphSnapX, .000001, 10_000),
        nameof(value.GraphSnapY) => InRange(value.GraphSnapY, .000001, 10_000),
        nameof(value.ResourceEditorPlacement) => value.ResourceEditorPlacement is "Docked" or "Window",
        _ => true
    };

    internal static bool InRange(double value, double min, double max) => double.IsFinite(value) && value >= min && value <= max;
    internal sealed record SavedWorkspace(WorkspacePreferences.Pane Layout, string[] Hidden, string[] Toolbar);
}
