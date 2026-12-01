using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;

namespace PD.Samples.Workspace;

internal static class WorkspaceBenchmarks
{
    internal static void Run(string path)
    {
        var report = new StringBuilder("workload,first_ms,p50_ms,p95_ms,p99_ms,managed_bytes_per_operation\n");
        var dispatcher = new BenchmarkDispatcher();
        var demo = new WorkspaceDemo();
        using var tree = new VisualTree(dispatcher) { Root = demo.Root };
        var size = new Size2D(1180, 760);
        _ = tree.Update(size);
        bool toggle = false;
        Measure("workspace_construct", () => GC.KeepAlive(new WorkspaceDemo()));
        Measure("workspace_resize_prepare", () =>
        {
            toggle = !toggle;
            _ = tree.Update(new(toggle ? 1200 : 1180, 760));
        });
        Measure("tab_switch_prepare", () =>
        {
            TabControl? tabs = FindTabControl(demo.Workspace);
            if (tabs is null) { throw new InvalidOperationException("Document tabs unavailable."); }
            toggle = !toggle;
            tabs.SelectedId = toggle ? "notes" : "graph";
            _ = tree.Update(size);
        });
        Measure("docking_model_change_prepare", () =>
        {
            toggle = !toggle;
            _ = demo.Workspace.TryDock("notes", toggle ? new("timeline-group", DockDropPosition.Center) :
                new("graph-group", DockDropPosition.Center));
            _ = tree.Update(size);
        });
        Measure("property_read_200", () =>
        {
            for (int i = 0; i < 200; i++) { _ = demo.Graph.InspectValue(GraphEditor.ShowGridProperty); }
        });
        Measure("property_inspector_change_source_prepare", () =>
        {
            toggle = !toggle;
            demo.ObjectTree.SelectedId = toggle ? "geometry" : "settings";
            _ = tree.Update(size);
        });
        Measure("multiple_curves_prepare", () =>
        {
            demo.Graph.InvalidateRender();
            _ = tree.Update(size);
        });
        Measure("spline_edit_prepare", () =>
        {
            toggle = !toggle;
            _ = demo.Graph.TryMovePoint(new("spline", 2), new(4.2, toggle ? 3.4 : 3.1));
            _ = tree.Update(size);
        });
        Measure("graph_pan_zoom_prepare", () =>
        {
            toggle = !toggle;
            demo.Graph.Viewport = toggle ? new(new(0.5, 9.5), new(0.2, 5.5)) : new(new(0, 10), new(0, 6));
            _ = tree.Update(size);
        });

        var timeline = new TimelineEditor { Channels = WorkspaceDemo.Channels(), Viewport = new(new(0, 10), new(0, 5)) };
        using var timelineTree = new VisualTree(dispatcher) { Root = timeline };
        _ = timelineTree.Update(size);
        Measure("timeline_key_and_region_prepare", () =>
        {
            toggle = !toggle;
            _ = timeline.TryMoveKey("upper", "a1", toggle ? 4.25 : 4, 2.6);
            _ = timeline.TryMoveRegionBoundary("upper", "early", false, toggle ? 4.75 : 4.5);
            _ = timelineTree.Update(size);
        });

        var largeVisuals = new StackPanel();
        for (int i = 0; i < 1000; i++) { largeVisuals.AddChild(new Button { Height = 10 }); }
        using var visualTree = new VisualTree(dispatcher) { Root = largeVisuals };
        Measure("1000_visual_layout_prepare", () =>
        {
            largeVisuals.InvalidateArrange();
            _ = visualTree.Update(size);
        });

        var largeTree = new TreeView();
        var groups = ImmutableArray.CreateBuilder<TreeItem>(100);
        for (int i = 0; i < 100; i++)
        {
            int group = i;
            groups.Add(new($"group-{i}", $"Group {i}", Enumerable.Range(0, 99)
                .Select(item => new TreeItem($"{group}-{item}", $"Object {item}")).ToImmutableArray()));
        }
        largeTree.Items = groups.MoveToImmutable();
        for (int i = 0; i < 100; i++) { largeTree.TrySetExpanded($"group-{i}", true); }
        using var treeView = new VisualTree(dispatcher) { Root = largeTree };
        _ = treeView.Update(size);
        Measure("10000_tree_select_reveal_prepare", () =>
        {
            toggle = !toggle;
            largeTree.SelectedId = toggle ? "0-15" : "98-60";
            _ = treeView.Update(size);
        });
        Measure("10000_tree_expand_prepare", () =>
        {
            toggle = !toggle;
            largeTree.TrySetExpanded("group-42", toggle);
            _ = treeView.Update(size);
        });

        report.AppendLine(FormattableString.Invariant($"# {RuntimeInformation.ProcessArchitecture}; {RuntimeInformation.FrameworkDescription}; 1180x760 logical; CPU-side model and snapshot preparation"));
        File.WriteAllText(path, report.ToString());

        void Measure(string name, Action action)
        {
            const int samples = 150;
            long start = Stopwatch.GetTimestamp();
            action();
            double first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            for (int i = 0; i < 30; i++) { action(); }
            var timings = new double[samples];
            long bytes = 0;
            for (int i = 0; i < samples; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                start = Stopwatch.GetTimestamp();
                action();
                timings[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Array.Sort(timings);
            report.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{name},{first:F4},{timings[74]:F4},{timings[142]:F4},{timings[148]:F4},{bytes / (double)samples:F1}"));
        }
    }

    private static TabControl? FindTabControl(Visual root)
    {
        if (root is TabControl tab && tab.Items.Any(item => item.Id == "notes") && tab.Items.Any(item => item.Id == "graph"))
        {
            return tab;
        }
        foreach (Visual child in root.Children)
        {
            if (FindTabControl(child) is { } nested) { return nested; }
        }
        return null;
    }

    private sealed class BenchmarkDispatcher : IPlatformDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action callback) => throw new NotSupportedException();
        public void Run() => throw new NotSupportedException();
        public void RequestStop() => throw new NotSupportedException();
    }
}

