using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer.App;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering.Skia;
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
    public void DesignerFrameAndPlacementContractsUseWindowBackend()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            var appearance = WindowsPlatform.GetAppearanceService(backend);
            Assert.IsTrue(Enum.IsDefined(appearance.Current.ColorScheme));
            using var window = backend.CreateWindow(new()
            {
                InitialClientSize = new(420, 320), StartupPlacement = WindowStartupPlacement.CenterScreen,
                FrameColorScheme = WindowFrameColorScheme.Dark
            });
            var frame = (IPlatformWindowFrameAppearance)window;
            var placement = (IPlatformWindowPlacement)window;
            Assert.AreEqual(WindowFrameColorScheme.Dark, frame.FrameColorScheme);
            frame.FrameColorScheme = WindowFrameColorScheme.Light;
            Assert.AreEqual(WindowFrameColorScheme.Light, frame.FrameColorScheme);
            string token = placement.CaptureRestoreState();
            Assert.IsFalse(placement.TryRestoreState("win32:9:0:0:400:300:0"));
            Assert.IsFalse(placement.TryRestoreState("win32:1:1000000:1000000:1000500:1000500:0"));
            Assert.AreEqual(token, placement.CaptureRestoreState());
            Assert.IsTrue(placement.TryRestoreState(token));
            Assert.IsFalse(window.IsVisible);
            Assert.AreEqual(token, placement.CaptureRestoreState());
        });
    }

    [TestMethod]
    public void DesignerPreferencesOpensAsOwnedWindowAndCancelDoesNotWriteSettings()
    {
        string path = Path.Combine(Path.GetTempPath(), $"pd-m7-dialog-{Guid.NewGuid():N}", "settings.json");
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var owner = backend.CreateWindow(new());
            using var workspace = new DesignerWorkspace(backend.Dispatcher, new DesignerAppearance(), path);
            workspace.AttachFileCommands(backend, owner, WindowsPlatform.GetFileDialogService(), confirmOnClose: false);
            owner.IsVisible = true;
            typeof(DesignerWorkspace).GetMethod("ShowPreferences",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workspace, ["Appearance"]);
            var field = typeof(DesignerWorkspace).GetField("_dialogWindow",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            Assert.IsInstanceOfType<IPlatformOwnedWindow>(field.GetValue(workspace));
            var modal = (IPlatformOwnedWindow)field.GetValue(workspace)!;
            Assert.AreSame(owner, modal.Owner);
            modal.Close();
            backend.Dispatcher.Post(backend.Dispatcher.RequestStop);
            backend.Dispatcher.Run();
            Assert.IsNull(field.GetValue(workspace));
            Assert.IsFalse(File.Exists(path));
        });
        string directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory))
        {
            foreach (string file in Directory.EnumerateFiles(directory)) { File.Delete(file); }
            Directory.Delete(directory);
        }
    }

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

    [TestMethod]
    public void SnapPilotUsesThePresentedEligibleMaximizeRoleAndNativeClickOnly()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new()
            {
                Chrome = WindowChromeMode.Custom, InitialClientSize = new(420, 320)
            });
            var canvas = new Canvas();
            var button = new Button { Width = 80, Height = 40 };
            Canvas.SetLeft(button, 50);
            Canvas.SetTop(button, 35);
            canvas.AddChild(button);
            WindowChrome.SetHitRole(button, WindowChromeHitRole.MaximizeButton);
            int retained = 0;
            button.AddHandler(ButtonBase.ActivatedEvent, (_, _) => retained++);
            using var tree = new VisualTree(backend.Dispatcher) { Root = new ControlRoot { Content = canvas } };
            using var input = new InputManager(tree);
            using var attachment = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(), new(250, 250, 250), input);
            window.IsVisible = true;
            _ = NativeMethods.UpdateWindow(window.Handle);
            Assert.IsNotNull(input.PresentedSnapshot);
            nint point = Screen(60, 42);
            nint expected = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? 9 : 1;
            Assert.AreEqual(expected, SendMessageW(window.Handle, 0x0084, 0, point));
            Assert.AreEqual((nint)13, SendMessageW(window.Handle, 0x0084, 0, Screen(0, 0)));
            button.IsEnabled = false;
            Assert.AreEqual((nint)1, SendMessageW(window.Handle, 0x0084, 0, point));
            button.IsEnabled = true;
            _ = NativeMethods.UpdateWindow(window.Handle);
            WindowChrome.SetHitRole(button, WindowChromeHitRole.Client);
            Assert.AreEqual((nint)1, SendMessageW(window.Handle, 0x0084, 0, point));
            WindowChrome.SetHitRole(button, WindowChromeHitRole.MaximizeButton);
            _ = NativeMethods.UpdateWindow(window.Handle);
            if (expected == 9)
            {
                SendMessageW(window.Handle, 0x00A1, 9, point);
                SendMessageW(window.Handle, 0x00A2, 9, point);
                Assert.AreEqual(WindowState.Maximized, window.State);
                _ = NativeMethods.UpdateWindow(window.Handle);
                point = Screen(60, 42);
                SendMessageW(window.Handle, 0x00A1, 9, point);
                SendMessageW(window.Handle, 0x00A2, 9, point);
                Assert.AreEqual(WindowState.Normal, window.State);
            }
            Assert.AreEqual(0, retained);

            nint Screen(int x, int y)
            {
                var origin = new NativeTypes.Point { X = (int)(x * window.ScaleFactor), Y = (int)(y * window.ScaleFactor) };
                Assert.AreNotEqual(0, NativeMethods.ClientToScreen(window.Handle, ref origin));
                return WindowsInputTranslationTests.Pack(origin.X, origin.Y);
            }
        });
    }

    [TestMethod]
    public void AccessibilitySnapshotMapsClippedBoundsAndValidatedActions()
    {
        OnUiThread(() =>
        {
            using var backend = CreateBackend();
            using var window = (Win32PlatformWindow)backend.CreateWindow(new() { InitialClientSize = new(280, 180) });
            var canvas = new Canvas { Width = 100, Height = 80, ClipToBounds = true,
                HorizontalAlignment = LayoutAlignment.Start, VerticalAlignment = LayoutAlignment.Start };
            var button = new ToggleButton { Width = 80, Height = 30, AccessibleName = "Review filter",
                LocalTransform = Affine2D.CreateTranslation(25, 0) };
            Canvas.SetLeft(button, 50);
            canvas.AddChild(button);
            using var tree = new VisualTree(backend.Dispatcher) { Root = new ControlRoot { Content = canvas } };
            using var input = new InputManager(tree);
            using var attachment = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(),
                new(250, 250, 250), input, enableAccessibility: true);
            window.IsVisible = true;
            _ = NativeMethods.UpdateWindow(window.Handle);
            using var provider = new Win32Accessibility(window.Handle, input);
            provider.Activate();
            provider.Present(input.PresentedSnapshot, window.ScaleFactor);
            var row = provider.Read.Nodes.Single(entry => entry.Value.Data.Name == "Review filter");
            Assert.AreEqual(25 * window.ScaleFactor, row.Value.Bounds.Width, .01);
            var accessible = provider.Provider(row.Key);
            Assert.AreEqual(0, accessible.Pattern(10015, out nint toggle));
            Assert.AreNotEqual(0, toggle);
            UiaProvider.Release(toggle);
            Assert.AreEqual(0, accessible.Toggle());
            Assert.IsTrue(button.IsChecked);
            using var modal = (Win32PlatformWindow)backend.CreateWindow(new() { Owner = window });
            _ = modal.ShowDialogAsync();
            Assert.AreEqual(Win32Accessibility.Disabled, accessible.Toggle());
            Assert.IsTrue(button.IsChecked);
            modal.Close();
            canvas.RemoveChild(button);
            Assert.AreEqual(Win32Accessibility.Unavailable, accessible.Toggle());
            provider.Dispose();
            Assert.AreEqual(Win32Accessibility.Unavailable, accessible.Bounds(out _));
        });
    }
}

