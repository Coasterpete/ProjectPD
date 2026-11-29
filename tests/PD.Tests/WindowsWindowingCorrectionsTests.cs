using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform;
using PD.Platform.Windows;
using static PD.Tests.Win32WindowIntegrationTests;
using static PD.Tests.WindowsBackendIntegrationTests;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Tests;

[TestClass]
[TestCategory("WindowsIntegration")]
public sealed class WindowsWindowingCorrectionsTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(true, true, false)]
    [DataRow(false, false, true)]
    public void NestedRestoreFinishesMaximizeNotificationsBeforePublishingGeometry(
        bool throwInSubscriber, bool disposeInSubscriber, bool supersedeRestore)
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
            {
                InitialClientSize = new WindowSize(360, 250)
            });
            window.IsVisible = true;
            nint handle = window.Handle;
            WindowSize normalSize = window.ClientSize;
            PixelSize normalPixels = window.ClientSizeInPixels;
            double scale = window.ScaleFactor;
            WindowSize maximizedSize = default;
            PixelSize maximizedPixels = default;
            var failure = new ApplicationException("maximize resize subscriber");
            var notifications = new List<string>();
            int closed = 0;

            window.Closed += (_, _) => closed++;
            window.SizeChanged += (_, args) =>
            {
                if (args.PreviousSize == normalSize)
                {
                    notifications.Add("A maximized");
                    maximizedSize = args.NewSize;
                    maximizedPixels = window.ClientSizeInPixels;
                    window.State = WindowState.Normal;
                    Assert.AreEqual(WindowState.Normal, window.State);
                    Assert.AreEqual(normalPixels, ReadNativePixels(handle));
                    Assert.AreEqual(maximizedSize, window.ClientSize);
                    Assert.AreEqual(maximizedPixels, window.ClientSizeInPixels);
                    if (supersedeRestore)
                    {
                        window.State = WindowState.Maximized;
                    }
                }
                else
                {
                    notifications.Add("A restored");
                    Assert.AreEqual(maximizedSize, args.PreviousSize);
                    Assert.AreEqual(normalSize, args.NewSize);
                }
            };
            window.SizeChanged += (_, args) =>
            {
                bool maximized = args.PreviousSize == normalSize;
                notifications.Add(maximized ? "B maximized" : "B restored");
                Assert.AreEqual(args.NewSize, window.ClientSize);
                Assert.AreEqual(scale, window.ScaleFactor);
                Assert.AreEqual(maximized ? maximizedPixels : normalPixels, window.ClientSizeInPixels);
                PixelSize published = window.ClientSizeInPixels;
                Assert.AreEqual(new WindowSize(published.Width / scale, published.Height / scale), args.NewSize);
                if (maximized && disposeInSubscriber)
                {
                    window.Dispose();
                }

                if (maximized && throwInSubscriber)
                {
                    ThrowFromHandler(failure);
                }
            };

            if (throwInSubscriber)
            {
                Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(() => window.State = WindowState.Maximized));
                StringAssert.Contains(failure.StackTrace, nameof(ThrowFromHandler));
            }
            else
            {
                window.State = WindowState.Maximized;
            }

            Assert.AreNotEqual(normalSize, maximizedSize);
            if (disposeInSubscriber)
            {
                CollectionAssert.AreEqual(new[] { "A maximized", "B maximized" }, notifications);
                Assert.AreEqual(1, closed);
                Assert.AreEqual(0, IsWindow(handle));
                Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
                Assert.ThrowsExactly<ObjectDisposedException>(() => _ = window.ClientSize);
            }
            else
            {
                SendMessageW(handle, WmSize, 0, 0);
                string[] expected = supersedeRestore
                    ? ["A maximized", "B maximized"]
                    : ["A maximized", "B maximized", "A restored", "B restored"];
                CollectionAssert.AreEqual(expected, notifications);
                Assert.AreEqual(supersedeRestore ? maximizedSize : normalSize, window.ClientSize);
                Assert.AreEqual(ReadNativePixels(handle), window.ClientSizeInPixels);
            }
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void HostCallbackFailureFaultsFirstRunBeforeDispatchingWork(bool stopBeforeRun)
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            var failure = new ApplicationException("host WM_CLOSE before Run");
            nint handle = window.Handle;
            window.Closing += (_, _) => ThrowFromHandler(failure);

            SendMessageW(handle, WmClose, 0, 0);
            Assert.AreNotEqual(0, IsWindow(handle));
            window.Title = "The host call has returned";
            bool ran = false;
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            dispatcher.Post(() =>
            {
                ran = true;
                dispatcher.RequestStop();
            });
            if (stopBeforeRun)
            {
                dispatcher.RequestStop();
            }

            Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(dispatcher.Run));
            StringAssert.Contains(failure.StackTrace, nameof(ThrowFromHandler));
            Assert.IsFalse(ran);
            Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
            Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Post(() => { }));
            backend.Dispose();
            Assert.AreEqual(0, IsWindow(handle));
            using var replacement = CreateBackend();
            replacement.Dispatcher.Post(replacement.Dispatcher.RequestStop);
            replacement.Dispatcher.Run();
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void HostFailureDuringPostedWorkFaultsRunBeforeAnotherCallback(bool requestStop, bool throwFromCallback)
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            var hostFailure = new ApplicationException("host WM_CLOSE during posted work");
            var callbackFailure = new InvalidOperationException("posted callback after the host send");
            bool sendReturned = false;
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            window.Closing += (_, _) => ThrowFromHandler(hostFailure);
            dispatcher.Post(() =>
            {
                SendMessageW(handle, WmClose, 0, 0);
                sendReturned = true;
                if (requestStop)
                {
                    dispatcher.RequestStop();
                }

                if (throwFromCallback)
                {
                    ThrowFromHandler(callbackFailure);
                }
            });
            dispatcher.Post(() => Assert.Fail("No later queued callback should run."));

            Assert.AreSame(hostFailure, Assert.ThrowsExactly<ApplicationException>(dispatcher.Run));
            Assert.IsTrue(sendReturned);
            StringAssert.Contains(hostFailure.StackTrace, nameof(ThrowFromHandler));
            if (throwFromCallback)
            {
                CollectionAssert.AreEqual(new[] { callbackFailure },
                    (List<Exception>)hostFailure.Data[Win32CallbackErrors.SecondaryFailuresKey]!);
            }
        });
    }

    [TestMethod]
    public void DisposalReportsHostFailuresAfterCleanupAndClearsThemBeforeBackendReplacement()
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using var backend = CreateBackend();
            using var first = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            using var second = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            nint firstHandle = first.Handle;
            nint secondHandle = second.Handle;
            var hostFailure = new ApplicationException("first host WM_CLOSE");
            var laterHostFailure = new NotSupportedException("second host WM_CLOSE");
            var cleanupFailure = new InvalidOperationException("Closed during backend cleanup");
            var closed = new List<nint>();
            first.Closing += (_, _) => ThrowFromHandler(hostFailure);
            second.Closing += (_, _) => ThrowFromHandler(laterHostFailure);
            first.Closed += (_, _) =>
            {
                closed.Add(firstHandle);
                ThrowFromHandler(cleanupFailure);
            };
            second.Closed += (_, _) => closed.Add(secondHandle);

            SendMessageW(firstHandle, WmClose, 0, 0);
            SendMessageW(secondHandle, WmClose, 0, 0);
            Assert.AreSame(hostFailure, Assert.ThrowsExactly<ApplicationException>(backend.Dispose));
            StringAssert.Contains(hostFailure.StackTrace, nameof(ThrowFromHandler));
            StringAssert.Contains(laterHostFailure.StackTrace, nameof(ThrowFromHandler));
            StringAssert.Contains(cleanupFailure.StackTrace, nameof(ThrowFromHandler));
            CollectionAssert.AreEqual(new Exception[] { laterHostFailure, cleanupFailure },
                (List<Exception>)hostFailure.Data[Win32CallbackErrors.SecondaryFailuresKey]!);
            CollectionAssert.AreEqual(new[] { firstHandle, secondHandle }, closed);
            Assert.AreEqual(0, IsWindow(firstHandle));
            Assert.AreEqual(0, IsWindow(secondHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(firstHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(secondHandle));
            Assert.ThrowsExactly<ObjectDisposedException>(() => dispatcher.CheckAccess());
            backend.Dispose();

            using var replacement = CreateBackend();
            bool ran = false;
            replacement.Dispatcher.Post(() =>
            {
                ran = true;
                replacement.Dispatcher.RequestStop();
            });
            replacement.Dispatcher.Run();
            Assert.IsTrue(ran);
        });
    }

    private static PixelSize ReadNativePixels(nint handle) => Win32DpiAwareness.RunPerMonitorV2(() =>
    {
        Assert.AreNotEqual(0, NativeMethods.GetClientRect(handle, out Rect rect));
        return new PixelSize(rect.Right - rect.Left, rect.Bottom - rect.Top);
    });
}
