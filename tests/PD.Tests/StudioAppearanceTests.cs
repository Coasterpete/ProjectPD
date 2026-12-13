using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Designer.App;
using PD.Rendering;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
public sealed class StudioAppearanceTests
{
    private static IEnumerable<T> Find<T>(Visual root) => root.GetVisualDescendants().OfType<T>();
    private static TextBox Field(Window dialog, string key) => Find<TextBox>(dialog).Single(b => Equals(b.Tag, key));
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Expect(string hex, IBrush? brush) =>
        Assert.AreEqual(Color.Parse(hex), (brush as ISolidColorBrush)?.Color, hex);

    private static Window Appearance(DesignerWindow window)
    {
        _ = window.Preferences("Appearance");
        var dialog = window.OwnedWindows.Single();
        using var frame = dialog.CaptureRenderedFrame();
        return dialog;
    }

    private static void Close(DesignerWindow shell)
    {
        foreach (var child in shell.OwnedWindows.ToArray()) { child.Close(); }
        Dispatcher.UIThread.RunJobs();
        shell.Close();
    }

    [TestMethod]
    public Task LiveColorsReachEditorPaintAndControlsWithoutChangingAuthoredValues() => Ui(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        var shell = new DesignerWindow(settingsDirectory: folder.FullName);
        try
        {
            var button = Element("pd.text-box", "entry");
            shell.Install(Form("ColorForm", button));
            shell.Show();
            using var frame = shell.CaptureRenderedFrame();
            var authored = (TextBox)shell.Session.Realization.Visuals[button.Id];
            var background = authored.Background;
            var document = shell.Session.Document;
            var code = Find<TextBox>(shell).Single(b => b.IsReadOnly && b.Text?.Contains("partial class") == true);
            string? generated = code.Text;
            var dialog = Appearance(shell);
            var inputs = new Dictionary<string, string>
            {
                ["GraphBackground"] = "#123456", ["TimelineBackground"] = "#254261", ["VectorBackground"] = "#335566",
                ["FunctionBackground"] = "#654321", ["CodeBackground"] = "#443322", ["DialogBackground"] = "#263749",
                ["Text"] = "#D1D2D3", ["MutedText"] = "#919293", ["Field"] = "#152535", ["Outline"] = "#587898",
                ["AxisLabels"] = "#AABBCC", ["TickMarks"] = "#778899", ["Artboard"] = "#404142"
            };
            foreach (var (key, text) in inputs) { Field(dialog, key).Text = text; }
            Dispatcher.UIThread.RunJobs();
            using var preview = dialog.CaptureRenderedFrame();
            var graph = Find<GraphEditor>(dialog).Single();
            var timeline = Find<TimelineEditor>(dialog).Single();
            Expect("#123456", graph.Background);
            Expect("#254261", timeline.Background);
            Expect("#654321", Find<FunctionPreview>(dialog).Single().GetValue(FunctionPreview.PlotBackgroundProperty));
            Expect("#443322", code.Background);
            Expect("#263749", dialog.Background);
            Expect("#D1D2D3", Field(dialog, "Field").Foreground);
            Expect("#919293", Find<TextBlock>(dialog).First(b => b.Classes.Contains("secondary")).Foreground);
            Expect("#152535", Field(dialog, "Field").Background);
            Expect("#587898", Field(dialog, "Field").BorderBrush);
            foreach (var plot in new PdControl[] { graph, timeline })
            {
                var commands = plot.RecordContent(new Size(500, 220)).Commands.ToArray();
                Assert.IsTrue(commands.OfType<DrawingCommand.TextDraw>().Any(t => t.Brush is PD.Rendering.SolidBrush { Color: var c } &&
                    c == new ColorRgba32(170, 187, 204)));
                Assert.IsTrue(commands.OfType<DrawingCommand.Line>().Any(l => l.Brush is PD.Rendering.SolidBrush { Color: var c } &&
                    c == new ColorRgba32(119, 136, 153)));
            }
            var artboard = Find<PdControl>(shell.Surface).First();
            ColorRgba32 Board() => ((PD.Rendering.SolidBrush)((DrawingCommand.Rectangle)artboard.RecordContent(new(740, 550)).Commands[0]).Brush).Color;
            Assert.AreEqual(new ColorRgba32(64, 65, 66), Board());
            Assert.AreEqual(background, authored.Background);
            Click(Find<Button>(dialog).Single(b => Equals(b.Content, "Apply")));
            Dispatcher.UIThread.RunJobs();
            Assert.IsTrue(shell.Surface.TrySetMode(DesignerMode.Preview, out var error), error);
            Assert.AreEqual(shell.Surface.Options.Background, Board());
            Assert.IsTrue(shell.Surface.TrySetMode(DesignerMode.Design, out error), error);
            Assert.AreEqual(new ColorRgba32(64, 65, 66), Board());
            Assert.AreSame(document, shell.Session.Document);
            Assert.IsFalse(shell.Session.CanUndo);
            Assert.AreEqual(generated, code.Text);
        }
        finally { Close(shell); folder.Delete(true); }
    });

    [TestMethod]
    public Task PickerPreviewsBeforeAcceptanceAndRevertsDismissal() => Ui(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        var shell = new DesignerWindow(settingsDirectory: folder.FullName);
        try
        {
            shell.Show();
            var dialog = Appearance(shell);
            var button = Find<Button>(dialog).Single(b => AutomationProperties.GetName(b) == "Choose color for Window");
            var flyout = (Flyout)button.Flyout!;
            var original = shell.Background;
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var panel = (StackPanel)flyout.Content!;
            Assert.IsTrue(panel.IsAttachedToVisualTree());
            var red = panel.Children.OfType<Slider>().First();
            red.Value = 126;
            Expect("#7E1B26", shell.Background);
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
            Assert.AreEqual(original!.ToString(), shell.Background!.ToString());
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            panel = (StackPanel)flyout.Content!;
            panel.Children.OfType<Slider>().First().Value = 77;
            Click(panel.Children.OfType<Button>().Single());
            Dispatcher.UIThread.RunJobs();
            Expect("#4D1B26", shell.Background);
            Click(Find<Button>(dialog).Single(b => Equals(b.Content, "Cancel")));
            Dispatcher.UIThread.RunJobs();
            Assert.AreEqual(original.ToString(), shell.Background!.ToString());
        }
        finally { Close(shell); folder.Delete(true); }
    });

    [TestMethod]
    [DataRow("pd.graph-editor", "GraphBackground")]
    [DataRow("pd.timeline-editor", "TimelineBackground")]
    [DataRow("pd.vector-view", "VectorBackground")]
    public Task DockedDraftUsesIndependentPaintAndCancelsLiveChanges(string type, string key) => Ui(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        var shell = new DesignerWindow(settingsDirectory: folder.FullName);
        try
        {
            var element = Element(type, "editor");
            shell.Install(Form("EditorColors", element));
            shell.Session.TrySelect([element.Id]);
            shell.Refresh();
            shell.Show();
            using var frame = shell.CaptureRenderedFrame();
            var dialog = Appearance(shell);
            Field(dialog, key).Text = "#234452";
            Click(Find<Button>(dialog).Single(b => Equals(b.Content, "Apply")));
            Dispatcher.UIThread.RunJobs();
            Click(Find<Button>(shell).Single(b => Equals(b.Tag, "resource.newPlot")));
            Dispatcher.UIThread.RunJobs();
            var draft = Find<PdControl>(shell).Single(c => c.IsEffectivelyVisible && c is GraphEditor or TimelineEditor or VectorView);
            Expect("#234452", draft.Background);
            var document = shell.Session.Document;
            dialog = Appearance(shell);
            Field(dialog, key).Text = "#503014";
            Expect("#503014", draft.Background);
            Click(Find<Button>(dialog).Single(b => Equals(b.Content, "Cancel")));
            Dispatcher.UIThread.RunJobs();
            Expect("#234452", draft.Background);
            Assert.AreSame(document, shell.Session.Document);
            Click(Find<Button>(shell).Single(b => Equals(b.Tag, "resource.cancelDraft")));
            Dispatcher.UIThread.RunJobs();
            Assert.IsTrue(shell.Session.TryUndo(out _));
        }
        finally
        {
            foreach (var child in shell.OwnedWindows.ToArray()) { child.Close(); }
            var cancel = Find<Button>(shell).FirstOrDefault(b => Equals(b.Tag, "resource.cancelDraft"));
            if (cancel != null) { Click(cancel); }
            while (shell.Session.CanUndo && shell.Session.TryUndo(out _)) { }
            Close(shell);
            folder.Delete(true);
        }
    });

    [TestMethod]
    public Task MutedPresetAndIndividualResetsPersistAndThemeNewDialogs() => Ui(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        var shell = new DesignerWindow(settingsDirectory: folder.FullName);
        try
        {
            shell.Show();
            var dialog = Appearance(shell);
            Find<ComboBox>(dialog).Single(b => AutomationProperties.GetName(b) == "Studio theme").SelectedItem = ShellTheme.MutedDark;
            var graph = Find<GraphEditor>(dialog).Single();
            var muted = graph.Background;
            Field(dialog, "GraphBackground").Text = "#AB0021";
            Field(dialog, "DialogBackground").Text = "#374044";
            Field(dialog, "FunctionBackground").Text = "#102431";
            Expect("#AB0021", graph.Background);
            Click(Find<Button>(dialog).Single(b => AutomationProperties.GetName(b) == "Reset Graph Editor background"));
            Assert.AreEqual(muted!.ToString(), graph.Background!.ToString());
            Expect("#374044", dialog.Background);
            Click(Find<Button>(dialog).Single(b => Equals(b.Content, "Apply")));
            Dispatcher.UIThread.RunJobs();
            Close(shell);
            shell = new DesignerWindow(settingsDirectory: folder.FullName);
            shell.Show();
            using var frame = shell.CaptureRenderedFrame();
            Expect("#25292F", shell.Background);
            var menu = Find<Menu>(shell).Single();
            var library = menu.Items.OfType<MenuItem>().SelectMany(i => i.Items.OfType<MenuItem>())
                .Single(i => Equals(i.Tag, "resource.functionLibrary"));
            library.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var picker = shell.OwnedWindows.Single();
            using var libraryFrame = picker.CaptureRenderedFrame();
            Expect("#374044", picker.Background);
            Assert.AreEqual(shell.RequestedThemeVariant, picker.RequestedThemeVariant);
            var plots = Find<FunctionPreview>(picker).ToArray();
            Assert.IsTrue(plots.Length > 0);
            foreach (var plot in plots) { Expect("#102431", plot.GetValue(FunctionPreview.PlotBackgroundProperty)); }
        }
        finally { Close(shell); folder.Delete(true); }
    });
}
