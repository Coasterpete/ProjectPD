using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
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
public sealed class WindowsRenderingTests
{
    private static readonly PortableFrame Red = new(new DrawingCommandList(), new(255, 0, 0));
    private static readonly PortableFrame Blue = new(new DrawingCommandList(), new(0, 0, 255));

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CachedPathFollowsNativeSurfaceLifetimeAcrossInvalidationResizeAndClose()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            var draw = new DrawingContext();
            var path = new Path2D([new(new(10, 10),
                [new LinePathSegment2D(new(80, 10)), new LinePathSegment2D(new(10, 80))], isClosed: true)]);
            draw.FillPath(path, new SolidBrush(new(0, 0, 255)));
            var frame = new PortableFrame(draw.Finish(), new(255, 255, 255));
            using var attachment = WindowsRendering.Attach(window, renderer, frame);
            window.IsVisible = true;
            nint handle = window.Handle;
            PaintNow(handle);
            SkiaCpuRenderer.Surface first = renderer.LastSurface!;
            for (int i = 0; i < 12; i++)
            {
                attachment.Invalidate();
                PaintNow(handle);
            }
            Assert.AreEqual(1L, first.GetReplayStatistics().Paths.Created);
            Assert.AreEqual(12L, first.GetReplayStatistics().Paths.Hits);
            Assert.AreNotEqual(0, NativeMethods.SetWindowPos(handle, 0, 0, 0, 420, 290,
                SwpNoMove | SwpNoZOrder | SwpNoActivate));
            PaintNow(handle);
            SkiaCpuRenderer.Surface replacement = renderer.LastSurface!;
            Assert.AreNotSame(first, replacement);
            Assert.AreEqual(0, first.GetReplayStatistics().Paths.Live);
            Assert.AreEqual(1L, replacement.GetReplayStatistics().Paths.Created);
            int sample = (int)(20 * window.ScaleFactor);
            Assert.AreEqual(0x00FF0000u, ReadClientPixel(handle, sample, sample));
            window.Close();
            Assert.AreEqual(0, replacement.GetReplayStatistics().Paths.Live);
        });
    }

    [TestMethod]
    public void PhaseCResourcesPresentThroughNativeWindow()
    {
        OnDesktop(() =>
        {
            var services = SkiaAssetServices.Create();
            using Stream fontStream = typeof(WindowsRenderingTests).Assembly
                .GetManifestResourceStream("ProjectPD.Fonts.NotoSans-Regular.ttf")!;
            PD.Rendering.Text.FontFace face = services.Fonts.Load(fontStream);
            var layout = services.Text.Layout("H", services.CreateFontCollection([face]), new(new(face, 24)));
            byte[] png = PhaseCImageTests.Encode(SkiaSharp.SKEncodedImageFormat.Png, 1, 1, [SkiaSharp.SKColors.Red]);
            var svg = PD.Rendering.Vector.SvgAssetCodec.Import("""
                <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><rect width="10" height="10" fill="blue"/></svg>
                """u8);
            var draw = new DrawingContext();
            draw.DrawImage(services.Images.Decode(png), new(10, 10, 24, 24));
            draw.DrawVectorAsset(svg, new(45, 10, 24, 24));
            draw.DrawText(layout, new(80, 10), new SolidBrush(new(0, 255, 0)));
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            using var attachment = WindowsRendering.Attach(window, new SkiaCpuRenderer(), new(draw.Finish(), new(0, 0, 0)));
            window.IsVisible = true;
            PaintNow(window.Handle);
            double scale = window.ScaleFactor;

            Assert.AreEqual(0x000000FFu, ReadClientPixel(window.Handle, (int)(20 * scale), (int)(20 * scale)));
            Assert.AreEqual(0x00FF0000u, ReadClientPixel(window.Handle, (int)(55 * scale), (int)(20 * scale)));
            bool visible = false;
            for (int x = (int)(80 * scale); x < 103 * scale && !visible; x++)
            {
                for (int y = (int)(12 * scale); y < 42 * scale && !visible; y++)
                {
                    visible = (ReadClientPixel(window.Handle, x, y) & 0x0000FF00u) != 0;
                }
            }
            Assert.IsTrue(visible);
        });
    }

    [TestMethod]
    public void InitialPaintPresentsTopDownBgraAndNativeExposureRedraws()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var scene = new PrototypeScene(new(23, 47, 89),
                [new PrototypeCommand.FillRectangle(new(24, 20, 40, 40), new(187, 53, 29)),
                 new PrototypeCommand.FillRectangle(new(24, 120, 40, 40), new(31, 103, 191))]);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, PrototypeDrawing.FrameFor(scene));
            window.IsVisible = true;
            PaintNow(window.Handle);
            Assert.AreEqual(1, renderer.Draws);
            RenderViewport viewport = renderer.LastViewport;
            Assert.AreEqual(window.ClientSizeInPixels.Width, viewport.PixelWidth);
            Assert.AreEqual(0x001D35BBu, ReadClientPixel(window.Handle, (int)(40 * viewport.ScaleFactor), (int)(40 * viewport.ScaleFactor)));
            Assert.AreEqual(0x00BF671Fu, ReadClientPixel(window.Handle, (int)(40 * viewport.ScaleFactor), (int)(140 * viewport.ScaleFactor)));
            Assert.AreEqual(0x00592F17u, ReadClientPixel(window.Handle, 8, 8));

            Assert.AreNotEqual(0, NativeMethods.InvalidateRect(window.Handle, 0, 1));
            PaintNow(window.Handle);
            Assert.AreEqual(2, renderer.Draws);
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(window.Handle, 0, 0));
            PaintNow(window.Handle);
            Assert.AreEqual(2, renderer.Draws);
        });
    }

    [TestMethod]
    public void BurstsCoalesceAndReentrantSceneChangesRejectTheOldFrame()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            var native = Win32Window.FindAssociatedWindow(window.Handle)!;
            int invalidations = 0;
            using var attachment = native.AttachRendering(renderer, Red, hwnd =>
            {
                invalidations++;
                return NativeMethods.InvalidateRect(hwnd, 0, 0);
            });

            window.IsVisible = true;
            PaintNow(window.Handle);
            int queued = invalidations;
            for (int index = 0; index < 10; index++)
            {
                attachment.Invalidate();
            }
            Assert.AreEqual(queued + 1, invalidations);
            attachment.SetFrame(Blue);
            Assert.AreEqual(queued + 1, invalidations);
            renderer.BeforeDraw = () =>
            {
                renderer.BeforeDraw = null;
                attachment.SetFrame(Red);
                Assert.AreNotEqual(0, NativeMethods.InvalidateRect(window.Handle, 0, 0));
                PaintNow(window.Handle);
                Assert.AreEqual(2, renderer.Draws);
            };

            PaintNow(window.Handle);
            Assert.AreSame(Blue, renderer.LastFrame);
            Assert.AreEqual(1, renderer.Reads, "The obsolete frame must never be borrowed for GDI.");
            Assert.AreNotEqual(0, NativeMethods.GetUpdateRect(window.Handle, 0, 0));
            PaintNow(window.Handle);
            Assert.AreEqual(3, renderer.Draws);
            Assert.AreSame(Red, renderer.LastFrame);
            Assert.AreEqual(2, renderer.Reads);
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(window.Handle, 0, 0));
        });
    }

    [TestMethod]
    public void ReplacingTheViewPresentsTheSameCommandsAtTheNewPosition()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            var context = new DrawingContext();
            context.FillRectangle(new(8, 8, 14, 14),
                new LinearGradientBrush(new(12, 8), new(20, 8), [new(0, new(242, 64, 39)), new(1, new(50, 180, 201))]));
            DrawingCommandList commands = context.Finish();
            var initial = new PortableFrame(commands, new(8, 16, 24));
            var replaced = new PortableFrame(commands, initial.ClearColor, new(2, 0, 0, 2, 34, 18));
            using var attachment = WindowsRendering.Attach(window, renderer, initial);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            PaintNow(hwnd);
            Assert.AreSame(initial, renderer.LastFrame);
            double scale = renderer.LastViewport.ScaleFactor;
            Assert.AreEqual(0x002740F2u, At(10, 12));
            Assert.AreEqual(0x00181008u, At(54, 42));

            attachment.SetFrame(replaced);
            PaintNow(hwnd);
            Assert.AreSame(replaced, renderer.LastFrame);
            Assert.AreSame(initial.Commands, renderer.LastFrame!.Commands);
            Assert.AreEqual(scale, renderer.LastViewport.ScaleFactor);
            Assert.AreEqual(0x00181008u, At(10, 12));
            Assert.AreEqual(0x002740F2u, At(54, 42));
            Assert.AreEqual(1, renderer.Allocations);
            Assert.AreEqual(0, renderer.Releases);

            Assert.ThrowsExactly<ArgumentException>(() => attachment.SetFrame(new(commands, default)));
            Assert.ThrowsExactly<ArgumentNullException>(() => attachment.SetFrame(null!));
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(hwnd, 0, 0));
            ForceExposure(hwnd);
            PaintNow(hwnd);
            Assert.AreSame(replaced, renderer.LastFrame);
            Assert.AreEqual(0x002740F2u, At(54, 42));
            attachment.Dispose();
            Assert.AreEqual(1, renderer.Releases);

            uint At(int x, int y) => ReadClientPixel(hwnd, (int)(x * scale), (int)(y * scale));
        });
    }

    [TestMethod]
    public void FailedGradientFrameNeverLendsPixelsAndReplacementRecovers()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            PaintNow(hwnd);

            var context = new DrawingContext();
            context.FillRectangle(new(0, 0, 32, 32), new RadialGradientBrush(default, double.Epsilon,
                [new(0, new(0, 0, 0, 120)), new(1, new(0, 0, 255))]));
            attachment.SetFrame(new(context.Finish(), new(0, 255, 0)));
            var failure = Assert.ThrowsExactly<DrawingConversionException>(() => PaintNow(hwnd));
            StringAssert.Contains(failure.Message, "gradient radius");
            StringAssert.Contains(failure.StackTrace!, nameof(SkiaCpuRenderer.Surface.Draw));
            Assert.AreEqual(1, renderer.Reads);
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(hwnd, 0, 0));
            PaintNow(hwnd);
            Assert.AreEqual(2, renderer.Draws);

            attachment.SetFrame(Blue);
            PaintNow(hwnd);
            Assert.AreSame(Blue, renderer.LastFrame);
            Assert.AreEqual(2, renderer.Reads);
            Assert.AreEqual(1, renderer.Allocations);
            Assert.AreEqual(0x00FF0000u, ReadClientPixel(hwnd, 8, 8));
        });
    }

    [TestMethod]
    public void ResizeRecreatesTheSurfaceAndScaleOnlyRefreshesTheViewport()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            PaintNow(hwnd);
            Assert.AreEqual(1, renderer.Allocations);

            Assert.AreNotEqual(0, GetWindowRect(hwnd, out Rect bounds));
            uint dpi = window.ScaleFactor == 1.5 ? 120u : 144u;
            nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<Rect>());
            try
            {
                Marshal.StructureToPtr(bounds, pointer, fDeleteOld: false);
                SendMessageW(hwnd, WmDpiChanged, (dpi << 16) | dpi, pointer);
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }

            PaintNow(hwnd);
            Assert.AreEqual(1, renderer.Allocations);
            Assert.AreEqual(dpi / 96.0, renderer.LastViewport.ScaleFactor);
            Assert.AreEqual(window.ClientSize.Width, renderer.LastViewport.LogicalWidth);

            Resize(hwnd, 71);
            Resize(hwnd, 29);
            PaintNow(hwnd);
            Assert.AreEqual(2, renderer.Allocations);
            Assert.AreEqual(1, renderer.Releases);
            Assert.AreEqual(window.ClientSizeInPixels.Width, renderer.LastViewport.PixelWidth);
            Assert.AreEqual(window.ClientSizeInPixels.Height, renderer.LastViewport.PixelHeight);
        });
    }

    [TestMethod]
    public void HiddenMinimizedAndEmptyClientsSuspendAndRestoreDrawsLatestScene()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            nint hwnd = window.Handle;
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            attachment.Invalidate();
            PaintNow(hwnd);
            Assert.AreEqual(0, renderer.Allocations);

            window.IsVisible = true;
            PaintNow(hwnd);
            Assert.AreEqual(1, renderer.Draws);
            window.State = WindowState.Minimized;
            attachment.SetFrame(Blue);
            ForceExposure(hwnd);
            PaintNow(hwnd);
            Assert.AreEqual(1, renderer.Draws);

            window.State = WindowState.Normal;
            PaintNow(hwnd);
            Assert.IsTrue(renderer.Draws >= 2);
            Assert.AreSame(Blue, renderer.LastFrame);
            Assert.AreNotEqual(0, GetWindowRect(hwnd, out Rect bounds));
            PixelSize visibleSize = window.ClientSizeInPixels;
            const uint noSendChanging = 0x0400;
            const uint resizeFlags = SwpNoMove | SwpNoZOrder | SwpNoActivate | noSendChanging;
            Assert.AreNotEqual(0, NativeMethods.SetWindowPos(hwnd, 0, 0, 0,
                bounds.Right - bounds.Left - visibleSize.Width,
                bounds.Bottom - bounds.Top - visibleSize.Height, resizeFlags));
            Assert.IsTrue(window.ClientSizeInPixels.Width == 0 || window.ClientSizeInPixels.Height == 0);
            int drawsBeforeEmpty = renderer.Draws;
            attachment.SetFrame(Red);
            ForceExposure(hwnd);
            PaintNow(hwnd);
            Assert.AreEqual(drawsBeforeEmpty, renderer.Draws);

            Assert.AreNotEqual(0, NativeMethods.SetWindowPos(hwnd, 0, 0, 0,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, resizeFlags));
            PaintNow(hwnd);
            Assert.IsTrue(renderer.Draws > drawsBeforeEmpty);
            Assert.AreSame(Red, renderer.LastFrame);

            window.IsVisible = false;
            int drawsBeforeHide = renderer.Draws;
            attachment.SetFrame(Blue);
            ForceExposure(hwnd);
            PaintNow(hwnd);
            Assert.AreEqual(drawsBeforeHide, renderer.Draws);
            window.IsVisible = true;
            PaintNow(hwnd);
            Assert.IsTrue(renderer.Draws > drawsBeforeHide);
            Assert.AreSame(Blue, renderer.LastFrame);
        });
    }

    [TestMethod]
    public void AttachRollsBackInitialInvalidationAndRejectsDuplicateOrWrongThread()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            window.IsVisible = true;
            var renderer = new RecordingRenderer();
            var native = Win32Window.FindAssociatedWindow(window.Handle)!;
            Assert.ThrowsExactly<Win32Exception>(() => native.AttachRendering(renderer, Red, _ => 0));
            Assert.AreEqual(0, renderer.Allocations);
            Assert.ThrowsExactly<ArgumentException>(() => WindowsRendering.Attach(window, renderer, new(new DrawingCommandList(), default)));

            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            Assert.ThrowsExactly<InvalidOperationException>(() => WindowsRendering.Attach(window, renderer, Red));
            Task.Run(() =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(attachment.Invalidate);
                Assert.ThrowsExactly<InvalidOperationException>(attachment.Dispose);
            }).GetAwaiter().GetResult();
            PaintNow(window.Handle);
            Assert.AreEqual(1, renderer.Draws);
        });
    }

    [TestMethod]
    public void RestoreSchedulesOneFollowUpPaintAndLeavesTheWindowIdle()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            PaintNow(hwnd);
            window.State = WindowState.Minimized;
            window.State = WindowState.Normal;
            PaintNow(hwnd);
            int restoredDraws = renderer.Draws;
            Assert.IsTrue(restoredDraws >= 2);

            Message timer = default;
            Assert.IsTrue(SpinWait.SpinUntil(
                () => NativeMethods.PeekMessageW(out timer, hwnd, WmTimer, WmTimer, PmRemove) != 0,
                TimeSpan.FromSeconds(2)));
            using var scope = new Win32CallbackErrors.Scope();
            NativeMethods.DispatchMessageW(in timer);
            Win32Window.ThrowPendingCallbackFailure();
            PaintNow(hwnd);
            Assert.AreEqual(restoredDraws + 1, renderer.Draws);
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(hwnd, 0, 0));

            // A queued duplicate delivery for the canceled native timer cannot schedule another paint.
            NativeMethods.DispatchMessageW(in timer);
            Win32Window.ThrowPendingCallbackFailure();
            PaintNow(hwnd);
            Assert.AreEqual(restoredDraws + 1, renderer.Draws);
        });
    }

    [TestMethod]
    public void AllocationAndPresentationFailuresValidateAndRequireANewTrigger()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var original = new ApplicationException("injected allocation failure");
            var renderer = new RecordingRenderer { BeforeAllocate = () => ThrowFromHandler(original) };
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            Assert.AreSame(original, Assert.ThrowsExactly<ApplicationException>(() => PaintNow(hwnd)));
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(hwnd, 0, 0));
            PaintNow(hwnd);
            Assert.AreEqual(1, renderer.Allocations);

            renderer.BeforeAllocate = null;
            attachment.Invalidate();
            PaintNow(hwnd);
            Assert.AreEqual(2, renderer.Allocations);
            Assert.AreEqual(1, renderer.Draws);
            renderer.BadStride = true;
            attachment.Invalidate();
            var presentation = Assert.ThrowsExactly<ArgumentException>(() => PaintNow(hwnd));
            StringAssert.Contains(presentation.StackTrace!, nameof(Win32Presentation.Transfer));
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(hwnd, 0, 0));
            PaintNow(hwnd);
            Assert.AreEqual(2, renderer.Draws);
            renderer.BadStride = false;
            ForceExposure(hwnd);
            PaintNow(hwnd);
            Assert.AreEqual(3, renderer.Draws);
        });
    }

    [TestMethod]
    public void ReentrantResizeRejectsAnObsoleteFrameAndPreservesTheFinalSize()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            renderer.BeforeDraw = () =>
            {
                renderer.BeforeDraw = null;
                Resize(hwnd, 55);
            };
            PaintNow(hwnd);
            Assert.AreEqual(0, renderer.Reads);
            PaintNow(hwnd);
            Assert.AreEqual(1, renderer.Reads);
            Assert.AreEqual(2, renderer.Allocations);
            Assert.AreEqual(window.ClientSizeInPixels.Width, renderer.LastViewport.PixelWidth);
        });
    }

    [TestMethod]
    public void PaintDuringGeometryDeliveryDefersToTheStableSnapshot()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            PaintNow(hwnd);
            int callbacks = 0;
            window.SizeChanged += (_, _) =>
            {
                callbacks++;
                ForceExposure(hwnd);
                PaintNow(hwnd);
                Assert.AreEqual(1, renderer.Draws);
            };
            Resize(hwnd, 55);
            Assert.AreEqual(1, callbacks);
            PaintNow(hwnd);
            Assert.AreEqual(2, renderer.Draws);
            Assert.AreEqual(window.ClientSizeInPixels.Width, renderer.LastViewport.PixelWidth);
        });
    }

    [TestMethod]
    public void NativePresenterDistinguishesEmptyClipFromInvalidDeviceContext()
    {
        OnDesktop(() =>
        {
            byte[] pixels = [255, 0, 0, 255];
            var failure = Assert.ThrowsExactly<Win32Exception>(
                () => Win32Presentation.Transfer(0, 1, 1, 4, pixels));
            StringAssert.Contains(failure.Message, nameof(NativeMethods.SetDIBitsToDevice));

            nint dc = CreateCompatibleDC(0);
            Assert.AreNotEqual((nint)0, dc);
            try
            {
                Assert.IsTrue(Win32Presentation.HasVisibleClip(dc));
                nint empty = CreateRectRgn(0, 0, 0, 0);
                Assert.AreNotEqual((nint)0, empty);
                try
                {
                    Assert.AreEqual(1, SelectClipRgn(dc, empty));
                    Assert.IsFalse(Win32Presentation.HasVisibleClip(dc));
                }
                finally
                {
                    Assert.AreNotEqual(0, DeleteObject(empty));
                }
            }
            finally
            {
                Assert.AreNotEqual(0, DeleteDC(dc));
            }
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReentrantDetachOrExternalDestructionDefersDisposalUntilDrawReturns(bool destroy)
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            int closed = 0;
            window.Closed += (_, _) => closed++;
            renderer.BeforeDraw = () =>
            {
                if (destroy)
                {
                    Assert.AreNotEqual(0, NativeMethods.DestroyWindow(hwnd));
                }
                else
                {
                    attachment.Dispose();
                }
                Assert.AreEqual(0, renderer.Releases);
            };
            PaintNow(hwnd);
            Assert.AreEqual(1, renderer.Releases);
            Assert.AreEqual(0, renderer.Reads);
            Assert.AreEqual(destroy ? 1 : 0, closed);
            Assert.ThrowsExactly<ObjectDisposedException>(attachment.Invalidate);
            attachment.Dispose();
            Assert.AreEqual(1, renderer.Releases);
        });
    }

    [TestMethod]
    public void CanceledCloseKeepsSurfaceAndBackendReleasesEachWindowOnce()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var first = NewWindow(backend);
            var second = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
            {
                InitialClientSize = new WindowSize(280, 210)
            });
            Assert.AreNotEqual(0, NativeMethods.SetWindowPos(second.Handle, -1, 650, 50, 0, 0, SwpNoSize | SwpNoActivate));
            var renderer = new RecordingRenderer();
            using var firstAttachment = WindowsRendering.Attach(first, renderer, Red);
            using var secondAttachment = WindowsRendering.Attach(second, renderer, Blue);
            first.IsVisible = true;
            second.IsVisible = true;
            PaintNow(first.Handle);
            PaintNow(second.Handle);
            Assert.AreEqual(2, renderer.Allocations);
            Assert.AreEqual(0x000000FFu, ReadClientPixel(first.Handle, 20, 20));
            Assert.AreEqual(0x00FF0000u, ReadClientPixel(second.Handle, 20, 20));

            first.Closing += (_, args) => args.Cancel = true;
            first.Close();
            Assert.AreEqual(0, renderer.Releases);
            backend.Dispose();
            Assert.AreEqual(2, renderer.Releases);
            Assert.ThrowsExactly<ObjectDisposedException>(firstAttachment.Invalidate);
            Assert.ThrowsExactly<ObjectDisposedException>(secondAttachment.Invalidate);
            second.Dispose();
        });
    }

    [TestMethod]
    public void HostPaintFailureKeepsIdentityAndBackendDisposesAfterDispatchFailure()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var original = new ApplicationException("host paint failure");
            var renderer = new RecordingRenderer { BeforeDraw = () => ThrowFromHandler(original) };
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            Assert.AreNotEqual(0, UpdateWindow(window.Handle)); // Host call without a ProjectPD scope.
            Assert.AreEqual(0, NativeMethods.GetUpdateRect(window.Handle, 0, 0));
            Assert.AreSame(original, Assert.ThrowsExactly<ApplicationException>(backend.Dispatcher.Run));
            StringAssert.Contains(original.StackTrace!, nameof(ThrowFromHandler));
            backend.Dispose();
            Assert.AreEqual(1, renderer.Releases);
        });
    }

    [TestMethod]
    public void FailedDestroyDetachesAndAllowsFreshAttachmentBeforeRetry()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = NewWindow(backend);
            var renderer = new RecordingRenderer();
            using var attachment = WindowsRendering.Attach(window, renderer, Red);
            window.IsVisible = true;
            nint hwnd = window.Handle;
            PaintNow(hwnd);
            const int whCbt = 5;
            const int hcbtDestroyWnd = 4;
            using (new ThreadHook(whCbt, (code, handle, _) => code == hcbtDestroyWnd && (nint)handle == hwnd ? 1 : 0))
            {
                Assert.ThrowsExactly<Win32Exception>(window.Close);
                Assert.AreEqual(1, renderer.Releases);
                Assert.AreEqual(hwnd, window.Handle);
                Assert.ThrowsExactly<ObjectDisposedException>(attachment.Invalidate);
            }
            using var replacement = WindowsRendering.Attach(window, renderer, Blue);
            PaintNow(hwnd);
            Assert.AreEqual(2, renderer.Allocations);
            window.Close();
            Assert.AreEqual(2, renderer.Releases);
        });
    }

    private void OnDesktop(Action action) => RunOnDesktopThread(TestContext, action);

    private static Win32PlatformWindow NewWindow(IPlatformBackend backend)
    {
        var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
        {
            InitialClientSize = new WindowSize(340, 240)
        });
        Assert.AreNotEqual(0, NativeMethods.SetWindowPos(window.Handle, -1, 50, 50, 0, 0, SwpNoSize | SwpNoActivate));
        return window;
    }

    private static void PaintNow(nint handle)
    {
        using var scope = new Win32CallbackErrors.Scope();
        Assert.AreNotEqual(0, UpdateWindow(handle));
        Win32Window.ThrowPendingCallbackFailure();
    }

    private static void ForceExposure(nint handle) => Assert.AreNotEqual(0, NativeMethods.InvalidateRect(handle, 0, 0));

    private static uint ReadClientPixel(nint handle, int x, int y)
    {
        nint dc = GetDC(handle);
        Assert.AreNotEqual((nint)0, dc);
        try
        {
            return GetPixel(dc, x, y);
        }
        finally
        {
            Assert.AreEqual(1, ReleaseDC(handle, dc));
        }
    }

    private sealed class RecordingRenderer : ICpuRenderer
    {
        private readonly SkiaCpuRenderer _renderer = new();

        internal int Allocations { get; private set; }
        internal int Releases { get; private set; }
        internal int Draws { get; private set; }
        internal int Reads { get; private set; }
        internal bool BadStride { get; set; }
        internal Action? BeforeAllocate { get; set; }
        internal Action? BeforeDraw { get; set; }
        internal RenderViewport LastViewport { get; private set; }
        internal PortableFrame? LastFrame { get; private set; }
        internal SkiaCpuRenderer.Surface? LastSurface { get; private set; }

        public ICpuRenderSurface CreateSurface(int pixelWidth, int pixelHeight)
        {
            Allocations++;
            BeforeAllocate?.Invoke();
            LastSurface = _renderer.CreateSurface(pixelWidth, pixelHeight);
            return new RecordingSurface(this, LastSurface);
        }

        private sealed class RecordingSurface(RecordingRenderer owner, ICpuRenderSurface surface) : ICpuRenderSurface
        {
            public int Stride => owner.BadStride ? surface.Stride + 4 : surface.Stride;

            public void Draw(PortableFrame frame, RenderViewport viewport)
            {
                owner.Draws++;
                owner.LastFrame = frame;
                owner.LastViewport = viewport;
                owner.BeforeDraw?.Invoke();
                surface.Draw(frame, viewport);
            }

            public ReadOnlySpan<byte> GetPixels()
            {
                owner.Reads++;
                return surface.GetPixels();
            }

            public void Dispose()
            {
                owner.Releases++;
                surface.Dispose();
            }
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int UpdateWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseDC(nint hwnd, nint dc);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint GetPixel(nint dc, int x, int y);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int SelectClipRgn(nint dc, nint region);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int DeleteObject(nint value);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int DeleteDC(nint dc);
}
