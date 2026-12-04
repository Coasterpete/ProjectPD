using System.Collections.Immutable;
using PD.Controls;
using PD.Designer;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private void EditTypography(DesignResource entry)
    {
        var resources = _session.Realization.Model.Resources;
        object authored = resources.Get(entry.Id);
        bool typography = authored is TextFormat;
        var original = authored switch
        {
            TextFormat value => value,
            FontDescription description => new(description),
            FontFace face => new(new FontDescription(face, 18)),
            _ => throw new DesignRejection("Choose a font or typography resource.")
        };
        var allFaces = resources.Values.Values.OfType<FontFace>().DistinctBy(face => face.Id).ToArray();
        var fonts = _appearance.Assets.CreateFontCollection(allFaces, includeSystemFonts: true, automaticSystemFallback: false);
        var embedded = _session.Document.ResourceLibrary.Values.Where(resource => resource.Value.LiteralType == typeof(FontFace))
            .OrderBy(resource => resource.Name, StringComparer.Ordinal).ToArray();
        var embeddedChoice = new ComboBox { AccessibleName = "Embedded font face", Items = [new("Use installed family"),
            .. embedded.Select(resource => new SelectionItem(resource.Name))] };
        int initialFace = Array.FindIndex(embedded, item => ((FontFace)resources.Get(item.Id)).Id == original.Font.Face?.Id);
        embeddedChoice.SelectedIndex = initialFace + 1;
        var family = Field("Font family", original.Font.Family);
        var installed = new ComboBox { AccessibleName = "Installed font families", Items = [.. fonts.Families.Select(name => new SelectionItem(name))] };
        var size = Field("Font size", Number(original.Font.Size));
        var weight = Field("Weight", Number(original.Font.Style.Weight));
        var slant = EnumChoices(original.Font.Style.Slant);
        var stretch = EnumChoices(original.Font.Style.Stretch);
        var styles = new ComboBox { AccessibleName = "Available family styles" };
        IReadOnlyList<FontStyle> available = [];
        var fallback = Field("Fallback families", string.Join(", ", original.FallbackFamilies));
        var spacing = Field("Line spacing multiplier", Number(original.LineSpacingMultiplier));
        var tracking = Field("Tracking", Number(original.Tracking));
        var language = Field("Shaping language", original.Language ?? "");
        var direction = EnumChoices(original.Direction);
        var alignment = EnumChoices(original.Alignment);
        var kerning = new CheckBox { IsChecked = original.Kerning, Content = Label("Kerning") };
        var ligatures = new CheckBox { IsChecked = original.StandardLigatures, Content = Label("Standard ligatures") };
        var licenses = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var status = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var input = new TextBox { IsMultiline = true, Text = "Sphinx of black quartz\nAV · ffi · café · العربية · עברית", Height = 70,
            MaxLength = 2000, AccessibleName = "Editable type specimen" };
        var preview = new TextBlock { Text = input.Text, TextFormat = original, Wrap = TextWrap.WordOrGrapheme,
            TextServices = new(_appearance.Assets.Text, fonts, original) };
        var details = new StackPanel { Spacing = 5, Padding = new(8) };
        var axes = new StackPanel { Spacing = 3 };
        var coordinates = new List<(FontVariationAxis Axis, TextBox Field)>();

        Add("Embedded font", embeddedChoice);
        Add("Installed family", installed);
        Add("Family request", family);
        Add("Available styles", styles);
        Add("Size", size); Add("Weight", weight); Add("Slant", slant.Control); Add("Stretch", stretch.Control);
        details.AddChild(axes);
        details.AddChild(licenses);
        if (typography)
        {
            Add("Fallback families, in order", fallback); Add("Tracking in logical units", tracking);
            Add("Line spacing multiplier", spacing); Add("Shaping language", language);
            Add("Base direction", direction.Control); Add("Alignment", alignment.Control);
            details.AddChild(kerning); details.AddChild(ligatures);
        }
        Add("Editable preview text", input);
        details.AddChild(preview);
        details.AddChild(status);
        details.AddChild(Commands(("Refresh preview", Refresh), ("Create outlined artwork", Outline)));
        embeddedChoice.SelectionChanged += (_, _) => { ReadAxes(); Refresh(); };
        installed.SelectionChanged += (_, _) =>
        {
            if (installed.SelectedIndex < 0) { return; }
            embeddedChoice.SelectedIndex = 0;
            family.Text = installed.Items[installed.SelectedIndex].Text;
            ReadStyles(); Refresh();
        };
        styles.SelectionChanged += (_, _) =>
        {
            if ((uint)styles.SelectedIndex >= (uint)available.Count) { return; }
            var current = available[styles.SelectedIndex];
            weight.Text = Number(current.Weight);
            slant.Control.SelectedIndex = Array.IndexOf(Enum.GetValues<FontSlant>(), current.Slant);
            stretch.Control.SelectedIndex = Array.IndexOf(Enum.GetValues<FontStretch>(), current.Stretch);
            Refresh();
        };
        input.TextChanged += (_, _) => Refresh();
        BindEnter(family, () => { ReadStyles(); Refresh(); });
        BindEnter(size, Refresh); BindEnter(weight, Refresh); BindEnter(spacing, Refresh); BindEnter(tracking, Refresh);
        ReadAxes(); ReadStyles();
        ShowPanel("Typography — " + entry.Name, new(640, 710),
            new ScrollViewer { Content = details, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            ("Apply", () => RunAuthoring(Save, status)), ("Cancel", null));

        void Add(string label, LayoutElement field) { details.AddChild(Label(label)); details.AddChild(field); }

        (Guid? Id, FontFace? Face) Face()
        {
            int index = embeddedChoice.SelectedIndex - 1;
            if ((uint)index < (uint)embedded.Length) { return (embedded[index].Id, (FontFace)resources.Get(embedded[index].Id)); }
            if (initialFace < 0 && original.Font.Face is { } face && installed.SelectedIndex < 0 && family.Text == face.Family)
            {
                return (null, face);
            }
            return (null, null);
        }

        void ReadAxes()
        {
            foreach (var child in axes.Children.ToArray()) { axes.RemoveChild(child); }
            coordinates.Clear();
            var (_, face) = Face();
            if (face is null)
            {
                licenses.Text = "The generated app resolves this family on the computer where it runs.";
                return;
            }
            var permission = _session.Document.AssetLicenses.GetValueOrDefault(face.Id.Sha256);
            string flags = face.EmbeddingFlags is ushort bits ? $"0x{bits:X4}" : "unavailable";
            licenses.Text = $"{face.Family} · face {face.Id.FaceIndex} · OpenType embedding flags {flags}\n" +
                (permission?.AllowRedistribution == true ? permission.Notice : "Record redistribution permission and a notice under Asset licenses before export.");
            foreach (var axis in face.VariationAxes)
            {
                var prior = original.Font.Face?.Id == face.Id ? original.Font.Variations.FirstOrDefault(item => item.Tag == axis.Tag) : default;
                var field = Field(axis.Tag, prior.Tag is null ? "" : Number(prior.Value));
                axes.AddChild(Label($"{axis.Tag} · {Number(axis.Minimum)} to {Number(axis.Maximum)} · default {Number(axis.Default)}"));
                axes.AddChild(field);
                BindEnter(field, Refresh);
                coordinates.Add((axis, field));
            }
        }

        void ReadStyles()
        {
            available = string.IsNullOrWhiteSpace(family.Text) ? [] : fonts.GetStyles(family.Text.Trim());
            styles.Items = [.. available.Select(style => new SelectionItem($"{style.Weight} · {style.Slant} · {style.Stretch}"))];
        }

        (TextFormat Format, DesignValue Font) Draft()
        {
            double pointSize = ReadNumber(size.Text);
            var (id, face) = Face();
            FontDescription description;
            DesignValue value;
            if (face is not null)
            {
                ImmutableArray<FontVariation> settings = [.. coordinates.Where(item => !string.IsNullOrWhiteSpace(item.Field.Text))
                    .Select(item => new FontVariation(item.Axis.Tag, ReadNumber(item.Field.Text)))];
                description = new(face, pointSize, settings);
                value = id is Guid reference ? new DesignLiteral<DesignFont>(new(new DesignResourceIdReference(reference), pointSize)
                    { Variations = settings }) : new DesignLiteral<FontDescription>(description);
            }
            else
            {
                double weightNumber = ReadNumber(weight.Text);
                if (weightNumber != Math.Truncate(weightNumber)) { throw new DesignRejection("Enter a whole font weight from 1 to 1000."); }
                description = new(family.Text.Trim(), pointSize, new(checked((int)weightNumber), slant.Selected(), stretch.Selected()));
                value = new DesignLiteral<FontDescription>(description);
            }
            var format = new TextFormat(description, fallback.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                direction.Selected(), alignment.Selected(), string.IsNullOrWhiteSpace(language.Text) ? null : language.Text.Trim(),
                ReadNumber(spacing.Text), kerning.IsChecked, ligatures.IsChecked, ReadNumber(tracking.Text));
            return (format, value);
        }

        TextLayout Shape(TextFormat format) => _appearance.Assets.Text.Layout(input.Text, fonts, format);

        void Refresh() => RunAuthoring(() =>
        {
            var (format, _) = Draft();
            _ = Shape(format);
            preview.Text = input.Text;
            preview.TextFormat = format;
            status.Text = "";
        }, status);

        void Save()
        {
            var (format, value) = Draft();
            _ = Shape(format);
            if (typography)
            {
                value = new DesignLiteral<DesignTypography>(new(value, [.. format.FallbackFamilies], format.Direction, format.Alignment,
                    format.Language, format.LineSpacingMultiplier, format.Kerning, format.StandardLigatures) { Tracking = format.Tracking });
            }
            var target = authored is FontFace ? entry with { Id = Guid.NewGuid(), Name = UniqueResourceName(entry.Name + " font") } : entry;
            Apply(new DesignEdit.SetResourceEntry(target with { Value = value }));
        }

        void Outline() => RunAuthoring(() =>
        {
            var (format, _) = Draft();
            var layout = Shape(format);
            foreach (var face in layout.Lines.SelectMany(line => line.Runs).Select(run => run.Face).DistinctBy(face => face.Id))
            {
                _ = RequirePermission(face.Id.Sha256);
            }
            var outlines = SkiaAssetServices.GetTextOutlines(layout);
            if (outlines.IsEmpty) { throw new DesignRejection("Enter text with visible, supported glyph outlines."); }
            var paint = new DesignVectorPaint(new DesignLiteral<DrawingBrush>(new SolidBrush(new(35, 39, 46))),
                Affine2D.Identity, 1, VectorGradientInterpolation.PremultipliedSrgb);
            var root = new DesignVectorGroup(Guid.NewGuid(), Affine2D.Identity, 1, null, [.. outlines.Select(path =>
                new DesignVectorShape(Guid.NewGuid(), Affine2D.Identity, 1, null, new VectorGeometry.Path(path), paint, null, null))]);
            var viewport = VectorWorkspaceSurface.Bounds(root);
            var resource = new DesignResource(Guid.NewGuid(), UniqueResourceName(entry.Name + " outlines"), DesignResourceKind.VectorArtwork,
                new DesignLiteral<DesignVectorArtwork>(new(viewport, root)));
            if (Apply(new DesignEdit.SetResourceEntry(resource))) { status.Text = "Created editable artwork from positioned native glyph outlines."; }
        }, status);
    }
}
