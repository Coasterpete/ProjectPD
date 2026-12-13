using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Vector;
using PD.Serialization;

[assembly: AvaloniaTestApplication(typeof(PD.Tests.AvaloniaTestBootstrap))]

namespace PD.Tests;

public static class AvaloniaTestBootstrap
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<DesignerApplication>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia().UseHarfBuzz();
}

[TestClass]
public sealed class AvaloniaDesignerTests
{
    internal static readonly DesignControlRegistry Registry = DesignControlRegistry.CreateApplicationCatalog();
    internal static readonly ImmutableDictionary<string, DesignValue> Values = ImmutableDictionary<string, DesignValue>.Empty;

    internal static Task Ui(Action action) => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(AvaloniaDesignerTests).Assembly)
        .Dispatch(action, CancellationToken.None);

    private static Task UiAsync(Func<Task> action) => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(AvaloniaDesignerTests).Assembly)
        .Dispatch(async () => { await action(); return true; }, CancellationToken.None);

    internal static DesignDocument Form(string name, params DesignElement[] children)
    {
        var root = BuiltInDesignControls.Empty("pd.canvas") with
        {
            Id = Guid.NewGuid(),
            Children = [.. children.Select(child => new DesignChild("children", child, Values))]
        };
        return new(Guid.NewGuid(), new(Guid.NewGuid(), name, new(740, 550), root, Values), Values);
    }

    internal static DesignElement Element(string type, string name) => BuiltInDesignControls.Empty(type) with
    {
        Id = Guid.NewGuid(), Name = name
    };

    [TestMethod]
    public Task DesignerWindowPlacesARealAvaloniaControlAndCanUndoRedoAndPreview() => UiAsync(async () =>
    {
        using var profile = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: profile.Path);
        try
        {
            window.Show();
            using var initial = window.CaptureRenderedFrame();
            Assert.IsNotNull(initial);
            var toolboxButton = window.GetVisualDescendants().OfType<Border>().First(border =>
                border.Child is TextBlock { Text: "Button" });
            toolboxButton.BringIntoView();
            window.UpdateLayout();
            Point press = toolboxButton.TranslatePoint(new Point(20, 7), window)!.Value;
            Point origin = window.Surface.TranslatePoint(default, window)!.Value;
            var destination = new Point(origin.X + 140, origin.Y + 110);
            window.MouseDown(press, MouseButton.Left);
            window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
            window.MouseUp(destination, MouseButton.Left);
            var children = window.Session.Document.Window.Content!.Children;
            Assert.HasCount(1, children, $"{press} to {destination}, surface {window.Surface.Bounds}: {window.Surface.LastInteractionError}");
            Guid id = children[0].Element.Id;
            Assert.IsInstanceOfType<Button>(window.Session.Realization.Visuals[id]);

            var text = children[0].Element.Children.Single().Element.Id;
            var property = window.Session.Inspect(text);
            Assert.IsTrue(property.TrySetLocalValue("text", "Run", out string? error), error);
            Assert.AreEqual("Run", ((TextBlock)window.Session.Realization.Visuals[text]).Text);
            Assert.IsTrue(window.Session.TryUndo(out error), error);
            Assert.IsTrue(window.Session.TryRedo(out error), error);
            long revision = window.Session.DocumentRevision;
            Assert.IsTrue(window.Surface.TrySetMode(DesignerMode.Preview, out error), error);
            using var preview = window.CaptureRenderedFrame();
            Assert.IsNotNull(preview);
            Assert.IsTrue(window.Surface.TrySetMode(DesignerMode.Design, out error), error);
            Assert.AreEqual(revision, window.Session.DocumentRevision);

            Assert.IsTrue(window.Session.TrySelect([id]));
            await window.CopyElements(cut: false);
            await window.PasteElements(inPlace: false);
            var pasted = window.Session.Document.Window.Content!.Children;
            Assert.HasCount(2, pasted);
            Assert.AreNotEqual(pasted[0].Element.Id, pasted[1].Element.Id);
            Assert.AreEqual("Run", ((TextBlock)window.Session.Realization.Visuals[pasted[1].Element.Children.Single().Element.Id]).Text);
            Assert.IsTrue(window.Session.TryUndo(out error), error);
            Assert.HasCount(1, window.Session.Document.Window.Content!.Children);
        }
        finally
        {
            window.Surface.TrySetMode(DesignerMode.Design, out _);
            while (window.Session.CanUndo && window.Session.TryUndo(out _)) { }
            window.Close();
        }
    });

    [TestMethod]
    public Task ResourceEditorsRetainConicWeightAndCommitBrushEditsWithUndo() => UiAsync(async () =>
    {
        using var profile = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: profile.Path);
        window.Show();
        try
        {
            var shape = VectorAuthoring.Create(Guid.NewGuid(), VectorTool.RationalQuadratic, new(20, 20), new(140, 120));
            var artwork = new DesignVectorArtwork(new(0, 0, 160, 160), new(Guid.NewGuid(), Affine2D.Identity, 1, null, [shape]));
            Guid artId = Guid.NewGuid();
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.SetResourceEntry(
                new(artId, "Rational curve", DesignResourceKind.VectorArtwork, new DesignLiteral<DesignVectorArtwork>(artwork))), out var error), error);
            Task edit = window.EditResource(artId);
            using var frame = window.CaptureRenderedFrame();
            Assert.IsNotNull(frame);
            var view = window.GetVisualDescendants().OfType<VectorView>().Single();
            var original = Conic(shape);
            double scale = Math.Min(view.Bounds.Width / artwork.Viewport.Width, view.Bounds.Height / artwork.Viewport.Height);
            Assert.IsGreaterThan(0, scale);
            Point Local(Point2D p) => new(
                (view.Bounds.Width - artwork.Viewport.Width * scale) / 2 + p.X * scale,
                (view.Bounds.Height - artwork.Viewport.Height * scale) / 2 + p.Y * scale);
            var newPoint = new Point2D(original.Control.X + 10, original.Control.Y + 5);
            var grabOffset = new Vector(9, -3);
            Point start = view.TranslatePoint(Local(original.Control) + grabOffset, window)!.Value;
            Point end = view.TranslatePoint(Local(newPoint) + grabOffset, window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.Close();
            Assert.IsTrue(window.IsVisible);
            Assert.IsFalse(edit.IsCompleted);
            Assert.IsTrue(window.GetVisualDescendants().Contains(view));
            Apply(window);
            await edit;
            var updated = ((DesignLiteral<DesignVectorArtwork>)window.Session.Document.ResourceLibrary[artId].Value).Value;
            var conic = Conic((DesignVectorShape)updated.Root.Children.Single());
            Assert.AreEqual(original.Weight, conic.Weight);
            Assert.AreEqual(newPoint.X, conic.Control.X, 1e-12);
            Assert.AreEqual(newPoint.Y, conic.Control.Y, 1e-12);

            Guid brushId = Guid.NewGuid();
            var color = new DesignLiteral<ColorRgba32>(new(1, 2, 3));
            var brush = new DesignResource(brushId, "Paint", DesignResourceKind.Brush, new DesignLiteral<DesignSolidBrush>(new(color)));
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.SetResourceEntry(brush), out error), error);
            edit = window.EditResource(brushId);
            var dialog = window.OwnedWindows.Single();
            using var swatchFrame = dialog.CaptureRenderedFrame();
            dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.Text == "#010203FF").Text = "#12345678";
            Apply(dialog);
            await edit;
            var updatedBrush = ((DesignLiteral<DesignSolidBrush>)window.Session.Document.ResourceLibrary[brushId].Value).Value;
            Assert.AreEqual(new DesignLiteral<ColorRgba32>(new(0x12, 0x34, 0x56, 0x78)), updatedBrush.Color);
            Assert.IsTrue(window.Session.TryUndo(out error), error);
            Assert.AreEqual(brush.Value, window.Session.Document.ResourceLibrary[brushId].Value);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) { dialog.Close(); }
            while (window.Session.CanUndo && window.Session.TryUndo(out _)) { }
            window.Close();
        }

        static RationalQuadraticBezierSegment2D Conic(DesignVectorShape shape) =>
            (RationalQuadraticBezierSegment2D)((VectorGeometry.Path)shape.Geometry).Shape.Contours[0].Segments[0];
        static void Apply(Window dialog) => dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, "Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    });

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(2.0)]
    public Task GraphAndTimelineUseTheDrawnCoordinatesWithAsymmetricBorders(double scale) => Ui(() =>
    {
        var ink = new PlotAppearance(new PD.Rendering.SolidBrush(new(1, 1, 1)), new StrokeStyle(2));
        PlotViewport initial = new(new(0, 10), new(-5, 5));
        var graph = new GraphEditor
        {
            BorderThickness = new Avalonia.Thickness(11, 17, 3, 7),
            Width = 510, Height = 280, Background = Brushes.White, Foreground = Brushes.Black,
            Viewport = initial, Series = [new ParametricGraphSeries("line",
                new SegmentCurve2D(new(2, 1), new QuadraticBezierSegment2D(new(5, -3), new(7, 3))), ink)]
        };
        var timeline = new TimelineEditor
        {
            BorderThickness = graph.BorderThickness, Width = graph.Width, Height = graph.Height,
            Background = Brushes.White, Foreground = Brushes.Black, Viewport = initial,
            Channels = [new TimelineChannel("track", "Track", [new("start", new(2, 1)), new("end", new(7, 3))], [], ink)]
        };
        var window = new Window { Width = 620, Height = 620, Content = new StackPanel { Children = { graph, timeline } } };
        try
        {
            window.Show();
            window.SetRenderScaling(scale);
            using var rendered = window.CaptureRenderedFrame();
            Assert.IsNotNull(rendered);
            Assert.IsTrue(graph.TryGraphToLocal(new(2, 1), out Point2D start));
            Assert.IsTrue(graph.TryLocalToGraph(start, out var graphPoint));
            Assert.IsTrue(timeline.ReadPlotPoint(start, out var timelinePoint));
            Assert.AreEqual(graphPoint.X, timelinePoint.X, 1e-12);
            Assert.AreEqual(graphPoint.Y, timelinePoint.Y, 1e-12);
            Assert.IsTrue(graph.TryGraphToLocal(new(3, 2), out Point2D end));
            Drag(graph, start, end);
            Drag(timeline, start, end);
            var line = (SegmentCurve2D)((ParametricGraphSeries)graph.Series[0]).Curve;
            var key = timeline.Channels[0].Keys[0].Keyframe;
            Assert.AreEqual(3, line.AuthoredStart.X, 1e-12);
            Assert.AreEqual(2, line.AuthoredStart.Y, 1e-12);
            Assert.AreEqual(line.AuthoredStart.X, key.Coordinate, 1e-12);
            Assert.AreEqual(line.AuthoredStart.Y, key.Value, 1e-12);
        }
        finally { window.Close(); }

        void Drag(Control control, Point2D start, Point2D end)
        {
            Point from = control.TranslatePoint(new Point(start.X + 2, start.Y - 2), window)!.Value;
            Point to = control.TranslatePoint(new Point(end.X + 2, end.Y - 2), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
        }
    });

    [TestMethod]
    public void AllLegacyVersionsAndAvaloniaCatalogRoundTripWindowIdentity()
    {
        var codec = new DesignDocumentCodec(Registry);
        var original = Form("Compatibility");
        for (int version = 1; version <= 7; version++)
        {
            using var stream = new MemoryStream();
            codec.Write(stream, original, (DesignDocumentFormatVersion)version);
            stream.Position = 0;
            var loaded = codec.Read(stream);
            Assert.AreEqual(original.Id, loaded.Id);
            Assert.AreEqual(original.Window.Id, loaded.Window.Id);
            Assert.AreEqual(original.Window.Content!.Id, loaded.Window.Content!.Id);
            using var saved = new MemoryStream();
            codec.Write(saved, loaded, (DesignDocumentFormatVersion)version);
            CollectionAssert.AreEqual(stream.ToArray(), saved.ToArray());
        }
    }
}
