using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Tests;

[TestClass]
public sealed class M6ApplicationTests
{
    [TestMethod]
    public void BindingPreservesLocalBitsAndDeliversOneCoercedSourceWrite()
    {
        var dispatcher = new QueueDispatcher();
        using var tree = new VisualTree(dispatcher);
        var slider = new Slider { Value = 7 };
        var model = new Model { Position = 3 };
        var source = BindingSource<double>.From(model, nameof(Model.Position), item => item.Position, (item, value) =>
        {
            item.Writes++;
            item.Position = Math.Min(25, value);
            return true;
        });
        using var binding = slider.Bind(RangeControl.ValueProperty, source, dispatcher,
            new BindingOptions<double>(BindingMode.TwoWay, BindingUpdateTrigger.Explicit));
        Assert.AreEqual(7d, slider.Value);
        tree.Root = slider;
        Assert.AreEqual(3d, slider.Value);
        slider.Value = 9;
        Assert.AreEqual(3d, slider.Value);
        Assert.AreEqual(9d, slider.InspectValue(RangeControl.ValueProperty).Local.Value);
        Assert.AreEqual(BindingUpdateResult.Pending, slider.EditValue(RangeControl.ValueProperty, 80, BindingEditStage.Commit, out _));
        Assert.AreEqual(0, model.Writes);
        Assert.AreEqual(BindingUpdateResult.Applied, binding.UpdateSource());
        Assert.AreEqual(1, model.Writes);
        Assert.AreEqual(25d, slider.Value);
        Assert.AreEqual(BindingUpdateResult.Rejected,
            slider.EditValue(RangeControl.ValueProperty, double.NaN, BindingEditStage.Commit, out _));
        Assert.AreEqual(1, model.Writes);
        model.Position = -0d;
        dispatcher.Drain();
        Assert.AreEqual(long.MinValue, BitConverter.DoubleToInt64Bits(slider.Value));
        binding.Dispose();
        Assert.AreEqual(9d, slider.Value);
        Assert.AreEqual(0, model.Listeners);
    }

    [TestMethod]
    public void NullFallbackReplacementAndWorkerNotificationsUseDispatcher()
    {
        var dispatcher = new QueueDispatcher();
        using var tree = new VisualTree(dispatcher);
        var control = new Button { AccessibleName = "Local" };
        tree.Root = control;
        var outer = new Model();
        var inner = new Model();
        var source = BindingSource<Model?>.From(outer, nameof(Model.Child), value => value.Child)
            .Select(nameof(Model.Name), value => value!.Name);
        using var binding = control.Bind(Control.AccessibleNameProperty, source, dispatcher,
            new BindingOptions<string?> { HasFallbackValue = true, FallbackValue = "Unavailable",
                HasNullValue = true, NullValue = "Null" });
        Assert.AreEqual("Unavailable", control.AccessibleName);
        outer.Child = inner;
        dispatcher.Drain();
        Assert.AreEqual("Null", control.AccessibleName);
        Enumerable.Range(0, 10).ToList().ForEach(index => Task.Run(() => inner.Name = index.ToString()).GetAwaiter().GetResult());
        Assert.AreEqual(1, dispatcher.Pending);
        dispatcher.Drain();
        Assert.AreEqual("9", control.AccessibleName);
        tree.Root = null;
        Assert.AreEqual(0, inner.Listeners);
        inner.Name = "Detached";
        tree.Root = control;
        Assert.AreEqual("Detached", control.AccessibleName);
        binding.ReplaceSource(BindingSource<string?>.From(inner, nameof(Model.Name), value => value.Name));
        Assert.AreEqual(0, outer.Listeners);
        Assert.AreEqual("Detached", control.AccessibleName);
    }

    [TestMethod]
    public void OneTimeAndSourceOnlyModesHonorTheirDirectionsAndCommitStage()
    {
        var dispatcher = new QueueDispatcher();
        var model = new Model { Position = 10 };
        var source = BindingSource<double>.From(model, nameof(Model.Position), item => item.Position,
            (item, value) =>
            {
                if (value > 20) { return false; }
                item.Writes++;
                item.Position = value;
                return true;
            });
        using var tree = new VisualTree(dispatcher);
        var control = new NumericUpDown { Value = 5 };
        tree.Root = control;
        using (var binding = control.Bind(RangeControl.ValueProperty, source, dispatcher,
            new BindingOptions<double>(BindingMode.OneTime)))
        {
            Assert.AreEqual(10d, control.Value);
            model.Position = 14;
            dispatcher.Drain();
            Assert.AreEqual(10d, control.Value);
            Assert.AreEqual(BindingUpdateResult.Unchanged, binding.UpdateTarget());
        }
        using var sourceOnly = control.Bind(RangeControl.ValueProperty, source, dispatcher,
            new BindingOptions<double>(BindingMode.OneWayToSource, BindingUpdateTrigger.FocusLost));
        Assert.AreEqual(5d, control.Value);
        Assert.AreEqual(BindingUpdateResult.Pending,
            control.EditValue(RangeControl.ValueProperty, 7, BindingEditStage.Commit, out _));
        Assert.AreEqual(0, model.Writes);
        sourceOnly.CancelPendingEdit();
        Assert.AreEqual(BindingUpdateResult.Unchanged, sourceOnly.UpdateSource());
        Assert.AreEqual(BindingUpdateResult.Applied,
            control.EditValue(RangeControl.ValueProperty, 9, BindingEditStage.FocusLost, out _));
        Assert.AreEqual(9d, model.Position);
        Assert.AreEqual(9d, control.Value);
        Assert.AreEqual(BindingUpdateResult.Rejected,
            control.EditValue(RangeControl.ValueProperty, 21, BindingEditStage.FocusLost, out _));
        Assert.AreEqual(9d, control.Value);
        Assert.AreEqual(BindingFailureKind.SourceWrite, sourceOnly.Diagnostic!.Kind);
    }

    [TestMethod]
    public void CollectionDeltasPreserveSelectionAndReconcileAfterRejection()
    {
        var dispatcher = new QueueDispatcher();
        using var tree = new VisualTree(dispatcher);
        var list = new ListBox();
        tree.Root = list;
        var items = new ObservableCollection<string>(["a", "b", "c"]);
        using var subscription = ObservableItems.Attach(list, dispatcher, items, value => value, value => new(value));
        list.SelectedIndex = 1;
        var selected = list.SelectedItem;
        items.Move(1, 0);
        Assert.AreEqual(0, list.SelectedIndex);
        Assert.AreSame(selected, list.SelectedItem);
        Assert.ThrowsExactly<InvalidOperationException>(() => items.Add("a"));
        Assert.HasCount(3, list.Items);
        items.RemoveAt(items.Count - 1);
        Assert.AreSame(selected, list.SelectedItem);
        tree.Root = null;
        items.Add("d");
        Assert.HasCount(3, list.Items);
        tree.Root = list;
        Assert.HasCount(4, list.Items);
    }

    [TestMethod]
    public void AnimationUsesElapsedTimeAndReleasesToBinding()
    {
        var dispatcher = new QueueDispatcher();
        var clock = new TestClock();
        using var tree = new VisualTree(dispatcher);
        using var scheduler = new AnimationScheduler(dispatcher, clock);
        var element = new Border { Opacity = 0.25 };
        tree.Root = element;
        var model = new Model { Position = 0.5 };
        using var binding = element.Bind(Visual.OpacityProperty,
            BindingSource<double>.From(model, nameof(Model.Position), item => item.Position), dispatcher);
        using var animation = scheduler.Start(element, Visual.OpacityProperty, 0d, 1d,
            new(TimeSpan.FromSeconds(2)) { Easing = new(EasingKind.Quadratic), Fill = AnimationFill.Hold });
        clock.Advance(TimeSpan.FromSeconds(1));
        dispatcher.Drain();
        Assert.AreEqual(0.25, element.Opacity);
        Assert.AreEqual(PropertyValueSource.Animation, element.GetValueSource(Visual.OpacityProperty));
        scheduler.SetSuspended(tree, true);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.AreEqual(0, dispatcher.Pending);
        scheduler.SetSuspended(tree, false);
        Assert.AreEqual(AnimationOutcome.Completed, animation.Completion.GetAwaiter().GetResult());
        Assert.AreEqual(1d, element.Opacity);
        animation.Cancel();
        Assert.AreEqual(0.5, element.Opacity);
        Assert.AreEqual(Timeout.InfiniteTimeSpan, clock.Timer!.Due);
    }

    [TestMethod]
    public void NestedOpacityCompositesOverlapAndRejectsUnboundedGroups()
    {
        using var surface = SkiaRendering.CreateCpuRenderer().Implementation.CreateSurface(40, 40);
        var drawing = new DrawingContext();
        drawing.PushOpacity(0.5);
        drawing.PushTransform(Affine2D.CreateTranslation(3, 2));
        drawing.PushClip(new Rect2D(0, 0, 20, 20));
        drawing.PushOpacity(0.5);
        var brush = new SolidBrush(new(255, 0, 0));
        drawing.FillRectangle(new(0, 0, 18, 18), brush);
        drawing.FillRectangle(new(2, 2, 18, 18), brush);
        for (int index = 0; index < 4; index++) { drawing.Pop(); }
        surface.Draw(new(drawing.Finish(), default), new(40, 40, 40, 40, 1));
        var pixels = surface.GetPixels().ToArray();
        Assert.AreEqual(pixels[3 * surface.Stride + 4 * 4 + 2], pixels[8 * surface.Stride + 8 * 4 + 2]);
        Assert.IsTrue(pixels[8 * surface.Stride + 8 * 4 + 2] is >= 63 and <= 65);
        Assert.AreEqual(0, pixels[30 * surface.Stride + 30 * 4 + 2]);
        var excess = new DrawingContext();
        for (int index = 0; index < 9; index++) { excess.PushOpacity(0.5); }
        for (int index = 0; index < 9; index++) { excess.Pop(); }
        Assert.ThrowsExactly<InvalidOperationException>(() => surface.Draw(new(excess.Finish(), default), new(40, 40, 40, 40, 1)));
    }

    [TestMethod]
    public void ProjectRoundTripAndDeterministicGenerationKeepNewDeclarations()
    {
        var registry = DesignControlRegistry.CreateApplicationCatalog();
        var codec = new DesignDocumentCodec(registry);
        var numeric = Element("pd.numeric-up-down");
        var menuItem = Element("pd.menu-item") with { Properties = Values(("header", new DesignLiteral<string>("Apply"))) };
        var menu = Element("pd.menu-bar") with { Children = [Child("items", menuItem)] };
        var main = Document("MainWindow", Element("pd.stack-panel") with { Children = [Child("children", numeric), Child("children", menu)] }) with
        {
            Features = new()
            {
                Sources = [new("position", "f64", true)],
                Bindings = [new(numeric.Id, "value", "position", BindingMode.TwoWay, BindingUpdateTrigger.EditCommit,
                    SampleValue: new DesignLiteral<double>(23))],
                Commands = [new(menuItem.Id, "Apply")],
                Shortcuts = [new(null, "Apply", new(Key.F6, KeyModifiers.None))]
            }
        };
        var dialog = Document("SettingsWindow", Element("pd.text-box"));
        var project = new DesignProjectDocument(Guid.NewGuid(), "Demo", "Application.Demo", main.Id,
            [new(main.Id, "Main", "Main.pdform"), new(dialog.Id, "Settings", "Settings.pdform", DesignWindowKind.Modal, main.Id)],
            null, new("Generated", DesignSourceStyle.Readable, DesignRuntimeTarget.Windows));
        using var stream = new MemoryStream();
        codec.Write(stream, main);
        StringAssert.Contains(Encoding.UTF8.GetString(stream.ToArray()), "\"version\": 3");
        stream.Position = 0;
        var roundTrip = codec.Read(stream);
        Assert.AreEqual(main.Features.Bindings[0], roundTrip.Features.Bindings[0]);
        Assert.ThrowsExactly<DesignAuthoringException>(() => codec.Write(Stream.Null, roundTrip, DesignDocumentFormatVersion.Version2));
        var generator = new CSharpApplicationGenerator(registry);
        var documents = new Dictionary<Guid, DesignDocument> { [main.Id] = roundTrip, [dialog.Id] = dialog };
        var first = generator.Generate(project, documents);
        var second = generator.Generate(project, documents);
        Assert.IsTrue(first.Files.Zip(second.Files).All(pair => pair.First.Bytes.AsSpan().SequenceEqual(pair.Second.Bytes.AsSpan())));
        string generated = string.Join("\n", first.Files.Select(file => Encoding.UTF8.GetString(file.Bytes.AsSpan())));
        StringAssert.Contains(generated, "CreateSettingsWindow");
        StringAssert.Contains(generated, "BindingUpdateTrigger.EditCommit");
        StringAssert.Contains(generated, "RegisterShortcut");
        Assert.DoesNotContain("PD.Designer", generated);
        Assert.DoesNotContain(" = 23", generated);
        var bad = project with { Forms = project.Forms.SetItem(0, project.Forms[0] with { RelativePath = "../Main.pdform" }) };
        Assert.ThrowsExactly<DesignAuthoringException>(() => new DesignProjectCodec().Write(Stream.Null, bad));
    }

    [TestMethod]
    public void ProjectSaveRecoversManifestLastWithoutRewritingUnchangedForms()
    {
        string root = Path.Combine(Path.GetTempPath(), "PD-project-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var registry = DesignControlRegistry.CreateBuiltIn();
            var files = new ApplicationProjectFiles(new(registry), new(registry));
            var form = Document("MainWindow", Element("pd.text-block"));
            var project = new DesignProjectDocument(Guid.NewGuid(), "Demo", "TestProject", form.Id,
                [new(form.Id, "Main", "Main.pdform")], null,
                new("Generated", DesignSourceStyle.FullyQualified, DesignRuntimeTarget.Windows));
            string path = Path.Combine(root, "Demo.pdproject");
            var state = new ApplicationProjectFiles.Project(path, project, null, null,
                new() { [form.Id] = form }, new() { [form.Id] = null });
            Assert.ThrowsExactly<IOException>(() => files.SaveAll(state, new HashSet<Guid> { form.Id },
                index => { if (index == 0) { throw new IOException("Interrupted after form publication."); } }));
            Assert.IsFalse(File.Exists(path));
            var recovered = files.Open(path);
            Assert.AreEqual(form.Id, recovered.Documents[form.Id].Id);
            string fingerprint = recovered.Hashes[form.Id]!;
            files.SaveAll(recovered, new HashSet<Guid>());
            Assert.AreEqual(fingerprint, files.Open(path).Hashes[form.Id]);
            string handwritten = Path.Combine(root, "Program.cs");
            string developerProject = Path.Combine(root, "Demo.csproj");
            File.WriteAllText(handwritten, "// Developer source.");
            File.WriteAllText(developerProject, "<Project />");
            byte[] startupBytes = File.ReadAllBytes(handwritten);
            byte[] projectBytes = File.ReadAllBytes(developerProject);
            var first = files.Export(recovered);
            var regenerated = files.Export(recovered);
            CollectionAssert.AreEqual(first.Files[^1].Bytes.ToArray(), regenerated.Files[^1].Bytes.ToArray());
            CollectionAssert.AreEqual(startupBytes, File.ReadAllBytes(handwritten));
            CollectionAssert.AreEqual(projectBytes, File.ReadAllBytes(developerProject));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static DesignElement Element(string type) => BuiltInDesignControls.Empty(type) with { Id = Guid.NewGuid() };
    private static DesignChild Child(string slot, DesignElement element) => new(slot, element, BuiltInDesignControls.EmptyValues);
    private static ImmutableDictionary<string, DesignValue> Values(params (string Id, DesignValue Value)[] values) =>
        BuiltInDesignControls.Values(values);
    private static DesignDocument Document(string name, DesignElement root) =>
        new(Guid.NewGuid(), new(Guid.NewGuid(), name, new(400, 300), root, BuiltInDesignControls.EmptyValues),
            BuiltInDesignControls.EmptyValues);

    private sealed class QueueDispatcher : IPlatformDispatcher
    {
        private readonly Thread _owner = Thread.CurrentThread;
        private readonly ConcurrentQueue<Action> _queue = new();
        internal int Pending => _queue.Count;
        internal void Drain() { while (_queue.TryDequeue(out var action)) { action(); } }
        public bool CheckAccess() => Thread.CurrentThread == _owner;
        public void Post(Action callback) => _queue.Enqueue(callback);
        public void Run() => Drain();
        public void RequestStop() { }
    }

    private sealed class Model : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _changed;
        private string? _name;
        private double _position;
        private Model? _child;
        internal int Writes { get; set; }
        internal int Listeners => _changed?.GetInvocationList().Length ?? 0;
        public event PropertyChangedEventHandler? PropertyChanged { add => _changed += value; remove => _changed -= value; }
        internal double Position { get => _position; set { _position = value; _changed?.Invoke(this, new(nameof(Position))); } }
        internal string? Name { get => _name; set { _name = value; _changed?.Invoke(this, new(nameof(Name))); } }
        internal Model? Child { get => _child; set { _child = value; _changed?.Invoke(this, new(nameof(Child))); } }
    }

    private sealed class TestClock : TimeProvider
    {
        private long _timestamp;
        internal TestTimer? Timer { get; private set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            Timer = new TestTimer(callback, state) { Due = dueTime };
        internal void Advance(TimeSpan duration)
        {
            _timestamp += duration.Ticks;
            if (Timer is { } timer && timer.Due != Timeout.InfiniteTimeSpan && timer.Due <= duration) { timer.Fire(); }
        }
    }

    private sealed class TestTimer(TimerCallback callback, object? state) : ITimer
    {
        internal TimeSpan Due { get; set; }
        public bool Change(TimeSpan dueTime, TimeSpan period) { Due = dueTime; return true; }
        public void Dispose() => Due = Timeout.InfiniteTimeSpan;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        internal void Fire() { Due = Timeout.InfiniteTimeSpan; callback(state); }
    }
}
