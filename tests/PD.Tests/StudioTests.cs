using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Designer.App;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
public sealed class StudioTests
{
    private static void Press(Window window, string text) => window.GetVisualDescendants().OfType<Button>()
        .Single(b => Equals(b.Content, text)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static Task Studio(Action<DesignerWindow> test) => Ui(() =>
    {
        var settings = Directory.CreateTempSubdirectory();
        var window = new DesignerWindow(settingsDirectory: settings.FullName);
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            test(window);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) { child.Close(); }
            if (window.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Tag, "resource.cancelDraft"))) { Press(window, "Cancel"); }
            while (window.Session.CanUndo && window.Session.TryUndo(out _)) { }
            window.Close();
            settings.Delete(true);
        }
    });

    [TestMethod]
    public Task AppearancePreviewCancelsWithoutChangingDocument() => Studio(window =>
    {
        var background = window.Background;
        var initial = window.Session.Document;
        _ = window.Preferences("Appearance");
        var dialog = window.OwnedWindows.Single();
        using var frame = dialog.CaptureRenderedFrame();
        var field = dialog.GetVisualDescendants().OfType<TextBox>().First(b => b.PlaceholderText == "Theme default");
        field.Text = "#415161FF";
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual("#ff415161", window.Background!.ToString()!.ToLowerInvariant());
        Press(dialog, "Cancel");
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual(background!.ToString(), window.Background!.ToString());
        Assert.AreSame(initial, window.Session.Document);
    });

    [TestMethod]
    public Task GraphicalMarginAndLocalGradientCommitThroughInspector() => Studio(window =>
    {
        var control = Element("pd.button", "sample");
        window.Install(Form("EditForm", control));
        window.Session.TrySelect([control.Id]);
        window.Refresh();
        window.UpdateLayout();
        window.GetVisualDescendants().OfType<Grid>().Single(g => Equals(g.Tag, "Margin margin"))
            .Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var dialog = window.OwnedWindows.Single();
        using var frame = dialog.CaptureRenderedFrame();
        dialog.GetVisualDescendants().OfType<TextBox>().First().Text = "2.2500000000000004";
        Press(dialog, "Apply");
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual(2.2500000000000004, ((PD.Designer.Thickness)window.Session.Inspect(control.Id).GetProperties().Single(r => r.Id == "margin").Value!).Left);
        window.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Choose brush…"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog = window.OwnedWindows.Single();
        using var brushFrame = dialog.CaptureRenderedFrame();
        dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 1;
        Press(dialog, "Apply");
        Dispatcher.UIThread.RunJobs();
        Assert.IsInstanceOfType<PD.Rendering.LinearGradientBrush>(window.Session.Inspect(control.Id).GetProperties().Single(r => r.Id == "background").Value);
        Assert.IsTrue(window.Session.Document.ResourceLibrary.IsEmpty);
    });

    [TestMethod]
    public Task InspectorTextReuseRetargetsUndoWithoutRecommittingStaleText() => Studio(window =>
    {
        var control = Element("pd.text-box", "input");
        window.Install(Form("DraftForm", control));
        var session = window.Session;
        session.TrySelect([control.Id]);
        void Set(string s)
        {
            Assert.IsTrue(session.TryApply(new DesignEdit.SetProperty(control.Id, "text", new DesignLiteral<string>(s)), out var e), e);
            window.Refresh();
            window.UpdateLayout();
        }
        Set("First");
        var field = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Text == "First" && b.FindAncestorOfType<Expander>() != null);
        Set("Second");
        Assert.AreEqual("Second", field.Text);
        Assert.IsTrue(session.TryUndo(out _));
        window.Refresh();
        Assert.AreEqual("First", field.Text);
        Assert.IsTrue(field.Focus());
        var revision = session.DocumentRevision;
        window.Surface.Focus();
        Assert.AreEqual(revision, session.DocumentRevision);
        Assert.IsTrue(session.CanRedo);
    });

    [TestMethod]
    public Task MarqueeGroupDragUndoAndCursorAnchoredZoom() => Studio(window =>
    {
        var session = window.Session;
        var surface = window.Surface;
        surface.Options = surface.Options with { SnapToGrid = false, SnapToAlignment = false };
        var parent = session.Document.Window.Content!.Id;
        for (int i = 0; i < 2; i++)
        {
            var properties = Values.Add(BuiltInDesignControls.Left, new DesignLiteral<double>(40 + i * 180))
                .Add(BuiltInDesignControls.Top, new DesignLiteral<double>(52));
            Assert.IsTrue(session.TryApply(new DesignEdit.Place("pd.text-box", new(parent, "children", i), properties), out var error), error);
        }
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Point At(double x, double y)
        {
            Assert.IsTrue(surface.TryDocumentToViewport(new(x, y), out var point));
            return surface.TranslatePoint(new(point.X, point.Y), window)!.Value;
        }
        void Drag(Point from, Point to)
        {
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Drag(At(20, 28), At(402, 120));
        Assert.HasCount(2, session.SelectedIds);
        var ids = session.SelectedIds;
        double Left(int index) => (double)session.Realization.Model.Get(ids[index]).Element.Properties[BuiltInDesignControls.Left].LiteralValue!;
        Drag(At(56, 66), At(80, 78));
        Assert.AreEqual(64d, Left(0), 1e-9);
        Assert.AreEqual(244d, Left(1), 1e-9);
        Assert.IsTrue(session.TryUndo(out _));
        Assert.AreEqual(40d, Left(0));
        Assert.AreEqual(220d, Left(1));
        Assert.IsTrue(session.TryRedo(out _));
        Assert.AreEqual(244d, Left(1));
        Point cursor = At(150, 160);
        var zoom = surface.View.Zoom;
        window.MouseWheel(cursor, new(0, 1), RawInputModifiers.None);
        Assert.IsTrue(surface.View.Zoom > zoom);
        Assert.AreEqual(cursor.X, At(150, 160).X, 1e-8);
        Assert.AreEqual(cursor.Y, At(150, 160).Y, 1e-8);
    });

    [TestMethod]
    public Task ParentChoicesRespectCapacityCyclesAndHistory() => Studio(window =>
    {
        var panel = Element("pd.stack-panel", "container");
        var button = Element("pd.button", "acceptButton");
        window.Install(Form("PanelForm", panel, button));
        var session = window.Session;
        var attach = window.PlacementChoices("pd.context-menu", null).Single(c => c.Label.StartsWith("acceptButton")).Edit;
        Assert.IsTrue(session.TryApply(attach, out var error), error);
        Assert.IsFalse(window.PlacementChoices("pd.context-menu", null).Any(c => c.Label.StartsWith("acceptButton")));
        var menu = window.PlacementChoices("pd.menu-item", null).Single().Edit;
        Assert.IsTrue(session.TryApply(menu, out error), error);
        var move = window.PlacementChoices(button.TypeId, button.Id).Single(c => c.Label.StartsWith("container")).Edit;
        Assert.IsTrue(session.TryApply(move, out error), error);
        Assert.AreEqual(panel.Id, session.Realization.Model.Get(button.Id).ParentId);
        Assert.IsFalse(window.PlacementChoices(panel.TypeId, panel.Id).Any(c => c.Label.StartsWith("acceptButton")));
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.AreEqual(session.Document.Window.Content!.Id, session.Realization.Model.Get(button.Id).ParentId);
        Assert.IsTrue(session.TryRedo(out error), error);
        Assert.AreEqual(panel.Id, session.Realization.Model.Get(button.Id).ParentId);
    });

    [TestMethod]
    public Task PreferencesNavigationRevertsLiveGridAndSearchesAcrossPages() => Studio(window =>
    {
        var document = window.Session.Document;
        bool visible = window.Surface.Options.ShowGrid;
        _ = window.Preferences("Artboard and Grid");
        var dialog = window.OwnedWindows.Single();
        using var frame = dialog.CaptureRenderedFrame();
        dialog.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Show grid")).IsChecked = !visible;
        Assert.AreEqual(!visible, window.Surface.Options.ShowGrid);
        var search = dialog.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Search preferences");
        search.Text = "frames";
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual("Designer Preferences — Timeline Editor", dialog.Title);
        Assert.AreEqual(visible, window.Surface.Options.ShowGrid);
        search.Text = "density";
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual("Designer Preferences — Interface", dialog.Title);
        dialog.Close();
        Assert.AreSame(document, window.Session.Document);
    });

    [TestMethod]
    public Task ClientSizeAndInspectorSearchPreservePrecisionAndView() => Studio(window =>
    {
        var width = window.GetVisualDescendants().OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == "Window width");
        var view = window.Surface.View;
        width.Focus();
        width.Text = "745.0000000000001";
        var search = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Find properties or events");
        search.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual(745.0000000000001, window.Session.Document.Window.ClientSize.Width);
        Assert.AreEqual(view, window.Surface.View);
        search.Text = "Client size";
        Dispatcher.UIThread.RunJobs();
        Assert.IsTrue(window.GetVisualDescendants().OfType<Expander>().Any(e => Equals(e.Header, "Layout") && e.IsVisible));
        Assert.IsFalse(window.GetVisualDescendants().OfType<Expander>().Any(e => Equals(e.Header, "Identity") && e.IsVisible));
        Assert.IsTrue(window.Session.TryUndo(out _));
        Assert.AreEqual(740d, window.Session.Document.Window.ClientSize.Width);
    });

    [TestMethod]
    [DataRow("pd.graph-editor", "Add curve")]
    [DataRow("pd.timeline-editor", "Add channel")]
    [DataRow("pd.vector-view", "")]
    public Task ResourceAssignmentAndDraftAreSeparateTransactions(string type, string add) => Studio(window =>
    {
        var control = Element(type, "workspaceControl");
        window.Install(Form("ResourceForm", control));
        window.Session.TrySelect([control.Id]);
        window.Refresh();
        window.UpdateLayout();
        Press(window, "Create and assign…");
        Dispatcher.UIThread.RunJobs();
        var assigned = window.Session.Document;
        var entry = assigned.ResourceLibrary.Values.Single();
        var linked = window.Session.Realization.Model.Get(control.Id).Element;
        Assert.AreEqual(entry.Id, linked.PlotResourceId ?? ((DesignResourceIdReference)linked.Properties["source"]).Id);
        if (add.Length > 0)
        {
            Press(window, add);
            if (type == "pd.timeline-editor")
            {
                Press(window, "Add keyframe…");
                var dialog = window.OwnedWindows.Single();
                using var frame = dialog.CaptureRenderedFrame();
                var time = dialog.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Time");
                time.Text = "5";
                dialog.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Value").Text = "1.5";
                Press(dialog, "Add keyframe");
                Assert.IsTrue(dialog.IsVisible);
                time.Text = "6.000000000000001";
                Press(dialog, "Add keyframe");
                Dispatcher.UIThread.RunJobs();
                var track = window.GetVisualDescendants().OfType<TimelineEditor>().Single(t => t.IsEffectivelyVisible).Channels[1];
                Assert.AreEqual(6.000000000000001, track.Keys[2].Keyframe.Coordinate);
            }
            Assert.AreSame(assigned, window.Session.Document);
            Press(window, "Apply");
            var value = window.Session.Document.ResourceLibrary[entry.Id].Value.LiteralValue;
            Assert.AreEqual(2, value is DesignGraph graph ? graph.Series.Length : ((DesignTimeline)value!).Channels.Length);
            Assert.IsTrue(window.Session.TryUndo(out _));
        }
        else { Press(window, "Cancel"); }
        Assert.IsTrue(window.Session.TryUndo(out _));
        Assert.IsTrue(window.Session.Document.ResourceLibrary.IsEmpty);
    });
}
