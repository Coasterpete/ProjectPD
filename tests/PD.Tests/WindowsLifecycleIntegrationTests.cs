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
public sealed class WindowsLifecycleIntegrationTests
{
    private const int WhCallWndProcRet = 12;
    private const uint WmWindowPosChanging = 0x0046;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void NativeTeardownRejectsOperationsAndCompletesReentrantDisposal()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            int closed = 0;
            bool reentered = false;
            window.Closing += (_, _) => Assert.Fail("Native destruction is already in progress.");
            window.Closed += (_, _) =>
            {
                closed++;
                Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.Handle);
            };

            using (new ThreadHook(WhCallWndProc, (_, _, data) =>
            {
                var message = Marshal.PtrToStructure<CallWindowMessage>(data);
                if (message.Handle == handle && message.Message == WmNcDestroy)
                {
                    reentered = true;
                    Assert.IsNotNull(Win32Window.FindAssociatedWindow(handle));
                    Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.ClientSize);
                    Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.Handle);
                    window.Close();
                    SendMessageW(handle, WmClose, 0, 0);
                    window.Dispose();
                    window.Dispose();
                }

                return 0;
            }))
            {
                using var errors = new Win32CallbackErrors.Scope();
                Assert.AreNotEqual(0, NativeMethods.DestroyWindow(handle));
                Win32Window.ThrowPendingCallbackFailure();
            }

            Assert.IsTrue(reentered);
            Assert.AreEqual(1, closed);
            Assert.AreEqual(0, IsWindow(handle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            Assert.ThrowsExactly<ObjectDisposedException>(window.Close);
            window.Dispose();
            Assert.AreEqual(1, closed);
        });
    }

    [TestMethod]
    public void VetoedDestructionKeepsReentrantDisposalRequestUntilNativeClose()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            int closed = 0;
            window.Closed += (_, _) => closed++;
            using (new ThreadHook(WhCbt, (code, target, _) =>
            {
                if (code == HcbtDestroyWnd && unchecked((nint)target) == handle)
                {
                    window.Dispose();
                    return 1;
                }

                return 0;
            }))
            {
                Assert.ThrowsExactly<Win32Exception>(window.Close);
                Assert.AreEqual(handle, window.Handle);
                Assert.AreEqual(0, closed);
            }

            using var errors = new Win32CallbackErrors.Scope();
            Assert.AreNotEqual(0, NativeMethods.DestroyWindow(handle));
            Win32Window.ThrowPendingCallbackFailure();
            Assert.AreEqual(1, closed);
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            Assert.ThrowsExactly<ObjectDisposedException>(window.Close);
        });
    }

    [TestMethod]
    public void ClosedDeliversItsOriginalSubscriptionsInOrderDespiteFailures()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            var firstFailure = new ApplicationException("first subscriber");
            var secondFailure = new ApplicationException("second subscriber");
            var thirdFailure = new ApplicationException("third subscriber");
            var calls = new List<int>();
            EventHandler second = (_, _) =>
            {
                calls.Add(2);
                window.Dispose();
                ThrowFromHandler(secondFailure);
            };
            EventHandler repeated = (_, _) => calls.Add(4);
            window.Closed += (_, _) =>
            {
                calls.Add(1);
                Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
                window.Close();
                window.Closed -= second;
                ThrowFromHandler(firstFailure);
            };
            window.Closed += second;
            window.Closed += (_, _) =>
            {
                calls.Add(3);
                ThrowFromHandler(thirdFailure);
            };
            window.Closed += repeated;
            window.Closed += repeated;

            Assert.AreSame(firstFailure, Assert.ThrowsExactly<ApplicationException>(window.Close));
            CollectionAssert.AreEqual(new Exception[] { secondFailure, thirdFailure },
                (List<Exception>)firstFailure.Data[Win32CallbackErrors.SecondaryFailuresKey]!);
            foreach (Exception failure in new[] { firstFailure, secondFailure, thirdFailure })
            {
                StringAssert.Contains(failure.StackTrace, nameof(ThrowFromHandler));
            }

            Assert.ThrowsExactly<ObjectDisposedException>(window.Close);
            window.Dispose();
            Assert.AreEqual(0, IsWindow(handle));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 4 }, calls);
        });
    }

    [TestMethod]
    public void WindowCanDisposeItselfThenThrowDuringResize()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            var original = new ApplicationException("resize after disposal");
            int closed = 0;
            window.IsVisible = true;
            window.Closing += (_, _) => Assert.Fail("Disposal must bypass Closing.");
            window.Closed += (_, _) => closed++;
            window.SizeChanged += (_, args) =>
            {
                Assert.AreEqual(args.NewSize, window.ClientSize);
                window.Dispose();
                ThrowFromHandler(original);
            };

            Assert.AreSame(original, Assert.ThrowsExactly<ApplicationException>(() => Resize(handle, -30)));
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = window.ClientSize);
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            Assert.AreEqual(0, IsWindow(handle));
            window.Dispose();
            Assert.AreEqual(1, closed);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SuccessfulShowAppliesPendingStateBeforeReportingResizeFailure(bool recoveryAlsoThrows)
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            var primary = new ApplicationException("resize during show");
            var secondary = new ApplicationException("resize during state recovery");
            int calls = 0;
            window.State = WindowState.Maximized;
            window.SizeChanged += (_, _) =>
            {
                if (++calls == 1)
                {
                    Assert.IsFalse(window.IsVisible);
                    ThrowFromHandler(primary);
                }

                if (calls == 2 && recoveryAlsoThrows)
                {
                    ThrowFromHandler(secondary);
                }
            };

            using (ResizeWhileShowing(handle))
            {
                Assert.AreSame(primary,
                    Assert.ThrowsExactly<ApplicationException>(() => window.IsVisible = true));
            }

            Assert.IsTrue(window.IsVisible);
            Assert.AreEqual(WindowState.Maximized, window.State);
            Assert.IsGreaterThanOrEqualTo(2, calls);
            StringAssert.Contains(primary.StackTrace, nameof(ThrowFromHandler));
            if (recoveryAlsoThrows)
            {
                var failures = (List<Exception>)primary.Data[Win32CallbackErrors.SecondaryFailuresKey]!;
                Assert.AreSame(secondary, failures.Single());
                StringAssert.Contains(secondary.StackTrace, nameof(ThrowFromHandler));
            }
        });
    }

    [TestMethod]
    public void NewerHiddenStateRequestedDuringShowTakesPrecedence()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            var original = new ApplicationException("resize requested a newer state");
            window.State = WindowState.Maximized;
            window.SizeChanged += (_, _) =>
            {
                if (!window.IsVisible)
                {
                    window.State = WindowState.Minimized;
                    ThrowFromHandler(original);
                }
            };

            using (ResizeWhileShowing(handle))
            {
                Assert.AreSame(original,
                    Assert.ThrowsExactly<ApplicationException>(() => window.IsVisible = true));
            }

            Assert.IsTrue(window.IsVisible);
            Assert.AreEqual(WindowState.Minimized, window.State);
            window.State = WindowState.Normal;
            window.IsVisible = false;
            window.IsVisible = true;
            Assert.AreEqual(WindowState.Normal, window.State);
        });
    }

    [TestMethod]
    public void HidingDuringStateRecoveryKeepsNewRequestForNextShow()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            bool hidDuringRecovery = false;
            window.State = WindowState.Maximized;
            window.SizeChanged += (_, _) =>
            {
                if (!hidDuringRecovery && window.State == WindowState.Maximized)
                {
                    hidDuringRecovery = true;
                    window.IsVisible = false;
                    window.State = WindowState.Minimized;
                }
            };

            window.IsVisible = true;
            Assert.IsTrue(hidDuringRecovery);
            Assert.IsFalse(window.IsVisible);
            Assert.AreEqual(WindowState.Maximized, window.State);
            window.IsVisible = true;
            Assert.IsTrue(window.IsVisible);
            Assert.AreEqual(WindowState.Minimized, window.State);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ClosureDuringShowSkipsPendingStateRecovery(bool dispose)
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            var original = new ApplicationException("resize closed the window");
            int closed = 0;
            window.State = WindowState.Maximized;
            window.Closed += (_, _) => closed++;
            window.SizeChanged += (_, _) =>
            {
                if (dispose)
                {
                    window.Dispose();
                }
                else
                {
                    window.Close();
                }

                ThrowFromHandler(original);
            };

            using (ResizeWhileShowing(handle))
            {
                Assert.AreSame(original,
                    Assert.ThrowsExactly<ApplicationException>(() => window.IsVisible = true));
            }

            if (original.Data[Win32CallbackErrors.SecondaryFailuresKey] is List<Exception> failures)
            {
                // Losing the window during SetWindowPos can make that operation fail as well.
                Assert.IsInstanceOfType<Win32Exception>(failures.Single());
                StringAssert.Contains(failures[0].Message, nameof(NativeMethods.SetWindowPos));
            }

            Assert.AreEqual(1, closed);
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            Assert.AreEqual(0, IsWindow(handle));
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void RunFromWindowCallbackLeavesRunAllowanceAndShutdownStateIntact(bool nativeClose, bool stopFirst)
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            var calls = new List<int>();
            int rejections = 0;
            dispatcher.Post(() => calls.Add(1));
            if (stopFirst)
            {
                dispatcher.RequestStop();
            }

            window.Closing += (_, args) =>
            {
                args.Cancel = true;
                var failure = Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
                StringAssert.Contains(failure.Message, "active window callback");
                rejections++;
                Assert.IsEmpty(calls);
            };

            if (nativeClose)
            {
                using var errors = new Win32CallbackErrors.Scope();
                SendMessageW(window.Handle, WmClose, 0, 0);
                Win32Window.ThrowPendingCallbackFailure();
            }
            else
            {
                window.Close();
            }

            Assert.AreEqual(1, rejections);
            if (!stopFirst)
            {
                dispatcher.Post(() =>
                {
                    calls.Add(2);
                    dispatcher.RequestStop();
                });
            }
            else
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Post(() => calls.Add(2)));
            }

            dispatcher.Run();
            CollectionAssert.AreEqual(stopFirst ? Array.Empty<int>() : new[] { 1, 2 }, calls);
            Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
        });
    }

    [TestMethod]
    public void RunRejectsNativeProcedureReentrancyWithoutManagedEventDelivery()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            int executed = 0;
            bool rejected = false;
            dispatcher.Post(() =>
            {
                executed++;
                dispatcher.RequestStop();
            });
            window.IsVisible = true;
            using (new ThreadHook(WhCallWndProc, (_, _, data) =>
            {
                var message = Marshal.PtrToStructure<CallWindowMessage>(data);
                if (message.Handle == handle && message.Message == WmSize && Win32Window.IsInWindowProcedure)
                {
                    Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
                    rejected = true;
                }

                return 0;
            }))
            {
                Resize(handle, -30);
            }

            Assert.IsTrue(rejected);
            Assert.AreEqual(0, executed);
            dispatcher.Run();
            Assert.AreEqual(1, executed);
        });
    }

    [TestMethod]
    public void FailedCreationAndRollbackRetainNativeOwnershipForCleanupRetry()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            Win32Window? failedWindow = null;
            nint failedHandle = 0;
            int vetoes = 0;
            using (new ThreadHook(WhCbt, (code, handle, _) =>
            {
                if (code == HcbtDestroyWnd && unchecked((nint)handle) == failedHandle)
                {
                    vetoes++;
                    return 1;
                }

                return 0;
            }))
            {
                using (new ThreadHook(WhCallWndProcRet, (_, _, data) =>
                {
                    var returned = Marshal.PtrToStructure<CallWindowReturnMessage>(data);
                    CallWindowMessage message = returned.Call;
                    if (message.Message == WmCreate && returned.Result == 0 && failedHandle == 0 &&
                        Win32Window.FindAssociatedWindow(message.Handle) is { } associated)
                    {
                        failedHandle = message.Handle;
                        failedWindow = associated;
                        // Fail after the original WM_CREATE was accepted, so rollback owns a live HWND.
                        Assert.AreEqual((nint)0, SendMessageW(failedHandle, WmNcCreate, 0, message.LParam));
                    }

                    return 0;
                }))
                {
                    var primary = Assert.ThrowsExactly<InvalidOperationException>(
                        () => backend.CreateWindow(new WindowOptions()));
                    StringAssert.Contains(primary.Message, "already associated");
                    StringAssert.Contains(primary.StackTrace, "WindowProcedure");
                    var failures = (List<Exception>)primary.Data[Win32CallbackErrors.SecondaryFailuresKey]!;
                    Assert.IsInstanceOfType<Win32Exception>(failures.Single());
                    StringAssert.Contains(failures[0].Message, nameof(NativeMethods.DestroyWindow));
                }

                Assert.AreEqual(1, vetoes);
                Assert.AreNotEqual(0, IsWindow(failedHandle));
                Assert.AreSame(failedWindow, Win32Window.FindAssociatedWindow(failedHandle));
                Assert.ThrowsExactly<Win32Exception>(backend.Dispose);
                Assert.AreEqual(2, vetoes);
                Assert.ThrowsExactly<ObjectDisposedException>(() => dispatcher.CheckAccess());
                using var competing = WindowsPlatform.CreateBackend();
                Assert.ThrowsExactly<InvalidOperationException>(competing.Initialize);
            }

            backend.Dispose();
            Assert.AreEqual(0, IsWindow(failedHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(failedHandle));
            Assert.IsNotNull(failedWindow);
            Assert.IsFalse(failedWindow.HasNativeWindow);
            using var replacement = CreateBackend();
            using var window = replacement.CreateWindow(new WindowOptions());
            Assert.AreEqual(WindowState.Normal, window.State);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NativeClientMeasurementsFollowStateAndVisibility(bool resizable)
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
            {
                InitialClientSize = new WindowSize(340, 260),
                IsResizable = resizable
            });
            nint handle = window.Handle;
            WindowSize restoredSize = window.ClientSize;
            int notifications = 0;
            var lastSize = restoredSize;
            window.SizeChanged += (_, args) =>
            {
                Assert.AreEqual(lastSize, args.PreviousSize);
                Assert.AreNotEqual(lastSize, args.NewSize);
                Assert.AreEqual(window.ClientSize, args.NewSize);
                lastSize = args.NewSize;
                notifications++;
            };

            VerifyState(WindowState.Normal, visible: false);
            window.State = WindowState.Maximized;
            window.State = WindowState.Minimized;
            VerifyState(WindowState.Normal, visible: false);
            window.IsVisible = true;
            VerifyState(WindowState.Minimized, visible: true);
            window.State = WindowState.Normal;
            VerifyState(WindowState.Normal, visible: true);
            Assert.AreEqual(restoredSize, window.ClientSize);
            window.State = WindowState.Maximized;
            VerifyState(WindowState.Maximized, visible: true);
            window.IsVisible = false;
            VerifyState(WindowState.Maximized, visible: false);
            window.State = WindowState.Normal;
            VerifyState(WindowState.Maximized, visible: false);
            window.IsVisible = true;
            VerifyState(WindowState.Normal, visible: true);
            Assert.AreEqual(restoredSize, window.ClientSize);
            Assert.IsGreaterThan(0, notifications);

            void VerifyState(WindowState expected, bool visible)
            {
                Assert.AreEqual(expected, window.State);
                Assert.AreEqual(visible, window.IsVisible);
                Assert.AreEqual(visible, NativeMethods.IsWindowVisible(handle) != 0);
                Assert.AreEqual(expected == WindowState.Minimized, NativeMethods.IsIconic(handle) != 0);
                Assert.AreEqual(expected == WindowState.Maximized, NativeMethods.IsZoomed(handle) != 0);
                Rect rect = Win32DpiAwareness.RunPerMonitorV2(() =>
                {
                    Assert.AreNotEqual(0, NativeMethods.GetClientRect(handle, out Rect client));
                    return client;
                });
                Assert.AreEqual(new PixelSize(rect.Right - rect.Left, rect.Bottom - rect.Top), window.ClientSizeInPixels);
                Assert.AreEqual(new WindowSize((rect.Right - rect.Left) / window.ScaleFactor,
                    (rect.Bottom - rect.Top) / window.ScaleFactor), window.ClientSize);
                int count = notifications;
                using var errors = new Win32CallbackErrors.Scope();
                SendMessageW(handle, WmSize, 0, 0);
                Win32Window.ThrowPendingCallbackFailure();
                Assert.AreEqual(count, notifications);
            }
        });
    }

    private void OnUiThread(Action action) => RunOnDesktopThread(TestContext, action);

    private static ThreadHook ResizeWhileShowing(nint handle)
    {
        bool resized = false;
        return new ThreadHook(WhCallWndProc, (_, _, data) =>
        {
            var message = Marshal.PtrToStructure<CallWindowMessage>(data);
            if (!resized && message.Handle == handle && message.Message == WmWindowPosChanging &&
                (Marshal.PtrToStructure<WindowPosition>(message.LParam).Flags & SwpShowWindow) != 0)
            {
                // Deliver a real size change inside the synchronous native show, while still hidden.
                resized = true;
                Assert.AreNotEqual(0, GetWindowRect(handle, out Rect rect));
                Assert.AreNotEqual(0, NativeMethods.SetWindowPos(handle, 0, 0, 0,
                    rect.Right - rect.Left - 40, rect.Bottom - rect.Top - 40, SwpNoMove | SwpNoZOrder | SwpNoActivate));
                if (IsWindow(handle) != 0)
                {
                    SendMessageW(handle, WmSize, 0, 0);
                }
            }

            return 0;
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        internal nint Handle;
        internal nint InsertAfter;
        internal int X;
        internal int Y;
        internal int Width;
        internal int Height;
        internal uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CallWindowReturnMessage
    {
        internal nint Result;
        internal CallWindowMessage Call;
    }
}
