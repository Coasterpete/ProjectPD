using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Serialization;
using PD.Serialization.CSharp;
using PD.Themes;

namespace PD.Tests;

[TestClass]
public sealed class M6PhaseDTests
{
    [TestMethod]
    public void GridReferenceSurvivesVersionFiveAndBothGeneratedSourceStyles()
    {
        var registry = DesignControlRegistry.CreateApplicationCatalog();
        var codec = new DesignDocumentCodec(registry);
        var value = new GridAppearance(GridPattern.DotsAndCrosses, HorizontalSpacing: 11.000000000000002,
            VerticalSpacing: 20, Origin: new(-4.125, 15), Offset: new(1, 2), HorizontalSubdivisions: 3,
            MajorColor: new(15, 43, 100, 162), Opacity: .85);
        Guid id = Guid.NewGuid();
        var panel = BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid() };
        var grid = BuiltInDesignControls.Empty("pd.grid-layer") with { Id = Guid.NewGuid(),
            Properties = BuiltInDesignControls.Values(("grid-appearance", new DesignResourceIdReference(id))) };
        var original = new DesignDocument(Guid.NewGuid(), new(Guid.NewGuid(), "GridSample", new(300, 200), panel,
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues);
        var document = original with
        {
            Window = original.Window with { Content = panel with { Children = [new("children", grid, BuiltInDesignControls.EmptyValues)] } },
            ResourceLibrary = original.ResourceLibrary.Add(id, new(id, "Engineering grid", DesignResourceKind.GridAppearance,
                new DesignLiteral<GridAppearance>(value)))
        };
        using var stream = new MemoryStream();
        codec.Write(stream, original);
        StringAssert.Contains(Encoding.UTF8.GetString(stream.ToArray()), "\"version\": 1");
        stream.SetLength(0);
        codec.Write(stream, document);
        byte[] bytes = stream.ToArray();
        StringAssert.Contains(Encoding.UTF8.GetString(bytes), "\"version\": 5");
        Assert.ThrowsExactly<DesignAuthoringException>(() => codec.Write(Stream.Null, document, DesignDocumentFormatVersion.Version4));
        stream.Position = 0;
        DesignDocument reopened = codec.Read(stream);
        Assert.AreEqual(value, reopened.ResourceLibrary[id].Value.LiteralValue);
        using var session = new DesignerSession(new M6AuthoringTests.QueueDispatcher(), registry, reopened, new(new DesignerAppearance().Text));
        var visual = (GridLayer)session.Realization.Visuals[grid.Id];
        Assert.AreEqual(HitTestMode.None, visual.HitTestMode);
        Assert.AreEqual(value, visual.GridAppearance);
        var generator = new CSharpFormGenerator(registry);
        foreach (var style in Enum.GetValues<CSharpFormSourceStyle>())
        {
            var options = new CSharpFormOptions("Review") { SourceStyle = style };
            var generated = generator.Generate(reopened, options).Files.First(file => file.RelativePath.EndsWith(".g.cs"));
            var previous = generator.Generate(document, options).Files.First(file => file.RelativePath.EndsWith(".g.cs"));
            CollectionAssert.AreEqual(previous.Bytes.ToArray(), generated.Bytes.ToArray());
            string source = Encoding.UTF8.GetString(generated.Bytes.AsSpan());
            Assert.IsTrue(source.Contains(".GridAppearance = ", StringComparison.Ordinal) ||
                source.Contains(".GridAppearanceProperty,", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public void GridPatternsClipAndRemainDistinctUnderPanZoomAndDpi()
    {
        var appearance = new GridAppearance(HorizontalSpacing: 12, VerticalSpacing: 14, Origin: new(3, 5),
            HorizontalSubdivisions: 2, VerticalSubdivisions: 3, MajorColor: new(44, 82, 129), MinorColor: new(118, 148, 182));
        double[] scales = [1, 1.5, 2];
        foreach (double scale in scales)
        {
            var viewport = new RenderViewport(160, 120, (int)(160 * scale), (int)(120 * scale), scale);
            using var surface = new SkiaCpuRenderer().CreateSurface(viewport.PixelWidth, viewport.PixelHeight);
            var frames = new HashSet<string>();
            foreach (var pattern in new[] { GridPattern.None, GridPattern.Lines, GridPattern.Dots, GridPattern.Crosses, GridPattern.All })
            {
                frames.Add(Render(pattern, Affine2D.Identity, appearance));
            }
            Assert.HasCount(5, frames);
            Assert.AreNotEqual(Render(GridPattern.Lines, Affine2D.Identity, appearance),
                Render(GridPattern.Lines, Affine2D.CreateScale(1.15, 1.25).Then(Affine2D.CreateTranslation(7, -1)), appearance));
            Assert.AreNotEqual(Render(GridPattern.All, Affine2D.Identity, appearance),
                Render(GridPattern.All, Affine2D.Identity, appearance with { ShowMinor = false }));

            string Render(GridPattern pattern, Affine2D transform, GridAppearance style)
            {
                var draw = new DrawingContext();
                draw.DrawGrid(new(24, 30, 106, 56), style with { Pattern = pattern });
                surface.Draw(new(draw.Finish(), new(255, 255, 255), transform), viewport);
                ReadOnlySpan<byte> pixels = surface.GetPixels();
                Assert.AreEqual((byte)255, pixels[0]);
                Assert.AreEqual((byte)255, pixels[^4]);
                return Convert.ToHexString(SHA256.HashData(pixels));
            }
        }
    }

    [TestMethod]
    [DataRow(0d, .16, 1.25, true)]
    [DataRow(0d, 1.25, 2d, false)]
    [DataRow(1_048_576d, .16, 1.25, true)]
    [DataRow(4_398_046_511_104d, 1.25, 2d, false)]
    public void GridReplayMatchesOrderedTranslucentPrimitives(double offset, double width, double scale, bool clip)
    {
        var bounds = new Rect2D(offset + 4, offset + 5, 33, 29);
        var appearance = new GridAppearance(GridPattern.All, HorizontalSpacing: 10, VerticalSpacing: 8,
            Origin: new(offset + 6, offset + 7), Offset: new(.125, .25),
            HorizontalMajorInterval: 2, VerticalMajorInterval: 2,
            MajorColor: new(23, 101, 188, 160), MinorColor: new(211, 29, 63, 128),
            Opacity: .5, LineThickness: width, DotDiameter: 5.5, CrossSize: new(9, 11),
            MinimumSpacingPixels: .5, ClipToViewport: clip);
        var view = Affine2D.CreateTranslation(-offset, -offset)
            .Then(new(-1.125, .25, .125, .875, 56.5, 3.25));
        var viewport = new RenderViewport(80, 64, (int)(80 * scale), (int)(64 * scale), scale);
        using var surface = new SkiaCpuRenderer().CreateSurface(viewport.PixelWidth, viewport.PixelHeight);
        var actual = new DrawingContext();
        actual.DrawGrid(bounds, appearance);
        surface.Draw(new(actual.Finish(), new(242, 231, 217), view), viewport);
        byte[] result = surface.GetPixels().ToArray();

        var expected = new DrawingContext();
        if (clip) { expected.PushClip(bounds); }
        var minor = new SolidBrush(appearance.MinorColor!.Value with { Alpha = 64 });
        var major = new SolidBrush(appearance.MajorColor!.Value with { Alpha = 80 });
        double[] minorXs = [offset + 16.125, offset + 36.125], minorYs = [offset + 15.25, offset + 31.25];
        double[] majorXs = [offset + 6.125, offset + 26.125], majorYs = [offset + 7.25, offset + 23.25];
        var minorStroke = new StrokeStyle(width);
        var majorStroke = new StrokeStyle(width * appearance.MajorEmphasis);
        Lines(minorXs, minorYs, minor, minorStroke);
        foreach (double x in minorXs.Concat(majorXs))
        {
            foreach (double y in minorYs.Concat(majorYs))
            {
                if (!majorXs.Contains(x) || !majorYs.Contains(y)) { Mark(x, y, minor, minorStroke, 1); }
            }
        }
        Lines(majorXs, majorYs, major, majorStroke);
        foreach (double x in majorXs)
        {
            foreach (double y in majorYs) { Mark(x, y, major, majorStroke, appearance.MajorEmphasis); }
        }
        if (clip) { expected.Pop(); }
        surface.Draw(new(expected.Finish(), new(242, 231, 217), view), viewport);
        Assert.IsTrue(surface.GetPixels().SequenceEqual(result), "Combined grid replay differs from independent source-over draws.");

        void Lines(double[] xs, double[] ys, SolidBrush brush, StrokeStyle stroke)
        {
            foreach (double x in xs) { Line(x, bounds.Y, x, bounds.Bottom, brush, stroke); }
            foreach (double y in ys) { Line(bounds.X, y, bounds.Right, y, brush, stroke); }
        }

        void Mark(double x, double y, SolidBrush brush, StrokeStyle stroke, double emphasis)
        {
            double dot = appearance.DotDiameter * emphasis;
            double halfX = appearance.CrossSize.Width * emphasis / 2;
            double halfY = appearance.CrossSize.Height * emphasis / 2;
            expected.FillEllipse(new(new(x - dot / 2, y - dot / 2, dot, dot)), brush);
            Line(x - halfX, y, x + halfX, y, brush, stroke);
            Line(x, y - halfY, x, y + halfY, brush, stroke);
        }

        void Line(double x0, double y0, double x1, double y1, SolidBrush brush, StrokeStyle stroke) =>
            expected.DrawLine(new(new(x0, y0), new(x1, y1)), brush, stroke);
    }

    [TestMethod]
    public void ArtboardAppearanceDoesNotChangeTheSnapInterval()
    {
        var registry = DesignControlRegistry.CreateBuiltIn();
        var canvas = BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid() };
        var document = new DesignDocument(Guid.NewGuid(), new(Guid.NewGuid(), "Form", new(400, 300), canvas,
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues);
        using var session = new DesignerSession(new M6AuthoringTests.QueueDispatcher(), registry, document, new(new DesignerAppearance().Text));
        var surface = new DesignerSurface(session) { Options = new(new(255, 255, 255), GridSpacing: 13, SnapToAlignment: false) };
        var destination = new Point2D(31, 69);
        var original = DesignPlacement.Find(session, destination, "pd.button", null, surface.Options, false, 1, 1)!;
        surface.ArtboardGrid = new(GridPattern.None, HorizontalSpacing: 47, VerticalSpacing: 99, Origin: new(5, 8));
        var modified = DesignPlacement.Find(session, destination, "pd.button", null, surface.Options, false, 1, 1)!;
        Assert.AreEqual(original.Preview, modified.Preview);
        Assert.AreEqual(original.Properties[BuiltInDesignControls.Left], modified.Properties[BuiltInDesignControls.Left]);
        Assert.AreEqual(original.Properties[BuiltInDesignControls.Top], modified.Properties[BuiltInDesignControls.Top]);
    }

    [TestMethod]
    public void ReferenceThemeReplacementPreservesLocalPaintAndBinary64Values()
    {
        var root = new ControlRoot();
        var editor = new NumericUpDown { Value = 0.17197452229299362 };
        var local = new SolidBrush(new(41, 86, 145));
        var button = new Button { Background = local };
        var panel = new StackPanel();
        panel.AddChild(editor);
        panel.AddChild(button);
        root.Content = panel;
        long original = BitConverter.DoubleToInt64Bits(editor.Value);
        Styling.SetTheme(root, ReferenceControlThemes.Light);
        var light = root.Background;
        Assert.IsTrue(editor.CommitEdit());
        Styling.SetTheme(root, ReferenceControlThemes.Dark);
        Assert.AreNotEqual(light, root.Background);
        Assert.AreSame(local, button.Background);
        editor.Presentation = new(NumericNotation.FixedPoint, 3, "m");
        Assert.AreEqual("0.172 m", editor.Presentation.Format(editor.Value));
        Assert.IsTrue(editor.CommitEdit());
        Assert.AreEqual(original, BitConverter.DoubleToInt64Bits(editor.Value));
        Assert.AreEqual("1.25k", new NumericPresentation(NumericNotation.Compact, 3).Format(1250));
        Assert.AreEqual("1M", new NumericPresentation(NumericNotation.Compact, 3).Format(999900));
        Assert.AreEqual("800k", new NumericPresentation(NumericNotation.Compact, 1).Format(750000));
    }

    [TestMethod]
    public void InteractivePreviewUsesTheApplicationThemeInsideTheOppositeDesignerTheme()
    {
        var registry = DesignControlRegistry.CreateBuiltIn();
        var label = BuiltInDesignControls.Empty("pd.text-block") with { Id = Guid.NewGuid(),
            Properties = BuiltInDesignControls.Values(("text", new DesignLiteral<string>("Light preview"))) };
        var document = new DesignDocument(Guid.NewGuid(), new(Guid.NewGuid(), "Form", new(300, 200), label,
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues);
        var dispatcher = new M6AuthoringTests.QueueDispatcher();
        var text = new DesignerAppearance().Text;
        using var session = new DesignerSession(dispatcher, registry, document, new(text, ReferenceControlThemes.Light));
        var surface = new DesignerSurface(session);
        var root = new ControlRoot { Content = surface, TextServices = text };
        Styling.SetTheme(root, ReferenceControlThemes.Dark);
        using var tree = new VisualTree(dispatcher) { Root = root };
        using var input = new InputManager(tree);
        tree.Update(new(420, 320));
        Assert.IsTrue(surface.TrySetMode(DesignerMode.Preview, out string? error), error);
        tree.Update(new(420, 320));
        var preview = (ContentControl)surface.Children[0];
        Assert.IsTrue(ReferenceControlThemes.Light.Resources.TryGet(ReferenceControlThemes.Text, out var ink));
        Assert.AreEqual(ink, ((TextBlock)preview.Content!).Foreground);
        Assert.AreNotEqual(root.Foreground, ((TextBlock)preview.Content!).Foreground);
    }
}
