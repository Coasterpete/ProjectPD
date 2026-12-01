using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Themes;

namespace PD.Samples.Controls;

internal static class GalleryBenchmarks
{
    internal static void Run(string path)
    {
        var output = new StringBuilder("workload,first_ms,p50_ms,p95_ms,p99_ms,managed_bytes_per_operation\n");
        var dispatcher = new Dispatcher();
        var gallery = new Gallery();
        using var tree = new VisualTree(dispatcher) { Root = gallery.Root };
        using var input = new InputManager(tree);
        var peer = new Peer();
        input.Bind(peer);
        input.SetKeyboardActive(peer, true);
        Size2D size = new(Gallery.Width, Gallery.Height);
        var viewport = new RenderViewport(size.Width, size.Height, Gallery.Width, Gallery.Height, 1);
        using SkiaCpuRenderer.Surface surface = new SkiaCpuRenderer().CreateSurface(Gallery.Width, Gallery.Height);
        VisualSnapshot snapshot = Present();
        PortableFrame initial = new(snapshot.Commands, new(240, 242, 243));

        Measure("button_create", () => GC.KeepAlive(new Button()), output);
        Measure("button_activate", gallery.ActionButton.RequestActivation, output);
        Measure("gallery_theme_resolution", gallery.SwitchTheme, output);
        Measure("gallery_prepare", () =>
        {
            gallery.Root.InvalidateArrange();
            _ = Present();
        }, output);
        Measure("gallery_replay", () => surface.Draw(initial, viewport), output);
        Measure("gallery_theme_prepare_replay", () =>
        {
            gallery.SwitchTheme();
            surface.Draw(new(Present().Commands, new(240, 242, 243)), viewport);
        }, output);
        Measure("editor_replace", () =>
        {
            gallery.Editor.SelectAll();
            _ = gallery.Editor.TryFocus();
            input.ReceiveText(peer, "Text edit", 1);
            _ = gallery.Editor.Undo();
        }, output);
        Measure("mixed_script_edit_prepare", () =>
        {
            _ = gallery.Multiline.TryFocus();
            gallery.Multiline.SelectAll();
            input.ReceiveText(peer, "abc אבג العربية", 1);
            _ = Present();
            _ = gallery.Multiline.Undo();
            _ = Present();
        }, output);

        Point2D sliderStart = Position(gallery.Slider, 0.15);
        Point2D sliderEnd = Position(gallery.Slider, 0.85);
        Measure("slider_drag_8_packets", () =>
        {
            Pointer(PointerPacketKind.Press, sliderStart, PointerButtons.Primary, PointerButton.Primary);
            for (int step = 1; step <= 8; step++)
            {
                var point = new Point2D(double.Lerp(sliderStart.X, sliderEnd.X, step / 8d), sliderStart.Y);
                Pointer(PointerPacketKind.Move, point, PointerButtons.Primary);
                _ = Present();
            }
            Pointer(PointerPacketKind.Release, sliderEnd, PointerButtons.None, PointerButton.Primary);
        }, output);
        double scroll = 0;
        Measure("scroll_prepare", () =>
        {
            scroll = scroll == 0 ? 96 : 0;
            _ = gallery.Scroller.ScrollTo(0, scroll);
            _ = Present();
        }, output);
        Measure("list_selection", () => gallery.List.SelectedIndex = (gallery.List.SelectedIndex + 1) % gallery.List.Items.Length, output);
        _ = gallery.Combo.TryFocus();
        Measure("dropdown_open_prepare_and_escape", () =>
        {
            if (!gallery.Combo.TryOpenDropDown()) { throw new InvalidOperationException("Dropdown benchmark could not open."); }
            _ = Present();
            input.ReceiveKey(peer, new(Key.Down, Key.Down, KeyModifiers.None, 1, false), pressed: true);
            input.ReceiveKey(peer, new(Key.Escape, Key.Escape, KeyModifiers.None, 1, false), pressed: true);
            _ = Present();
        }, output);

        var large = new StackPanel();
        var scopes = new StackPanel[10];
        for (int group = 0; group < scopes.Length; group++)
        {
            StackPanel section = scopes[group] = new StackPanel();
            large.AddChild(section);
            for (int item = 0; item < 100; item++) { section.AddChild(new Button { Height = 10 }); }
        }
        using var largeTree = new VisualTree(dispatcher) { Root = large };
        ControlTheme first = Gallery.CreateTheme(false), second = Gallery.CreateTheme(true);
        foreach (StackPanel scope in scopes) { Styling.SetResources(scope, ResourceDictionary.Empty); }
        bool alternate = false;
        Measure("1000_button_theme_resolution", () => Styling.SetTheme(large, (alternate = !alternate) ? first : second), output);
        Measure("1000_button_layout_prepare", () =>
        {
            large.InvalidateMeasure();
            _ = largeTree.Update(new(512, 480));
        }, output);

        var list = new ListBox { Items = Enumerable.Range(0, 10_000).Select(index => new SelectionItem($"Row {index:D5}"))
            .ToImmutableArray(), TextServices = gallery.Root.TextServices };
        Styling.SetTheme(list, first);
        using var listTree = new VisualTree(dispatcher) { Root = list };
        Measure("10000_item_selection_scroll_prepare", () =>
        {
            list.SelectedIndex = (list.SelectedIndex + 59) % list.Items.Length;
            list.ScrollIntoView(list.SelectedIndex);
            _ = listTree.Update(new(320, 288));
        }, output);

        ReplayStatistics stats = surface.GetReplayStatistics();
        output.AppendLine($"# architecture={RuntimeInformation.ProcessArchitecture}; runtime={RuntimeInformation.FrameworkDescription}; os={RuntimeInformation.OSDescription}; viewport={Gallery.Width}x{Gallery.Height}; dpi=96 (offscreen)");
        output.AppendLine($"# paths={stats.Paths}; brushes={stats.Gradients}; images={stats.Images}; text={stats.TextBlobs}; faces={stats.Typefaces}");
        File.WriteAllText(path, output.ToString());

        VisualSnapshot Present()
        {
            VisualSnapshot frame = tree.Update(size);
            input.SetPresented(peer, frame);
            return frame;
        }

        Point2D Position(Visual visual, double x)
        {
            if (input.PresentedSnapshot?.TryGetPlacement(visual, out VisualPlacement placement) != true)
            {
                throw new InvalidOperationException("Control placement is unavailable.");
            }
            return placement.LocalToViewport.Transform(new Point2D(placement.LocalBounds.Width * x,
                placement.LocalBounds.Height / 2));
        }

        void Pointer(PointerPacketKind kind, Point2D point, PointerButtons buttons, PointerButton button = PointerButton.None) =>
            input.ReceivePointer(peer, new(new(new(1), PointerDeviceKind.Mouse, point.X, point.Y, buttons,
                KeyModifiers.None, true), kind, button));
    }

    private static void Measure(string name, Action operation, StringBuilder output)
    {
        long start = Stopwatch.GetTimestamp();
        operation();
        double first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        for (int index = 0; index < 30; index++) { operation(); }
        long[] times = new long[150];
        long allocated = 0;
        for (int index = 0; index < times.Length; index++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            start = Stopwatch.GetTimestamp();
            operation();
            times[index] = Stopwatch.GetTimestamp() - start;
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Array.Sort(times);
        output.AppendLine(FormattableString.Invariant(
            $"{name},{first:F4},{Percentile(0.50):F4},{Percentile(0.95):F4},{Percentile(0.99):F4},{allocated / 150d:F1}"));

        double Percentile(double fraction) =>
            times[(int)Math.Ceiling(times.Length * fraction) - 1] * 1000d / Stopwatch.Frequency;
    }

    private sealed class Dispatcher : IPlatformDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action callback) => throw new NotSupportedException();
        public void Run() => throw new NotSupportedException();
        public void RequestStop() => throw new NotSupportedException();
    }

    private sealed class Peer : IPlatformInputPeer
    {
        private bool _capture;
        public bool TryCapture(PointerId id) => _capture = true;
        public bool HasCapture(PointerId id) => _capture;
        public void ReleaseCapture(PointerId id) => _capture = false;
        public void SetCursor(CursorShape cursor) { }
        public void ResetText() { }
        public void Detach() { }
    }
}
