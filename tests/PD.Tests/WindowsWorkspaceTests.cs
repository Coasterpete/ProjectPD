using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform;
using PD.Platform.Windows;
using static PD.Tests.Win32WindowIntegrationTests;
using static PD.Tests.WindowsBackendIntegrationTests;

namespace PD.Tests;

[TestClass]
[TestCategory("WindowsIntegration")]
public sealed class WindowsWorkspaceTests
{
    public TestContext TestContext { get; set; } = null!;
    private void OnUiThread(Action action) => RunOnDesktopThread(TestContext, action);

    [TestMethod]
    public void CustomChromeTracksLogicalConstraintsAndUsesNativeResizeHitTesting()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new()
            {
                Chrome = WindowChromeMode.Custom, InitialClientSize = new(420, 320),
                MinimumClientSize = new(360, 230), MaximumClientSize = new(680, 540)
            });
            window.IsVisible = true;
            Assert.AreEqual(420, window.ClientSize.Width, 1);
            Assert.AreEqual(320, window.ClientSize.Height, 1);
            var origin = new NativeTypes.Point();
            Assert.AreNotEqual(0, NativeMethods.ClientToScreen(window.Handle, ref origin));
            nint detail = (nint)((uint)(ushort)origin.X | ((uint)(ushort)origin.Y << 16));
            Assert.AreEqual((nint)13, SendMessageW(window.Handle, 0x0084, 0, detail));
            nint buffer = Marshal.AllocHGlobal(Marshal.SizeOf<Win32Window.MinMaxInfo>());
            try
            {
                Marshal.StructureToPtr(default(Win32Window.MinMaxInfo), buffer, false);
                SendMessageW(window.Handle, 0x0024, 0, buffer);
                var limits = Marshal.PtrToStructure<Win32Window.MinMaxInfo>(buffer);
                Assert.AreEqual(Win32DisplayScaling.ToNativeDimension(360, window.ScaleFactor, "width"), limits.MinTrack.X);
                Assert.AreEqual(Win32DisplayScaling.ToNativeDimension(680, window.ScaleFactor, "width"), limits.MaxTrack.X);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        });
    }

    [TestMethod]
    public void NestedModalCloseCancellationAndOwnerDisposalReleaseEnableState()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var owner = (Win32PlatformWindow)backend.CreateWindow(new());
            using var dialog = (Win32PlatformWindow)backend.CreateWindow(new() { Owner = owner });
            using var nested = (Win32PlatformWindow)backend.CreateWindow(new() { Owner = dialog });
            owner.IsVisible = true;
            Assert.AreSame(owner, dialog.Owner);
            Task shown = dialog.ShowDialogAsync();
            Assert.AreEqual(0, NativeMethods.IsWindowEnabled(owner.Handle));
            Assert.IsFalse(shown.IsCompleted);
            Task shownNested = nested.ShowDialogAsync();
            Assert.AreEqual(0, NativeMethods.IsWindowEnabled(dialog.Handle));
            Assert.ThrowsExactly<InvalidOperationException>(() => nested.IsVisible = false);
            EventHandler<WindowClosingEventArgs> cancel = (_, e) => e.Cancel = true;
            nested.Closing += cancel;
            nested.Close();
            Assert.IsFalse(shownNested.IsCompleted);
            nested.Closing -= cancel;
            nested.Close();
            Assert.IsTrue(shownNested.IsCompletedSuccessfully);
            Assert.AreNotEqual(0, NativeMethods.IsWindowEnabled(dialog.Handle));
            owner.Dispose();
            Assert.IsTrue(shown.IsCompletedSuccessfully);
        });
    }

    [TestMethod]
    public void ModalRestoresPriorDisabledStateAndNonmodalOwnerCanClose()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var owner = (Win32PlatformWindow)backend.CreateWindow(new());
            using var nonmodal = (Win32PlatformWindow)backend.CreateWindow(new() { Owner = owner });
            using var modal = (Win32PlatformWindow)backend.CreateWindow(new() { Owner = owner });
            owner.IsVisible = true;
            nonmodal.IsVisible = true;
            Assert.AreNotEqual(0, NativeMethods.IsWindowEnabled(owner.Handle));
            NativeMethods.EnableWindow(owner.Handle, 0);
            var result = modal.ShowDialogAsync();
            modal.Close();
            Assert.IsTrue(result.IsCompletedSuccessfully);
            Assert.AreEqual(0, NativeMethods.IsWindowEnabled(owner.Handle));
            bool closed = false;
            nonmodal.Closed += (_, _) => closed = true;
            owner.Close();
            Assert.IsTrue(closed);
        });
    }
}

