using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;
using static PD.Tests.Win32WindowIntegrationTests;
using static PD.Tests.WindowsBackendIntegrationTests;

namespace PD.Tests;

[TestClass]
[TestCategory("WindowsIntegration")]
public sealed class WindowsRetainedTests
{
    private static readonly ColorRgba32 Clear = new(255, 255, 255);
    private const uint RedPixel = 0x000000FF;
    private const uint BluePixel = 0x00FF0000;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void NativePaintCoalescesUpdatesReusesResourcesAndIdles()
    {
        OnDesktop(() =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var shape = new Tile { Path = RetainedVisualTests.BoxPath(24) };
            var root = new OverlayPanel();
            root.AddChild(shape);
            using var tree = new VisualTree(backend.Dispatcher) { Root = root };
            var renderer = new RecordingRenderer();
            using IDisposable attachment = WindowsRetainedRendering.Attach(window, tree, new(renderer), Clear);
            window.IsVisible = true;
            PaintNow(window.Handle);
            Assert.AreEqual(RedPixel, SamplePixel(window));
            Assert.AreEqual(1, renderer.Draws);

            VisualSnapshot first = tree.Snapshot!;
            for (int step = 0; step < 40; step++) { shape.HitTestMode = (HitTestMode)(step % 4); }
            PaintNow(window.Handle);
            Assert.AreEqual(2, renderer.Draws);
            Assert.AreEqual(first.Version + 1, tree.Snapshot!.Version);
            Assert.AreSame(first.Commands, tree.Snapshot.Commands);
            Assert.AreEqual(1, shape.Recorded);
            Assert.AreEqual(1L, renderer.LastSurface!.GetReplayStatistics().Paths.Created);
            Assert.AreEqual(1L, renderer.LastSurface!.GetReplayStatistics().Paths.Hits);
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(window.Handle, 0, 0));
            PaintNow(window.Handle);
            Assert.AreEqual(2, renderer.Draws);

            SkiaCpuRenderer.Surface oldSurface = renderer.LastSurface;
            Resize(window.Handle, 430, 300);
            PaintNow(window.Handle);
            Assert.AreEqual(new Size2D(window.ClientSize.Width, window.ClientSize.Height), tree.Snapshot.ViewportSize);
            Assert.AreEqual(3, renderer.Draws);
            Assert.AreNotSame(oldSurface, renderer.LastSurface);
            Assert.AreEqual(0, oldSurface.GetReplayStatistics().Paths.Live);

            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using (var timer = new Timer(_ => dispatcher.RequestStop(), null, 250, Timeout.Infinite))
            {
                dispatcher.Run();
            }
            Assert.AreEqual(3, renderer.Draws);
            window.Close();
            Assert.AreEqual(2, renderer.Released);
            Assert.AreSame(root, tree.Root);
        });
    }

    [TestMethod]
    public void BindingRejectsIncompatibleOwnersAndDisposalReleasesBothDirections()
    {
        OnDesktop(() =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow first = Window(backend);
            using Win32PlatformWindow second = Window(backend);
            using var tree = new VisualTree(backend.Dispatcher) { Root = new Tile() };
            using var wrong = new VisualTree(new RetainedVisualTests.TestDispatcher());
            var renderer = new RecordingRenderer();
            var token = new CpuRenderer(renderer);
            Assert.ThrowsExactly<ArgumentException>(() => WindowsRetainedRendering.Attach(first, wrong, token, Clear));
            Assert.ThrowsExactly<ArgumentException>(() => WindowsRetainedRendering.Attach(first, tree, token, default));
            using IDisposable firstLease = WindowsRetainedRendering.Attach(first, tree, token, Clear);
            Assert.ThrowsExactly<InvalidOperationException>(() => WindowsRetainedRendering.Attach(second, tree, token, Clear));
            Assert.ThrowsExactly<InvalidOperationException>(() => tree.Update(new(10, 10)));
            first.IsVisible = true;
            PaintNow(first.Handle);
            firstLease.Dispose();
            Assert.AreEqual(1, renderer.Released);
            Assert.IsNotNull(tree.Update(new(10, 10)));

            using IDisposable secondLease = WindowsRetainedRendering.Attach(second, tree, token, Clear);
            second.IsVisible = true;
            PaintNow(second.Handle);
            Visual formerRoot = tree.Root!;
            tree.Dispose();
            Assert.IsNull(formerRoot.Tree);
            Assert.IsNull(tree.Snapshot);
            Assert.AreEqual(2, renderer.Released);
            Assert.ThrowsExactly<ObjectDisposedException>(() => WindowsRetainedRendering.Attach(first, tree, token, Clear));
        });
    }

    [TestMethod]
    public void FailedPreparationAndReplayHaveDifferentSnapshotAndPresentationEffects()
    {
        OnDesktop(() =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var item = new Tile();
            using var tree = new VisualTree(backend.Dispatcher) { Root = item };
            var renderer = new RecordingRenderer();
            using IDisposable lease = WindowsRetainedRendering.Attach(window, tree, new(renderer), Clear);
            window.IsVisible = true;
            PaintNow(window.Handle);
            Assert.AreEqual(RedPixel, SamplePixel(window));
            VisualSnapshot first = tree.Snapshot!;

            var preparationFailure = new ApplicationException("prepare");
            item.Rendering = () => throw preparationFailure;
            item.InvalidateRender();
            Assert.AreSame(preparationFailure, Assert.ThrowsExactly<ApplicationException>(() => PaintNow(window.Handle)));
            Assert.AreSame(first, tree.Snapshot);
            Assert.AreEqual(1, renderer.Draws);
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(window.Handle, 0, 0));

            item.Rendering = null;
            item.Brush = new(new(0, 0, 255));
            var drawFailure = new ApplicationException("draw");
            renderer.Drawing = () => throw drawFailure;
            tree.RequestUpdate();
            Assert.AreSame(drawFailure, Assert.ThrowsExactly<ApplicationException>(() => PaintNow(window.Handle)));
            Assert.AreEqual(first.Version + 1, tree.Snapshot!.Version);
            Assert.AreEqual(RedPixel, SamplePixel(window));
            Assert.AreEqual(1, renderer.Reads);
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(window.Handle, 0, 0));

            VisualSnapshot prepared = tree.Snapshot;
            renderer.Drawing = null;
            tree.RequestUpdate();
            PaintNow(window.Handle);
            Assert.AreSame(prepared, tree.Snapshot);
            Assert.AreEqual(BluePixel, SamplePixel(window));
            Assert.AreEqual(2, renderer.Reads);
        });
    }

    [TestMethod]
    public void ReentrantResizeDiscardsObsoletePreparationAndSyntheticDpiRemeasures()
    {
        OnDesktop(() =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var tile = new Tile();
            using var tree = new VisualTree(backend.Dispatcher) { Root = tile };
            var renderer = new RecordingRenderer();
            using IDisposable lease = WindowsRetainedRendering.Attach(window, tree, new(renderer), Clear);
            window.IsVisible = true;
            PaintNow(window.Handle);
            VisualSnapshot before = tree.Snapshot!;
            tile.Rendering = () =>
            {
                tile.Rendering = null;
                Resize(window.Handle, 490, 320);
            };
            tile.InvalidateRender();
            PaintNow(window.Handle);
            Assert.AreSame(before, tree.Snapshot);
            Assert.AreEqual(1, renderer.Draws);
            PaintNow(window.Handle);
            Assert.AreEqual(before.Version + 1, tree.Snapshot!.Version);
            Assert.AreEqual(new Size2D(window.ClientSize.Width, window.ClientSize.Height), tree.Snapshot.ViewportSize);

            Assert.AreNotEqual(0, GetWindowRect(window.Handle, out Rect outer));
            uint dpi = window.ScaleFactor == 1.5 ? 120u : 144u;
            nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<Rect>());
            try
            {
                Marshal.StructureToPtr(outer, pointer, fDeleteOld: false);
                SendMessageW(window.Handle, WmDpiChanged, (dpi << 16) | dpi, pointer);
            }
            finally { Marshal.FreeHGlobal(pointer); }

            int created = renderer.Created;
            PaintNow(window.Handle);
            Assert.AreEqual(dpi / 96d, renderer.Viewport.ScaleFactor);
            Assert.AreEqual(created, renderer.Created);
            Assert.AreEqual(new Size2D(window.ClientSize.Width, window.ClientSize.Height), tree.Snapshot.ViewportSize);
        });
    }

    [TestMethod]
    public void WindowDestructionDuringRecordingUnbindsAndDiscardsTheCandidate()
    {
        OnDesktop(() =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var tile = new Tile();
            using var tree = new VisualTree(backend.Dispatcher) { Root = tile };
            var renderer = new RecordingRenderer();
            using IDisposable lease = WindowsRetainedRendering.Attach(window, tree, new(renderer), Clear);
            window.IsVisible = true;
            nint handle = window.Handle;
            PaintNow(handle);
            VisualSnapshot published = tree.Snapshot!;
            tile.Rendering = () =>
            {
                tile.Rendering = null;
                window.Close();
            };
            tile.InvalidateRender();
            PaintNow(handle);
            Assert.AreEqual(1, renderer.Draws);
            Assert.AreEqual(1, renderer.Released);
            Assert.AreSame(published, tree.Snapshot);
            Assert.AreSame(tile, tree.Root);
            Assert.AreEqual(published.Version + 1, tree.Update(new(200, 100)).Version);
        });
    }

    [TestMethod]
    public void ASecondWindowDefersRetainedCallbacksDuringPreparation()
    {
        OnDesktop(() =>
        {
            using IPlatformBackend backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using Win32PlatformWindow first = Window(backend);
            using Win32PlatformWindow second = Window(backend);
            Assert.AreNotEqual(0, NativeMethods.SetWindowPos(second.Handle, 0, 460, 55, 0, 0,
                SwpNoSize | SwpNoZOrder | SwpNoActivate));
            var firstVisual = new Tile();
            using var firstTree = new VisualTree(dispatcher) { Root = firstVisual };
            using var secondTree = new VisualTree(dispatcher) { Root = new Tile() };
            var firstRenderer = new RecordingRenderer();
            var secondRenderer = new RecordingRenderer();
            using IDisposable firstLease = WindowsRetainedRendering.Attach(first, firstTree, new(firstRenderer), Clear);
            using IDisposable secondLease = WindowsRetainedRendering.Attach(second, secondTree, new(secondRenderer), Clear);
            first.IsVisible = true;
            second.IsVisible = true;
            firstVisual.Rendering = () =>
            {
                PaintNow(second.Handle);
                Assert.IsNull(secondTree.Snapshot);
                Assert.AreEqual(0, secondRenderer.Draws);
            };
            PaintNow(first.Handle);
            Assert.AreEqual(1, firstRenderer.Draws);
            Assert.AreEqual(0, secondRenderer.Draws);

            using var timeout = new Timer(_ => dispatcher.RequestStop(), null, 500, Timeout.Infinite);
            dispatcher.Run();
            Assert.AreEqual(1, secondRenderer.Draws);
            Assert.IsNotNull(secondTree.Snapshot);
        });
    }

    private void OnDesktop(Action test) => RunOnDesktopThread(TestContext, test);

    private static Win32PlatformWindow Window(IPlatformBackend backend)
    {
        var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions { InitialClientSize = new(340, 240) });
        Assert.AreNotEqual(0, NativeMethods.SetWindowPos(window.Handle, -1, 55, 55, 0, 0, SwpNoSize | SwpNoActivate));
        return window;
    }

    private static void Resize(nint handle, int width, int height) =>
        Assert.AreNotEqual(0, NativeMethods.SetWindowPos(handle, 0, 0, 0, width, height,
            SwpNoMove | SwpNoZOrder | SwpNoActivate));

    private static void PaintNow(nint handle)
    {
        using var scope = new Win32CallbackErrors.Scope();
        Assert.AreNotEqual(0, NativeMethods.UpdateWindow(handle));
        Win32Window.ThrowPendingCallbackFailure();
    }

    private static uint SamplePixel(Win32PlatformWindow window)
    {
        nint dc = NativeMethods.GetDC(window.Handle);
        Assert.AreNotEqual(0, dc);
        try
        {
            int coordinate = (int)(12 * window.ScaleFactor);
            return GetPixel(dc, coordinate, coordinate);
        }
        finally { Assert.AreEqual(1, NativeMethods.ReleaseDC(window.Handle, dc)); }
    }

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint GetPixel(nint dc, int x, int y);

    private sealed class Tile : LayoutElement
    {
        internal SolidBrush Brush { get; set; } = new(new(255, 0, 0));
        internal Path2D? Path { get; init; }
        internal Action? Rendering { get; set; }
        internal int Recorded { get; private set; }

        protected override Size2D MeasureOverride(LayoutConstraint available) => new(24, 24);

        protected override void OnRender(DrawingContext context, Rect2D localBounds)
        {
            Recorded++;
            Rendering?.Invoke();
            if (Path is null) { context.FillRectangle(localBounds, Brush); }
            else { context.FillPath(Path, Brush); }
        }
    }

    private sealed class RecordingRenderer : ICpuRenderer
    {
        private readonly SkiaCpuRenderer _renderer = new();
        internal int Created { get; private set; }
        internal int Released { get; private set; }
        internal int Draws { get; private set; }
        internal int Reads { get; private set; }
        internal RenderViewport Viewport { get; private set; }
        internal SkiaCpuRenderer.Surface? LastSurface { get; private set; }
        internal Action? Drawing { get; set; }

        public ICpuRenderSurface CreateSurface(int pixelWidth, int pixelHeight)
        {
            Created++;
            LastSurface = _renderer.CreateSurface(pixelWidth, pixelHeight);
            return new Surface(this, LastSurface);
        }

        private sealed class Surface(RecordingRenderer owner, SkiaCpuRenderer.Surface adapter) : ICpuRenderSurface
        {
            public int Stride => adapter.Stride;
            public ReadOnlySpan<byte> GetPixels()
            {
                owner.Reads++;
                return adapter.GetPixels();
            }
            public void Draw(PortableFrame frame, RenderViewport viewport)
            {
                owner.Draws++;
                owner.Viewport = viewport;
                owner.Drawing?.Invoke();
                adapter.Draw(frame, viewport);
            }
            public void Dispose()
            {
                owner.Released++;
                adapter.Dispose();
            }
        }
    }
}
