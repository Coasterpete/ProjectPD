using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Rendering;
using PD.Serialization;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
public sealed class M8QualificationTests
{
    [TestMethod]
    public void InvariantNumbersRejectGroupingAndPreserveStoredBitsAndTicks()
    {
        Assert.IsTrue(DesignerWindow.TryNumber("1.5", out var number1));
        Assert.AreEqual(1.5, number1);
        foreach (var text in new[] { "1,5", "1,234", "1e-", "NaN", "Infinity", "1e999", "1 234" })
        {
            Assert.IsFalse(DesignerWindow.TryNumber(text, out _));
        }
        foreach (double number in new[] { -0d, double.Epsilon, double.MaxValue, Math.PI, Math.BitIncrement(1d) })
        {
            Assert.IsTrue(DesignerWindow.TryNumber(number.ToString("R", CultureInfo.InvariantCulture), out double parsed));
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(number), BitConverter.DoubleToInt64Bits(parsed));
        }
        Assert.IsFalse(DesignerWindow.TryDuration("0.00011", out _));
        Assert.IsFalse(DesignerWindow.TryDuration("922337203685477.5808", out _));
        Assert.IsTrue(DesignerWindow.TryDuration("922337203685477.5807", out var max));
        Assert.AreEqual(TimeSpan.MaxValue, max);
        Assert.IsTrue(DesignerWindow.TryDuration("123.4567", out var time));
        Assert.AreEqual(1234567L, time.Ticks);
    }

    [TestMethod]
    public Task InspectorFocusRejectsAmbiguousDraftAndCommitsOnce() => Ui(() =>
    {
        using var profile = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: profile.Path);
        var button = Element("pd.button", "saveButton");
        const double exact = 186.00000000000003;
        button = button with { Properties = Values.Add(BuiltInDesignControls.Width, new DesignLiteral<double?>(exact)) };
        window.Install(Form("WidthWindow", button));
        var session = window.Session;
        Assert.IsTrue(session.TrySelect([button.Id]));
        window.Refresh();
        window.Show();
        try
        {
            using var frame = window.CaptureRenderedFrame();
            var width = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Text == exact.ToString("R", CultureInfo.InvariantCulture));
            var search = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Find controls");
            Assert.IsTrue(width.Focus());
            Assert.IsTrue(search.Focus());
            Assert.IsFalse(session.CanUndo);
            Assert.IsTrue(width.Focus());
            width.Text = "1,5";
            Assert.IsTrue(search.Focus());
            Assert.IsFalse(session.CanUndo);
            Assert.IsTrue(width.Focus());
            width.Text = "1.5e2";
            window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, "");
            window.KeyRelease(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, "");
            Assert.IsTrue(search.Focus());
            Assert.AreEqual(150d, session.Inspect(button.Id).GetProperties().Single(r => r.Id == BuiltInDesignControls.Width).Value);
            Assert.IsTrue(session.TryUndo(out _));
            Assert.AreEqual(exact, session.Inspect(button.Id).GetProperties().Single(r => r.Id == BuiltInDesignControls.Width).Value);
            Assert.IsFalse(session.CanUndo);
        }
        finally
        {
            while (session.CanUndo && session.TryUndo(out _)) { }
            window.Close();
        }
    });

    [TestMethod]
    public Task ApplyDurationWithoutReselectingEasing() => Ui(() =>
    {
        using var profile = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: profile.Path);
        var button = Element("pd.button", "saveButton");
        var doc = Form("TransitionWindow", button);
        var transition = new DesignTransition(button.Id, "opacity", new(TimeSpan.FromTicks(1234567), TransitionTriggers.Hover));
        window.Install(doc with { Features = new() { Transitions = [transition] } });
        window.Show();
        try
        {
            _ = window.EditTransitions(button.Id);
            var dialog = window.OwnedWindows.Single();
            using var frame = dialog.CaptureRenderedFrame();
            var selector = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
            selector.SelectedItem = "Opacity";
            var duration = dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == "Duration in milliseconds");
            Assert.AreEqual("123.4567", duration.Text);
            duration.Text = "321.0001";
            dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Apply"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(3210001L, window.Session.Document.Features.Transitions.Single().Options.Duration.Ticks);
            Assert.IsTrue(window.Session.TryUndo(out _));
            Assert.AreEqual(transition, window.Session.Document.Features.Transitions.Single());
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) { dialog.Close(); }
            window.Close();
        }
    });

    [TestMethod]
    public Task GradientSwatchUsesEditedAbsoluteEndpoints() => Ui(() =>
    {
        using var profile = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: profile.Path);
        window.Show();
        try
        {
            var brush = new DesignLinearBrush(new(12.25, 4), new(77, 15),
                [new(0, new DesignLiteral<ColorRgba32>(new(12, 0, 0))), new(1, new DesignLiteral<ColorRgba32>(new(0, 9, 0)))]);
            var resource = new DesignResource(Guid.NewGuid(), "Paint", DesignResourceKind.Brush, new DesignLiteral<DesignLinearBrush>(brush));
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.SetResourceEntry(resource), out var error), error);
            _ = window.EditResource(resource.Id);
            var dialog = window.OwnedWindows.Single();
            using var frame = dialog.CaptureRenderedFrame();
            var swatch = dialog.GetVisualDescendants().OfType<Border>().Single(b => b.Height == 72);
            var x = dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.Text == "12.25");
            x.Text = "19.125";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var line = (Avalonia.Media.LinearGradientBrush)swatch.Background!;
            Assert.AreEqual(Avalonia.RelativeUnit.Absolute, line.StartPoint.Unit);
            Assert.AreEqual(19.125, line.StartPoint.Point.X);
            Assert.AreEqual(77d, line.EndPoint.Point.X);
            dialog.Close();
            Assert.AreEqual(resource, window.Session.Document.ResourceLibrary[resource.Id]);
            Assert.IsTrue(window.Session.TryUndo(out _));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) { dialog.Close(); }
            window.Close();
        }
    });

    [TestMethod]
    public Task AbsoluteBrushGeometrySurvivesAvaloniaConversion() => Ui(() =>
    {
        GradientStop[] stops = [new(0, new(255, 0, 0)), new(.37, new(100, 23, 7, 31)), new(1, new(0, 0, 255))];
        var linear = new LinearGradientBrush(new(2.125, -3), new(44, 77), stops);
        var radial = new RadialGradientBrush(new(11.125, 7), 15.75, stops);
        var line = (LinearGradientBrush)PdBrushes.From(AvaloniaRealization.Brush(linear))!;
        var circle = (RadialGradientBrush)PdBrushes.From(AvaloniaRealization.Brush(radial))!;
        Assert.AreEqual(linear.Start, line.Start);
        Assert.AreEqual(linear.End, line.End);
        Assert.AreEqual(radial.Center, circle.Center);
        Assert.AreEqual(radial.Radius, circle.Radius);
        CollectionAssert.AreEqual(stops, line.Stops.ToArray());
        CollectionAssert.AreEqual(stops, circle.Stops.ToArray());
    });

    [TestMethod]
    public Task LibraryInstallHistoryAndInterruptedProjectSave() => Ui(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        var window = new DesignerWindow(settingsDirectory: folder.FullName);
        try
        {
            var a = Form("FirstWindow", Element("pd.function-picker", "pickerA"));
            var b = Form("SecondWindow", Element("pd.function-picker", "pickerB"));
            var project = new ApplicationProjectFiles.Project(Path.Combine(folder.FullName, "Demo.pdproject"),
                new(Guid.NewGuid(), "Demo", "Demo", a.Id, [new(a.Id, "First", "Forms/A.pdform"),
                    new(b.Id, "Second", "Forms/B.pdform")], null, new("Generated", DesignSourceStyle.Readable, DesignRuntimeTarget.Windows)),
                null, null, new() { [a.Id] = a, [b.Id] = b }, new() { [a.Id] = null, [b.Id] = null });
            window.ResetProject(project);
            window.SwitchForm(a.Id);
            window.Show();
            var first = window.Session;
            var firstSurface = window.Surface;
            window.SwitchForm(b.Id);
            var second = window.Session;
            var resource = new DesignResource(Guid.NewGuid(), "Ramp", DesignResourceKind.Function,
                new DesignLiteral<FunctionDefinition>(FunctionDefinition.Default(FunctionKind.Linear)));
            window.InstallProjectResource(resource);
            Assert.IsNotNull(project.Library);
            var codec = new DesignDocumentCodec(Registry);
            using var bytes = new MemoryStream();
            codec.Write(bytes, DesignerWindow.ResourceDocument(project.Library));
            bytes.Position = 0;
            var exported = codec.Read(bytes);
            Assert.IsTrue(exported.ResourceLibrary.ContainsKey(resource.Id));
            var recipient = new DesignerWindow(settingsDirectory: folder.FullName);
            recipient.ImportDefinitions(exported);
            Assert.IsTrue(DesignResourceSemantics.Equal(resource, recipient.Session.Document.ResourceLibrary[resource.Id]));
            Assert.IsTrue(recipient.Session.TryUndo(out _));
            recipient.Close();
            foreach (var session in new[] { first, second })
            {
                var picker = session.Document.Window.Content!.Children.Single().Element;
                Assert.IsTrue(session.TryApply(new DesignEdit.Batch("Use shared function",
                    [new DesignEdit.SetFormFeatures(new() { SharedResourceIds = [resource.Id] }),
                     new DesignEdit.SetProperty(picker.Id, "function", new DesignResourceIdReference(resource.Id))]), out var error), error);
                project.Documents[session.Document.Id] = session.Document;
            }
            var original = project.Library;
            long revision = first.DocumentRevision;
            Assert.ThrowsExactly<DesignAuthoringException>(() => window.InstallProjectResource(
                resource with { Value = new DesignLiteral<string>("Invalid function") }));
            Assert.AreSame(original, project.Library);
            Assert.AreEqual(revision, first.DocumentRevision);
            int notifications = 0;
            void Observe(object? sender, EventArgs e)
            {
                Assert.AreEqual(first.Realization.Model.Resources.Get(resource.Id), second.Realization.Model.Resources.Get(resource.Id));
                notifications++;
            }
            first.Changed += Observe;
            second.Changed += Observe;
            var updated = resource with { Value = new DesignLiteral<FunctionDefinition>(FunctionDefinition.Default(FunctionKind.Back)) };
            window.InstallProjectResource(updated);
            Assert.AreEqual(2, notifications);
            Assert.IsTrue(window.Surface.GetVisualDescendants().Contains(second.Realization.Root));
            window.SwitchForm(a.Id);
            Assert.IsTrue(firstSurface.GetVisualDescendants().Contains(first.Realization.Root));
            Assert.AreEqual(FunctionKind.Back, firstSurface.GetVisualDescendants().OfType<FunctionPicker>().Single().Definition.Kind);
            window.SwitchForm(b.Id);
            Assert.IsTrue(window.Surface.GetVisualDescendants().Contains(second.Realization.Root));
            Assert.IsTrue(window.Surface.TrySetMode(DesignerMode.Preview, out var previewError), previewError);
            Assert.AreEqual(FunctionKind.Back, window.Surface.GetVisualDescendants().OfType<FunctionPicker>().Single().Definition.Kind);
            Assert.IsTrue(window.Surface.TrySetMode(DesignerMode.Design, out previewError), previewError);
            Assert.IsTrue(window.Surface.GetVisualDescendants().Contains(second.Realization.Root));
            window.Undo();
            Assert.AreEqual(resource.Value, project.Library.ResourceLibrary[resource.Id].Value);
            window.Redo();
            Assert.AreEqual(updated.Value, project.Library.ResourceLibrary[resource.Id].Value);
            Assert.AreEqual(6, notifications);
            first.Changed -= Observe;
            second.Changed -= Observe;
            var files = new ApplicationProjectFiles(codec, new(Registry));
            Assert.ThrowsExactly<IOException>(() => files.SaveAll(project, new HashSet<Guid> { a.Id, b.Id },
                index => { if (index == 0) { throw new IOException("Simulated interruption"); } }));
            var recovered = files.Open(project.Path);
            Assert.AreEqual(2, recovered.Documents.Count);
            Assert.HasCount(2, files.Export(recovered).Forms);
            Assert.IsTrue(recovered.Library!.ResourceLibrary.ContainsKey(resource.Id));
            window.Undo();
            window.Undo();
            window.Undo();
            window.Undo();
            Assert.IsNull(project.Library);
            Assert.IsNull(project.Manifest.SharedLibraryPath);
            window.Redo();
            Assert.IsNotNull(project.Library);
        }
        finally
        {
            window.ResetProject(null);
            window.Close();
            folder.Delete(true);
        }
    });

    [TestMethod]
    public Task StructuralTransactionsSnapAndViewRoundTrip() => Ui(() =>
    {
        using var profile = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: profile.Path);
        var session = window.Session;
        var root = session.Document.Window.Content!;
        var site = new DesignChildSite(root.Id, "children", 0);
        var place = new DesignEdit.Place("pd.text-box", site, Values);
        Assert.IsFalse(session.TryApply(new DesignEdit.Batch("Invalid placement",
            [place, new DesignEdit.Delete([Guid.NewGuid()])]), out _));
        Assert.IsEmpty(session.Document.Window.Content!.Children);
        Assert.IsFalse(session.CanUndo);
        Assert.IsTrue(session.TryApply(place, out var error), error);
        var id = session.Document.Window.Content!.Children.Single().Element.Id;
        Assert.IsTrue(session.TrySelect([id]));
        Assert.IsTrue(session.TryApply(new DesignEdit.Duplicate([id]), out error), error);
        Assert.HasCount(2, session.Document.Window.Content!.Children);
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.AreEqual(id, session.SelectedIds.Single());
        var surface = window.Surface;
        surface.Measure(new(800, 600));
        surface.Arrange(new(0, 0, 800, 600));
        surface.View = new(2.5, new(-11, 37));
        Assert.IsTrue(surface.TryDocumentToViewport(new(8, 20), out var view));
        Assert.AreEqual(new Point2D(9, 87), view);
        Assert.IsTrue(surface.TryViewportToDocument(view, out var point));
        Assert.AreEqual(new Point2D(8, 20), point);
        var realization = session.Realization;
        Vector2D Delta(bool bypass) => DesignPlacement.Snap(realization, realization.Visuals[root.Id], [],
            new(13, 18, 24, 24), new(default, SnapToAlignment: false), bypass, 2.5, 1.5, new(0, 0, 740, 550)).Delta;
        Assert.AreEqual(new Vector2D(3, -2), Delta(false));
        Assert.AreEqual(default(Vector2D), Delta(true));
        Assert.IsTrue(session.TryUndo(out _));
        window.Close();
    });
}
