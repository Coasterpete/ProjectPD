using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform;
using PD.Platform.Windows;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;
using static PD.Tests.Win32WindowIntegrationTests;

namespace PD.Tests;

[TestClass]
[TestCategory("WindowsIntegration")]
public sealed class WindowsBackendIntegrationTests
{
    private static readonly TimeSpan WorkerTimeout = TimeSpan.FromSeconds(4);
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void OnlyOneBackendOwnsTheQueueUntilDisposal()
    {
        OnUiThread(() =>
        {
            using var first = CreateBackend();
            using var rejected = WindowsPlatform.CreateBackend();
            Assert.ThrowsExactly<InvalidOperationException>(rejected.Initialize);
            rejected.Dispose();
            first.Dispatcher.RequestStop();
            first.Dispatcher.Run();
            using var alsoRejected = WindowsPlatform.CreateBackend();
            Assert.ThrowsExactly<InvalidOperationException>(alsoRejected.Initialize);

            first.Dispose();
            Assert.ThrowsExactly<InvalidOperationException>(alsoRejected.Initialize);
            using var replacement = CreateBackend();
            Assert.IsTrue(replacement.Dispatcher.CheckAccess());
        });
    }

    [TestMethod]
    public void DistinctUiThreadsOwnIndependentBackends()
    {
        OnUiThread(() =>
        {
            using var first = CreateBackend();
            IPlatformDispatcher firstDispatcher = first.Dispatcher;
            OnUiThread(() =>
            {
                using var second = CreateBackend();
                Assert.IsFalse(firstDispatcher.CheckAccess());
                Assert.IsTrue(second.Dispatcher.CheckAccess());
                using var window = second.CreateWindow(new WindowOptions());
                second.Dispatcher.RequestStop();
                second.Dispatcher.Run();
            });
            Assert.IsTrue(firstDispatcher.CheckAccess());
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InitializationFailureConsumesAttemptAndRetainsOnlyResourcesNeedingRetry(bool blockCleanup)
    {
        OnUiThread(() =>
        {
            var original = new ApplicationException("dispatcher creation");
            Win32WindowClass? registration = null;
            Win32Window? obstacle = null;
            using var failed = new WindowsPlatformBackend(windowClass =>
            {
                registration = windowClass;
                if (blockCleanup)
                {
                    obstacle = windowClass.CreateWindow(new WindowOptions());
                }

                throw original;
            });

            Assert.AreSame(original, Assert.ThrowsExactly<ApplicationException>(failed.Initialize));
            Assert.IsNotNull(registration);
            Assert.AreEqual(blockCleanup, IsRegistered(registration));
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = failed.Dispatcher);
            Assert.ThrowsExactly<InvalidOperationException>(failed.Initialize);
            if (blockCleanup)
            {
                var secondary = (List<Exception>)original.Data[Win32CallbackErrors.SecondaryFailuresKey]!;
                Assert.IsInstanceOfType<Win32Exception>(secondary.Single());
                using var competing = WindowsPlatform.CreateBackend();
                Assert.ThrowsExactly<InvalidOperationException>(competing.Initialize);
                obstacle!.Dispose();
                failed.Dispose();
                Assert.IsFalse(IsRegistered(registration));
            }

            using var replacement = CreateBackend();
            failed.Dispose();
            Assert.IsTrue(replacement.Dispatcher.CheckAccess());
        });
    }

    [TestMethod]
    public void UiOperationsRejectOtherThreadsAndDispatcherRejectsUseAfterDisposal()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var window = backend.CreateWindow(new WindowOptions());
            EventHandler handler = (_, _) => { };
            Await(Task.Run(() =>
            {
                Assert.IsFalse(dispatcher.CheckAccess());
                Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
                Assert.ThrowsExactly<InvalidOperationException>(backend.Initialize);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = backend.Dispatcher);
                Assert.ThrowsExactly<InvalidOperationException>(() => backend.CreateWindow(new WindowOptions()));
                Assert.ThrowsExactly<InvalidOperationException>(backend.Dispose);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.Title);
                Assert.ThrowsExactly<InvalidOperationException>(() => window.Closed += handler);
                Assert.ThrowsExactly<InvalidOperationException>(() => window.Closed -= handler);
                Assert.ThrowsExactly<InvalidOperationException>(window.Close);
                Assert.ThrowsExactly<InvalidOperationException>(window.Dispose);
            }));

            backend.Dispose();
            backend.Dispose();
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = backend.Dispatcher);
            Assert.ThrowsExactly<ObjectDisposedException>(backend.Initialize);
            Assert.ThrowsExactly<ObjectDisposedException>(() => backend.CreateWindow(new WindowOptions()));
            Assert.ThrowsExactly<ObjectDisposedException>(() => dispatcher.CheckAccess());
            Assert.ThrowsExactly<ObjectDisposedException>(() => dispatcher.Post(() => { }));
            Assert.ThrowsExactly<ObjectDisposedException>(dispatcher.RequestStop);
            Assert.ThrowsExactly<ObjectDisposedException>(dispatcher.Run);
        });
    }

    [TestMethod]
    public void StopBeforeRunDiscardsPostsAndConsumesSingleRun()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            Assert.ThrowsExactly<ArgumentNullException>(() => dispatcher.Post(null!));
            dispatcher.Post(() => Assert.Fail("Pre-run stop should discard this callback."));
            dispatcher.RequestStop();
            dispatcher.RequestStop();
            Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Post(() => { }));
            dispatcher.Run();
            dispatcher.RequestStop();
            Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
        });
    }

    [TestMethod]
    public void PostsRunAsynchronouslyInFifoOrderAndOnlyOnOwnerThread()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            int owner = Environment.CurrentManagedThreadId;
            var calls = new List<int>();
            dispatcher.Post(() =>
            {
                Assert.AreEqual(owner, Environment.CurrentManagedThreadId);
                Assert.IsTrue(dispatcher.CheckAccess());
                calls.Add(1);
                dispatcher.Post(() => calls.Add(3));
                Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
                Assert.ThrowsExactly<InvalidOperationException>(backend.Dispose);
                Assert.HasCount(1, calls);
            });
            dispatcher.Post(() => calls.Add(2));
            dispatcher.Post(() => dispatcher.Post(dispatcher.RequestStop));
            Assert.IsEmpty(calls);
            dispatcher.Run();
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, calls);
        });
    }

    [TestMethod]
    public void ConcurrentWorkersPostExactlyOnceAndInEachWritersOrder()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var start = new ManualResetEventSlim();
            var calls = new List<(int Worker, int Sequence)>();
            const int workerCount = 4;
            const int callsPerWorker = 40;
            Task[] workers = Enumerable.Range(0, workerCount).Select(worker => Task.Run(() =>
            {
                Assert.IsTrue(start.Wait(WorkerTimeout));
                for (int index = 0; index < callsPerWorker; index++)
                {
                    int sequence = index;
                    dispatcher.Post(() =>
                    {
                        Assert.IsTrue(dispatcher.CheckAccess());
                        calls.Add((worker, sequence));
                        if (calls.Count == workerCount * callsPerWorker)
                        {
                            dispatcher.RequestStop();
                        }
                    });
                }
            })).ToArray();
            dispatcher.Post(start.Set);
            dispatcher.Run();
            Await(Task.WhenAll(workers));
            Assert.HasCount(workerCount * callsPerWorker, calls);
            for (int worker = 0; worker < workerCount; worker++)
            {
                int[] actual = calls.Where(call => call.Worker == worker).Select(call => call.Sequence).ToArray();
                CollectionAssert.AreEqual(Enumerable.Range(0, callsPerWorker).ToArray(), actual);
            }
        });
    }

    [TestMethod]
    public void WorkerPostsAndStopsWhenUiThreadReturnsToNativeWait()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var running = new ManualResetEventSlim();
            using var executed = new ManualResetEventSlim();
            int threadId = checked((int)GetCurrentThreadId());
            Task worker = Task.Run(() =>
            {
                try
                {
                    Assert.IsTrue(running.Wait(WorkerTimeout));
                    WaitForIdleThread(threadId);
                    dispatcher.Post(() =>
                    {
                        Assert.IsTrue(dispatcher.CheckAccess());
                        executed.Set();
                    });
                    Assert.IsTrue(executed.Wait(WorkerTimeout));
                    WaitForIdleThread(threadId);
                }
                finally
                {
                    dispatcher.RequestStop();
                }
            });
            dispatcher.Post(running.Set);
            dispatcher.Run();
            Await(worker);
        });
    }

    [TestMethod]
    public void StopClearsUnclaimedCallbacksWhileMultipleThreadsRaceToPost()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var start = new ManualResetEventSlim();
            using var ready = new CountdownEvent(4);
            int unexpectedCalls = 0;
            Task[] workers = Enumerable.Range(0, 4).Select(index => Task.Run(() =>
            {
                ready.Signal();
                Assert.IsTrue(start.Wait(WorkerTimeout));
                if (index == 0)
                {
                    dispatcher.RequestStop();
                    return;
                }

                for (int attempt = 0; attempt < 40; attempt++)
                {
                    try
                    {
                        dispatcher.Post(() => unexpectedCalls++);
                    }
                    catch (InvalidOperationException)
                    {
                        break;
                    }
                }
            })).ToArray();

            dispatcher.Post(() =>
            {
                Assert.IsTrue(ready.Wait(WorkerTimeout));
                start.Set();
                Await(Task.WhenAll(workers));
                Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Post(() => { }));
                Assert.ThrowsExactly<InvalidOperationException>(backend.Dispose);
            });
            dispatcher.Post(() => unexpectedCalls++);
            dispatcher.Run();
            Assert.AreEqual(0, unexpectedCalls);
            dispatcher.RequestStop();
        });
    }

    [TestMethod]
    public void DisposalSerializesWithWorkerPostingAndStopping()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var firstPost = new ManualResetEventSlim();
            using var mayStop = new ManualResetEventSlim();
            Task worker = Task.Run(() =>
            {
                dispatcher.Post(() => Assert.Fail("Disposal should discard queued work."));
                firstPost.Set();
                Assert.IsTrue(mayStop.Wait(WorkerTimeout));
                try
                {
                    dispatcher.Post(() => { });
                    dispatcher.RequestStop();
                }
                catch (ObjectDisposedException)
                {
                    // The owner can dispose the dispatcher before either operation reaches the lock.
                }
            });

            Assert.IsTrue(firstPost.Wait(WorkerTimeout));
            mayStop.Set();
            backend.Dispose();
            Await(worker);
            Await(Task.Run(() =>
            {
                Assert.ThrowsExactly<ObjectDisposedException>(() => dispatcher.Post(() => { }));
                Assert.ThrowsExactly<ObjectDisposedException>(dispatcher.RequestStop);
            }));
        });
    }

    [TestMethod]
    public void NativeMessagesAndManagedCallbacksBothProgressUnderSustainedWork()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            int messages = 0;
            int callbacks = 0;
            const int limit = 48;

            window.Closing += (_, args) =>
            {
                args.Cancel = true;
                if (++messages < limit)
                {
                    QueueClose(handle);
                }
                else
                {
                    Assert.IsGreaterThan(0, callbacks);
                    StopWhenBothComplete();
                }
            };

            QueueClose(handle);
            dispatcher.Post(ManagedWork);
            dispatcher.Run();
            Assert.AreEqual(limit, messages);
            Assert.AreEqual(limit, callbacks);

            void ManagedWork()
            {
                if (++callbacks < limit)
                {
                    dispatcher.Post(ManagedWork);
                }
                else
                {
                    Assert.IsGreaterThan(0, messages);
                    StopWhenBothComplete();
                }
            }

            void StopWhenBothComplete()
            {
                if (messages == limit && callbacks == limit)
                {
                    dispatcher.RequestStop();
                }
            }
        });
    }

    [TestMethod]
    public void ConcurrentBurstsAndNativeMessagesProgressBeforeWorkersRaceToStop()
    {
        OnUiThread(() =>
        {
            const int workerCount = 3;
            const int workPerWorker = 128;
            const int nativeLimit = 128;
            for (int cycle = 0; cycle < 3; cycle++)
            {
                using var backend = CreateBackend();
                IPlatformDispatcher dispatcher = backend.Dispatcher;
                using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
                nint handle = window.Handle;
                using var started = new ManualResetEventSlim();
                using var drained = new ManualResetEventSlim();
                using var stopRace = new Barrier(workerCount + 1);
                var nextSequence = new int[workerCount];
                int managed = 0;
                int native = 0;
                window.Closing += (_, args) =>
                {
                    args.Cancel = true;
                    if (++native < nativeLimit)
                    {
                        QueueClose(handle);
                    }

                    SignalWhenDrained();
                };

                Task[] posters = Enumerable.Range(0, workerCount).Select(worker => Task.Run(() =>
                {
                    Assert.IsTrue(started.Wait(WorkerTimeout));
                    for (int index = 0; index < workPerWorker; index++)
                    {
                        int sequence = index;
                        dispatcher.Post(() =>
                        {
                            Assert.AreEqual(sequence, nextSequence[worker]++);
                            managed++;
                            SignalWhenDrained();
                        });
                    }

                    Assert.IsTrue(stopRace.SignalAndWait(WorkerTimeout));
                    for (int index = 0; index < workPerWorker; index++)
                    {
                        try
                        {
                            dispatcher.Post(() => Assert.IsTrue(dispatcher.CheckAccess()));
                        }
                        catch (InvalidOperationException)
                        {
                            break;
                        }
                    }
                })).ToArray();

                Task stopper = Task.Run(() =>
                {
                    try
                    {
                        Assert.IsTrue(drained.Wait(WorkerTimeout));
                        Assert.IsTrue(stopRace.SignalAndWait(WorkerTimeout));
                    }
                    finally
                    {
                        dispatcher.RequestStop();
                    }
                });

                QueueClose(handle);
                dispatcher.Post(started.Set);
                dispatcher.Run();
                Await(Task.WhenAll([.. posters, stopper]));
                Assert.AreEqual(nativeLimit, native);
                Assert.AreEqual(workerCount * workPerWorker, managed);
                Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Post(() => { }));
                backend.Dispose();
                Assert.AreEqual(0, IsWindow(handle));
                Assert.ThrowsExactly<ObjectDisposedException>(dispatcher.RequestStop);

                void SignalWhenDrained()
                {
                    if (managed == workerCount * workPerWorker && native == nativeLimit)
                    {
                        drained.Set();
                    }
                }
            }
        });
    }

    [TestMethod]
    public void WmQuitStopsAndDiscardsQueuedWork()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            dispatcher.Post(() => Assert.Fail("WM_QUIT should stop the dispatcher."));
            PostQuitMessage(0);
            dispatcher.Run();
            Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Post(() => { }));
        });
    }

    [TestMethod]
    public void ManagedCallbackFailurePreservesExceptionAndStack()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            var original = new ApplicationException("posted callback");
            dispatcher.Post(() => ThrowFromHandler(original));
            dispatcher.Post(() => Assert.Fail("The fault should stop later callbacks."));
            var actual = Assert.ThrowsExactly<ApplicationException>(dispatcher.Run);
            Assert.AreSame(original, actual);
            StringAssert.Contains(actual.StackTrace, nameof(ThrowFromHandler));
            Assert.ThrowsExactly<InvalidOperationException>(dispatcher.Run);
            Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Post(() => { }));
        });
    }

    [TestMethod]
    public void FaultedDispatcherDisposalReleasesWindowsAndAllowsReplacementToRun()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var first = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            using var second = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint firstHandle = first.Handle;
            nint secondHandle = second.Handle;
            int closed = 0;
            first.Closed += (_, _) => closed++;
            second.Closed += (_, _) => closed++;
            var original = new ApplicationException("dispatcher failure before backend disposal");
            dispatcher.Post(() => ThrowFromHandler(original));
            dispatcher.Post(() => Assert.Fail("Fault must discard unclaimed callbacks."));
            Assert.AreSame(original, Assert.ThrowsExactly<ApplicationException>(dispatcher.Run));
            Assert.AreEqual(0, closed);

            backend.Dispose();
            Assert.AreEqual(2, closed);
            Assert.AreEqual(0, IsWindow(firstHandle));
            Assert.AreEqual(0, IsWindow(secondHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(firstHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(secondHandle));
            Assert.ThrowsExactly<ObjectDisposedException>(() => dispatcher.Post(() => { }));

            using var replacement = CreateBackend();
            int callbacks = 0;
            replacement.Dispatcher.Post(() =>
            {
                callbacks++;
                replacement.Dispatcher.RequestStop();
            });
            replacement.Dispatcher.Run();
            Assert.AreEqual(1, callbacks);
        });
    }

    [TestMethod]
    public void WindowPropertiesReportNativeValuesAndHiddenStateRequestsWaitForShow()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = backend.CreateWindow(new WindowOptions
            {
                Title = "ProjectPD – 窓",
                InitialClientSize = new WindowSize(350.5, 250.25)
            });
            Assert.AreEqual("ProjectPD – 窓", window.Title);
            window.Title = "🪟";
            Assert.AreEqual("🪟", window.Title);
            window.Title = "";
            Assert.AreEqual("", window.Title);
            Assert.ThrowsExactly<ArgumentNullException>(() => window.Title = null!);
            double scale = window.ScaleFactor;
            Assert.AreEqual(new WindowSize(
                Math.Round(350.5 * scale, MidpointRounding.AwayFromZero) / scale,
                Math.Round(250.25 * scale, MidpointRounding.AwayFromZero) / scale), window.ClientSize);
            Assert.IsFalse(window.IsVisible);
            Assert.AreEqual(WindowState.Normal, window.State);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => window.State = (WindowState)42);

            window.State = WindowState.Minimized;
            window.State = WindowState.Maximized;
            Assert.IsFalse(window.IsVisible);
            Assert.AreEqual(WindowState.Normal, window.State);
            window.IsVisible = true;
            Assert.IsTrue(window.IsVisible);
            Assert.AreEqual(WindowState.Maximized, window.State);
            window.State = WindowState.Minimized;
            Assert.IsTrue(window.IsVisible);
            Assert.AreEqual(WindowState.Minimized, window.State);
            window.State = WindowState.Normal;
            Assert.AreEqual(WindowState.Normal, window.State);
            window.IsVisible = false;
            Assert.IsFalse(window.IsVisible);
        });
    }

    [TestMethod]
    public void SizeChangedReportsUpdatedSizeAndSuppressesDuplicates()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            WindowSize before = window.ClientSize;
            int notifications = 0;
            window.SizeChanged += (sender, args) =>
            {
                Assert.AreSame(window, sender);
                Assert.AreEqual(before, args.PreviousSize);
                Assert.AreEqual(window.ClientSize, args.NewSize);
                Assert.AreNotEqual(before, args.NewSize);
                notifications++;
            };

            Resize(window.Handle, 30);
            using var errors = new Win32CallbackErrors.Scope();
            SendMessageW(window.Handle, WmSize, 0, 0);
            Win32Window.ThrowPendingCallbackFailure();
            Assert.AreEqual(1, notifications);
        });
    }

    [TestMethod]
    public void NativeAndApplicationCloseShareCancellationAndIgnoreRecursion()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            int closing = 0;
            int closed = 0;
            EventHandler closedHandler = (_, _) =>
            {
                Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
                window.Close();
                closed++;
            };
            window.Closing += (_, args) =>
            {
                closing++;
                window.Close();
                SendMessageW(handle, WmClose, 0, 0);
                args.Cancel = closing == 1;
            };
            window.Closed += closedHandler;
            using var errors = new Win32CallbackErrors.Scope();
            SendMessageW(handle, WmClose, 0, 0);
            Win32Window.ThrowPendingCallbackFailure();
            Assert.AreEqual(1, closing);
            Assert.AreEqual(0, closed);
            Assert.AreNotEqual(0, IsWindow(handle));

            window.Close();
            window.Close();
            Assert.AreEqual(2, closing);
            Assert.AreEqual(1, closed);
            Assert.AreEqual(0, IsWindow(handle));
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = window.Title);
            Assert.ThrowsExactly<InvalidOperationException>(() => window.Closed += closedHandler);
            window.Closed -= closedHandler;
            window.Dispose();
            Assert.ThrowsExactly<ObjectDisposedException>(window.Close);
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = window.State);
            Assert.ThrowsExactly<ObjectDisposedException>(() => window.Closed -= closedHandler);
        });
    }

    [TestMethod]
    public void ForcedDisposalTakesPrecedenceOverAnActiveClosingRequest()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            int closing = 0;
            int closed = 0;
            window.Closing += (_, args) =>
            {
                closing++;
                window.Dispose();
                args.Cancel = true;
            };
            window.Closed += (_, _) =>
            {
                closed++;
                window.Dispose();
            };

            window.Close();
            window.Dispose();
            Assert.AreEqual(1, closing);
            Assert.AreEqual(1, closed);
            Assert.AreEqual(0, IsWindow(handle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = window.ClientSize);
        });
    }

    [TestMethod]
    public void ReentrantWindowCreationKeepsAssociationsAndRejectsBackendDisposal()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            Win32PlatformWindow? nested = null;
            bool entered = false;
            using var hook = new ThreadHook(WhCbt, (code, _, _) =>
            {
                if (code == HcbtCreateWnd && !entered)
                {
                    entered = true;
                    Assert.ThrowsExactly<InvalidOperationException>(backend.Dispose);
                    nested = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions { Title = "Inner" });
                }

                return 0;
            });

            using var outer = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions { Title = "Outer" });
            Assert.IsNotNull(nested);
            using (nested)
            {
                Assert.AreNotEqual(outer.Handle, nested.Handle);
                Assert.AreEqual("Outer", outer.Title);
                Assert.AreEqual("Inner", nested.Title);
                Assert.IsNotNull(Win32Window.FindAssociatedWindow(outer.Handle));
                Assert.IsNotNull(Win32Window.FindAssociatedWindow(nested.Handle));
            }
        });
    }

    [TestMethod]
    public void ClosingLastWindowLeavesDispatcherRunning()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            using var first = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            using var second = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint firstHandle = first.Handle;
            nint secondHandle = second.Handle;
            int callbacks = 0;
            dispatcher.Post(() =>
            {
                first.Close();
                Assert.AreEqual(0, IsWindow(firstHandle));
                Assert.AreNotEqual(0, IsWindow(secondHandle));
                second.Close();
                Assert.AreEqual(0, IsWindow(secondHandle));
                Assert.AreEqual(0, NativeMethods.PeekMessageW(out _, 0, WmQuit, WmQuit, 0));
                dispatcher.Post(() =>
                {
                    callbacks++;
                    dispatcher.RequestStop();
                });
            });
            dispatcher.Run();
            Assert.AreEqual(1, callbacks);
        });
    }

    [TestMethod]
    public void BackendDisposalRetriesVetoedWindowAndCleansIndependentWindows()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var first = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            using var second = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint firstHandle = first.Handle;
            nint secondHandle = second.Handle;
            int firstClosed = 0;
            int secondClosed = 0;
            first.Closing += (_, _) => Assert.Fail("Disposal must bypass Closing.");
            second.Closing += (_, _) => Assert.Fail("Disposal must bypass Closing.");
            first.Closed += (_, _) => firstClosed++;
            second.Closed += (_, _) => secondClosed++;

            using (new ThreadHook(WhCbt, (code, handle, _) =>
                code == HcbtDestroyWnd && unchecked((nint)handle) == firstHandle ? 1 : 0))
            {
                Assert.ThrowsExactly<Win32Exception>(backend.Dispose);
                Assert.AreEqual(0, firstClosed);
                Assert.AreEqual(1, secondClosed);
                Assert.AreNotEqual(0, IsWindow(firstHandle));
                Assert.IsNotNull(Win32Window.FindAssociatedWindow(firstHandle));
                Assert.AreEqual(0, IsWindow(secondHandle));
                Assert.IsNull(Win32Window.FindAssociatedWindow(secondHandle));
                Assert.ThrowsExactly<InvalidOperationException>(() => backend.CreateWindow(new WindowOptions()));
                using var competing = WindowsPlatform.CreateBackend();
                Assert.ThrowsExactly<InvalidOperationException>(competing.Initialize);
            }

            backend.Dispose();
            Assert.AreEqual(1, firstClosed);
            Assert.AreEqual(1, secondClosed);
            Assert.AreEqual(0, IsWindow(firstHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(firstHandle));
            using var replacement = CreateBackend();
        });
    }

    [TestMethod]
    public void BackendDisposalCompletesAfterMultipleClosedHandlerFailures()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var first = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            using var second = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint firstHandle = first.Handle;
            nint secondHandle = second.Handle;
            var firstFailure = new ApplicationException("first Closed handler");
            var secondFailure = new ApplicationException("second Closed handler");
            first.Closed += (_, _) =>
            {
                backend.Dispose();
                ThrowFromHandler(firstFailure);
            };
            second.Closed += (_, _) => ThrowFromHandler(secondFailure);

            Assert.AreSame(firstFailure, Assert.ThrowsExactly<ApplicationException>(backend.Dispose));
            var secondary = (List<Exception>)firstFailure.Data[Win32CallbackErrors.SecondaryFailuresKey]!;
            Assert.AreSame(secondFailure, secondary.Single());
            StringAssert.Contains(firstFailure.StackTrace, nameof(ThrowFromHandler));
            StringAssert.Contains(secondFailure.StackTrace, nameof(ThrowFromHandler));
            Assert.AreEqual(0, IsWindow(firstHandle));
            Assert.AreEqual(0, IsWindow(secondHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(firstHandle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(secondHandle));
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = first.Title);
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = second.Title);
            using var replacement = CreateBackend();
        });
    }

    [TestMethod]
    public void ClosingFailureFromSentMessageFaultsRunWithoutClosingWindow()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            IPlatformDispatcher dispatcher = backend.Dispatcher;
            nint handle = window.Handle;
            var original = new ApplicationException("sent WM_CLOSE");
            using var running = new ManualResetEventSlim();
            window.Closing += (_, _) => ThrowFromHandler(original);
            Task worker = Task.Run(() =>
            {
                Assert.IsTrue(running.Wait(WorkerTimeout));
                Assert.AreNotEqual((nint)0, SendMessageTimeoutW(handle, WmClose, 0, 0, 0x0002, 3_000, out _));
            });
            dispatcher.Post(running.Set);

            var actual = Assert.ThrowsExactly<ApplicationException>(dispatcher.Run);
            Await(worker);
            Assert.AreSame(original, actual);
            StringAssert.Contains(actual.StackTrace, nameof(ThrowFromHandler));
            Assert.AreNotEqual(0, IsWindow(handle));
            Assert.IsNotNull(Win32Window.FindAssociatedWindow(handle));
        });
    }

    [TestMethod]
    public void ManagedClosingFailureKeepsWindowOpenAndDisallowsBackendDisposalInHandler()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            var original = new ApplicationException("managed Closing");
            EventHandler<WindowClosingEventArgs> handler = (_, _) =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(backend.Dispose);
                ThrowFromHandler(original);
            };
            window.Closing += handler;
            Assert.AreSame(original, Assert.ThrowsExactly<ApplicationException>(window.Close));
            nint handle = window.Handle;
            Assert.AreNotEqual(0, IsWindow(handle));

            window.Closing -= handler;
            window.Close();
            Assert.AreEqual(0, IsWindow(handle));
        });
    }

    [TestMethod]
    public void PostedClosePropagatesClosedFailureAfterNativeCleanup()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint handle = window.Handle;
            var original = new ApplicationException("posted Closed");
            int closed = 0;
            window.Closed += (_, _) =>
            {
                closed++;
                ThrowFromHandler(original);
            };

            QueueClose(handle);
            Assert.AreSame(original, Assert.ThrowsExactly<ApplicationException>(backend.Dispatcher.Run));
            StringAssert.Contains(original.StackTrace, nameof(ThrowFromHandler));
            Assert.AreEqual(1, closed);
            Assert.AreEqual(0, IsWindow(handle));
            Assert.IsNull(Win32Window.FindAssociatedWindow(handle));
            window.Dispose();
            Assert.AreEqual(1, closed);
        });
    }

    [TestMethod]
    public void NestedWindowCallbacksKeepSizeAndClosedFailuresAtTheirOwnBoundaries()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var resized = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            using var closing = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            nint closingHandle = closing.Handle;
            var resizeFailure = new ApplicationException("outer SizeChanged");
            var closeFailure = new ApplicationException("nested Closed");
            closing.Closed += (_, _) => ThrowFromHandler(closeFailure);
            WindowSize previous = resized.ClientSize;
            resized.SizeChanged += (_, args) =>
            {
                Assert.AreEqual(args.NewSize, resized.ClientSize);
                Assert.AreSame(closeFailure, Assert.ThrowsExactly<ApplicationException>(closing.Dispose));
                Assert.AreEqual(0, IsWindow(closingHandle));
                Assert.IsNull(Win32Window.FindAssociatedWindow(closingHandle));
                ThrowFromHandler(resizeFailure);
            };

            Assert.AreSame(resizeFailure, Assert.ThrowsExactly<ApplicationException>(() => Resize(resized.Handle, 30)));
            StringAssert.Contains(resizeFailure.StackTrace, nameof(ThrowFromHandler));
            StringAssert.Contains(closeFailure.StackTrace, nameof(ThrowFromHandler));
            Assert.AreNotEqual(previous, resized.ClientSize);
        });
    }

    private void OnUiThread(Action action) => RunOnDesktopThread(TestContext, action);

    internal static IPlatformBackend CreateBackend()
    {
        IPlatformBackend backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        return backend;
    }

    private static void Await(Task task) => task.WaitAsync(WorkerTimeout).GetAwaiter().GetResult();

    private static void WaitForIdleThread(int threadId)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Assert.IsTrue(SpinWait.SpinUntil(() =>
        {
            process.Refresh();
            foreach (System.Diagnostics.ProcessThread thread in process.Threads)
            {
                using (thread)
                {
                    if (thread.Id == threadId && thread.ThreadState == System.Diagnostics.ThreadState.Wait &&
                        thread.WaitReason == System.Diagnostics.ThreadWaitReason.UserRequest)
                    {
                        return true;
                    }
                }
            }

            return false;
        }, WorkerTimeout), "The dispatcher UI thread did not enter a native idle wait.");
    }

    private static void QueueClose(nint handle) => Assert.AreNotEqual(0, PostMessageW(handle, WmClose, 0, 0));

    internal static void Resize(nint handle, int change)
    {
        Assert.AreNotEqual(0, GetWindowRect(handle, out Rect rect));
        using var errors = new Win32CallbackErrors.Scope();
        int result = NativeMethods.SetWindowPos(handle, 0, 0, 0, rect.Right - rect.Left + change,
            rect.Bottom - rect.Top + change, SwpNoMove | SwpNoZOrder | SwpNoActivate);
        Win32Window.ThrowPendingCallbackFailure();
        Assert.AreNotEqual(0, result);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ThrowFromHandler(Exception exception) => throw exception;

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int PostMessageW(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint SendMessageTimeoutW(
        nint hwnd, uint message, nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);
}
