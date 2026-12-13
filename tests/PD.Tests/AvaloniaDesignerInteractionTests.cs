using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Rendering;
using PD.Serialization;
using AKey = Avalonia.Input.Key;
using Modifiers = Avalonia.Input.KeyModifiers;

namespace PD.Tests;

[TestClass]
public sealed class AvaloniaDesignerInteractionTests
{
    [TestMethod]
    public Task StudioWelcomeAndAboutShareLogoAndLeaveFormUnchanged() => AvaloniaDesignerTests.Ui(() =>
    {
        using var folder = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: folder.Path);
        window.Show();
        try
        {
            var original = window.Session.Document;
            Assert.AreEqual("MainWindow — PDV Studio", window.Title);
            Assert.IsNotNull(window.Icon);
            var welcome = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Welcome to PDV Studio");
            var panel = welcome.GetVisualAncestors().OfType<DockPanel>().First();
            var logo = panel.Children.OfType<Image>().Single().Source;
            Assert.IsNotNull(logo);
            Click(window, Button(window, "Dismiss"));
            Assert.IsFalse(panel.IsVisible);
            Menu(window, "help.about").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var about = window.OwnedWindows.Single();
            Assert.AreEqual("About PDV Studio", about.Title);
            Assert.AreSame(window.Icon, about.Icon);
            Assert.IsTrue(about.GetVisualDescendants().OfType<Image>().Any(image => image.Source == logo));
            Click(about, Button(about, "Close"));
            Assert.IsEmpty(window.OwnedWindows);
            Assert.AreSame(original, window.Session.Document);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void KeymapsValidateScopesAndPersistAtomicConflictResolutionAndImport()
    {
        using var folder = new ScratchFolder();
        string file = Path.Combine(folder.Path, "keymap.json");
        string exported = Path.Combine(folder.Path, "export.json");
        var first = new DesignerShortcut(ShortcutScope.Global, AKey.F6);
        var second = new DesignerShortcut(ShortcutScope.Global, AKey.F7, Modifiers.Control | Modifiers.Alt);
        var artboard = new DesignerShortcut(ShortcutScope.Artboard, AKey.Delete);
        var graph = new DesignerShortcut(ShortcutScope.Graph, AKey.Delete);
        var map = Open(file);
        Assert.ThrowsExactly<ArgumentException>(() => map.Register("edit", [ShortcutScope.Global], []));
        Assert.ThrowsExactly<FormatException>(() => map.Assign("other", first, reassign: false));
        Assert.AreEqual("edit", map.Resolve(first));
        Assert.AreEqual("edit", map.Resolve(artboard));
        Assert.AreEqual("plot", map.Resolve(graph));
        map.Assign("other", first, reassign: true);
        map.Assign("other", second, reassign: false);
        map.Remove("edit", artboard);
        Assert.IsEmpty(map.Bindings("edit"));
        Assert.HasCount(2, Open(file).Bindings("other"));
        Assert.ThrowsExactly<FormatException>(() => map.Restore("edit", reassign: false));
        map.Export(exported);
        map.Restore("edit", reassign: true);
        Assert.AreEqual("edit", map.Resolve(first));
        Assert.AreEqual("other", map.Resolve(second));
        map.RestoreAll();
        Assert.IsEmpty(map.Bindings("other"));
        map.Import(exported);
        Assert.IsEmpty(map.Bindings("edit"));
        Assert.HasCount(2, map.Bindings("other"));
        File.WriteAllText(exported, File.ReadAllText(exported).Replace("\"F7\"", "\"F6\"")
            .Replace("\"Control, Alt\"", "\"None\"").Replace("\"Alt, Control\"", "\"None\""));
        Assert.ThrowsExactly<FormatException>(() => map.Import(exported));
        Assert.HasCount(2, map.Bindings("other"));
        Assert.IsEmpty(Open(file).Bindings("edit"));

        static AvaloniaDesignerKeymap Open(string path)
        {
            var candidate = new AvaloniaDesignerKeymap(new(path, "ProjectPD.AvaloniaDesignerKeymap"));
            candidate.Register("edit", [ShortcutScope.Global, ShortcutScope.Artboard],
                [new(ShortcutScope.Global, AKey.F6), new(ShortcutScope.Artboard, AKey.Delete)]);
            candidate.Register("other", [ShortcutScope.Global], []);
            candidate.Register("plot", [ShortcutScope.Graph], [new(ShortcutScope.Graph, AKey.Delete)]);
            candidate.Load();
            return candidate;
        }
    }

    [TestMethod]
    public Task ShortcutCaptureUpdatesMenuAndToolbarAndRunsUndoAndRedo() => AvaloniaDesignerTests.Ui(() =>
    {
        using var folder = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: folder.Path);
        window.Show();
        try
        {
            var undoMenu = Menu(window, "edit.undo");
            var undoButton = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "edit.undo"));
            Assert.AreEqual(new KeyGesture(AKey.Z, Modifiers.Control), undoMenu.InputGesture);
            Assert.IsNull(undoMenu.HotKey);
            Menu(window, "preferences.shortcuts").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog = window.OwnedWindows.Single();
            using var frame = dialog.CaptureRenderedFrame();
            var search = dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText?.StartsWith("Search by name") == true);
            search.Text = "edit.undo";
            var capture = dialog.GetVisualDescendants().OfType<ShortcutCaptureBox>().Single();
            Dispatcher.UIThread.RunJobs();
            Click(dialog, capture);
            Press(dialog, AKey.F8, RawInputModifiers.Alt | RawInputModifiers.Shift);
            Assert.AreEqual(new DesignerShortcut(ShortcutScope.Global, AKey.F8, Modifiers.Alt | Modifiers.Shift), capture.Captured,
                $"Scope {capture.Scope?.Invoke()} and focus {dialog.FocusManager?.GetFocusedElement()}");
            var assign = Button(dialog, "Assign shortcut");
            Assert.IsTrue(assign.IsEnabled);
            Click(dialog, assign);
            Assert.HasCount(2, window.Keymap.Bindings("edit.undo"));
            Assert.Contains(new KeyGesture(AKey.F8, Modifiers.Alt | Modifiers.Shift).ToString(), ToolTip.GetTip(undoButton)!.ToString()!);
            dialog.Close();
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.Rename(window.Session.Document.Window.Id, "Renamed"), out string? error), error);
            window.Surface.Focus();
            window.KeyPress(AKey.F8, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.None, "");
            Assert.AreEqual("MainWindow", window.Session.Document.Window.Name);
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.Rename(window.Session.Document.Window.Id, "Held"), out error), error);
            window.KeyPress(AKey.F8, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.None, "");
            Assert.AreEqual("Held", window.Session.Document.Window.Name);
            window.KeyRelease(AKey.F8, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.None, "");
            Press(window, AKey.F8, RawInputModifiers.Alt | RawInputModifiers.Shift);
            Press(window, AKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.AreEqual("Held", window.Session.Document.Window.Name);
            window.Keymap.Remove("edit.undo", new(ShortcutScope.Global, AKey.Z, Modifiers.Control));
            window.RefreshCommandDisplay();
            Assert.AreEqual(new KeyGesture(AKey.F8, Modifiers.Alt | Modifiers.Shift), undoMenu.InputGesture);
            Assert.IsTrue(window.Session.TryUndo(out error), error);
        }
        finally { Close(window); }
    });

    [TestMethod]
    public Task ArtboardTextAndPreviewUseSeparateShortcutContexts() => AvaloniaDesignerTests.Ui(() =>
    {
        using var folder = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: folder.Path);
        window.Show();
        try
        {
            using var toolboxFrame = window.CaptureRenderedFrame();
            var row = window.GetVisualDescendants().OfType<Border>().Single(border => border.Child is TextBlock { Text: "TextBox" });
            row.BringIntoView();
            Assert.IsTrue(row.Focus());
            Press(window, AKey.Enter);
            Guid id = window.Session.Document.Window.Content!.Children.Single().Element.Id;
            window.Surface.Focus();
            // The scoped Delete takes precedence over the same shortcut assigned globally.
            window.Keymap.Assign("edit.duplicate", new(ShortcutScope.Global, AKey.Delete), reassign: false);
            Press(window, AKey.Delete);
            Assert.IsEmpty(window.Session.Document.Window.Content!.Children);
            Press(window, AKey.Z, RawInputModifiers.Control);
            Assert.HasCount(1, window.Session.Document.Window.Content.Children);
            long revision = window.Session.DocumentRevision;
            var search = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == "Find controls");
            search.Text = "find";
            search.SelectAll();
            Assert.IsTrue(search.Focus());
            Press(window, AKey.Delete);
            Assert.AreEqual("", search.Text);
            Press(window, AKey.Z, RawInputModifiers.Control);
            Assert.AreEqual(revision, window.Session.DocumentRevision);

            window.Surface.Focus();
            Press(window, AKey.F5);
            using var frame = window.CaptureRenderedFrame();
            Assert.AreEqual(DesignerMode.Preview, window.Surface.Mode);
            var runtimeText = window.Surface.GetVisualDescendants().OfType<TextBox>().Single();
            runtimeText.Text = "preview only";
            runtimeText.SelectAll();
            Assert.IsTrue(runtimeText.Focus());
            Press(window, AKey.Delete);
            Assert.AreEqual("", runtimeText.Text);
            Press(window, AKey.D, RawInputModifiers.Control);
            Assert.AreEqual(revision, window.Session.DocumentRevision);
            Press(window, AKey.F5);
            Assert.AreEqual(DesignerMode.Design, window.Surface.Mode);
            Assert.IsTrue(window.Session.Realization.Visuals.ContainsKey(id));
        }
        finally { Close(window); }
    });

    [TestMethod]
    public Task PlotDeleteUpdatesItsDraftAndPreservesCurveDefinitionAndDocumentUndo() => AvaloniaDesignerTests.Ui(() =>
    {
        using var folder = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: folder.Path);
        window.Show();
        try
        {
            Place(window, "Button");
            var id = Guid.NewGuid();
            var control = new Point2D(3.125, 2.875);
            var curve = new CatmullRomCurve2D([new(1, 1), control, new(5, 1), new(7, 3)],
                CatmullRomParameterization.Chordal);
            var ink = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new PD.Rendering.SolidBrush(new(90, 100, 110))),
                new StrokeStyle(2));
            var graph = new DesignGraph(new(new(new(0, 10), new(0, 5)), null, null, null, null),
                [new DesignGraphSeries.Parametric("curve", ink, curve)]);
            var resource = new DesignResource(id, "Interpolation", DesignResourceKind.Graph, new DesignLiteral<DesignGraph>(graph));
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.SetResourceEntry(resource), out var error), error);
            long before = window.Session.DocumentRevision;
            _ = window.EditResource(id);
            using var frame = window.CaptureRenderedFrame();
            var editor = window.GetVisualDescendants().OfType<GraphEditor>().Single();
            Assert.IsTrue(editor.TryGraphToLocal(control, out var at));
            Click(window, editor, new(at.X + 10, at.Y));
            Assert.AreSame(curve, ((ParametricGraphSeries)editor.Series[0]).Curve);
            Press(window, AKey.Delete);
            Assert.AreEqual(before, window.Session.DocumentRevision);
            var changed = (CatmullRomCurve2D)((ParametricGraphSeries)editor.Series[0]).Curve;
            Assert.HasCount(3, changed.Points);
            Assert.AreEqual(curve.Parameterization, changed.Parameterization);
            Assert.AreEqual(curve.Points[2], changed.Points[1]);
            Press(window, AKey.Z, RawInputModifiers.Control);
            Assert.AreSame(curve, ((ParametricGraphSeries)editor.Series[0]).Curve);
            Press(window, AKey.Y, RawInputModifiers.Control);
            Assert.AreSame(changed, ((ParametricGraphSeries)editor.Series[0]).Curve);
            Click(window, Button(window, "Apply"));
            Assert.HasCount(1, window.Session.Document.Window.Content!.Children);
            Assert.AreNotEqual(before, window.Session.DocumentRevision);
            window.Surface.Focus();
            Press(window, AKey.Z, RawInputModifiers.Control);
            Assert.AreEqual(resource, window.Session.Document.ResourceLibrary[id]);
        }
        finally { Close(window); }
    });

    [TestMethod]
    public Task TimelineDeleteRemovesASelectedKeyframeAndRetainsTheMinimumTwo() => AvaloniaDesignerTests.Ui(() =>
    {
        using var folder = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: folder.Path);
        window.Show();
        try
        {
            var id = Guid.NewGuid();
            var ink = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new PD.Rendering.SolidBrush(new(90, 100, 110))),
                new StrokeStyle(2));
            var timeline = new DesignTimeline(new(new(new(0, 10), new(0, 5)), null, null, null, null),
                [new DesignTimelineChannel("chan", "Channel", [new("first", new(0, 0)), new("middle", new(5.125, 2.875)),
                    new("last", new(10, 4.25))], [], ink)]);
            var entry = new DesignResource(id, "Keys", DesignResourceKind.Timeline, new DesignLiteral<DesignTimeline>(timeline));
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.SetResourceEntry(entry), out var error), error);
            _ = window.EditResource(id);
            using var frame = window.CaptureRenderedFrame();
            var editor = window.GetVisualDescendants().OfType<TimelineEditor>().Single();
            editor.Selection = new("chan", TimelineSelectionKind.Keyframe, "middle");
            Assert.IsTrue(editor.Focus());
            Press(window, AKey.Delete);
            CollectionAssert.AreEqual(new[] { timeline.Channels[0].Keys[0], timeline.Channels[0].Keys[2] },
                editor.Channels[0].Keys.ToArray());
            editor.Selection = new("chan", TimelineSelectionKind.Keyframe, "last");
            Press(window, AKey.Delete);
            Assert.HasCount(2, editor.Channels[0].Keys);
            Click(window, Button(window, "Apply"));
            Assert.HasCount(2, ((DesignTimeline)window.Session.Document.ResourceLibrary[id].Value.LiteralValue!).Channels[0].Keys);
            Assert.IsTrue(window.Session.TryUndo(out error), error);
            Assert.AreEqual(entry, window.Session.Document.ResourceLibrary[id]);
        }
        finally { Close(window); }
    });

    [TestMethod]
    public Task InterfacePreferencesApplyToExistingControlsWithoutChangingGeneratedSource() => AvaloniaDesignerTests.Ui(() =>
    {
        using var folder = new ScratchFolder();
        var window = new DesignerWindow(settingsDirectory: folder.Path);
        window.Show();
        try
        {
            using var frame = window.CaptureRenderedFrame();
            var toolbar = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "view.preview"));
            var source = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.IsReadOnly && box.Text?.Contains("partial class") == true);
            string? original = source.Text;
            var view = window.Surface.View;
            Menu(window, "preferences.interface").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog = window.OwnedWindows.Single();
            using var preferencesFrame = dialog.CaptureRenderedFrame();
            SetField("Interface scale", 1.25);
            SetField("Interface font size", 18);
            SetField("Toolbar button size", 47);
            Click(dialog, Button(dialog, "Apply"));
            using var updatedFrame = window.CaptureRenderedFrame();
            Assert.IsTrue(toolbar.Bounds.Height >= 47);
            Assert.AreEqual(18, toolbar.FontSize, 1e-9);
            Assert.AreEqual(view, window.Surface.View);
            Assert.AreEqual(original, source.Text);
            var reloaded = DesignerInteractionPreferences.Load(new(Path.Combine(folder.Path, "avalonia-settings.json")));
            Assert.AreEqual(1.25, reloaded.Scale);
            Assert.AreEqual(47, reloaded.ToolbarSize);

            void SetField(string name, double value)
            {
                var field = dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == name);
                field.Text = value.ToString("G", System.Globalization.CultureInfo.CurrentCulture);
            }
        }
        finally { Close(window); }
    });

    [TestMethod]
    [DataRow(.75, 1d)]
    [DataRow(1.25, 1.5)]
    [DataRow(1.5, 2d)]
    public Task FullRowTargetsSplitterAndOffCenterResizeWorkAtIndependentScales(double shellScale, double displayScale) => AvaloniaDesignerTests.Ui(() =>
    {
        using var folder = new ScratchFolder();
        var settings = new SettingsStore(Path.Combine(folder.Path, "avalonia-settings.json"));
        var preferences = DesignerInteractionPreferences.Defaults with
        {
            Scale = shellScale, FontSize = 16, Density = DesignerDensity.Comfortable,
            ToolbarSize = 44, SplitterWidth = 18, ResizeRadius = 14
        };
        preferences.Save(settings);
        Assert.AreEqual(preferences, DesignerInteractionPreferences.Load(new(Path.Combine(folder.Path, "avalonia-settings.json"))));
        var window = new DesignerWindow(settingsDirectory: folder.Path) { Width = 1600, Height = 1040 };
        window.Show();
        window.SetRenderScaling(displayScale);
        try
        {
            var toolbar = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "view.preview"));
            using var frame = window.CaptureRenderedFrame();
            Assert.IsTrue(toolbar.Bounds.Height >= preferences.ToolbarSize, $"Toolbar height {toolbar.Bounds.Height}");
            var id = Place(window, "Button", fromRightEdge: true);
            var splitter = window.GetVisualDescendants().OfType<GridSplitter>().First(split => split.ResizeDirection == GridResizeDirection.Columns);
            Assert.AreEqual(preferences.SplitterWidth, splitter.Bounds.Width, 1e-9);
            var screenPosition = splitter.TranslatePoint(new(2, 90), window)!.Value;
            double widthBefore = ((Grid)splitter.Parent!).ColumnDefinitions[0].ActualWidth;
            Drag(window, screenPosition, screenPosition + new Vector(22 * shellScale, 0));
            Assert.AreEqual(widthBefore + 22, ((Grid)splitter.Parent!).ColumnDefinitions[0].ActualWidth, 2);
            var hierarchy = window.GetVisualDescendants().OfType<TabItem>().Single(tab => Equals(tab.Header, "Hierarchy"));
            Click(window, hierarchy);
            window.UpdateLayout();
            var row = window.GetVisualDescendants().OfType<TreeViewItem>().Single(item => Equals(item.Tag, id));
            var header = row.GetVisualDescendants().OfType<ContentPresenter>().First();
            Assert.IsTrue(window.Session.TrySelect([window.Session.Document.Window.Id]));
            Dispatcher.UIThread.RunJobs();
            Click(window, header, new(header.Bounds.Width - 5, header.Bounds.Height / 2));
            CollectionAssert.AreEqual(new[] { id }, window.Session.SelectedIds.ToArray());

            window.Surface.View = new DesignerView(1.25, new Vector2D(5, 5));
            window.Surface.Options = window.Surface.Options with { SnapToGrid = false };
            var visual = window.Session.Realization.Visuals[id];
            double width = visual.Bounds.Width;
            Assert.IsTrue(window.Session.Realization.TryConvertPoint(visual, null, new(width, visual.Bounds.Height / 2), out var end));
            Assert.IsTrue(window.Surface.TryDocumentToViewport(end, out var handle));
            var handlePoint = window.Surface.TranslatePoint(new(handle.X, handle.Y), window)!.Value;
            var nextPoint = window.Surface.TranslatePoint(new(handle.X + 25, handle.Y), window)!.Value;
            Assert.AreEqual(25, nextPoint.X - handlePoint.X, 1.5, "Artboard zoom is independent of interface scale.");
            var start = handlePoint + new Vector(10, 0);
            Drag(window, start, start + new Vector(25, 0));
            var model = window.Session.Realization.Model.Get(id).Element;
            var resized = (DesignLiteral<double?>)model.Properties[BuiltInDesignControls.Width];
            Assert.AreEqual(width + 20, resized.Value!.Value, 1.5);
            Dispatcher.UIThread.RunJobs();
            var check = window.GetVisualDescendants().OfType<CheckBox>().Single(item => item.Content is TextBlock { Text: "Is enabled" });
            check.BringIntoView();
            var label = (TextBlock)check.Content!;
            Click(window, label);
            Assert.IsFalse(window.Session.Realization.Visuals[id].IsEnabled, "Clicking the label toggles the Inspector checkbox.");
            Click(window, toolbar, new(3, toolbar.Bounds.Height / 2));
            Assert.AreEqual(DesignerMode.Preview, window.Surface.Mode);
        }
        finally { Close(window); }
    });

    private static Guid Place(DesignerWindow window, string name, bool fromRightEdge = false)
    {
        using var frame = window.CaptureRenderedFrame();
        var row = window.GetVisualDescendants().OfType<Border>().First(border => border.Child is TextBlock text && text.Text == name);
        row.BringIntoView();
        window.UpdateLayout();
        var from = row.TranslatePoint(new(fromRightEdge ? row.Bounds.Width - 4 : 20, row.Bounds.Height / 2), window)!.Value;
        var to = window.Surface.TranslatePoint(new(100, 80), window)!.Value;
        var hit = window.InputHitTest(from);
        window.MouseDown(from, MouseButton.Left);
        Assert.IsTrue(window.Surface.HasActiveGesture,
            $"Hit {(hit is Visual v ? string.Join("/", v.GetSelfAndVisualAncestors().Select(item => item.GetType().Name)) : hit)}. Point {from}.");
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        window.UpdateLayout();
        var children = window.Session.Document.Window.Content!.Children;
        Assert.HasCount(1, children, $"Toolbox at {row.Bounds} dragged from {from} to {to}: {window.Surface.LastInteractionError}. Hit {hit}");
        return children[0].Element.Id;
    }

    private static void Press(Window window, AKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, "");
        window.KeyRelease(key, modifiers, PhysicalKey.None, "");
    }

    private static MenuItem Menu(DesignerWindow window, string id)
    {
        var menu = window.GetVisualDescendants().OfType<Menu>().Single();
        return menu.Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>()).Single(item => Equals(item.Tag, id));
    }

    private static Button Button(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));

    private static void Click(Window window, Control target, Point? at = null)
    {
        window.UpdateLayout();
        var point = target.TranslatePoint(at ?? new(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static void Drag(Window window, Point start, Point end)
    {
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        window.UpdateLayout();
    }

    private static void Close(DesignerWindow window)
    {
        foreach (var dialog in window.OwnedWindows.ToArray()) { dialog.Close(); }
        window.Surface.TrySetMode(DesignerMode.Design, out _);
        while (window.Session.CanUndo && window.Session.TryUndo(out _)) { }
        window.Close();
    }
}

internal sealed class ScratchFolder : IDisposable
{
    internal string Path { get; } = Directory.CreateTempSubdirectory("PD-Designer-").FullName;
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
