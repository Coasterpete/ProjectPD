using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform;
using PD.Platform.Windows;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;
using static PD.Tests.Win32WindowIntegrationTests;
using static PD.Tests.WindowsBackendIntegrationTests;

namespace PD.Tests;

[TestClass]
[TestCategory("WindowsIntegration")]
public sealed class WindowsDisplayScalingIntegrationTests
{
    private const uint WmWindowPosChanging = 0x0046;
    private static readonly nint Unaware = -1;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void InitialSizingUsesEffectiveWindowDpiAndRestoresCallerContext(bool resizable)
    {
        OnDesktop(() => WithUnawareContext(() =>
        {
            using var backend = CreateBackend();
            nint callerContext = NativeMethods.GetThreadDpiAwarenessContext();
            var requested = new WindowSize(414.4, 301.5);
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
            {
                InitialClientSize = requested,
                IsResizable = resizable
            });
            nint handle = window.Handle;
            Assert.AreEqual(callerContext, NativeMethods.GetThreadDpiAwarenessContext());
            Assert.AreNotEqual(0, NativeMethods.AreDpiAwarenessContextsEqual(
                GetWindowDpiAwarenessContext(handle), Win32DpiAwareness.PerMonitorV2));
            Assert.IsFalse(window.IsVisible);
            Assert.AreEqual(WindowState.Normal, window.State);
            uint dpi = NativeMethods.GetDpiForWindow(handle);
            Assert.IsGreaterThan(0u, dpi);
            double scale = dpi / 96.0;
            Assert.AreEqual(scale, window.ScaleFactor);

            var expectedPixels = new PixelSize(
                (int)Math.Round(requested.Width * scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(requested.Height * scale, MidpointRounding.AwayFromZero));
            Assert.AreEqual(expectedPixels, ClientPixels(handle));
            AssertPublishedGeometry(window, dpi, expectedPixels);
            Win32DpiAwareness.RunPerMonitorV2(() =>
            {
                Assert.AreNotEqual(0, GetWindowRect(handle, out Rect actual));
                var expected = new Rect { Right = expectedPixels.Width, Bottom = expectedPixels.Height };
                uint style = resizable ? 0x00CF0000u : 0x00CA0000u;
                Assert.AreNotEqual(0, NativeMethods.AdjustWindowRectExForDpi(ref expected, style, 0, 0, dpi));
                Assert.AreEqual(expected.Right - expected.Left, actual.Right - actual.Left);
                Assert.AreEqual(expected.Bottom - expected.Top, actual.Bottom - actual.Top);
                return 0;
            });
            Assert.AreEqual(callerContext, NativeMethods.GetThreadDpiAwarenessContext());
        }));
    }

    [TestMethod]
    public void FailedCreationRestoresCallerContextAndLeavesBackendUsable()
    {
        OnDesktop(() => WithUnawareContext(() =>
        {
            using var backend = CreateBackend();
            nint callerContext = NativeMethods.GetThreadDpiAwarenessContext();
            Win32DpiAwareness.RunPerMonitorV2(() =>
            {
                nint scopedContext = NativeMethods.GetThreadDpiAwarenessContext();
                Assert.AreNotEqual(0, NativeMethods.AreDpiAwarenessContextsEqual(scopedContext, Win32DpiAwareness.PerMonitorV2));
                Assert.AreEqual(scopedContext, Win32DpiAwareness.RunPerMonitorV2(NativeMethods.GetThreadDpiAwarenessContext));
                Assert.AreEqual(scopedContext, NativeMethods.GetThreadDpiAwarenessContext());
                return 0;
            });
            Assert.AreEqual(callerContext, NativeMethods.GetThreadDpiAwarenessContext());
            int attempts = 0;
            using (new ThreadHook(WhCbt, (code, _, _) =>
            {
                if (code != HcbtCreateWnd)
                {
                    return 0;
                }

                attempts++;
                return 1;
            }))
            {
                var failure = Assert.ThrowsExactly<Win32Exception>(() => backend.CreateWindow(new WindowOptions()));
                StringAssert.Contains(failure.Message, nameof(NativeMethods.CreateWindowExW));
            }

            Assert.AreEqual(1, attempts);
            Assert.AreEqual(callerContext, NativeMethods.GetThreadDpiAwarenessContext());
            using var replacement = backend.CreateWindow(new WindowOptions());
            Assert.AreEqual(callerContext, NativeMethods.GetThreadDpiAwarenessContext());
            Assert.IsFalse(replacement.IsVisible);
        }));
    }

    [TestMethod]
    public void SyntheticDpiChangeCanPreserveLogicalSizeAndSuppressDuplicateMessages()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            var logical = new WindowSize(384, 288);
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions { InitialClientSize = logical });
            nint handle = window.Handle;
            uint oldDpi = NativeMethods.GetDpiForWindow(handle);
            uint newDpi = oldDpi == 120 ? 96u : 120u;
            var pixels = new PixelSize(4 * (int)newDpi, 3 * (int)newDpi);
            int scaleEvents = 0;
            window.ScaleChanged += (sender, args) =>
            {
                scaleEvents++;
                Assert.AreSame(window, sender);
                Assert.AreEqual(oldDpi / 96.0, args.PreviousScaleFactor);
                Assert.AreEqual(newDpi / 96.0, args.NewScaleFactor);
                AssertPublishedGeometry(window, newDpi, pixels);
            };
            window.SizeChanged += (_, _) => Assert.Fail("The synthetic scale change preserves the logical size.");

            using var errors = new Win32CallbackErrors.Scope();
            SendSyntheticDpiChange(handle, newDpi, BoundsForClientPixels(handle, pixels));
            Win32Window.ThrowPendingCallbackFailure();
            SendSyntheticDpiChange(handle, newDpi, BoundsForClientPixels(handle, new PixelSize(240, 170)));
            SendMessageW(handle, WmSize, 0, 0);
            Win32Window.ThrowPendingCallbackFailure();
            Assert.AreEqual(1, scaleEvents);
            Assert.AreEqual(logical, window.ClientSize);
            Assert.AreEqual(pixels, ClientPixels(handle));
            Assert.AreEqual(oldDpi, NativeMethods.GetDpiForWindow(handle), "A sent message does not change the monitor DPI.");
        });
    }

    [TestMethod]
    public void SyntheticDpiSequencePublishesAtAllFourRequestedScales()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            var logical = new WindowSize(384, 288);
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions { InitialClientSize = logical });
            nint handle = window.Handle;
            uint monitorDpi = NativeMethods.GetDpiForWindow(handle);
            using var errors = new Win32CallbackErrors.Scope();
            foreach (uint dpi in new uint[] { 120, 144, 192, 96 })
            {
                var pixels = new PixelSize(4 * (int)dpi, 3 * (int)dpi);
                SendSyntheticDpiChange(handle, dpi, BoundsForClientPixels(handle, pixels));
                Win32Window.ThrowPendingCallbackFailure();
                AssertPublishedGeometry(window, dpi, pixels);
                Assert.AreEqual(logical, window.ClientSize);
                Assert.AreEqual(monitorDpi, NativeMethods.GetDpiForWindow(handle));
            }
        });
    }

    [TestMethod]
    public void SyntheticDpiNotificationsStayCoherentAcrossReentrantGeometryChanges()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            uint initialDpi = NativeMethods.GetDpiForWindow(handle);
            uint firstDpi = initialDpi + 24;
            uint secondDpi = initialDpi + 48;
            var firstPixels = new PixelSize(300, 220);
            var secondPixels = new PixelSize(450, 320);
            var notifications = new List<string>();
            WindowSize previousSize = window.ClientSize;
            window.ScaleChanged += (_, args) =>
            {
                if (args.NewScaleFactor == firstDpi / 96.0)
                {
                    notifications.Add("first scale");
                    AssertPublishedGeometry(window, firstDpi, firstPixels);
                    Resize(handle, 20);
                    SendSyntheticDpiChange(handle, secondDpi, BoundsForClientPixels(handle, secondPixels));
                    AssertPublishedGeometry(window, firstDpi, firstPixels);
                }
                else
                {
                    notifications.Add("second scale");
                    Assert.AreEqual(firstDpi / 96.0, args.PreviousScaleFactor);
                    AssertPublishedGeometry(window, secondDpi, secondPixels);
                }
            };
            window.SizeChanged += (_, args) =>
            {
                notifications.Add(window.ScaleFactor == firstDpi / 96.0 ? "first size" : "second size");
                Assert.AreEqual(previousSize, args.PreviousSize);
                Assert.AreEqual(window.ClientSize, args.NewSize);
                previousSize = args.NewSize;
            };

            using var errors = new Win32CallbackErrors.Scope();
            SendSyntheticDpiChange(handle, firstDpi, BoundsForClientPixels(handle, firstPixels));
            Win32Window.ThrowPendingCallbackFailure();
            CollectionAssert.AreEqual(new[] { "first scale", "first size", "second scale", "second size" }, notifications);
            Assert.AreEqual(secondPixels, ClientPixels(handle));
        });
    }

    [TestMethod]
    public void SyntheticDpiReceivedDuringNativePositioningPublishesTheNewestGeometry()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            uint initialDpi = NativeMethods.GetDpiForWindow(handle);
            uint nextDpi = initialDpi + 24;
            uint newestDpi = initialDpi + 48;
            var newestPixels = new PixelSize(420, 305);
            Rect newestBounds = BoundsForClientPixels(handle, newestPixels);
            bool sentNested = false;
            int scaleEvents = 0;
            window.ScaleChanged += (_, args) =>
            {
                scaleEvents++;
                Assert.AreEqual(initialDpi / 96.0, args.PreviousScaleFactor);
                AssertPublishedGeometry(window, newestDpi, newestPixels);
            };
            using (new ThreadHook(WhCallWndProc, (_, _, data) =>
            {
                var message = Marshal.PtrToStructure<CallWindowMessage>(data);
                if (!sentNested && message.Handle == handle && message.Message == WmWindowPosChanging)
                {
                    sentNested = true;
                    SendSyntheticDpiChange(handle, newestDpi, newestBounds);
                }

                return 0;
            }))
            {
                using var errors = new Win32CallbackErrors.Scope();
                SendSyntheticDpiChange(handle, nextDpi, BoundsForClientPixels(handle, new PixelSize(510, 345)));
                Win32Window.ThrowPendingCallbackFailure();
            }

            Assert.IsTrue(sentNested);
            Assert.AreEqual(1, scaleEvents);
            Assert.AreEqual(newestPixels, ClientPixels(handle));
        });
    }

    [TestMethod]
    public void SyntheticScaleHandlerFailurePreservesApplicableResizeAndFailureOrder()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            uint dpi = NativeMethods.GetDpiForWindow(handle) + 24;
            var pixels = new PixelSize(400, 320);
            var primary = new ApplicationException("scale callback failed");
            var secondary = new ApplicationException("size callback failed");
            window.ScaleChanged += (_, _) => ThrowFromHandler(primary);
            int sizeEvents = 0;
            window.SizeChanged += (_, args) =>
            {
                sizeEvents++;
                Assert.AreEqual(window.ClientSize, args.NewSize);
                AssertPublishedGeometry(window, dpi, pixels);
                ThrowFromHandler(secondary);
            };

            using var errors = new Win32CallbackErrors.Scope();
            SendSyntheticDpiChange(handle, dpi, BoundsForClientPixels(handle, pixels));
            Assert.AreSame(primary, Assert.ThrowsExactly<ApplicationException>(Win32Window.ThrowPendingCallbackFailure));
            StringAssert.Contains(primary.StackTrace, nameof(ThrowFromHandler));
            StringAssert.Contains(secondary.StackTrace, nameof(ThrowFromHandler));
            CollectionAssert.AreEqual(new[] { secondary }, (List<Exception>)primary.Data[Win32CallbackErrors.SecondaryFailuresKey]!);
            Assert.AreEqual(1, sizeEvents);
            AssertPublishedGeometry(window, dpi, ClientPixels(handle));
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SyntheticScaleHandlerCanCloseOrDisposeBeforePairedResize(bool dispose)
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            uint dpi = NativeMethods.GetDpiForWindow(handle) + 24;
            int closing = 0;
            int closed = 0;
            window.Closing += (_, _) => closing++;
            window.Closed += (_, _) => closed++;
            window.ScaleChanged += (_, _) =>
            {
                if (dispose)
                {
                    window.Dispose();
                }
                else
                {
                    window.Close();
                }
            };
            window.SizeChanged += (_, _) => Assert.Fail("A closed window cannot deliver the paired resize.");

            using var errors = new Win32CallbackErrors.Scope();
            SendSyntheticDpiChange(handle, dpi, BoundsForClientPixels(handle, new PixelSize(350, 270)));
            Win32Window.ThrowPendingCallbackFailure();
            Assert.AreEqual(dispose ? 0 : 1, closing);
            Assert.AreEqual(1, closed);
            Assert.AreEqual(0, IsWindow(handle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            if (dispose)
            {
                Assert.ThrowsExactly<ObjectDisposedException>(() => _ = window.ScaleFactor);
            }
            else
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.ClientSizeInPixels);
            }
        });
    }

    [TestMethod]
    public void NativeDestructionDuringSyntheticDpiPositioningEndsTransitionAndCleansUp()
    {
        OnDesktop(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            uint dpi = NativeMethods.GetDpiForWindow(handle) + 24;
            int closed = 0;
            window.Closed += (_, _) => closed++;
            window.ScaleChanged += (_, _) => Assert.Fail("The window was destroyed before publication.");
            window.SizeChanged += (_, _) => Assert.Fail("The window was destroyed before publication.");

            using (new ThreadHook(WhCallWndProc, (_, _, data) =>
            {
                var message = Marshal.PtrToStructure<CallWindowMessage>(data);
                if (message.Handle == handle && message.Message == WmWindowPosChanging)
                {
                    window.Dispose();
                }

                return 0;
            }))
            {
                using var errors = new Win32CallbackErrors.Scope();
                SendSyntheticDpiChange(handle, dpi, BoundsForClientPixels(handle, new PixelSize(410, 290)));
                // Win32 may report success or failure if the window disappears during the call.
                try
                {
                    Win32Window.ThrowPendingCallbackFailure();
                }
                catch (Win32Exception failure)
                {
                    StringAssert.Contains(failure.Message, nameof(NativeMethods.SetWindowPos));
                }
            }

            Assert.AreEqual(1, closed);
            Assert.AreEqual(0, IsWindow(handle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            using var replacement = backend.CreateWindow(new WindowOptions());
            Assert.IsFalse(replacement.IsVisible);
        });
    }

    [TestMethod]
    public void FailedDpiPositioningPublishesActualClientGeometryAndPreservesTheNativeFailure()
    {
        OnDesktop(() =>
        {
            using var backend = new WindowsPlatformBackend();
            backend.Initialize();
            using var windowClass = Win32WindowClass.Register();
            using var nativeWindow = new Win32Window(windowClass, (_, _, _) =>
                NativeMethods.SetWindowPos(0, 0, 0, 0, 0, 0, SwpNoZOrder | SwpNoActivate));
            nativeWindow.Create(new WindowOptions());
            using var window = new Win32PlatformWindow(backend);
            window.Attach(nativeWindow);
            nint handle = window.Handle;
            uint dpi = NativeMethods.GetDpiForWindow(handle) + 24;
            PixelSize original = ClientPixels(handle);
            var callbackFailure = new ApplicationException("scale callback after positioning failure");
            window.ScaleChanged += (_, _) =>
            {
                AssertPublishedGeometry(window, dpi, original);
                ThrowFromHandler(callbackFailure);
            };
            int sizeEvents = 0;
            window.SizeChanged += (_, _) => sizeEvents++;

            using var errors = new Win32CallbackErrors.Scope();
            SendSyntheticDpiChange(handle, dpi, BoundsForClientPixels(handle, new PixelSize(410, 290)));
            var failure = Assert.ThrowsExactly<Win32Exception>(Win32Window.ThrowPendingCallbackFailure);
            StringAssert.Contains(failure.Message, nameof(NativeMethods.SetWindowPos));
            CollectionAssert.AreEqual(new[] { callbackFailure }, (List<Exception>)failure.Data[Win32CallbackErrors.SecondaryFailuresKey]!);
            Assert.AreEqual(1, sizeEvents);
            Assert.AreEqual(original, ClientPixels(handle));
            AssertPublishedGeometry(window, dpi, original);
            window.Dispose();
            Assert.AreEqual(0, IsWindow(handle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
        });
    }

    private void OnDesktop(Action action) => RunOnDesktopThread(TestContext, action);

    private static void WithUnawareContext(Action action)
    {
        nint previous = NativeMethods.SetThreadDpiAwarenessContext(Unaware);
        Assert.AreNotEqual((nint)0, previous);
        try
        {
            action();
        }
        finally
        {
            Assert.AreNotEqual((nint)0, NativeMethods.SetThreadDpiAwarenessContext(previous));
        }
    }

    private static void AssertPublishedGeometry(IPlatformWindow window, uint dpi, PixelSize pixels)
    {
        double scale = dpi / 96.0;
        Assert.AreEqual(scale, window.ScaleFactor);
        Assert.AreEqual(pixels, window.ClientSizeInPixels);
        Assert.AreEqual(new WindowSize(pixels.Width / scale, pixels.Height / scale), window.ClientSize);
    }

    private static PixelSize ClientPixels(nint handle) => Win32DpiAwareness.RunPerMonitorV2(() =>
    {
        Assert.AreNotEqual(0, NativeMethods.GetClientRect(handle, out Rect rect));
        return new PixelSize(rect.Right - rect.Left, rect.Bottom - rect.Top);
    });

    // A synthetic message changes the framework's reported DPI without changing the real native frame.
    private static Rect BoundsForClientPixels(nint handle, PixelSize pixels) => Win32DpiAwareness.RunPerMonitorV2(() =>
    {
        Assert.AreNotEqual(0, GetWindowRect(handle, out Rect bounds));
        PixelSize before = ClientPixels(handle);
        bounds.Right += pixels.Width - before.Width;
        bounds.Bottom += pixels.Height - before.Height;
        return bounds;
    });

    private static void SendSyntheticDpiChange(nint handle, uint dpi, Rect bounds)
    {
        nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<Rect>());
        try
        {
            Marshal.StructureToPtr(bounds, pointer, fDeleteOld: false);
            SendMessageW(handle, WmDpiChanged, (dpi << 16) | dpi, pointer);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindowDpiAwarenessContext(nint hwnd);
}
