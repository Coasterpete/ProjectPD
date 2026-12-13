using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Designer;
using PD.Designer.App;
using PD.Serialization;
using PD.Serialization.CSharp;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
public sealed class ApplicationStructureTests
{
    internal static ApplicationProjectFiles.Project Example(string path, DesignSourceStyle style)
    {
        var host = Element("pd.border", "pageHost");
        var slot = Element("pd.border", "cardHost");
        var second = Element("pd.border", "secondCard");
        var go = Element("pd.button", "openPage");
        var next = Element("pd.button", "nextPage");
        var back = Element("pd.button", "goBack");
        var forward = Element("pd.button", "goForward");
        var label = Element("pd.text-block", "label") with { Properties = Values.Add("text", new DesignLiteral<string>("original")) };
        var shared = Element("pd.button", "runShared");
        var modal = Element("pd.button", "prompt");
        var fade = Element("pd.button", "fade");
        var slide = Element("pd.button", "slide");
        var main = Form("MainWindow", host, slot, second, go, next, back, forward, shared, modal, fade, slide);
        var check = Element("pd.check-box", "done");
        var reading = Element("pd.slider", "reading");
        var card = Form("Card", label, check, reading);
        var page = Form("FirstPage", Element("pd.text-box", "notes"));
        var sharedPage = Element("pd.button", "alsoRunShared");
        var other = Form("SecondPage", sharedPage);
        var dialog = Form("PromptWindow");
        DesignDocument[] docs = [main, card, page, other, dialog];
        DesignProjectForm Member(DesignDocument d) => new(d.Id, d.Window.Name, d.Window.Name + ".pdform");
        var p = new DesignProjectDocument(Guid.NewGuid(), "Structure", "Generated", main.Id,
            [Member(main), Member(card) with { ViewKind = DesignViewKind.Component },
                Member(page) with { ViewKind = DesignViewKind.Page, Lifetime = DesignInstanceLifetime.Persistent },
                Member(other) with { ViewKind = DesignViewKind.Page },
                Member(dialog) with { WindowKind = DesignWindowKind.Modal, OwnerFormId = main.Id }],
            null, new("Generated", style, DesignRuntimeTarget.Windows))
        {
            Components = [new(main.Id, slot.Id, card.Id) { Overrides = [new(label.Id, "override"), new(check.Id, IsChecked: true), new(reading.Id) { Number = Math.PI }] },
                new(main.Id, second.Id, card.Id)],
            Navigation = [new(main.Id, go.Id, DesignNavigationAction.Navigate, page.Id, host.Id, Command: "ReadNotes"),
                new(main.Id, next.Id, DesignNavigationAction.Navigate, other.Id, host.Id, ShareDataContext: true),
                new(main.Id, back.Id, DesignNavigationAction.Back, HostId: host.Id),
                new(main.Id, forward.Id, DesignNavigationAction.Forward, HostId: host.Id),
                new(main.Id, shared.Id, DesignNavigationAction.ApplicationCommand, Command: "SaveAll"),
                new(other.Id, sharedPage.Id, DesignNavigationAction.ApplicationCommand, Command: "SaveAll"),
                new(main.Id, modal.Id, DesignNavigationAction.OpenWindow, dialog.Id),
                new(main.Id, fade.Id, DesignNavigationAction.Back, HostId: host.Id, Transition: DesignNavigationTransition.Fade),
                new(main.Id, slide.Id, DesignNavigationAction.Forward, HostId: host.Id, Transition: DesignNavigationTransition.Slide)],
            ShutdownPolicy = DesignShutdownPolicy.MainWindowClosed, StartupHandler = "BeginApp", ExitHandler = "EndApp"
        };
        return new(path, p, null, null, docs.ToDictionary(d => d.Id), docs.ToDictionary(d => d.Id, _ => (string?)null));
    }

    [TestMethod]
    public Task ProjectRoundTripsAndProtectsLinks() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var files = new ApplicationProjectFiles(new(Registry), new(Registry));
        var project = Example(Path.Combine(folder.Path, "Review.pdproject"), DesignSourceStyle.Readable);
        files.SaveAll(project, project.Documents.Keys.ToHashSet());
        var bytes = File.ReadAllBytes(project.Path);
        var reopened = files.Open(project.Path);
        using var stream = new MemoryStream();
        new DesignProjectCodec().Write(stream, reopened.Manifest);
        CollectionAssert.AreEqual(bytes, stream.ToArray());
        var p = reopened.Manifest;
        var card = p.Components[0].DefinitionId;
        Assert.ThrowsExactly<DesignAuthoringException>(() => DesignProjectCodec.Validate(p with
            { Components = p.Components.Add(new(card, Guid.NewGuid(), card)) }));
        Assert.ThrowsExactly<DesignAuthoringException>(() => DesignProjectCodec.Validate(p with { StartupFormId = card }));
        var link = p.Components[0];
        Assert.ThrowsExactly<DesignAuthoringException>(() => DesignProjectCodec.Validate(p with
            { Components = [link with { Overrides = link.Overrides.Add(link.Overrides[0]) }] }));
        Assert.ThrowsExactly<DesignAuthoringException>(() => DesignProjectCodec.ValidateLinks(p with
            { Components = [link with { Overrides = [new(link.Overrides[0].TargetId, IsChecked: true)] }] }, reopened.Documents));
        Assert.ThrowsExactly<DesignAuthoringException>(() => DesignProjectCodec.ValidateLinks(
            p with { StartupHandler = "ExecuteSaveAll" }, reopened.Documents));
        reopened.Manifest = p with { Navigation = [p.Navigation[0] with { HostId = Guid.NewGuid() }] };
        Assert.ThrowsExactly<DesignAuthoringException>(() => files.SaveAll(reopened, new HashSet<Guid>()));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(project.Path));
        using var legacy = new MemoryStream();
        new DesignProjectCodec().Write(legacy, p with { Forms = [p.Forms[0]], Navigation = [], Components = [],
            ShutdownPolicy = default, StartupHandler = null, ExitHandler = null });
        Assert.Contains("\"version\": 1", System.Text.Encoding.UTF8.GetString(legacy.ToArray()));
    });

    [TestMethod]
    public Task InstancesFollowDefinitionAndHistoryAndPreviewNavigates() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: folder.Path);
        var project = Example(Path.Combine(folder.Path, "Test.pdproject"), DesignSourceStyle.Readable);
        shell.ResetProject(project);
        var p = project.Manifest;
        var card = p.Components[0];
        shell.SwitchForm(card.DefinitionId);
        var target = card.Overrides[0].TargetId;
        Assert.IsTrue(shell.Session.TryApply(new DesignEdit.SetProperty(target, "text", new DesignLiteral<string>("updated")), out var e), e);
        shell.SwitchForm(p.StartupFormId);
        string Text(int index) => ((TextBlock)shell.Session.Realization.Instances[index].Visuals[target]).Text!;
        Assert.AreEqual("override", Text(0));
        Assert.AreEqual("updated", Text(1));
        Assert.IsFalse(shell.Session.TryApply(new DesignEdit.Delete([card.HostId]), out _));
        shell.ChangeStructure(p with { Components = p.Components.RemoveAt(0) });
        Assert.HasCount(1, shell.Session.Realization.Instances);
        shell.Undo();
        Assert.HasCount(2, shell.Session.Realization.Instances);
        shell.Redo();
        shell.Undo();
        using (var preview = shell.Session.BuildPreview())
        {
            Assert.IsTrue(((CheckBox)preview.Instances[0].Visuals[card.Overrides[1].TargetId]).IsChecked);
            Assert.IsFalse(((CheckBox)preview.Instances[1].Visuals[card.Overrides[1].TargetId]).IsChecked);
            void Click(int index) => ((Button)preview.Visuals[p.Navigation[index].TriggerId]).Command!.Execute(null);
            Control? Page() => ((TransitioningContentControl)((Border)preview.Visuals[p.Navigation[0].HostId!.Value]).Child!).Content as Control;
            Click(0);
            var first = Page();
            Assert.IsNotNull(first);
            Click(1);
            var second = Page();
            Click(2);
            Assert.AreSame(first, Page());
            Click(3);
            Assert.AreNotSame(second, Page());
        }
        shell.Undo();
        shell.SwitchForm(p.StartupFormId);
        Assert.AreEqual("original", Text(1));
        shell.ResetProject(null);
        shell.Install(Form("Blank"));
        shell.Close();
    });

    [TestMethod]
    public Task CanvasAnchorsRespondToSizeAndRetainPrecision() => Ui(() =>
    {
        using var profile = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: profile.Path);
        var item = Element("pd.button", "anchor") with { Properties = Values
            .Add("width", new DesignLiteral<double?>(120)).Add("height", new DesignLiteral<double?>(48))
            .Add(BuiltInDesignControls.Left, new DesignLiteral<double>(10)) };
        shell.Install(Form("Anchors", item));
        shell.Show();
        var session = shell.Session;
        const double margin = 20.000000000000004;
        Assert.IsTrue(session.TryApply(new DesignEdit.Batch("Anchor", [
            new DesignEdit.SetProperty(item.Id, BuiltInDesignControls.Right, new DesignLiteral<double>(margin)),
            new DesignEdit.SetProperty(item.Id, BuiltInDesignControls.Bottom, new DesignLiteral<double>(8))]), out var error), error);
        using var frame = shell.CaptureRenderedFrame();
        var visual = session.Realization.Visuals[item.Id];
        Assert.AreEqual(600, visual.Bounds.X, .01);
        Assert.IsTrue(session.TryApply(new DesignEdit.SetWindowSize(new(800, 600)), out error), error);
        shell.UpdateLayout();
        Assert.AreEqual(660, visual.Bounds.X, .01);
        Assert.AreEqual(544, visual.Bounds.Y, .01);
        using var stream = new MemoryStream();
        var codec = new DesignDocumentCodec(Registry);
        codec.Write(stream, session.Document);
        stream.Position = 0;
        var doc = codec.Read(stream);
        var properties = doc.Window.Content!.Children.Single().Element.Properties;
        Assert.IsFalse(properties.ContainsKey(BuiltInDesignControls.Left));
        Assert.AreEqual(margin, properties[BuiltInDesignControls.Right].LiteralValue);
        var code = new CSharpFormGenerator(Registry).Generate(doc, new("AnchorsApp"));
        Assert.Contains("Canvas.SetRight", System.Text.Encoding.UTF8.GetString(code.Files[0].Bytes.AsSpan()));
        while (session.CanUndo) { Assert.IsTrue(session.TryUndo(out _)); }
        shell.Close();
    });

    [TestMethod]
    public Task StructureWorkspaceSwitchesViewsAndRestoresSettings() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: folder.Path);
        var project = Example(Path.Combine(folder.Path, "Test.pdproject"), DesignSourceStyle.Readable);
        shell.ResetProject(project);
        shell.SwitchForm(project.Manifest.StartupFormId);
        shell.Show();
        using var frame = shell.CaptureRenderedFrame();
        _ = shell.Structure();
        var dialog = shell.OwnedWindows.Single();
        using var map = dialog.CaptureRenderedFrame();
        void Click(string label)
        {
            dialog.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, label))
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            dialog.UpdateLayout();
        }
        Click("→ FirstPage");
        Assert.AreEqual("FirstPage", shell.Session.Document.Window.Name);
        var keep = dialog.GetVisualDescendants().OfType<ComboBox>().Single(c => c.SelectedItem is DesignInstanceLifetime);
        Assert.AreEqual(DesignInstanceLifetime.Persistent, keep.SelectedItem);
        keep.SelectedItem = DesignInstanceLifetime.Transient;
        Click("Apply page lifetime");
        Click("Done");
        Assert.AreEqual(DesignInstanceLifetime.Transient, project.Manifest.Forms[2].Lifetime);
        shell.Undo();
        Assert.AreEqual(DesignInstanceLifetime.Persistent, project.Manifest.Forms[2].Lifetime);
        shell.ResetProject(null);
        shell.Install(Form("Blank"));
        shell.Close();
    });

    [TestMethod]
    public Task TabHistorySeparatesInstancesAndState() => Ui(() =>
    {
        var tabs = new TabControl();
        var history = new PageHistory(tabs);
        history.Navigate("One", () => new TextBox(), true, false, null);
        var first = ((TabItem)tabs.Items[0]!).Content;
        history.Navigate("Two", () => new TextBox(), false, true, null);
        history.Move(-1, null);
        Assert.AreEqual(0, tabs.SelectedIndex);
        history.Move(1, null);
        Assert.AreEqual(1, tabs.SelectedIndex);
        history.Navigate("One", () => new TextBox(), true, false, null);
        Assert.AreEqual(2, tabs.ItemCount);
        Assert.AreSame(first, ((TabItem)tabs.SelectedItem!).Content);
        var model = new object();
        history.Navigate("Local", () => new TextBox { DataContext = model }, false, false, null);
        Assert.AreSame(model, ((Control)((TabItem)tabs.SelectedItem!).Content!).DataContext);
    });

    [TestMethod]
    public Task ProjectBrushCopiesDependenciesAndResolvesFromLibrary() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: folder.Path);
        var project = Example(Path.Combine(folder.Path, "Resources.pdproject"), DesignSourceStyle.Readable);
        var main = project.Documents[project.Manifest.StartupFormId];
        var color = new DesignResource(Guid.NewGuid(), "Ocean", DesignResourceKind.Color,
            new DesignLiteral<PD.Rendering.ColorRgba32>(new(1, 22, 33)));
        var brush = new DesignResource(Guid.NewGuid(), "Ocean brush", DesignResourceKind.Brush,
            new DesignLiteral<DesignSolidBrush>(new(new DesignResourceIdReference(color.Id))));
        project.Documents[main.Id] = main with { ResourceLibrary = main.ResourceLibrary.Add(color.Id, color).Add(brush.Id, brush) };
        shell.ResetProject(project);
        shell.SwitchForm(main.Id);
        shell.CopyProjectResource(brush, "Shared paint");
        var shared = project.Library!.ResourceLibrary.Values.Single(r => r.Kind == DesignResourceKind.Brush);
        Assert.AreEqual(2, project.Library.ResourceLibrary.Count);
        Assert.IsFalse(project.Library.ResourceLibrary.ContainsKey(color.Id));
        Assert.IsTrue(shell.Session.TryApply(new DesignEdit.SetFormFeatures(new() { SharedResourceIds = [shared.Id] }), out var error), error);
        Assert.IsTrue(shell.Session.TryApply(new DesignEdit.SetProperty(project.Manifest.Components[0].HostId,
            "background", new DesignResourceIdReference(shared.Id)), out error), error);
        project.Documents[main.Id] = shell.Session.Document;
        var files = new ApplicationProjectFiles(new(Registry), new(Registry));
        files.SaveAll(project, project.Documents.Keys.ToHashSet());
        var opened = files.Open(project.Path);
        var generated = new CSharpApplicationGenerator(Registry).Generate(opened.Manifest, opened.Documents, opened.Library);
        Assert.Contains("Shared", System.Text.Encoding.UTF8.GetString(generated.Forms[main.Id].Files[0].Bytes.AsSpan()));
        shell.ResetProject(null);
        shell.Install(Form("Blank"));
        shell.Close();
    });

    [TestMethod]
    public Task NestedCanvasMoveAndDesignOnlyLayerFlags() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: folder.Path);
        DesignElement At(string type, string name, double x) => Element(type, name) with
        {
            Properties = Values.Add("layout.canvas.left", new DesignLiteral<double>(x))
                .Add("width", new DesignLiteral<double?>(200)).Add("height", new DesignLiteral<double?>(100))
        };
        var group = At("pd.canvas", "box", 30);
        var button = At("pd.button", "moveMe", 75);
        shell.Install(Form("Levels", group, button));
        shell.Show();
        using var frame = shell.CaptureRenderedFrame();
        var session = shell.Session;
        Assert.IsTrue(session.TryApply(shell.PositionMove(new(button.Id, new(group.Id, "children", 0))), out var error), error);
        Assert.AreEqual(45d, session.Realization.Model.Get(button.Id).Element.Properties["layout.canvas.left"].LiteralValue);
        Assert.IsTrue(session.TryApply(new DesignEdit.SetMetadata(group.Id, "studio.lock", "true"), out error), error);
        Assert.IsFalse(session.TrySelect([button.Id]));
        Assert.IsTrue(session.TryApply(new DesignEdit.SetMetadata(group.Id, "studio.hide", "true"), out error), error);
        Assert.AreEqual(0d, session.Realization.Visuals[group.Id].Opacity);
        using var preview = session.BuildPreview();
        Assert.AreEqual(1d, preview.Visuals[group.Id].Opacity);
        while (session.CanUndo) { Assert.IsTrue(session.TryUndo(out _)); }
        shell.Close();
    });
}
