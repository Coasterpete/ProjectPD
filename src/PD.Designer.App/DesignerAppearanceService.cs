using PD.Controls;
using PD.Designer;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;

namespace PD.Designer.App;

internal sealed class DesignerAppearanceService(DesignerAppearance appearance, string? directory)
{
    private FontCollection? _fonts;
    private readonly List<string> _notices = [];
    internal string? DirectoryPath => directory;
    internal SystemAppearance System { get; set; } = new(SystemColorScheme.Light, false, null);
    internal List<string> Notices => _notices;
    internal ControlTextServices Text { get; private set; } = appearance.Text;
    internal TextFormat Code { get; private set; } = appearance.Text.DefaultFormat;
    internal ControlTheme Theme { get; private set; } = appearance.DarkTheme;
    internal string Mode { get; private set; } = "Dark";
    internal ShellTheme? Custom { get; private set; }
    internal double Scale { get; private set; } = 1;
    internal DesignerAdornments Adornments { get; private set; } = new();
    internal DrawingBrush Workspace { get; private set; } = DesignerAppearance.Ink(0x191C22);
    internal DrawingBrush? Artboard { get; private set; }
    private readonly Dictionary<string, DrawingBrush> _icons = new(StringComparer.Ordinal);

    internal void Prepare(WorkspacePreferences preferences, ControlTheme? legacy, ShellTheme? live = null)
    {
        string mode = preferences.AppearanceMode ?? (preferences.Dark ? "Dark" : "Light");
        Mode = mode == "System" ? System.IsHighContrast ? "High contrast" : System.ColorScheme.ToString() : mode;
        string? path = Mode switch
        {
            "Light" => preferences.LightThemePath,
            "High contrast" => preferences.ContrastThemePath,
            _ => preferences.DarkThemePath
        };
        Custom = live;
        if (live is null && path is not null)
        {
            try { Custom = ShellTheme.Read(path); }
            catch (Exception error) when (SettingsStore.IsReadFailure(error)) { Notice(error.Message); }
        }
        var reference = (Custom?.Base ?? Mode) switch
        {
            "Light" => appearance.LightTheme,
            "High contrast" => appearance.ContrastTheme,
            _ => appearance.DarkTheme
        };
        var fonts = _fonts ??= LoadFonts();
        var body = Resolve(preferences.InterfaceFont, appearance.Text.DefaultFormat.Font, fonts);
        var impliedHeading = preferences.InterfaceFont is null ? appearance.Heading.Font :
            new FontDescription(body.Family, Math.Min(20, body.Size + 2), new(700, body.Style.Slant, body.Style.Stretch));
        var heading = Resolve(preferences.HeadingFont ?? Custom?.Get("Heading", _notices) as ShellFont, impliedHeading, fonts);
        var codeDefault = fonts.MatchFace("Cascadia Mono", new()) ?? fonts.MatchFace("Consolas", new());
        Code = new(Resolve(preferences.CodeFont, codeDefault is null ? body : new FontDescription(codeDefault, body.Size), fonts));
        Text = new(appearance.Text.Engine, fonts, new(body));
        bool overrideHeading = preferences.HeadingFont is not null || preferences.InterfaceFont is not null || Custom is not null;
        var resources = overrideHeading ? reference.Resources.With(ReferenceControlThemes.Heading, new TextFormat(heading)) : reference.Resources;
        foreach (var (key, resource) in ShellTheme.ReferenceKeys)
        {
            object? value = key == "Heading" ? null : Custom?.Get(key, _notices);
            resources = (resource, value) switch
            {
                (ResourceKey<DrawingBrush?> brush, DrawingBrush draw) => resources.With(brush, draw),
                (ResourceKey<double> number, double scalar) => resources.With(number, scalar),
                (ResourceKey<Thickness> inset, Thickness thickness) => resources.With(inset, thickness),
                _ => resources
            };
        }
        ColorRgba32? accent = preferences.AccentSource switch
        {
            "System" when System.Accent is { } color => new(color.R, color.G, color.B, color.A),
            "Custom" when preferences.AccentColor is { } hex && ShellTheme.TryColor(hex, out var color) => color,
            _ => null
        };
        if (accent is { } explicitColor) { resources = resources.With(ReferenceControlThemes.Accent, new SolidBrush(explicitColor)); }
        Theme = ReferenceEquals(resources, reference.Resources) ? reference : new(resources, reference.Styles);
        if (legacy is not null && Custom is null) { Theme = Theme.WithOverlay(legacy); }
        Scale = preferences.InterfaceScale;
        DrawingBrush? Token(string name) => Custom?.Get(name, _notices) as DrawingBrush;
        bool high = Mode == "High contrast";
        bool dark = Mode == "Dark";
        Workspace = Token("Workspace") ?? DesignerAppearance.Ink(high ? 0x000000u : dark ? 0x12151Bu : 0xDFE4ECu);
        Artboard = preferences.ArtboardColor is { } artboard && ShellTheme.TryColor(artboard, out var paper)
            ? new SolidBrush(paper) : Token("Artboard");
        var defaults = new DesignerAdornments();
        var selection = DesignerAppearance.Ink(high ? 0x002270u : 0x215AC7u);
        Adornments = defaults with
        {
            SelectionOutline = Token("SelectionOutline") ?? selection,
            HandleFill = Token("HandleFill") ?? defaults.HandleFill,
            HandleOutline = Token("HandleOutline") ?? selection,
            Marquee = Token("Marquee") ?? defaults.Marquee,
            DropRegion = Token("DropRegion") ?? defaults.DropRegion,
            InsertionPreview = Token("InsertionPreview") ?? defaults.InsertionPreview,
            AlignmentGuide = Token("AlignmentGuide") ?? defaults.AlignmentGuide,
            RulerBackground = Token("RulerBackground") ?? defaults.RulerBackground,
            RulerTick = Token("RulerTick") ?? defaults.RulerTick,
            RulerText = Token("RulerText") ?? defaults.RulerText,
            HintBackground = Token("HintBackground") ?? defaults.HintBackground,
            HintText = Token("HintText") ?? defaults.HintText,
            LayoutOverlay = Token("LayoutOverlay") ?? defaults.LayoutOverlay
        };
        _icons.Clear();
        foreach (string category in new[] { "Layout", "Input", "Display", "Other" })
        {
            uint rgb = (dark || high, category) switch
            {
                (true, "Layout") => 0x9ABEFF, (true, "Input") => 0x87D3B1, (true, "Display") => 0xC4B0FF,
                (true, _) => 0xC7D1DE, (false, "Layout") => 0x295C9C, (false, "Input") => 0x286E56,
                (false, "Display") => 0x6845A0, _ => 0x45546A
            };
            _icons[category] = Token("Icon" + category) ?? DesignerAppearance.Ink(rgb);
        }
    }

    internal void Apply(ControlRoot root, IPlatformWindow? window)
    {
        root.TextServices = Text;
        root.ContentScale = Scale;
        Styling.SetTheme(root, Theme);
        if (window is IPlatformWindowFrameAppearance frame)
        {
            frame.FrameColorScheme = Mode == "Light" ? WindowFrameColorScheme.Light : WindowFrameColorScheme.Dark;
        }
    }

    internal void Apply(DesignerSurface surface)
    {
        surface.InterfaceScale = Scale;
        surface.AdornmentText = Text;
        surface.SetWorkspaceBrush(Workspace);
        surface.SetAdornments(Adornments, Artboard);
    }

    internal VectorControlIcon Icon(string category)
    {
        string kind = _icons.ContainsKey(category) ? category : "Other";
        return Artwork("Icon." + kind) is { } art ? new(art) : DesignerAppearance.RectangleIcon(kind, _icons.GetValueOrDefault(kind));
    }

    internal VectorAsset? Artwork(string key) => Custom?.Get("Artwork." + key, _notices) as VectorAsset;
    internal DrawingBrush Brush(string key, uint light, uint dark, uint high) =>
        Custom?.Get(key, _notices) as DrawingBrush ?? DesignerAppearance.Ink(Mode == "High contrast" ? high : Mode == "Dark" ? dark : light);

    internal string InstallFont(string path)
    {
        var face = appearance.Assets.Fonts.LoadFile(path);
        using var input = File.OpenRead(path);
        var bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        var verified = appearance.Assets.Fonts.Load(bytes);
        if (verified.Id != face.Id) { throw new IOException("The font changed during import."); }
        ShellTheme.Install(Path.Combine(directory ?? throw new IOException("Settings are disabled."), "Fonts"),
            Path.GetExtension(path).ToLowerInvariant(), bytes);
        _fonts = null;
        return face.Family;
    }

    private FontCollection LoadFonts()
    {
        var faces = new List<FontFace> { appearance.Text.DefaultFormat.Font.Face!, appearance.Heading.Font.Face! };
        if (directory is not null && Directory.Exists(Path.Combine(directory, "Fonts")))
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(Path.Combine(directory, "Fonts")).Order(StringComparer.Ordinal))
                {
                    if (Path.GetExtension(path) is not (".ttf" or ".otf" or ".ttc" or ".otc")) { continue; }
                    try { faces.Add(appearance.Assets.Fonts.LoadFile(path)); }
                    catch (Exception error) when (SettingsStore.IsReadFailure(error)) { Notice(error.Message); }
                }
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error)) { Notice(error.Message); }
        }
        return appearance.Assets.CreateFontCollection(faces.ToArray(), includeSystemFonts: true, automaticSystemFallback: false);
    }

    private FontDescription Resolve(ShellFont? wanted, FontDescription fallback, FontCollection fonts)
    {
        if (wanted is null) { return fallback; }
        if (fonts.MatchFace(wanted.Family, wanted.Style) is { } face) { return new(face, wanted.Size); }
        Notice($"Designer font '{wanted.Family}' is unavailable. Using {fallback.Family}.");
        return fallback.Face is { } bundled ? new(bundled, wanted.Size) : new(fallback.Family, wanted.Size, fallback.Style);
    }

    private void Notice(string message) { if (!_notices.Contains(message)) { _notices.Add(message); } }
}
