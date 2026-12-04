using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer.App;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Themes;

namespace PD.Tests;

[TestClass]
public sealed class M6PhaseDAcceptanceTests
{
    [TestMethod]
    public void StrokeInclusiveIconFitsAnAsymmetricClippedControlAcrossDisplayScales()
    {
        var mark = new StrokeGlyph(StrokeGlyph.Closed(new(-5, 2), new(11, 2), new(11, 10), new(-5, 10)),
            StrokeGlyph.Open(new(9, 7), new(17, 7)));
        var ink = new SolidBrush(new(0, 0, 0));
        var icon = new GlyphIcon(mark, 22) { Foreground = ink };
        var button = new Button { Content = icon, BorderThickness = 1, FocusThickness = 1.5,
            Padding = new(7, 3, 2, 5), Margin = new(9, 7, 0, 0),
            HorizontalAlignment = LayoutAlignment.Start, VerticalAlignment = LayoutAlignment.Start,
            LocalTransform = Affine2D.CreateTranslation(.23, .37) };
        using var tree = new VisualTree(new M6AuthoringTests.QueueDispatcher()) { Root = button };
        foreach (var size in new[] { new Size2D(25, 23), new(34, 30), new(52, 25), new(46, 55) })
        {
            button.Width = size.Width;
            button.Height = size.Height;
            var snapshot = tree.Update(new(80, 80));
            Assert.IsTrue(snapshot.TryGetPlacement(icon, out var placement));
            var local = placement.LocalBounds;
            Assert.IsTrue(local.Width > 0 && local.Height > 0);
            var expected = new DrawingContext();
            expected.PushTransform(placement.LocalToViewport);
            expected.DrawCommands(icon.Recording!.Value.Commands);
            expected.Pop();
            var unclipped = expected.Finish();
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
            {
                int pixels = (int)(80 * scale);
                var viewport = new RenderViewport(80, 80, pixels, pixels, scale);
                using var surface = new SkiaCpuRenderer().CreateSurface(pixels, pixels);
                surface.Draw(new(unclipped, new(255, 255, 255)), viewport);
                var target = Mask(surface.GetPixels(), pixels);
                surface.Draw(new(snapshot.Commands, new(255, 255, 255)), viewport);
                var actual = Mask(surface.GetPixels(), pixels);
                Assert.IsNotEmpty(actual, $"{size} at {scale:P0}");
                CollectionAssert.AreEqual(target, actual, $"The content clip removed part of the icon at {size}, {scale:P0}.");
                var center = placement.LocalToViewport.Transform(new Point2D(local.X + local.Width / 2, local.Y + local.Height / 2));
                Assert.AreEqual(center.X * scale, (actual.First().X + actual.Last().X + 1) / 2d, 1.1);
                Assert.AreEqual(center.Y * scale, (actual.Min(p => p.Y) + actual.Max(p => p.Y) + 1) / 2d, 1.1);
            }
        }
    }

    [TestMethod]
    public void CompactComboBoxRendersUnclippedSelectedTextAcrossDisplayScales()
    {
        var appearance = new DesignerAppearance();
        var combo = new ComboBox { Width = 110, Height = 26, Items = [new("ÉjÅgy")], SelectedIndex = 0,
            Foreground = new SolidBrush(new(0, 0, 0)), Background = null, BorderBrush = null, IndicatorBrush = null,
            TextServices = appearance.Text };
        using var tree = new VisualTree(new M6AuthoringTests.QueueDispatcher()) { Root = combo };
        foreach (var theme in new[] { ReferenceControlThemes.Light, ReferenceControlThemes.Dark })
        {
            Styling.SetTheme(combo, theme);
            var snapshot = tree.Update(new(110, 26));
            Assert.IsTrue(snapshot.TryGetPlacement(combo, out var placement));
            var text = combo.Recording!.Value.Commands.Commands.ToArray().OfType<DrawingCommand.TextDraw>().Single();
            var expected = new DrawingContext();
            expected.PushTransform(placement.LocalToViewport);
            expected.DrawText(text.Layout, text.Origin, text.Brush);
            expected.Pop();
            var unclipped = expected.Finish();
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
            {
                int width = (int)Math.Ceiling(110 * scale), height = (int)Math.Ceiling(26 * scale);
                var viewport = new RenderViewport(110, 26, width, height, scale);
                using var surface = new SkiaCpuRenderer().CreateSurface(width, height);
                surface.Draw(new(unclipped, new(255, 255, 255)), viewport);
                byte[] target = surface.GetPixels().ToArray();
                surface.Draw(new(snapshot.Commands, new(255, 255, 255)), viewport);
                CollectionAssert.AreEqual(target, surface.GetPixels().ToArray(), $"The label was clipped at {scale:P0}. " +
                    $"Slot: {combo.GetContentBounds(placement.LocalBounds)}. Ink: {text.Layout.Measurement.InkBounds} at {text.Origin}.");
            }
        }
    }

    [TestMethod]
    public void DesignerSwitchesAndPersistsThemeAndDotGridGeometry()
    {
        string path = Path.Combine(Path.GetTempPath(), $"pd-designer-grid-{Guid.NewGuid():N}.json");
        var dispatcher = new M6AuthoringTests.QueueDispatcher();
        var appearance = new DesignerAppearance();
        var dots = GridAppearance.Artboard with
        {
            HorizontalSpacing = 19, VerticalSpacing = 14, Origin = new(3.25, -6), Offset = new(1, 2.75),
            CrossSize = new(3, 5), MajorColor = new(41, 78, 140, 164), Opacity = .83
        };
        try
        {
            using (var workspace = new DesignerWorkspace(dispatcher, appearance, path))
            {
                Assert.AreEqual(GridPattern.Dots, workspace.Surface.ArtboardGrid.Pattern);
                Assert.AreSame(appearance.DarkTheme, Styling.GetTheme(workspace.Root));
                SwitchTheme(workspace);
                Assert.AreSame(appearance.LightTheme, Styling.GetTheme(workspace.Root));
                workspace.Surface.ArtboardGrid = dots;
                workspace.Surface.Options = workspace.Surface.Options with { GridSpacing = 11 };
            }

            using (var reopened = new DesignerWorkspace(dispatcher, appearance, path))
            {
                Assert.AreSame(appearance.LightTheme, Styling.GetTheme(reopened.Root));
                Assert.AreEqual(dots, reopened.Surface.ArtboardGrid);
                Assert.AreEqual(11d, reopened.Surface.Options.GridSpacing);
                using var tree = new VisualTree(dispatcher) { Root = reopened.Root };
                var snapshot = tree.Update(new(1280, 780));
                Assert.IsTrue(snapshot.Commands.Commands.ToArray().OfType<DrawingCommand.GridDraw>()
                    .Any(command => command.Appearance == dots));
                SwitchTheme(reopened);
                Assert.AreSame(appearance.DarkTheme, Styling.GetTheme(reopened.Root));
            }
            Assert.IsTrue(WorkspacePreferences.Read(path, out var error).Dark, error);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void AllDesignerToolbarGlyphsKeepTheirFullRasterUnderThePresenterClip()
    {
        var dispatcher = new M6AuthoringTests.QueueDispatcher();
        using var workspace = new DesignerWorkspace(dispatcher, new DesignerAppearance());
        using var tree = new VisualTree(dispatcher) { Root = workspace.Root };
        foreach (bool toggle in new[] { false, true })
        {
            if (toggle) { SwitchTheme(workspace); }
            VisualSnapshot frame = tree.Update(new(1280, 780));
            var icons = Descendants(workspace.Root).OfType<ToolBar>().SelectMany(Descendants).OfType<GlyphIcon>().ToArray();
            Assert.HasCount(8, icons);
            var unclipped = new DrawingContext();
            var clipped = new DrawingContext();
            foreach (var icon in icons)
            {
                Assert.IsTrue(frame.TryGetPlacement(icon, out var slot));
                var commands = icon.Recording!.Value.Commands;
                Assert.IsGreaterThan(0, commands.Count);
                unclipped.PushTransform(slot.LocalToViewport);
                unclipped.DrawCommands(commands);
                unclipped.Pop();
                clipped.PushTransform(slot.LocalToViewport);
                clipped.PushClip(slot.LocalBounds);
                clipped.DrawCommands(commands);
                clipped.Pop();
                clipped.Pop();
            }
            var expected = unclipped.Finish();
            var actual = clipped.Finish();
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
            {
                int width = (int)(312 * scale), height = (int)(68 * scale);
                var viewport = new RenderViewport(312, 68, width, height, scale);
                using var raster = new SkiaCpuRenderer().CreateSurface(width, height);
                raster.Draw(new(expected, default), viewport);
                byte[] expectedPixels = raster.GetPixels().ToArray();
                raster.Draw(new(actual, default), viewport);
                ReadOnlySpan<byte> actualPixels = raster.GetPixels();
                int maximumDifference = 0;
                for (int i = 3; i < expectedPixels.Length; i += 4)
                {
                    int difference = Math.Abs(expectedPixels[i] - actualPixels[i]);
                    maximumDifference = Math.Max(maximumDifference, difference);
                }
                // Allow modest Skia edge-coverage rounding when an antialiased clip is active.
                Assert.IsLessThanOrEqualTo(24, maximumDifference, $"A toolbar glyph clipped at {scale:P0}.");
            }
        }
    }

    private static void SwitchTheme(DesignerWorkspace workspace) =>
        Descendants(workspace.Root).OfType<MenuBar>().Single().Items.Single(item => item.Header == "View")
            .Items.Single(item => item.Header == "Switch light or dark appearance").Command!.Execute(null);

    private static (int X, int Y)[] Mask(ReadOnlySpan<byte> pixels, int width)
    {
        var mask = new List<(int, int)>();
        for (int x = 0; x < width; x++)
        for (int y = 0; y < width; y++)
        {
            if (pixels[(y * width + x) * 4] < 155) { mask.Add((x, y)); }
        }
        return [.. mask];
    }

    private static IEnumerable<Visual> Descendants(Visual parent)
    {
        foreach (var child in parent.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) { yield return descendant; }
        }
    }
}
