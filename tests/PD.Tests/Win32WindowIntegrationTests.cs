using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform;
using PD.Platform.Windows;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Tests;

[TestClass]
[TestCategory("WindowsIntegration")]
public sealed class Win32WindowIntegrationTests
{
    internal const int WhCbt = 5;
    internal const int WhCallWndProc = 4;
    internal const int HcbtCreateWnd = 3;
    internal const int HcbtDestroyWnd = 4;
    private const uint WmClose = 0x0010;
    private const uint WmQuit = 0x0012;
    private const int GwlStyle = -16;
    private const uint GwHwndFirst = 0;
    private const uint GwHwndNext = 2;
    private const uint PmNoRemove = 0;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CreatesHiddenUnicodeWindowsWithRequestedClientAreaAndFrameStyles()
    {
        RunOnDesktopThread(() =>
        {
            const string title = "ProjectPD – 窓 – 🪟";
            using var windowClass = Win32WindowClass.Register();
            using var resizable = windowClass.CreateWindow(new WindowOptions
            {
                Title = title,
                InitialClientSize = new WindowSize(350.5, 250.25)
            });
            using var fixedSize = windowClass.CreateWindow(new WindowOptions
            {
                InitialClientSize = new WindowSize(380, 280),
                IsResizable = false
            });

            Assert.AreNotEqual(resizable.Handle, fixedSize.Handle);
            Assert.AreEqual(1, IsWindowUnicode(resizable.Handle));
            Assert.AreEqual(0, IsWindowVisible(resizable.Handle));
            Assert.AreEqual(0, IsWindowVisible(fixedSize.Handle));
            var buffer = new StringBuilder(title.Length + 1);
            Assert.AreEqual(title.Length, GetWindowTextW(resizable.Handle, buffer, buffer.Capacity));
            Assert.AreEqual(title, buffer.ToString());
            Assert.AreEqual(ExpectedPixels(resizable.Handle, 350.5, 250.25), resizable.GetClientSizeInNativePixels());
            Assert.AreEqual(ExpectedPixels(fixedSize.Handle, 380, 280), fixedSize.GetClientSizeInNativePixels());
            const uint frameAndVisibility = 0x10CF0000u;
            Assert.AreEqual(0x00CF0000u, unchecked((uint)GetWindowLongW(resizable.Handle, GwlStyle)) & frameAndVisibility);
            Assert.AreEqual(0x00CA0000u, unchecked((uint)GetWindowLongW(fixedSize.Handle, GwlStyle)) & frameAndVisibility);
        });
    }

    [TestMethod]
    public void ShowsAndHidesIndependentlyWithoutMovingResizingActivatingOrReordering()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            using var first = windowClass.CreateWindow(new WindowOptions());
            using var second = windowClass.CreateWindow(new WindowOptions());
            nint firstHandle = first.Handle;
            nint secondHandle = second.Handle;
            nint originalActive = GetActiveWindow();
            nint originalFirstInZOrder = FirstInZOrder(firstHandle, secondHandle);
            Assert.AreNotEqual((nint)0, originalFirstInZOrder);
            Assert.AreNotEqual(0, GetWindowRect(firstHandle, out Rect originalRect));

            first.Show();
            first.Show();
            Assert.AreNotEqual(0, IsWindowVisible(firstHandle));
            Assert.AreEqual(0, IsWindowVisible(secondHandle));
            Assert.AreEqual(originalActive, GetActiveWindow());
            Assert.AreEqual(originalFirstInZOrder, FirstInZOrder(firstHandle, secondHandle));

            second.Show();
            first.Hide();
            first.Hide();
            Assert.AreEqual(0, IsWindowVisible(firstHandle));
            Assert.AreNotEqual(0, IsWindowVisible(secondHandle));
            Assert.AreEqual(originalActive, GetActiveWindow());
            Assert.AreEqual(originalFirstInZOrder, FirstInZOrder(firstHandle, secondHandle));
            Assert.AreNotEqual(0, GetWindowRect(firstHandle, out Rect finalRect));
            Assert.AreEqual(originalRect, finalRect);
        });
    }

    [TestMethod]
    public void NativeCloseAndDisposalReleaseAssociationsWithoutPostingQuit()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            using var first = windowClass.CreateWindow(new WindowOptions());
            using var second = windowClass.CreateWindow(new WindowOptions());
            nint firstHandle = first.Handle;
            nint secondHandle = second.Handle;
            Assert.AreSame(first, Win32Window.FindAssociatedWindow(firstHandle));

            using var errors = new Win32CallbackErrors.Scope();
            SendMessageW(firstHandle, WmClose, 0, 0);
            Win32Window.ThrowPendingCallbackFailure();
            Assert.AreEqual(0, IsWindow(firstHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(firstHandle));
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = first.Handle);
            first.Dispose();
            first.Dispose();
            Assert.AreNotEqual(0, IsWindow(secondHandle));
            Assert.AreSame(second, Win32Window.FindAssociatedWindow(secondHandle));

            second.Dispose();
            second.Dispose();
            Assert.AreEqual(0, IsWindow(secondHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(secondHandle));
            Assert.AreEqual(0, PeekMessageW(out _, 0, WmQuit, WmQuit, PmNoRemove));
            Win32Window.ThrowPendingCallbackFailure();
        });
    }

    [TestMethod]
    public void IncorrectThreadOperationsAreRejectedBeforeNativeAccess()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            using var window = windowClass.CreateWindow(new WindowOptions());
            Task.Run(() =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.Handle);
                Assert.ThrowsExactly<InvalidOperationException>(window.Show);
                Assert.ThrowsExactly<InvalidOperationException>(window.Hide);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.GetClientSizeInNativePixels());
                Assert.ThrowsExactly<InvalidOperationException>(window.Dispose);
                Assert.ThrowsExactly<InvalidOperationException>(() => windowClass.CreateWindow(new WindowOptions()));
                Assert.ThrowsExactly<InvalidOperationException>(windowClass.Dispose);
            }).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

            Assert.AreNotEqual(0, IsWindow(window.Handle));
        });
    }

    [TestMethod]
    public void ClassRemainsRegisteredAfterEarlyDisposalAndCanBeReleasedLater()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            using var window = windowClass.CreateWindow(new WindowOptions());
            Assert.IsTrue(IsRegistered(windowClass));

            var failure = Assert.ThrowsExactly<Win32Exception>(windowClass.Dispose);
            Assert.AreEqual(1412, failure.NativeErrorCode); // ERROR_CLASS_HAS_WINDOWS
            StringAssert.Contains(failure.Message, nameof(NativeMethods.UnregisterClassW));
            Assert.IsTrue(IsRegistered(windowClass));
            using (var other = windowClass.CreateWindow(new WindowOptions()))
            {
                Assert.AreNotEqual(0, IsWindow(other.Handle));
            }

            window.Dispose();
            windowClass.Dispose();
            windowClass.Dispose();
            Assert.IsFalse(IsRegistered(windowClass));
            Assert.ThrowsExactly<ObjectDisposedException>(() => windowClass.CreateWindow(new WindowOptions()));
        });
    }

    [TestMethod]
    public void FailedDestructionKeepsWindowAssociatedForRetry()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            using var window = windowClass.CreateWindow(new WindowOptions());
            nint hwnd = window.Handle;
            bool destructionVetoed = false;

            using (new ThreadHook(WhCbt, (code, wParam, _) =>
            {
                if (code != HcbtDestroyWnd || unchecked((nint)wParam) != hwnd)
                {
                    return 0;
                }

                destructionVetoed = true;
                window.Dispose(); // A reentrant disposal must leave the original attempt in control.
                return 1;
            }))
            {
                var failure = Assert.ThrowsExactly<Win32Exception>(window.Dispose);
                StringAssert.Contains(failure.Message, nameof(NativeMethods.DestroyWindow));
                Assert.IsTrue(destructionVetoed);
                Assert.AreEqual(hwnd, window.Handle);
                Assert.AreNotEqual(0, IsWindow(hwnd));
                Assert.AreSame(window, Win32Window.FindAssociatedWindow(hwnd));
            }

            window.Dispose();
            Assert.AreEqual(0, IsWindow(hwnd));
            Assert.IsNull(Win32Window.FindAssociatedWindow(hwnd));
        });
    }

    [TestMethod]
    public void CreationVetoBeforeAssociationRollsBackAndAllowsAnotherWindow()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            nint rejectedHandle = 0;
            using (new ThreadHook(WhCbt, (code, wParam, _) =>
            {
                if (code != HcbtCreateWnd)
                {
                    return 0;
                }

                rejectedHandle = unchecked((nint)wParam);
                Assert.IsNull(Win32Window.FindAssociatedWindow(rejectedHandle));
                Assert.ThrowsExactly<InvalidOperationException>(windowClass.Dispose);
                return 1;
            }))
            {
                var failure = Assert.ThrowsExactly<Win32Exception>(() =>
                {
                    using var unexpected = windowClass.CreateWindow(new WindowOptions());
                });
                StringAssert.Contains(failure.Message, nameof(NativeMethods.CreateWindowExW));
            }

            Assert.AreNotEqual((nint)0, rejectedHandle);
            Assert.AreEqual(0, IsWindow(rejectedHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(rejectedHandle));
            AssertCanCreateAfterFailure(windowClass);
        });
    }

    [TestMethod]
    public void ReentrantCreationKeepsEachWindowAssociatedWithItsOwnHandle()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            Win32Window? nested = null;
            bool startedNestedCreation = false;
            try
            {
                using var hook = new ThreadHook(WhCbt, (code, _, _) =>
                {
                    if (code == HcbtCreateWnd && !startedNestedCreation)
                    {
                        startedNestedCreation = true;
                        nested = windowClass.CreateWindow(new WindowOptions());
                    }

                    return 0;
                });
                using var outer = windowClass.CreateWindow(new WindowOptions());
                Assert.IsNotNull(nested);
                Assert.AreNotEqual(outer.Handle, nested.Handle);
                Assert.AreSame(outer, Win32Window.FindAssociatedWindow(outer.Handle));
                Assert.AreSame(nested, Win32Window.FindAssociatedWindow(nested.Handle));
            }
            finally
            {
                nested?.Dispose();
            }
        });
    }

    [TestMethod]
    public void FailureAfterAssociationReportsOriginalCallbackExceptionAndRollsBack()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            nint rejectedHandle = 0;
            Win32Window? rejectedWindow = null;
            bool sawNativeDestruction = false;
            using (new ThreadHook(WhCallWndProc, (_, _, lParam) =>
            {
                var message = Marshal.PtrToStructure<CallWindowMessage>(lParam);
                if (message.Message == WmCreate && rejectedHandle == 0)
                {
                    Win32Window? associated = Win32Window.FindAssociatedWindow(message.Handle);
                    if (associated is null)
                    {
                        return 0;
                    }

                    rejectedHandle = message.Handle;
                    rejectedWindow = associated;
                    // Reenter with the real creation data while the creation token is still live.
                    Assert.AreEqual((nint)0, SendMessageW(rejectedHandle, WmNcCreate, 0, message.LParam));
                }
                else if (message.Message == WmNcDestroy && message.Handle == rejectedHandle)
                {
                    sawNativeDestruction = true;
                }

                return 0;
            }))
            {
                var failure = Assert.ThrowsExactly<InvalidOperationException>(
                    () =>
                    {
                        using var unexpected = windowClass.CreateWindow(new WindowOptions());
                    });
                Assert.AreEqual("The native window was already associated during creation.", failure.Message);
                StringAssert.Contains(failure.StackTrace, "WindowProcedure");
            }

            Assert.IsTrue(sawNativeDestruction);
            Assert.IsNotNull(rejectedWindow);
            Assert.IsFalse(rejectedWindow.HasNativeWindow);
            Assert.AreEqual(0, IsWindow(rejectedHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(rejectedHandle));
            AssertCanCreateAfterFailure(windowClass);
        });
    }

    [TestMethod]
    public void NativeFrameOverflowFailsBeforeCreatingAWindow()
    {
        RunOnDesktopThread(() =>
        {
            using var windowClass = Win32WindowClass.Register();
            using (new ThreadHook(WhCbt, (code, _, _) =>
            {
                Assert.AreNotEqual(HcbtCreateWnd, code, "The invalid size reached CreateWindowExW.");
                return 0;
            }))
            {
                var failure = Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                {
                    using var unexpected = windowClass.CreateWindow(new WindowOptions
                    {
                        InitialClientSize = new WindowSize(int.MaxValue, 300)
                    });
                });
                Assert.AreEqual(nameof(WindowSize.Width), failure.ParamName);
            }

            AssertCanCreateAfterFailure(windowClass);
        });
    }

    private static void AssertCanCreateAfterFailure(Win32WindowClass windowClass)
    {
        using var window = windowClass.CreateWindow(new WindowOptions());
        Assert.AreSame(window, Win32Window.FindAssociatedWindow(window.Handle));
    }

    private static PixelSize ExpectedPixels(nint handle, double width, double height)
    {
        double scale = NativeMethods.GetDpiForWindow(handle) / 96.0;
        return new PixelSize((int)Math.Round(width * scale, MidpointRounding.AwayFromZero),
            (int)Math.Round(height * scale, MidpointRounding.AwayFromZero));
    }

    private void RunOnDesktopThread(Action action) => RunOnDesktopThread(TestContext, action);

    internal static void RunOnDesktopThread(TestContext testContext, Action action)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063) || !Environment.UserInteractive)
        {
            Assert.Inconclusive("Windows integration requires an interactive desktop with Per-Monitor V2 support.");
        }

        testContext.WriteLine($"Win32 integration process architecture: {RuntimeInformation.ProcessArchitecture}.");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        })
        {
            IsBackground = true,
            Name = "ProjectPD Win32 integration"
        };

        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)), "The Win32 test thread exceeded its 10-second deadline.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    internal static bool IsRegistered(Win32WindowClass windowClass)
    {
        var definition = new WndClassEx { Size = (uint)Marshal.SizeOf<WndClassEx>() };
        return GetClassInfoExW(windowClass.Instance, windowClass.Name, ref definition) != 0;
    }

    private static nint FirstInZOrder(nint first, nint second)
    {
        nint current = GetWindow(first, GwHwndFirst);
        for (int remaining = 1024; current != 0 && remaining > 0; remaining--)
        {
            if (current == first || current == second)
            {
                return current;
            }

            current = GetWindow(current, GwHwndNext);
        }

        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CallWindowMessage
    {
        internal nint LParam;
        internal nuint WParam;
        internal uint Message;
        internal nint Handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        internal nint Handle;
        internal uint Id;
        internal nuint WParam;
        internal nint LParam;
        internal uint Time;
        internal int X;
        internal int Y;
        internal uint Private;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint HookProcedure(int code, nuint wParam, nint lParam);

    internal sealed class ThreadHook : IDisposable
    {
        private readonly Func<int, nuint, nint, nint> _callback;
        private readonly HookProcedure _dispatch;
        private readonly nint _handle;
        private Exception? _failure;

        internal ThreadHook(int kind, Func<int, nuint, nint, nint> callback)
        {
            _callback = callback;
            _dispatch = Dispatch;
            _handle = SetWindowsHookExW(kind, _dispatch, 0, GetCurrentThreadId());
            if (_handle == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Installing the test thread hook failed.");
            }
        }

        private nint Dispatch(int code, nuint wParam, nint lParam)
        {
            try
            {
                if (code >= 0)
                {
                    nint result = _callback(code, wParam, lParam);
                    if (result != 0)
                    {
                        return result;
                    }
                }

                return CallNextHookEx(0, code, wParam, lParam);
            }
            catch (Exception failure)
            {
                _failure ??= failure;
                return 0;
            }
        }

        public void Dispose()
        {
            if (UnhookWindowsHookEx(_handle) == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Removing the test thread hook failed.");
            }

            if (_failure is not null)
            {
                ExceptionDispatchInfo.Throw(_failure);
            }
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint SetWindowsHookExW(int kind, HookProcedure procedure, nint module, uint threadId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint CallNextHookEx(nint hook, int code, nuint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int IsWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int IsWindowUnicode(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetActiveWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindow(nint hwnd, uint command);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern int GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int GetWindowLongW(nint hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int GetWindowTextW(nint hwnd, StringBuilder buffer, int capacity);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint SendMessageW(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int PeekMessageW(out Message message, nint hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int GetClassInfoExW(nint instance, string name, ref WndClassEx definition);
}
