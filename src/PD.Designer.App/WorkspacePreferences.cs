using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using PD.Controls;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;

namespace PD.Designer.App;

internal sealed record WorkspacePreferences(int Version = 1, WorkspacePreferences.Pane? Layout = null,
    string[]? Hidden = null, string[]? Toolbar = null, bool Dark = true, bool Rulers = false,
    bool Grid = true, bool Snap = true, bool Guides = true, double GridSpacing = 8,
    int MajorGridInterval = 5, bool MinorGrid = true, string? NumberFormat = null, uint[]? RecentColors = null,
    string? NumberCulture = null, string? ShellThemePath = null, GridAppearance? ArtboardGrid = null,
    string? AppearanceMode = null, string? LightThemePath = null, string? DarkThemePath = null,
    string? ContrastThemePath = null, string AccentSource = "Theme", string? AccentColor = null,
    double InterfaceScale = 1, ShellFont? InterfaceFont = null, ShellFont? HeadingFont = null, ShellFont? CodeFont = null,
    string? ArtboardColor = null, bool LayoutOverlays = true, string? ActiveWorkspace = null,
    string[]? RecentFiles = null, int RecentLimit = 10, string? MainPlacement = null, string? PreferencesPlacement = null,
    bool MatchVisibleGrid = false, double? SnapY = null, double SnapOriginX = 0, double SnapOriginY = 0,
    bool SnapEdges = true, bool SnapSiblings = true, bool SnapCenters = true, bool SnapEqualSpacing = false,
    double AlignThreshold = 6, double NudgeSmall = 1, double NudgeLarge = 10, bool NudgeByGrid = false,
    bool WheelScrolls = false, double WheelStep = 1.18, bool InvertPlotWheel = false, double PlotWheelStep = 1.2,
    double FramePadding = .05, string GraphSnap = "Off", double GraphSnapX = 1, double GraphSnapY = 1,
    string ResourceEditorPlacement = "Docked")
{
    private const int MaximumBytes = 64 * 1024;
    internal static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 24,
        WriteIndented = true,
        Converters =
        {
            new CoordinatePairConverter<Point2D>("X", "Y", (x, y) => new(x, y), value => (value.X, value.Y)),
            new CoordinatePairConverter<Vector2D>("X", "Y", (x, y) => new(x, y), value => (value.X, value.Y)),
            new CoordinatePairConverter<Size2D>("Width", "Height", (width, height) => new(width, height),
                value => (value.Width, value.Height))
        }
    };

    internal static string UserPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ProjectPD", "Designer", "workspace.json");

    internal static WorkspacePreferences Read(string? path, out string? error)
    {
        error = null;
        if (path is null) { return new(); }
        try
        {
            using var source = File.OpenRead(path);
            if (source.Length > MaximumBytes) { throw new FormatException("The workspace preference file is too large."); }
            var result = JsonSerializer.Deserialize<WorkspacePreferences>(source, Json);
            if (result is null || result.Version != 1 || result.GridSpacing is < 1 or > 256 || !double.IsFinite(result.GridSpacing) ||
                result.MajorGridInterval is < 2 or > 20 || !NumericUpDown.IsDisplayFormat(result.NumberFormat) ||
                result.RecentColors is { Length: > 12 } || !NumericUpDown.IsCultureName(result.NumberCulture) ||
                result.ArtboardGrid is { IsValid: false })
            {
                throw new FormatException("The workspace preference values are invalid.");
            }
            return result.ArtboardGrid is not null ? result : result with { ArtboardGrid = GridAppearance.Artboard with
            {
                HorizontalSpacing = result.GridSpacing, VerticalSpacing = result.GridSpacing,
                HorizontalMajorInterval = result.MajorGridInterval, VerticalMajorInterval = result.MajorGridInterval,
                ShowMinor = result.MinorGrid
            } };
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            error = "Workspace preferences were reset. " + failure.Message;
            return new();
        }
    }

    internal void Write(string path)
    {
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, this, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    internal WorkspaceLayout RestoreLayout()
    {
        if (Layout is null) { throw new FormatException("Workspace layout data is missing."); }
        string[] hidden = Hidden ?? [];
        if (hidden.Any(id => id is not ("toolbox" or "hierarchy" or "inspector" or "output" or "source" or
                "resources" or "resource-editor")))
        {
            throw new FormatException("The artboard must remain visible.");
        }
        return new(Layout.Restore(0), [.. hidden]);
    }

    private sealed class CoordinatePairConverter<T>(string first, string second, Func<double, double, T> create,
        Func<T, (double First, double Second)> read) : JsonConverter<T> where T : struct
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var pair = JsonDocument.ParseValue(ref reader);
            JsonElement json = pair.RootElement;
            if (json.ValueKind != JsonValueKind.Object || !TryRead(first, out double a) || !TryRead(second, out double b))
            {
                throw new JsonException($"Expected finite {first} and {second} coordinates.");
            }
            try { return create(a, b); }
            catch (ArgumentException error) { throw new JsonException("The workspace geometry is invalid.", error); }

            bool TryRead(string name, out double value)
            {
                value = default;
                return json.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Number &&
                    field.TryGetDouble(out value) && double.IsFinite(value);
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            var (a, b) = read(value);
            writer.WriteStartObject();
            writer.WriteNumber(first, a);
            writer.WriteNumber(second, b);
            writer.WriteEndObject();
        }
    }

    internal sealed record Track(GridUnit Unit, double Value, double Min, double? Max)
    {
        internal static Track From(GridTrack track) => new(track.Unit, track.Value, track.Min, track.Max);
        internal GridTrack Restore() => new(Unit, Value, Min, Max);
    }

    internal sealed record Pane(string Id, DockRole Role, string[]? Items, string? Selected,
        Orientation Orientation, Track? FirstTrack, Track? SecondTrack, Pane? First, Pane? Second)
    {
        internal static Pane From(DockNode node) => node switch
        {
            DockGroup group => new(group.Id, group.Role, group.PaneIds.ToArray(), group.SelectedPaneId, default,
                null, null, null, null),
            DockSplit split => new(split.Id, default, null, null, split.Definition.Orientation,
                Track.From(split.Definition.FirstTrack), Track.From(split.Definition.SecondTrack), From(split.First), From(split.Second)),
            _ => throw new ArgumentException("Unknown workspace pane.", nameof(node))
        };

        internal DockNode Restore(int depth)
        {
            if (depth > 8) { throw new FormatException("The workspace layout is too deeply nested."); }
            if (Items is not null && First is null && Second is null) { return new DockGroup(Id, Role, [.. Items], Selected); }
            if (First is null || Second is null || FirstTrack is null || SecondTrack is null || Items is not null ||
                !Enum.IsDefined(Orientation)) { throw new FormatException("A workspace splitter is invalid."); }
            return new DockSplit(Id, new(Orientation, FirstTrack.Restore(), SecondTrack.Restore()),
                First.Restore(depth + 1), Second.Restore(depth + 1));
        }
    }
}
