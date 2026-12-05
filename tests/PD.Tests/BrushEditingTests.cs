using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using static PD.Tests.ResourceAuthoringTests;

namespace PD.Tests;

[TestClass]
public sealed class BrushEditingTests
{
    [TestMethod]
    public void EditGesturePreviewsLiveAndRecordsOneUndoEntry()
    {
        using var scene = new Scene();
        Guid button = scene.Place("pd.button", 40, 40, 140, 40);
        var session = scene.Session;
        var before = session.Document;

        var gesture = session.BeginEditGesture("Edit background");
        foreach (byte red in new byte[] { 10, 90, 200 })
        {
            Assert.IsTrue(gesture.TryUpdate(Background(button, red), out var error), error);
            Assert.AreEqual(red, ((SolidBrush)((Control)session.Realization.Visuals[button]).Background!).Color.Red);
        }
        Assert.IsTrue(gesture.Commit());
        Assert.IsFalse(gesture.IsActive);
        Assert.IsTrue(session.TryUndo(out var undo), undo);
        Assert.AreSame(before, session.Document);
        Assert.IsTrue(session.TryRedo(out undo), undo);
        Assert.AreEqual((byte)200, Red(session, button));

        // A canceled gesture restores the document without a history entry.
        var after = session.Document;
        gesture = session.BeginEditGesture("Edit background");
        Assert.IsTrue(gesture.TryUpdate(Background(button, 33), out undo), undo);
        gesture.Cancel();
        Assert.AreSame(after, session.Document);
        Assert.IsTrue(session.TryUndo(out undo), undo);
        Assert.AreSame(before, session.Document);

        // Another edit completes a pending gesture first, so each keeps its own Undo step.
        gesture = session.BeginEditGesture("Edit background");
        Assert.IsTrue(gesture.TryUpdate(Background(button, 70), out undo), undo);
        Assert.IsTrue(session.TryApply(new DesignEdit.Rename(button, "Accent"), out undo), undo);
        Assert.IsFalse(gesture.IsActive);
        Assert.IsTrue(session.TryUndo(out undo), undo);
        Assert.AreEqual((byte)70, Red(session, button));
        Assert.IsTrue(session.TryUndo(out undo), undo);
        Assert.AreSame(before, session.Document);
    }

    [TestMethod]
    public void ColorPickerDragPreviewsOnTheArtboardAndCommitsOneUndoStep()
    {
        using var scene = new Scene(new Size2D(1600, 2000));
        Guid button = scene.Place("pd.button", 40, 40, 140, 40);
        var before = scene.Session.Document;
        OpenBrushPage(scene, "Background");
        var page = scene.Field<DockPanel>("_brushPage");
        var picker = Descendants(page).Single(visual => visual.GetType().Name == "ColorPicker");
        var snapshot = scene.Input.PresentedSnapshot!;
        Assert.IsTrue(snapshot.TryGetPlacement(picker, out var placement) && placement.IsVisible);

        scene.Pointer(PointerPacketKind.Press, At(.15, .1), PointerButtons.Primary, PointerButton.Primary, 1);
        scene.Pointer(PointerPacketKind.Move, At(.85, .25), PointerButtons.Primary);
        scene.Pointer(PointerPacketKind.Move, At(.9, .3), PointerButtons.Primary);
        // The artboard shows the draft before the drag ends.
        Assert.IsTrue(scene.Session.Realization.Model.Get(button).Element.Properties.ContainsKey("background"));
        var preview = ((SolidBrush)((Control)scene.Session.Realization.Visuals[button]).Background!).Color;
        scene.Pointer(PointerPacketKind.Release, At(.9, .3), PointerButtons.None, PointerButton.Primary, 1);
        scene.Publish();
        Assert.AreEqual(preview, ((SolidBrush)((Control)scene.Session.Realization.Visuals[button]).Background!).Color);

        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        Assert.AreSame(before, scene.Session.Document);

        Point2D At(double x, double y)
        {
            Assert.IsTrue(snapshot.TryConvertPoint(picker, null,
                new(placement.LocalBounds.Width * x, (placement.LocalBounds.Height - 42) * y), out var point));
            return point;
        }
    }

    [TestMethod]
    public void BrushPageLinksEditsSharedUnlinksAndResetsAsSeparateSteps()
    {
        using var scene = new Scene(new Size2D(1600, 2000));
        Guid button = scene.Place("pd.button", 40, 40, 140, 40);
        var ink = scene.AddResource("Ink", DesignResourceKind.Brush, new DesignLiteral<DrawingBrush>(new SolidBrush(new(10, 20, 30))));
        scene.Session.TrySelect([button]);
        scene.Publish();
        OpenBrushPage(scene, "Background");
        var page = scene.Field<DockPanel>("_brushPage");

        Activate(Descendants(page).OfType<Button>().Single(item => item.AccessibleName == "Ink"));
        Assert.AreEqual(new DesignResourceIdReference(ink), Authored());
        Assert.IsTrue(Descendants(page).OfType<TextBlock>().Any(text => text.Text.StartsWith("Uses shared brush 'Ink'", StringComparison.Ordinal)));

        scene.Press(page, "Edit shared brush");
        Assert.IsTrue(Descendants(page).OfType<TextBlock>().Any(text => text.Text.StartsWith("Editing shared brush 'Ink'", StringComparison.Ordinal)));
        Descendants(page).OfType<BrushEditor>().Single().ChooseColor(new(200, 0, 0));
        scene.Publish();
        Assert.AreEqual(new DesignResourceIdReference(ink), Authored());
        Assert.AreEqual(new ColorRgba32(200, 0, 0), ((SolidBrush)scene.Session.Realization.Model.Resources.Get(ink)).Color);

        scene.Press(page, "Unlink");
        Assert.AreEqual(new ColorRgba32(200, 0, 0), ((SolidBrush)Authored()!.LiteralValue!).Color);
        scene.Press(page, "Reset to default");
        Assert.IsNull(Authored());

        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        Assert.IsInstanceOfType<DesignLiteral<DrawingBrush>>(Authored());
        Assert.IsTrue(scene.Session.TryUndo(out error), error);
        Assert.AreEqual(new DesignResourceIdReference(ink), Authored());
        Assert.IsTrue(scene.Session.TryUndo(out error), error);
        Assert.AreEqual(new ColorRgba32(10, 20, 30), ((SolidBrush)scene.Session.Realization.Model.Resources.Get(ink)).Color);
        Assert.IsTrue(scene.Session.TryUndo(out error), error);
        Assert.IsNull(Authored());

        DesignValue? Authored() => scene.Session.Realization.Model.Get(button).Element.Properties.GetValueOrDefault("background");
        void Activate(Button target) { target.Command!.Execute(null); scene.Publish(); }
    }

    [TestMethod]
    public void GraphStrokeFieldSavesASharedBrushInOneTransaction()
    {
        using var scene = new Scene(new Size2D(1600, 1400));
        scene.Call("CreateResource", DesignResourceKind.Graph, null);
        scene.Publish();
        var host = scene.Field<Border>("_editorHost");
        scene.Press(host, "Add series");
        var graph = scene.Session.Document.ResourceLibrary.Values.Single();
        Assert.IsTrue(Descendants(host).OfType<TextBlock>().Any(text => text.Text == "Series"));
        Assert.IsTrue(Descendants(host).OfType<TextBlock>().Any(text => text.Text == "Grid and labels"));
        Assert.IsFalse(Descendants(host).OfType<Button>().Any(button => Text(button) is "Apply plot settings" or "Apply curve style" or "Apply display options"));

        Descendants(host).OfType<Button>().Single(button => button.AccessibleName == "Edit brush Stroke").Command!.Execute(null);
        scene.Publish();
        scene.Press(host, "Save as shared brush");
        var brush = scene.Session.Document.ResourceLibrary.Values.Single(entry => entry.Kind == DesignResourceKind.Brush);
        Assert.AreEqual(new DesignResourceIdReference(brush.Id), Stroke());

        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        scene.Publish();
        Assert.HasCount(1, scene.Session.Document.ResourceLibrary);
        Assert.IsInstanceOfType<DesignLiteral<DrawingBrush>>(Stroke());

        DesignValue Stroke() => ((DesignGraph)scene.Session.Document.ResourceLibrary[graph.Id].Value.LiteralValue!).Series[0].Appearance.Brush;
    }

    [TestMethod]
    public void DoubleClickOnAPlaceholderWithChoicesKeepsTheMenuOpen()
    {
        using var scene = new Scene();
        scene.AddResource("Logo", DesignResourceKind.VectorArtwork, new DesignLiteral<DesignVectorArtwork>(
            new(new(0, 0, 480, 340), new(Guid.NewGuid(), Affine2D.Identity, 1, null, []))));
        Guid view = scene.Place("pd.vector-view", 40, 40, 300, 180);
        var center = scene.Center(view);
        var menu = scene.Field<ContextMenu>("_resourceMenu");

        scene.Click(center, 1);
        Assert.IsTrue(menu.IsOpen);
        var first = menu.Items[0];
        // The second press of the double-click passes through the open menu to the control.
        scene.Click(center, 2);
        Assert.IsTrue(menu.IsOpen);
        Assert.AreNotSame(first, menu.Items[0]);
        CollectionAssert.AreEqual(new[] { view }, scene.Session.SelectedIds.ToArray());
    }

    [TestMethod]
    public void VectorFillFieldSurvivesInspectorRebuildsAndEditsPaintOpacityPrecisely()
    {
        using var scene = new Scene(new Size2D(1600, 1600));
        Guid shape = Guid.NewGuid();
        var art = new DesignVectorArtwork(new(0, 0, 480, 340), new(Guid.NewGuid(), Affine2D.Identity, 1, null,
            [new DesignVectorShape(shape, Affine2D.Identity, 1, null, new PD.Rendering.Vector.VectorGeometry.Rectangle(new(20, 20, 200, 120)),
                new(new DesignLiteral<DrawingBrush>(new SolidBrush(new(30, 60, 90))), Affine2D.Identity, 1,
                    PD.Rendering.Vector.VectorGradientInterpolation.PremultipliedSrgb), null, null)]));
        var id = scene.AddResource("Mark", DesignResourceKind.VectorArtwork, new DesignLiteral<DesignVectorArtwork>(art));
        scene.Call("EditResource", id);
        scene.Publish();
        var host = scene.Field<Border>("_editorHost");
        Descendants(host).OfType<PD.Designer.App.VectorWorkspaceSurface>().Single().Select([shape]);
        scene.Publish();
        var chip = Descendants(host).OfType<Button>().Single(button => button.AccessibleName == "Edit brush Fill");
        Assert.IsTrue(chip.IsEnabled);
        chip.Command!.Execute(null);
        scene.Publish();
        var opacity = Descendants(host).OfType<Slider>().Single(slider => slider.AccessibleName == "Brush opacity");
        Assert.AreEqual(100d, opacity.Value);
        var before = scene.Session.Document;

        opacity.Value = 37;
        scene.Publish();
        var fill = Fill();
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(.37), BitConverter.DoubleToInt64Bits(fill!.Opacity));
        Assert.AreEqual(new ColorRgba32(30, 60, 90), ((SolidBrush)fill.Brush.LiteralValue!).Color);
        // The paint section stays expanded while the vector inspector rebuilds after the commit.
        Assert.AreSame(opacity, Descendants(host).OfType<Slider>().Single(slider => slider.AccessibleName == "Brush opacity"));
        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        Assert.AreSame(before, scene.Session.Document);

        DesignVectorPaint? Fill() => ((DesignVectorShape)((DesignVectorArtwork)scene.Session.Document.ResourceLibrary[id].Value.LiteralValue!)
            .Root.Children.Single()).Fill;
    }

    private static void OpenBrushPage(Scene scene, string property)
    {
        var inspector = scene.Field<PropertyGrid>("_inspector");
        Descendants(inspector).OfType<Button>().Single(button => button.AccessibleName == "Edit brush " + property).Command!.Execute(null);
        scene.Publish();
        Assert.AreEqual(Visibility.Visible, scene.Field<DockPanel>("_brushPage").Visibility);
    }

    private static DesignEdit Background(Guid id, byte red) =>
        new DesignEdit.SetProperty(id, "background", new DesignLiteral<DrawingBrush>(new SolidBrush(new(red, 0, 0))));

    private static byte Red(DesignerSession session, Guid id) =>
        ((SolidBrush)((Control)session.Realization.Visuals[id]).Background!).Color.Red;
}
