using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Platform;

namespace PD.Tests;

[TestClass]
public sealed class InputRoutingTests
{
    private static readonly RoutedEvent<ProbeArgs> Routed = new("Probe", RoutingStrategy.TunnelAndBubble);
    private static readonly RoutedEvent<ProbeArgs> Direct = new("DirectProbe", RoutingStrategy.Direct);
    private static readonly RoutingPhase Both = RoutingPhase.Tunnel | RoutingPhase.Bubble;

    [TestMethod]
    public void TunnelAndBubbleShareHandledStateAndRetainSources()
    {
        using var fixture = new InputFixture();
        List<string> calls = [];
        fixture.Root.AddHandler(Routed, (sender, e) =>
        {
            Assert.AreSame(fixture.Root, sender);
            Assert.AreSame(sender, e.CurrentTarget);
            Assert.AreSame(fixture.First, e.Source);
            Assert.AreSame(fixture.First, e.OriginalSource);
            calls.Add($"root {e.Phase}");
        }, Both, handledEventsToo: true);
        fixture.First.AddHandler(Routed, (_, e) => { calls.Add("target tunnel"); e.Handled = true; }, RoutingPhase.Tunnel);
        fixture.First.AddHandler(Routed, (_, _) => Assert.Fail("Handled event ran an ordinary handler."));
        fixture.First.AddHandler(Routed, (_, e) => { calls.Add("target bubble"); e.Handled = false; },
            handledEventsToo: true);
        var args = new ProbeArgs();
        fixture.First.RaiseEvent(Routed, args);
        CollectionAssert.AreEqual(new[] { "root Tunnel", "target tunnel", "target bubble", "root Bubble" }, calls);
        Assert.AreSame(Routed, args.Event);
        Assert.IsNull(args.CurrentTarget);
        Assert.AreEqual(RoutingPhase.None, args.Phase);
    }

    [TestMethod]
    public void HandlerChangesUseCapturedListsAndNestedArgumentsAreReservedImmediately()
    {
        var source = new Visual();
        List<string> calls = [];
        var nested = new ProbeArgs();
        EventHandler<ProbeArgs> removed = (_, _) => calls.Add("removed");
        EventHandler<ProbeArgs> added = (_, _) => calls.Add("added");
        source.AddHandler(Direct, (_, e) =>
        {
            if (ReferenceEquals(e, nested)) { calls.Add("nested"); return; }

            calls.Add("outer");
            source.RemoveHandler(Direct, removed);
            source.AddHandler(Direct, added);
            source.RaiseEvent(Direct, nested);
            Assert.ThrowsExactly<InvalidOperationException>(() => source.RaiseEvent(Direct, nested));
            calls.Add("outer returns");
        });
        source.AddHandler(Direct, removed);
        source.RaiseEvent(Direct, new ProbeArgs());
        CollectionAssert.AreEqual(new[] { "outer", "outer returns", "removed", "nested", "added" }, calls);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReparentAndDetachStopDeliveryToTheOldRoute(bool detach)
    {
        using var fixture = new InputFixture();
        var child = new Visual();
        fixture.First.AddChild(child);
        int later = 0;
        fixture.First.AddHandler(Routed, (_, _) =>
        {
            if (detach) { fixture.First.RemoveChild(child); }
            else { child.Reparent(fixture.Second, 0); }
        }, RoutingPhase.Tunnel);
        child.AddHandler(Routed, (_, _) => later++);
        fixture.Root.AddHandler(Routed, (_, _) => later++);
        child.RaiseEvent(Routed, new ProbeArgs());
        Assert.AreEqual(0, later);
        Assert.AreSame(detach ? null : fixture.Second, child.Parent);
    }

    [TestMethod]
    public void RetargetedDirectEventPreservesOriginalSourceAndResetsDeliveryFieldsAfterFailure()
    {
        using var fixture = new InputFixture();
        int after = 0;
        var failure = new ApplicationException("handler");
        fixture.Root.AddHandler(Direct, (_, e) =>
        {
            Assert.AreSame(fixture.Root, e.Source);
            Assert.AreSame(fixture.First, e.OriginalSource);
            throw failure;
        });
        fixture.Root.AddHandler(Direct, (_, _) => after++);
        var args = new ProbeArgs();
        Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(
            () => fixture.Root.RaiseEvent(Direct, args, fixture.First)));
        Assert.AreEqual(1, after);
        Assert.AreEqual(RoutingPhase.None, args.Phase);
        Assert.IsNull(args.CurrentTarget);
    }

    [TestMethod]
    public void QueueExhaustionDoesNotBlockCaptureCleanupOrTheNextDispatch()
    {
        using var fixture = new InputFixture();
        fixture.First.AddHandler(InputEvents.PointerPressed,
            (_, e) => Assert.IsTrue(fixture.Input.TryBeginDrag(e.Sample.Id, fixture.First, e.ChangedButton)));
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        int canceled = 0;
        fixture.First.AddHandler(InputEvents.DragCanceled, (_, _) => canceled++);
        var source = new Visual();
        int repeats = 0;
        EventHandler<ProbeArgs> recurse = (_, _) =>
        {
            repeats++;
            try { source.RaiseEvent(Direct, new ProbeArgs()); }
            catch (InvalidOperationException)
            {
                fixture.Root.RemoveChild(fixture.First);
                throw;
            }
        };
        source.AddHandler(Direct, recurse);
        Assert.ThrowsExactly<InvalidOperationException>(() => source.RaiseEvent(Direct, new ProbeArgs()));
        Assert.AreEqual(256, repeats);
        Assert.AreEqual(1, canceled);
        Assert.IsNull(fixture.Input.GetPointerState(InputFixture.Mouse)?.Captured);
        Assert.IsFalse(fixture.Peer.Captured);
        source.RemoveHandler(Direct, recurse);
        source.AddHandler(Direct, (_, _) => repeats++);
        source.RaiseEvent(Direct, new ProbeArgs());
        Assert.AreEqual(257, repeats);
    }

    private sealed class ProbeArgs : RoutedEventArgs;
}

[TestClass]
public sealed class PortableInteractionTests
{
    [TestMethod]
    public void PreparedGeometryAndStaleTopmostHitsCannotTakeNativeInput()
    {
        using var fixture = new InputFixture(overlap: true);
        var hits = new List<Visual>();
        fixture.Root.AddHandler(InputEvents.PointerPressed, (_, e) => hits.Add(e.OriginalSource!));
        VisualSnapshot original = fixture.Input.PresentedSnapshot!;
        fixture.Second.LocalTransform = Affine2D.CreateTranslation(80, 0);
        VisualSnapshot prepared = fixture.Tree.Update(InputFixture.Viewport);
        Assert.AreSame(original, fixture.Input.PresentedSnapshot);
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        fixture.Send(PointerPacketKind.Release, 15, 15, PointerButtons.None, PointerButton.Primary);
        CollectionAssert.AreEqual(new Visual[] { fixture.Second }, hits);

        fixture.Root.RemoveChild(fixture.Second);
        fixture.Root.AddChild(fixture.Second);
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        Assert.HasCount(1, hits);
        fixture.Input.SetPresented(fixture.Peer, fixture.Tree.Update(InputFixture.Viewport));
        Assert.AreSame(fixture.First, prepared.HitTest(new(15, 15))!.Value.Visual);
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        CollectionAssert.AreEqual(new Visual[] { fixture.Second, fixture.First }, hits);
    }

    [TestMethod]
    public void PointerCoordinatesAndHitClippingUseTheEventSnapshot()
    {
        using var fixture = new InputFixture();
        fixture.First.LocalTransform = new(2, 0, 0, 2, 10.5, 11.25);
        fixture.First.HitGeometry = RetainedVisualTests.BoxPath(16);
        fixture.First.HitTestMode = HitTestMode.Geometry;
        fixture.First.ClipToBounds = true;
        fixture.Publish();
        int calls = 0;
        fixture.Root.AddHandler(InputEvents.PointerMoved, (_, e) =>
        {
            if (!ReferenceEquals(e.Source, fixture.First)) { return; }
            fixture.First.LocalTransform = new(0, 0, 0, 0, 0, 0);
            Assert.IsTrue(e.TryGetPosition(fixture.First, out Point2D local));
            Assert.AreEqual(new Point2D(2.5, 3.125), local);
            Assert.AreEqual(new Point2D(15.5, 17.5), e.Position);
            calls++;
        });
        fixture.Send(PointerPacketKind.Move, 15.5, 17.5);
        fixture.Publish();
        fixture.Send(PointerPacketKind.Move, 15.5, 17.5);
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public void HoverExitsBeforeEnterAndWheelDoesNotAlterPressedState()
    {
        using var fixture = new InputFixture();
        var calls = new List<string>();
        fixture.First.AddHandler(InputEvents.PointerEntered, (_, _) => calls.Add("first enter"));
        fixture.First.AddHandler(InputEvents.PointerExited, (_, _) => calls.Add("first exit"));
        fixture.Second.AddHandler(InputEvents.PointerEntered, (_, _) => calls.Add("second enter"));
        fixture.Second.AddHandler(InputEvents.PointerExited, (_, _) => calls.Add("second exit"));
        fixture.Second.AddHandler(InputEvents.PointerWheel, (_, e) =>
        {
            Assert.AreEqual(-0.25, e.WheelDeltaX);
            Assert.AreEqual(0.5, e.WheelDeltaY);
            Assert.AreEqual(KeyModifiers.Shift, e.Sample.Modifiers);
            Assert.AreEqual(PointerButtons.None, e.Sample.Buttons);
            calls.Add("wheel");
        });
        fixture.Send(PointerPacketKind.Move, 15, 15);
        fixture.Send(PointerPacketKind.Move, 95, 15);
        fixture.Input.ReceivePointer(fixture.Peer,
            new(new(InputFixture.Mouse, PointerDeviceKind.Mouse, 95, 15, PointerButtons.None, KeyModifiers.Shift, true),
                PointerPacketKind.Wheel, WheelDeltaX: -0.25, WheelDeltaY: 0.5));
        fixture.Send(PointerPacketKind.Leave, 95, 15, inside: false);
        CollectionAssert.AreEqual(new[] { "first enter", "first exit", "second enter", "wheel", "second exit" }, calls);
        Assert.IsNull(fixture.Input.GetPointerState(InputFixture.Mouse)?.Over);
    }

    [TestMethod]
    public void CaptureCursorOverridesHoverAndReturnsToTheHoverPathAfterRelease()
    {
        using var fixture = new InputFixture();
        fixture.Root.Cursor = CursorShape.Crosshair;
        fixture.First.Cursor = CursorShape.Hand;
        fixture.Second.Cursor = CursorShape.Text;
        fixture.Send(PointerPacketKind.Move, 15, 15);
        Assert.AreEqual(CursorShape.Hand, fixture.Peer.Cursor);
        fixture.First.AddHandler(InputEvents.PointerPressed,
            (_, e) => fixture.Input.TryCapturePointer(e.Sample.Id, fixture.First));
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        fixture.Send(PointerPacketKind.Move, 95, 15, PointerButtons.Primary);
        Assert.AreSame(fixture.Second, fixture.Input.GetPointerState(InputFixture.Mouse)?.Over);
        Assert.AreEqual(CursorShape.Hand, fixture.Peer.Cursor);
        fixture.Send(PointerPacketKind.Release, 95, 15, PointerButtons.None, PointerButton.Primary);
        Assert.AreEqual(CursorShape.Text, fixture.Peer.Cursor);
        fixture.Send(PointerPacketKind.Leave, 95, 15, inside: false);
        Assert.AreEqual(CursorShape.Arrow, fixture.Peer.Cursor);
    }

    [TestMethod]
    public void FocusTraversalUsesTabIndexAndAuthoredOrderAndRestoresAfterActivation()
    {
        using var fixture = new InputFixture();
        fixture.First.ZIndex = 8;
        fixture.Root.Focusable = true;
        fixture.Root.TabIndex = 1;
        fixture.Tab();
        Assert.AreSame(fixture.First, fixture.Input.FocusedVisual);
        fixture.Tab();
        Assert.AreSame(fixture.Second, fixture.Input.FocusedVisual);
        fixture.Tab();
        Assert.AreSame(fixture.Root, fixture.Input.FocusedVisual);
        fixture.Tab(KeyModifiers.Shift);
        Assert.AreSame(fixture.Second, fixture.Input.FocusedVisual);
        fixture.Input.SetKeyboardActive(fixture.Peer, false);
        Assert.IsNull(fixture.Input.FocusedVisual);
        fixture.Input.SetKeyboardActive(fixture.Peer, true);
        Assert.AreSame(fixture.Second, fixture.Input.FocusedVisual);
        fixture.Second.Visibility = Visibility.Collapsed;
        Assert.IsNull(fixture.Input.FocusedVisual);
        fixture.First.Focusable = false;
        fixture.Tab();
        Assert.AreSame(fixture.Root, fixture.Input.FocusedVisual);
    }

    [TestMethod]
    public void AReentrantFocusRequestSkipsSupersededGainAndTextUsesTheNewFocus()
    {
        using var fixture = new InputFixture();
        fixture.Root.Focusable = true;
        fixture.Input.TryFocus(fixture.First);
        var gains = new List<Visual>();
        fixture.First.AddHandler(InputEvents.FocusLost, (_, _) => fixture.Input.TryFocus(fixture.Root));
        fixture.Second.AddHandler(InputEvents.FocusGained, (_, _) => gains.Add(fixture.Second));
        fixture.Root.AddHandler(InputEvents.FocusGained, (_, _) => gains.Add(fixture.Root));
        fixture.Input.TryFocus(fixture.Second);
        Assert.AreSame(fixture.Root, fixture.Input.FocusedVisual);
        CollectionAssert.AreEqual(new Visual[] { fixture.Root }, gains);

        fixture.Root.AddHandler(InputEvents.KeyPressed, (_, _) => fixture.Input.TryFocus(fixture.Second));
        fixture.Second.AddHandler(InputEvents.TextInput, (_, e) => Assert.AreEqual("😀", e.Text));
        int texts = 0;
        fixture.Second.AddHandler(InputEvents.TextInput, (_, _) => texts++);
        fixture.Input.ReceiveKey(fixture.Peer, new(Key.A, Key.Q, KeyModifiers.None, 1, false), true);
        fixture.Input.ReceiveText(fixture.Peer, "😀", 1);
        Assert.AreEqual(1, texts);
    }

    [TestMethod]
    public void AHandlerFailureSuppressesTabAndPointerFocusDefaults()
    {
        using var fixture = new InputFixture();
        var error = new ApplicationException("input");
        fixture.Root.AddHandler(InputEvents.KeyPressed, (_, _) => throw error);
        Assert.AreSame(error, Assert.ThrowsExactly<ApplicationException>(() => fixture.Tab()));
        Assert.IsNull(fixture.Input.FocusedVisual);
        fixture.First.AddHandler(InputEvents.PointerPressed, (_, _) => throw error);
        Assert.AreSame(error, Assert.ThrowsExactly<ApplicationException>(() =>
            fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary)));
        Assert.IsNull(fixture.Input.FocusedVisual);
        fixture.Send(PointerPacketKind.Release, 15, 15, PointerButtons.None, PointerButton.Primary);
        Assert.IsNull(fixture.Input.GetPressedVisual(InputFixture.Mouse, PointerButton.Primary));
    }

    [TestMethod]
    public void CaptureRoutesOutsideAndCompletesOnlyTheInitiatingButton()
    {
        using var fixture = new InputFixture();
        var calls = new List<string>();
        fixture.First.AddHandler(InputEvents.PointerPressed, (_, e) =>
        {
            if (e.ChangedButton == PointerButton.Primary)
            {
                Assert.IsTrue(fixture.Input.TryBeginDrag(e.Sample.Id, fixture.First, e.ChangedButton));
            }
        });
        fixture.First.AddHandler(InputEvents.DragStarted, (_, _) => calls.Add("start"));
        fixture.First.AddHandler(InputEvents.DragUpdated, (_, e) =>
        {
            Assert.AreEqual(new Point2D(-25.25, -10), e.Position);
            calls.Add("update");
        });
        fixture.First.AddHandler(InputEvents.DragCompleted, (_, _) => calls.Add("complete"));
        fixture.First.AddHandler(InputEvents.DragCanceled, (_, _) => Assert.Fail("Unexpected cancellation."));
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        fixture.Send(PointerPacketKind.Press, 16, 15, PointerButtons.Primary | PointerButtons.X1, PointerButton.X1);
        fixture.Send(PointerPacketKind.Move, -25.25, -10, PointerButtons.Primary | PointerButtons.X1, inside: false);
        fixture.Send(PointerPacketKind.Release, -25.25, -10, PointerButtons.X1, PointerButton.Primary, inside: false);
        Assert.AreSame(fixture.First, fixture.Input.GetPointerState(InputFixture.Mouse)?.Captured);
        fixture.Send(PointerPacketKind.Release, -25.25, -10, PointerButtons.None, PointerButton.X1, inside: false);
        CollectionAssert.AreEqual(new[] { "start", "update", "complete" }, calls);
        Assert.IsFalse(fixture.Peer.Captured);
        Assert.IsNull(fixture.Input.GetPointerState(InputFixture.Mouse)?.Captured);
    }

    [TestMethod]
    public void TransferAndNativeLossClearDragAndNotifyOwnersInOrder()
    {
        using var fixture = new InputFixture();
        fixture.First.AddHandler(InputEvents.PointerPressed,
            (_, e) => fixture.Input.TryBeginDrag(e.Sample.Id, fixture.First, e.ChangedButton));
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        List<string> events = [];
        fixture.First.AddHandler(InputEvents.DragCanceled, (_, e) => events.Add($"drag {e.CancelReason}"));
        fixture.First.AddHandler(InputEvents.PointerCanceled, (_, _) => events.Add("pointer"));
        fixture.First.AddHandler(InputEvents.PointerCaptureChanged, (_, e) => events.Add($"old {e.Reason}"));
        fixture.Second.AddHandler(InputEvents.PointerCaptureChanged, (_, e) => events.Add($"new {e.Reason}"));
        Assert.IsTrue(fixture.Input.TryCapturePointer(InputFixture.Mouse, fixture.Second));
        fixture.Peer.Captured = false;
        fixture.Input.CaptureLost(fixture.Peer, InputFixture.Mouse);
        CollectionAssert.AreEqual(new[] { "drag Transferred", "pointer", "old Transferred",
            "new Transferred", "new NativeCaptureLost" }, events);
        Assert.IsNull(fixture.Input.GetPressedVisual(InputFixture.Mouse, PointerButton.Primary));
        Assert.AreEqual(PointerButtons.None, fixture.Input.GetPointerState(InputFixture.Mouse)?.Sample.Buttons);
    }

    [TestMethod]
    [DataRow(PointerChangeReason.ViewportChanged)]
    [DataRow(PointerChangeReason.WindowDeactivated)]
    [DataRow(PointerChangeReason.TreeDisposed)]
    public void SuspensionAndDisposalCancelOnceEvenWhenCleanupHandlersThrow(PointerChangeReason reason)
    {
        using var fixture = new InputFixture();
        fixture.First.AddHandler(InputEvents.PointerPressed,
            (_, e) => fixture.Input.TryBeginDrag(e.Sample.Id, fixture.First, e.ChangedButton));
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        int canceled = 0;
        int lost = 0;
        var error = new ApplicationException("drag cleanup");
        fixture.First.AddHandler(InputEvents.DragCanceled, (_, e) =>
        {
            Assert.AreEqual(reason, e.CancelReason);
            canceled++;
            throw error;
        });
        fixture.First.AddHandler(InputEvents.PointerCaptureChanged, (_, e) =>
        {
            if (e.Current is null) { lost++; }
        });
        Action suspend = reason switch
        {
            PointerChangeReason.ViewportChanged => () => fixture.Input.InvalidatePresentation(fixture.Peer, viewportChanged: true),
            PointerChangeReason.WindowDeactivated => () => fixture.Input.SetKeyboardActive(fixture.Peer, false),
            _ => fixture.Tree.Dispose
        };
        Assert.AreSame(error, Assert.ThrowsExactly<ApplicationException>(suspend));
        Assert.AreEqual(1, canceled);
        Assert.AreEqual(1, lost);
        Assert.IsFalse(fixture.Peer.Captured);
        Assert.IsNull(fixture.Input.GetPointerState(InputFixture.Mouse)?.Captured);
    }

    [TestMethod]
    public void FailedReleaseKeepsConfirmedCaptureAndExpectedReentrantLossUsesReleaseReason()
    {
        using var fixture = new InputFixture();
        fixture.First.AddHandler(InputEvents.PointerPressed,
            (_, e) => fixture.Input.TryCapturePointer(e.Sample.Id, fixture.First));
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        var reasons = new List<PointerChangeReason>();
        fixture.First.AddHandler(InputEvents.PointerCaptureChanged, (_, e) => reasons.Add(e.Reason));
        var failure = new ApplicationException("native release");
        fixture.Peer.OnRelease = () => throw failure;
        Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(
            () => fixture.Input.ReleasePointerCapture(InputFixture.Mouse, fixture.First)));
        Assert.AreSame(fixture.First, fixture.Input.GetPointerState(InputFixture.Mouse)?.Captured);
        Assert.IsTrue(fixture.Peer.Captured);
        Assert.IsEmpty(reasons);

        fixture.Peer.OnRelease = () =>
        {
            fixture.Peer.Captured = false;
            fixture.Input.CaptureLost(fixture.Peer, InputFixture.Mouse);
        };
        Assert.IsTrue(fixture.Input.ReleasePointerCapture(InputFixture.Mouse, fixture.First));
        Assert.IsNull(fixture.Input.GetPointerState(InputFixture.Mouse)?.Captured);
        CollectionAssert.AreEqual(new[] { PointerChangeReason.Released }, reasons);
    }

    [TestMethod]
    public void CaptureAcquisitionRejectsReentrantNativeLoss()
    {
        using var fixture = new InputFixture();
        fixture.Peer.OnCapture = () =>
        {
            fixture.Peer.Captured = false;
            fixture.Input.CaptureLost(fixture.Peer, InputFixture.Mouse);
        };
        fixture.First.AddHandler(InputEvents.PointerPressed,
            (_, e) => Assert.IsFalse(fixture.Input.TryCapturePointer(e.Sample.Id, fixture.First)));
        fixture.Send(PointerPacketKind.Press, 15, 15, PointerButtons.Primary, PointerButton.Primary);
        Assert.IsNull(fixture.Input.GetPointerState(InputFixture.Mouse)?.Captured);
        Assert.IsFalse(fixture.Peer.Captured);
    }
}

internal sealed class InputFixture : IDisposable
{
    internal static readonly PointerId Mouse = new(1);
    internal static readonly Size2D Viewport = new(180, 100);
    internal readonly VisualTree Tree;
    internal readonly InputManager Input;
    internal readonly TestPeer Peer = new();
    internal readonly Visual Root = new Box();
    internal readonly Visual First = new Box { Focusable = true, LocalTransform = Affine2D.CreateTranslation(10, 10) };
    internal readonly Visual Second = new Box { Focusable = true, LocalTransform = Affine2D.CreateTranslation(90, 10) };

    internal InputFixture(bool overlap = false)
    {
        if (overlap) { Second.LocalTransform = First.LocalTransform; }
        Root.AddChild(First);
        Root.AddChild(Second);
        Tree = new(new RetainedVisualTests.TestDispatcher()) { Root = Root };
        Input = new(Tree);
        Input.Bind(Peer);
        Input.SetKeyboardActive(Peer, true);
        Publish();
    }

    internal void Publish() => Input.SetPresented(Peer, Tree.Update(Viewport));

    internal void Send(PointerPacketKind kind, double x, double y, PointerButtons buttons = PointerButtons.None,
        PointerButton changed = PointerButton.None, bool inside = true) =>
        Input.ReceivePointer(Peer, new(new(Mouse, PointerDeviceKind.Mouse, x, y, buttons, KeyModifiers.None, inside),
            kind, changed));

    internal void Tab(KeyModifiers modifiers = KeyModifiers.None) =>
        Input.ReceiveKey(Peer, new(Key.Tab, Key.Tab, modifiers, 1, false), pressed: true);

    public void Dispose()
    {
        Input.Dispose();
        Tree.Dispose();
    }

    private sealed class Box : Visual
    {
        protected override Rect2D GetLocalBounds() => new(0, 0, 36, 36);
    }

    internal sealed class TestPeer : IPlatformInputPeer
    {
        internal bool Captured;
        internal Action? OnCapture;
        internal Action? OnRelease;
        internal CursorShape Cursor;
        public bool TryCapture(PointerId id) { Captured = true; OnCapture?.Invoke(); return Captured; }
        public bool HasCapture(PointerId id) => Captured;
        public void ReleaseCapture(PointerId id)
        {
            OnRelease?.Invoke();
            Captured = false;
        }
        public void SetCursor(CursorShape cursor) => Cursor = cursor;
        public void ResetText() { }
        public void Detach() { }
    }
}

