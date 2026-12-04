using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Serialization;

namespace PD.Tests;

[TestClass]
public sealed class M7DesignerTests
{
    [TestMethod]
    public void BundledDesignerTypographyPreservesFontPreferencesAndAuthoredTypography()
    {
        var appearance = new DesignerAppearance();
        var service = new DesignerAppearanceService(appearance, null);
        var settings = new WorkspacePreferences();
        service.Prepare(settings, null);

        Assert.AreEqual("Overpass Mono", service.Text.DefaultFormat.Font.Family);
        Assert.AreEqual("Overpass Mono", service.Code.Font.Family);
        Assert.AreEqual(400, service.Code.Font.Style.Weight);
        Assert.IsTrue(service.Theme.Resources.TryGet(ReferenceControlThemes.Heading, out var heading));
        Assert.IsNotNull(heading);
        Assert.AreEqual("Overpass Mono", heading.Font.Family);
        Assert.AreEqual(700, heading.Font.Style.Weight);
        CollectionAssert.AreEqual(new[] { "Noto Sans" }, service.Text.DefaultFormat.FallbackFamilies.ToArray());
        Assert.IsNotNull(service.Text.Fonts.MatchFace("Noto Sans", new()));
        CollectionAssert.IsSubsetOf(new[] { 300, 400, 500, 600, 700 },
            service.Text.Fonts.GetStyles("Overpass Mono").Select(style => style.Weight).ToArray());

        var theme = new ShellTheme("Custom", "Light");
        theme.Set("Heading", new ShellFont("Overpass Mono", 16, 600));
        service.Prepare(settings with { InterfaceFont = new("Noto Sans", 14), CodeFont = new("Noto Sans", 15) }, null, theme);
        Assert.AreEqual("Noto Sans", service.Text.DefaultFormat.Font.Family);
        Assert.AreEqual(14d, service.Text.DefaultFormat.Font.Size);
        Assert.AreEqual("Noto Sans", service.Code.Font.Family);
        Assert.AreEqual(15d, service.Code.Font.Size);
        Assert.IsTrue(service.Theme.Resources.TryGet(ReferenceControlThemes.Heading, out heading));
        Assert.IsNotNull(heading);
        Assert.AreEqual("Overpass Mono", heading.Font.Family);
        Assert.AreEqual(600, heading.Font.Style.Weight);

        service.Prepare(settings with { HeadingFont = new("Noto Sans", 17, 700) }, null, theme);
        Assert.IsTrue(service.Theme.Resources.TryGet(ReferenceControlThemes.Heading, out heading));
        Assert.IsNotNull(heading);
        Assert.AreEqual("Noto Sans", heading.Font.Family);
        Assert.AreEqual(17d, heading.Font.Size);
        Assert.AreEqual("Noto Sans", appearance.Text.DefaultFormat.Font.Family);
        Assert.AreEqual(13d, appearance.Text.DefaultFormat.Font.Size);
    }

    [TestMethod]
    public void SharedRegionPlotsHaveContentInTheArtboard()
    {
        var regions = new SharedRegionModel([new("start", 0), new("end", 1)],
            [new("level", "Level", [PiecewiseScalarFunction.FromKeyframes([new(0, 0), new(1, 1)])], [])]);
        var graph = new GraphEditor();
        var timeline = new TimelineEditor();
        Assert.IsNotNull(DesignerSurface.EmptyContentHint(graph));
        Assert.IsNotNull(DesignerSurface.EmptyContentHint(timeline));
        graph.SharedRegions = timeline.SharedRegions = regions;
        Assert.IsNull(DesignerSurface.EmptyContentHint(graph));
        Assert.IsNull(DesignerSurface.EmptyContentHint(timeline));
    }

    [TestMethod]
    public void RulerLabelsRespectMeasuredInkAtTwoHundredPercent()
    {
        var dispatcher = new M6AuthoringTests.QueueDispatcher();
        using var workspace = new DesignerWorkspace(dispatcher, new DesignerAppearance());
        using var tree = new VisualTree(dispatcher) { Root = workspace.Root };
        var adornments = new DesignerAdornments();
        workspace.Surface.SetAdornments(adornments, null);
        workspace.Root.ContentScale = workspace.Surface.InterfaceScale = 2;
        workspace.Surface.ShowRulers = true;
        _ = tree.Update(new(1920, 1080));
        workspace.Surface.CenterView(.6);

        var view = workspace.Surface.View;
        var labels = tree.Update(new(1920, 1080)).Commands.Commands.ToArray().OfType<DrawingCommand.TextDraw>()
            .Where(draw => ReferenceEquals(draw.Brush, adornments.RulerText) &&
                Math.Abs(draw.Origin.Y + draw.Layout.Measurement.InkBounds.Y - view.Pan.Y - 1) < 1e-9)
            .ToArray();

        Assert.IsGreaterThan(2, labels.Length);
        double previousRight = view.Pan.X - 3;
        foreach (var label in labels)
        {
            var ink = label.Layout.Measurement.InkBounds;
            Assert.IsGreaterThanOrEqualTo(previousRight + 3 - 1e-9, label.Origin.X + ink.X);
            previousRight = label.Origin.X + ink.Right;
        }
        Assert.IsLessThanOrEqualTo(view.Pan.X + 740 * .6 / 2 + 1e-9, previousRight);
    }

    [TestMethod]
    public void ConcurrentSettingsSavesMergeLocalEditsAndPreserveUnknownAndNewerEntries()
    {
        using var work = new TemporarySettings();
        File.WriteAllText(work.Path, """
            {"format":"ProjectPD.DesignerSettings","version":1,"entries":{"Unknown":{"future":[1,true]},"untouched":5},"header":"future"}
            """);
        var first = new SettingsStore(work.Path);
        var second = new SettingsStore(work.Path);
        var left = new SettingDefinition<double>("left", "Test", "Left", "", 0, double.IsFinite);
        var right = new SettingDefinition<int>("right", "Test", "Right", "", 0, value => value >= 0);
        first.Set(left, -0d);
        second.Set(right, 39);
        Parallel.Invoke(first.Save, second.Save);
        var merged = new SettingsStore(work.Path);
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(-0d), BitConverter.DoubleToInt64Bits(merged.Get(left)));
        Assert.AreEqual(39, merged.Get(right));
        var root = JsonNode.Parse(File.ReadAllText(work.Path))!.AsObject();
        Assert.IsTrue(root["entries"]!["Unknown"]!["future"]![1]!.GetValue<bool>());
        Assert.AreEqual("future", root["header"]!.GetValue<string>());
        root["version"] = 9;
        string newer = root.ToJsonString();
        File.WriteAllText(work.Path, newer);
        first.Set(left, 6);
        first.Save();
        Assert.IsTrue(first.ReadOnly);
        Assert.AreEqual(newer, File.ReadAllText(work.Path));
        var future = new SettingsStore(work.Path);
        Assert.IsTrue(future.ReadOnly);
        Assert.AreEqual(39, future.Get(right));
    }

    [TestMethod]
    public void SettingsRecoverBackupAndValidateEntriesIndependently()
    {
        using var work = new TemporarySettings();
        var store = new SettingsStore(work.Path);
        store.Put("GridSpacing", JsonValue.Create("invalid"));
        store.Put("InterfaceScale", JsonValue.Create(1.5));
        store.Save();
        store.Put("LayoutOverlays", JsonValue.Create(false));
        store.Save();
        File.WriteAllText(work.Path, "{broken");
        var settings = new DesignerSettings(work.Path);
        var restored = settings.Load(System.IO.Path.Combine(work.Directory, "workspace.json"));
        Assert.AreEqual(8d, restored.GridSpacing);
        Assert.AreEqual(1.5, restored.InterfaceScale);
        Assert.IsTrue(restored.LayoutOverlays);
        Assert.IsTrue(settings.Store.Diagnostics.Any(message => message.Contains("Invalid Designer setting: GridSpacing")));
        Assert.IsTrue(System.IO.Directory.EnumerateFiles(work.Directory, "settings.corrupt-*.json").Any());
    }

    [TestMethod]
    public void SettingsMigrateLegacyWithoutRewritingSourceAndAvoidUnchangedWrites()
    {
        using var work = new TemporarySettings();
        string legacy = System.IO.Path.Combine(work.Directory, "workspace.json");
        new WorkspacePreferences(Dark: false, GridSpacing: 13).Write(legacy);
        byte[] original = File.ReadAllBytes(legacy);
        var settings = new DesignerSettings(work.Path);
        var migrated = settings.Load(legacy);
        Assert.IsFalse(migrated.Dark);
        Assert.AreEqual(13d, migrated.GridSpacing);
        Assert.AreEqual(13d, migrated.SnapY ?? migrated.GridSpacing);
        settings.Save(migrated);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(legacy));
        var reloaded = new DesignerSettings(work.Path);
        var values = reloaded.Load(legacy);
        DateTime unchanged = File.GetLastWriteTimeUtc(work.Path);
        reloaded.Save(values);
        Assert.AreEqual(unchanged, File.GetLastWriteTimeUtc(work.Path));
        Assert.IsFalse(File.Exists(work.Path + ".bak"));
    }

    [TestMethod]
    public void KeymapRejectsReservedAndConflictingGesturesAndSupportsPhysicalKeys()
    {
        var keymap = new DesignerKeymap(null);
        keymap.Register("save", [new("Ctrl+S", DesignerCommandContext.Global)]);
        keymap.Register("custom", []);
        Assert.ThrowsExactly<FormatException>(() => keymap.Replace("custom", [new("Alt+F", DesignerCommandContext.Global)]));
        Assert.ThrowsExactly<FormatException>(() => keymap.Replace("custom", [new("Ctrl+S", DesignerCommandContext.Global)]));
        keymap.Replace("custom", [new("Ctrl+S", DesignerCommandContext.Artboard, ShortcutKeyKind.Physical)]);
        Assert.IsTrue(keymap.Matches("custom", DesignerCommandContext.Artboard,
            new(Key.X, Key.S, KeyModifiers.Control | KeyModifiers.NumLock, 1, false)));
        Assert.IsFalse(keymap.Matches("custom", DesignerCommandContext.Hierarchy,
            new(Key.X, Key.S, KeyModifiers.Control, 1, false)));
        Assert.IsFalse(keymap.Matches("custom", DesignerCommandContext.Artboard,
            new(Key.X, Key.S, KeyModifiers.Control | KeyModifiers.Alt, 1, false)));
    }

    [TestMethod]
    public void DesignerThemeSharesGradientsAndKeepsUnknownTokens()
    {
        var theme = ShellTheme.Parse(System.Text.Encoding.UTF8.GetBytes("""
            {"format":"ProjectPD.DesignerTheme","version":1,"name":"Test","base":"Dark","tokens":{"FutureToken":{"data":3}}}
            """));
        var brush = new LinearGradientBrush(new(0, 0), new(19.25, 6.125),
            [new(0, new(84, 124, 255)), new(1, new(32, 66, 160, 230))]);
        theme.Set("Workspace", brush);
        var clone = ShellTheme.Parse(theme.Bytes());
        var notices = new List<string>();
        var actual = (LinearGradientBrush)clone.Get("Workspace", notices)!;
        Assert.AreEqual(brush.Start, actual.Start);
        Assert.AreEqual(brush.End, actual.End);
        CollectionAssert.AreEqual(brush.Stops.ToArray(), actual.Stops.ToArray());
        Assert.IsEmpty(notices);
        Assert.AreEqual(3, JsonNode.Parse(clone.Bytes())!["tokens"]!["FutureToken"]!["data"]!.GetValue<int>());
    }

    [TestMethod]
    public void FailedCutKeepsDocumentAndPastePublishesOnceWithFreshIdentity()
    {
        var queue = new M6AuthoringTests.QueueDispatcher();
        using var workspace = new DesignerWorkspace(queue, new DesignerAppearance());
        var clipboard = new TestClipboard { Fail = true };
        workspace.Root.Clipboard = clipboard;
        var session = workspace.Session;
        var root = session.Document.Window.Content!;
        Assert.IsTrue(session.TryApply(new DesignEdit.Place("pd.button", new(root.Id, "children", 0),
            BuiltInDesignControls.Values((BuiltInDesignControls.Left, new DesignLiteral<double>(19))), false), out var error), error);
        Guid original = session.SelectedIds[0];
        var before = session.Document;
        long revision = session.DocumentRevision;
        Call(workspace, "CopyElements", true);
        Assert.AreSame(before, session.Document);
        Assert.AreEqual(revision, session.DocumentRevision);

        clipboard.Fail = false;
        Call(workspace, "CopyElements", false);
        Assert.IsTrue(clipboard.Text!.Contains("ProjectPD.DesignerClipboard", StringComparison.Ordinal));
        Call(workspace, "PasteElements", false, false);
        Assert.AreEqual(revision + 1, session.DocumentRevision);
        Assert.AreNotEqual(original, session.SelectedIds[0]);
        Assert.AreEqual(35d, ((DesignLiteral<double>)session.Document.Window.Content!.Children[1].Element
            .Properties[BuiltInDesignControls.Left]).Value);
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.AreSame(before, session.Document);

        Call(workspace, "CopyElements", true);
        Assert.IsEmpty(session.Document.Window.Content!.Children);
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.AreSame(before, session.Document);
        clipboard.Text = """{"format":"ProjectPD.DesignerClipboard","version":9}""";
        Call(workspace, "PasteElements", false, false);
        Assert.AreSame(before, session.Document);
    }

    [TestMethod]
    public void ShellScaleChangesControlsWhileArtboardKeepsTrueOneHundredPercent()
    {
        var queue = new M6AuthoringTests.QueueDispatcher();
        using var workspace = new DesignerWorkspace(queue, new DesignerAppearance());
        using var tree = new VisualTree(queue) { Root = workspace.Root };
        foreach (double scale in new[] { 1d, 1.5, 2d })
        {
            workspace.Root.ContentScale = scale;
            workspace.Surface.InterfaceScale = scale;
            workspace.Surface.CenterView(1);
            var snapshot = tree.Update(new(1440, 900));
            Assert.IsTrue(snapshot.TryGetPlacement(workspace.Root.Content!, out var shell));
            Assert.AreEqual(scale, shell.LocalToViewport.M11);
            Assert.IsTrue(snapshot.TryGetPlacement(workspace.Surface, out var artboardSurface));
            Assert.AreEqual(scale, artboardSurface.LocalToViewport.M11);
            var grid = snapshot.Commands.Commands.ToArray().OfType<DrawingCommand.GridDraw>();
            Assert.IsTrue(grid.Any(item => item.Viewport.Width == 740));
            Assert.AreEqual(1 / scale, workspace.Surface.Children.OfType<LayoutElement>().First()
                .LocalTransform.M11, 1e-14);
        }
    }

    [TestMethod]
    public void VisibleGridSnapUsesTranslatedOriginAndIndependentAxisSteps()
    {
        var dispatcher = new M6AuthoringTests.QueueDispatcher();
        using var workspace = new DesignerWorkspace(dispatcher, new DesignerAppearance());
        var design = workspace.Session.Realization;
        var canvas = design.Visuals[workspace.Session.Document.Window.Content!.Id];
        var options = workspace.Surface.Options;
        var grid = GridAppearance.Artboard with
        {
            HorizontalSpacing = 24, VerticalSpacing = 30, HorizontalSubdivisions = 4, VerticalSubdivisions = 3,
            Origin = new(5, -6), Offset = new(2, .5)
        };
        var visible = DesignPlacement.Lattice(design, canvas, options, new(MatchVisibleGrid: true), grid, default);
        Assert.AreEqual(new Vector2D(6, 10), visible.Step);
        Assert.AreEqual(new Point2D(7, -5.5), visible.Origin);
        var independent = DesignPlacement.Lattice(design, canvas, options, new(13, new(1, 2)), grid, default);
        Assert.AreEqual(new Vector2D(8, 13), independent.Step);
        Assert.AreEqual(new Point2D(1, 2), independent.Origin);
    }

    [TestMethod]
    public void DesignerPlotWheelCanZoomSingleAxesAndPanWhileRuntimeKeepsDefault()
    {
        var queue = new M6AuthoringTests.QueueDispatcher();
        var initial = new PlotViewport(new(0, 12), new(-4, 8));
        var graph = new GraphEditor { Viewport = initial };
        var root = new ControlRoot { Content = graph };
        using var tree = new VisualTree(queue) { Root = root };
        using var input = new InputManager(tree);
        var peer = new InputFixture.TestPeer();
        input.Bind(peer);
        graph.Navigation = new(AxisModifiers: true);
        Wheel(KeyModifiers.Control, 0, 1);
        Assert.IsLessThan(Span(initial.Horizontal), Span(graph.Viewport.Horizontal));
        Assert.AreEqual(initial.Vertical, graph.Viewport.Vertical);
        graph.Viewport = initial;
        Wheel(KeyModifiers.Control | KeyModifiers.Shift, 0, 1);
        Assert.AreEqual(initial.Horizontal, graph.Viewport.Horizontal);
        Assert.IsLessThan(Span(initial.Vertical), Span(graph.Viewport.Vertical));
        graph.Viewport = initial;
        Wheel(KeyModifiers.None, 1, 0);
        Assert.AreEqual(Span(initial.Horizontal), Span(graph.Viewport.Horizontal));
        Assert.AreNotEqual(initial.Horizontal.Minimum, graph.Viewport.Horizontal.Minimum);
        Assert.AreEqual(initial.Vertical, graph.Viewport.Vertical);
        graph.Viewport = initial;
        graph.Navigation = new();
        Wheel(KeyModifiers.Control, 0, 1);
        Assert.IsLessThan(Span(initial.Horizontal), Span(graph.Viewport.Horizontal));
        Assert.IsLessThan(Span(initial.Vertical), Span(graph.Viewport.Vertical));

        static double Span(ParameterInterval axis) => axis.Maximum - axis.Minimum;

        void Wheel(KeyModifiers modifiers, double x, double y)
        {
            input.SetPresented(peer, tree.Update(new(500, 360)));
            input.ReceivePointer(peer, new(new(InputFixture.Mouse, PointerDeviceKind.Mouse, 240, 165,
                PointerButtons.None, modifiers, true), PointerPacketKind.Wheel, WheelDeltaX: x, WheelDeltaY: y));
        }
    }

    private static void Call(DesignerWorkspace workspace, string name, params object[] args) =>
        typeof(DesignerWorkspace).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(workspace, args);

    private sealed class TestClipboard : ITextClipboard
    {
        internal bool Fail { get; set; }
        internal string? Text { get; set; }
        public bool TryReadText([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? text) => (text = Text) is not null;
        public bool TryWriteText(string text)
        {
            if (Fail) { return false; }
            Text = text;
            return true;
        }
    }

    private sealed class TemporarySettings : IDisposable
    {
        internal string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("ProjectPD-M7-").FullName;
        internal string Path => System.IO.Path.Combine(Directory, "settings.json");
        public void Dispose()
        {
            foreach (string file in System.IO.Directory.EnumerateFiles(Directory)) { File.Delete(file); }
            System.IO.Directory.Delete(Directory);
        }
    }
}
