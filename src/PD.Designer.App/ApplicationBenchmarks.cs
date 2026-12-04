using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal static class ApplicationBenchmarks
{
    internal static void Run(string report, string manifest)
    {
        var dispatcher = new QueueDispatcher();
        var appearance = new DesignerAppearance();
        var registry = DesignControlRegistry.CreateApplicationCatalog();
        var documents = new ApplicationProjectFiles(new DesignDocumentCodec(registry, appearance.Assets),
            new CSharpApplicationGenerator(registry));
        using var output = new StreamWriter(report, append: false);
        output.WriteLine("work,items,samples,median_ms,p95_ms,max_ms,median_bytes,gen0,handle_delta");
        foreach (int count in new[] { 100, 1000, 5000 })
        {
            var model = new Position();
            var source = BindingSource<double>.From(model, nameof(Position.Value), item => item.Value);
            var targets = Enumerable.Range(0, count).Select(_ => new PositionTarget()).ToArray();
            Measure("binding_setup_and_disposal", count, 12, _ =>
            {
                var current = new BindingHandle<double>[targets.Length];
                for (int index = 0; index < current.Length; index++)
                {
                    current[index] = targets[index].Bind(PositionTarget.ValueProperty, source, dispatcher);
                }
                foreach (var binding in current) { binding.Dispose(); }
            });
            var bindings = targets.Select(target => target.Bind(PositionTarget.ValueProperty, source, dispatcher)).ToArray();
            Measure("property_notification_batch", count, 25, index =>
            {
                model.Value = index / 100d;
                dispatcher.Drain();
            });
            foreach (var binding in bindings) { binding.Dispose(); }

            using var tree = new VisualTree(dispatcher);
            var list = new ListBox();
            tree.Root = list;
            var items = new ObservableCollection<int>(Enumerable.Range(0, count));
            using var subscription = ObservableItems.Attach(list, dispatcher, items, FormatId, item => new(FormatId(item)));
            Measure("collection_insert_remove", count, 30, index =>
            {
                items.Insert(count / 2, -index - 1);
                items.RemoveAt(count / 2);
            });
        }
        {
            var command = new DelegateCommand(_ => { });
            using var tree = new VisualTree(dispatcher);
            var button = new Button { Command = command };
            tree.Root = button;
            Measure("command_enablement_and_activate", 1, 100, _ =>
            {
                command.RaiseCanExecuteChanged();
                button.RequestActivation();
            });
            using var animations = new AnimationScheduler(dispatcher);
            animations.MotionEnabled = false;
            Measure("create_and_settle_animation", 1, 100, _ =>
            {
                using var playback = animations.Start(button, Visual.OpacityProperty, 1d, 0.5,
                    new(TimeSpan.FromMilliseconds(200)));
            });
        }
        var project = documents.Open(manifest);
        Measure("load_project_and_forms", project.Manifest.Forms.Length, 15, _ => documents.Open(manifest));
        Measure("prepare_project_forms", project.Manifest.Forms.Length, 12, _ =>
        {
            foreach (var form in project.Documents.Values)
            {
                using var session = new DesignerSession(dispatcher, registry, form,
                    new(appearance.Text, appearance.Theme), project.Library!);
                if (session.Realization.Snapshot.NodeCount == 0) { throw new InvalidOperationException("The form has no snapshot."); }
            }
        });
        if (project.Library is { } library &&
            library.ResourceLibrary.Values.FirstOrDefault(resource => resource.Kind == DesignResourceKind.Brush) is { } brush)
        {
            var candidate = library with
            {
                ResourceLibrary = library.ResourceLibrary.SetItem(brush.Id, brush with
                {
                    Value = new DesignLiteral<DrawingBrush>(new SolidBrush(new(134, 67, 186)))
                })
            };
            var sessions = new List<DesignerSession>();
            try
            {
                foreach (var form in project.Documents.Values)
                {
                    sessions.Add(new(dispatcher, registry, form, new(appearance.Text, appearance.Theme), library));
                }
                Measure("publish_shared_brush_to_project_forms", sessions.Count, 12, index =>
                {
                    DesignDocument nextLibrary = index % 2 == 0 ? candidate : library;
                    var prepared = new List<DesignRealization>(sessions.Count);
                    int installed = 0;
                    try
                    {
                        foreach (var session in sessions) { prepared.Add(session.PrepareSharedLibrary(nextLibrary)); }
                        for (; installed < sessions.Count; installed++)
                        {
                            sessions[installed].InstallSharedLibrary(nextLibrary, prepared[installed]);
                        }
                        foreach (var session in sessions) { session.PublishSharedLibrary(); }
                    }
                    finally
                    {
                        for (int remaining = installed; remaining < prepared.Count; remaining++) { prepared[remaining].Dispose(); }
                    }
                });
            }
            finally
            {
                foreach (var session in sessions) { session.Dispose(); }
            }
        }
        using (IPlatformBackend backend = WindowsPlatform.CreateBackend())
        {
            backend.Initialize();
            Measure("native_window_create_dispose", 1, 60, _ =>
            {
                using var window = backend.CreateWindow(new WindowOptions { InitialClientSize = new(300, 200) });
                if (window.ClientSize.Width <= 0) { throw new InvalidOperationException("The window has no client area."); }
            });
        }
        return;

        static string FormatId(int item) => item.ToString(CultureInfo.InvariantCulture);

        void Measure(string name, int size, int count, Action<int> action)
        {
            for (int index = 0; index < 3; index++) { action(index + count); }
            using Process process = Process.GetCurrentProcess();
            int handles = process.HandleCount;
            int collections = GC.CollectionCount(0);
            double[] elapsed = new double[count];
            long[] bytes = new long[count];
            for (int index = 0; index < count; index++)
            {
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                action(index);
                elapsed[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes[index] = GC.GetAllocatedBytesForCurrentThread() - allocated;
            }
            Array.Sort(elapsed);
            Array.Sort(bytes);
            process.Refresh();
            output.WriteLine(FormattableString.Invariant(
                $"{name},{size},{count},{elapsed[count / 2]:F5},{elapsed[(int)Math.Ceiling(count * 0.95) - 1]:F5},{elapsed[^1]:F5},{bytes[count / 2]},{GC.CollectionCount(0) - collections},{process.HandleCount - handles}"));
            output.Flush();
        }
    }

    private sealed class QueueDispatcher : IPlatformDispatcher
    {
        private readonly Queue<Action> _pending = new();
        public bool CheckAccess() => true;
        public void Post(Action callback) => _pending.Enqueue(callback);
        public void Run() => Drain();
        public void RequestStop() { }
        internal void Drain() { while (_pending.TryDequeue(out var queued)) { queued(); } }
    }

    private sealed class PositionTarget : PropertyObject
    {
        internal static readonly Property<double> ValueProperty = Property<double>.Register<PositionTarget>("Value", new(0));
    }

    private sealed class Position : INotifyPropertyChanged
    {
        private double _value;
        public event PropertyChangedEventHandler? PropertyChanged;
        internal double Value
        {
            get => _value;
            set { _value = value; PropertyChanged?.Invoke(this, new(nameof(Value))); }
        }
    }
}
