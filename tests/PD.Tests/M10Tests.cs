using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Serialization;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
public sealed class M10Tests
{
    [TestMethod]
    public Task PlotRangesPrecisionBatchAndInspection() => Ui(() =>
    {
        var plot = new TelemetryPlot { ShowCrosshair = true };
        Assert.IsFalse(plot.IsEditable);
        plot.SetSeries("a", new("Voltage", new(20, 60, 120, 255), MarkerRadius: 2));
        plot.SetSeries("b", new("Other", new(20, 120, 60, 255)));
        var value = Math.BitIncrement(Math.PI);
        plot.Append("a", [new(0, -2), new(1, value), new(2, 4)]);
        plot.Append("b", [new(3, 100)]);
        Assert.IsTrue(plot.Viewport.Vertical.Maximum > 100);
        plot.SetSeries("b", new("Other", new(20, 120, 60, 255), Visible: false));
        plot.Axes = new(Horizontal: new(0, 10), Padding: 0, HorizontalUnit: "s", VerticalUnit: "V",
            Presentation: new(HorizontalTitle: "Time", VerticalTitle: "Voltage"));
        Assert.AreEqual(new PlotViewport(new(0, 10), new(-2, 4)), plot.Viewport);
        Assert.ThrowsExactly<ArgumentException>(() => plot.Append("a", [new(3, 0), new(2, 4)]));
        Assert.AreEqual(3, plot.Count("a"));
        plot.Arrange(new Rect(0, 0, 800, 500));
        Assert.IsTrue(plot.RecordContent(new Size(800, 500)).Count > 5);
        Assert.IsTrue(plot.TryInspect(new(438, 257.5), out var point));
        Assert.AreEqual(5d, point.X, 1e-12);
        Assert.AreEqual(1d, point.Y, 1e-12);
        Assert.AreEqual(value, plot.Sample("a", 1).Y);
        Assert.ThrowsExactly<ArgumentException>(() => plot.Axes = new(Vertical: new(1, 1)));
        plot.RemoveSeries("a");
        Assert.AreEqual(new ParameterInterval(0, 1), plot.Viewport.Vertical);
    });

    [TestMethod]
    public Task EditingIsOptInAndPreservesTime() => Ui(() =>
    {
        var plot = new TelemetryPlot { Axes = new(new(0, 10), new(-2, 4), Presentation: new(VerticalTitle: "Reading")) };
        plot.SetSeries("a", new("A", new(50, 100, 150, 255), MarkerRadius: 3));
        plot.Append("a", [new(5, 1)]);
        var window = new Window { Width = 800, Height = 500, Content = plot };
        window.Show();
        try
        {
            int edits = 0;
            plot.SampleEdited += (_, _) => edits++;
            void Drag()
            {
                window.MouseDown(new(438, 257.5), Avalonia.Input.MouseButton.Left);
                window.MouseMove(new(448, 217.5));
                window.MouseUp(new(448, 217.5), Avalonia.Input.MouseButton.Left);
            }
            Drag();
            Assert.AreEqual(new Point2D(5, 1), plot.Sample("a", 0));
            plot.IsEditable = true;
            Drag();
            Assert.AreEqual(1, edits);
            Assert.AreEqual(5d, plot.Sample("a", 0).X);
            Assert.AreEqual(1d + 40 * 6d / 395, plot.Sample("a", 0).Y, 1e-12);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public Task LibraryImportsAreAtomicAndStartupUsesHistory() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: folder.Path);
        try
        {
            var project = ApplicationStructureTests.Example(Path.Combine(folder.Path, "main.pdproject"), DesignSourceStyle.Readable);
            var id = project.Manifest.Components[0].DefinitionId;
            var color = new DesignResource(Guid.NewGuid(), "Signal", DesignResourceKind.Color,
                new DesignLiteral<PD.Rendering.ColorRgba32>(new(10, 20, 30, 255)));
            project.Library = DesignerWindow.ResourceDocument(Form("Library")) with
                { ResourceLibrary = project.Documents[id].ResourceLibrary.Add(color.Id, color) };
            project.Documents[id] = project.Documents[id] with { Features = new() { SharedResourceIds = [color.Id] } };
            var host = Element("pd.border", "nested");
            var trigger = Element("pd.button", "refresh");
            var wrapper = Form("ContainerCard", host, trigger);
            project.Documents.Add(wrapper.Id, wrapper);
            project.Manifest = project.Manifest with
            {
                Forms = project.Manifest.Forms.Add(new(wrapper.Id, "ContainerCard", "ContainerCard.pdform") { ViewKind = DesignViewKind.Component }),
                Components = project.Manifest.Components.Add(new(wrapper.Id, host.Id, id)),
                Navigation = project.Manifest.Navigation.Add(new(wrapper.Id, trigger.Id, DesignNavigationAction.ApplicationCommand, Command: "RefreshCards"))
            };
            var bytes = shell.CreateLibrary(project, "1.2.3");
            var next = Form("Second");
            var main = Form("Home");
            var p = new DesignProjectDocument(Guid.NewGuid(), "Target", "Target", main.Id,
                [new(main.Id, "Home", "Home.pdform"), new(next.Id, "Second", "Second.pdform")], null,
                new("Generated", DesignSourceStyle.Readable, DesignRuntimeTarget.Windows));
            var target = new ApplicationProjectFiles.Project(Path.Combine(folder.Path, "target.pdproject"), p, null, null,
                new() { [main.Id] = main, [next.Id] = next }, new() { [main.Id] = null, [next.Id] = null });
            shell.ResetProject(target);
            shell.SwitchForm(main.Id);
            shell.SetStartup(next.Id);
            Assert.AreEqual("1.2.3", shell.AddLibrary(target, bytes));
            shell.Undo();
            Assert.AreEqual(main.Id, target.Manifest.StartupFormId);
            Assert.AreEqual(id, target.Manifest.Components.Single().DefinitionId);
            Assert.AreEqual("RefreshCards", target.Manifest.Navigation.Single().Command);
            shell.Redo();
            Assert.AreEqual(next.Id, target.Manifest.StartupFormId);
            Assert.AreEqual(id, target.Manifest.Components.Single().DefinitionId);
            shell.Undo();
            Assert.IsTrue(target.Documents.ContainsKey(id));
            Assert.IsTrue(target.Documents[id].ResourceLibrary.ContainsKey(color.Id));
            Assert.IsTrue(target.Documents[id].Features.SharedResourceIds.IsEmpty);
            Assert.ThrowsExactly<IOException>(() => shell.AddLibrary(target, bytes));
            Assert.AreEqual(4, target.Documents.Count);
            Assert.IsFalse(DesignerWindow.CanStart(target.Manifest, id));
            shell.SetStartup(next.Id);
            Assert.AreEqual(next.Id, target.Manifest.StartupFormId);
            shell.Undo();
            Assert.AreEqual(main.Id, target.Manifest.StartupFormId);
            shell.Redo();
            var files = new ApplicationProjectFiles(new(Registry), new(Registry));
            files.SaveAll(target, target.Documents.Keys.ToHashSet());
            var saved = files.Open(target.Path);
            Assert.AreEqual(next.Id, saved.Manifest.StartupFormId);
            Assert.AreEqual(DesignViewKind.Component, saved.Manifest.Forms.Single(f => f.FormId == id).ViewKind);
        }
        finally { shell.Close(); }
    });

    [TestMethod]
    public Task CreationAndAssignmentUndoTogether() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: folder.Path);
        try
        {
            var session = shell.Session;
            var root = session.Document.Window.Content!;
            Assert.IsFalse(session.TryApply(new DesignEdit.Rename(root.Id, "2 signal plots"), out var message));
            Assert.Contains("View2SignalPlots", message!);
            shell.ToggleAutomaticPlots();
            foreach (string type in new[] { "pd.graph-editor", "pd.timeline-editor" })
            {
                Assert.IsTrue(session.TryApply(new DesignEdit.Place(type, new(root.Id, "children", 0), Values), out var error), error);
                var placed = session.Document.Window.Content!.Children[0].Element;
                Assert.AreEqual(session.Document.ResourceLibrary.Single().Key, placed.PlotResourceId);
                shell.Undo();
                Assert.IsTrue(session.Document.ResourceLibrary.IsEmpty);
                Assert.IsTrue(session.Document.Window.Content!.Children.IsEmpty);
            }
        }
        finally { shell.Close(); }
    });

    [TestMethod]
    public Task RepeatedComponentActivation() => Ui(() =>
    {
        using var folder = new ScratchFolder();
        var shell = new DesignerWindow(settingsDirectory: folder.Path);
        try
        {
            var hosts = Enumerable.Range(0, 100).Select(i => Element("pd.border", "host" + i)).ToArray();
            var main = Form("Dashboard", hosts);
            var card = Form("Reading", Element("pd.text-block", "value"));
            var manifest = new DesignProjectDocument(Guid.NewGuid(), "Readings", "Readings", main.Id,
                [new(main.Id, "Dashboard", "Main.pdform"), new(card.Id, "Reading", "Reading.pdform") { ViewKind = DesignViewKind.Component }],
                null, new("Generated", DesignSourceStyle.Readable, DesignRuntimeTarget.Windows))
            {
                Components = [.. hosts.Select(h => new DesignComponentInstance(main.Id, h.Id, card.Id))]
            };
            shell.ResetProject(new(Path.Combine(folder.Path, "test.pdproject"), manifest, null, null,
                new() { [main.Id] = main, [card.Id] = card }, new() { [main.Id] = null, [card.Id] = null }));
            var timer = Stopwatch.StartNew();
            shell.SwitchForm(main.Id);
            Console.WriteLine($"100 components initial {timer.Elapsed.TotalMilliseconds:F4} ms");
            for (int i = -3; i < 10; i++)
            {
                if (i == 0) { timer.Restart(); }
                shell.SwitchForm(card.Id);
                shell.SwitchForm(main.Id);
                Assert.HasCount(100, shell.Session.Realization.Instances);
            }
            Console.WriteLine($"10 round trips {timer.Elapsed.TotalMilliseconds:F4} ms");
        }
        finally { shell.Close(); }
    });

    [TestMethod]
    public Task IncrementalPlotWorkload() => Ui(() =>
    {
        var plot = new TelemetryPlot { Axes = new(Horizontal: new(99000, 100000), Vertical: new(-1, 1)) };
        plot.SetSeries("samples", new("Signal", new(40, 120, 200, 255)));
        var points = Enumerable.Range(0, 100000).Select(i => new Point2D(i, Math.Sin(i * .01))).ToArray();
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < points.Length; i += 100) { plot.Append("samples", points.AsSpan(i, 100)); }
        double append = timer.Elapsed.TotalMilliseconds;
        for (int i = 0; i < 5; i++) { plot.RecordContent(new(1000, 480)); }
        timer.Restart();
        for (int i = 0; i < 30; i++) { plot.RecordContent(new(1000, 480)); }
        Console.WriteLine($"100k append {append:F4} ms, 30 cached window recordings {timer.Elapsed.TotalMilliseconds:F4} ms");
        Assert.AreEqual(100000, plot.Count("samples"));
        Assert.AreEqual(points[56999], plot.Sample("samples", 56999));
        plot.Axes = new();
        timer.Restart();
        Assert.IsTrue(plot.RecordContent(new(1000, 480)).Count > 0);
        Console.WriteLine($"100k full recording {timer.Elapsed.TotalMilliseconds:F4} ms");
        for (int i = 0; i < 35; i++)
        {
            if (i == 5) { timer.Restart(); }
            int x = points.Length + i;
            plot.Axes = new(Horizontal: new(x - 1000, x), Vertical: new(-1, 1));
            plot.Append("samples", [new(x, Math.Sin(x * .01))]);
            plot.RecordContent(new(1000, 480));
        }
        Console.WriteLine($"30 scrolling updates with recording {timer.Elapsed.TotalMilliseconds:F4} ms");
    });
}
