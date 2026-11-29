using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform.Windows;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Tests;

[TestClass]
public sealed class WindowsBackendTests
{
    [TestMethod]
    public void FactoryReturnsAnUninitializedBackend()
    {
        using var backend = WindowsPlatform.CreateBackend();
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = backend.Dispatcher);
        Assert.ThrowsExactly<InvalidOperationException>(() => backend.CreateWindow(new()));
        backend.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(backend.Initialize);
    }

    [TestMethod]
    public void MessageMatchesNativePointerLayout()
    {
        Assert.AreEqual(IntPtr.Size == 8 ? 48 : 32, Marshal.SizeOf<Message>());
        Assert.AreEqual(IntPtr.Size, Marshal.OffsetOf<Message>(nameof(Message.Id)).ToInt32());
        Assert.AreEqual(IntPtr.Size * 2, Marshal.OffsetOf<Message>(nameof(Message.WParam)).ToInt32());
        Assert.AreEqual(IntPtr.Size * 3, Marshal.OffsetOf<Message>(nameof(Message.LParam)).ToInt32());
        Assert.AreEqual(IntPtr.Size * 4 + 12, Marshal.OffsetOf<Message>(nameof(Message.Private)).ToInt32());
    }

    [TestMethod]
    public void NestedNativeBoundaryKeepsPendingFailuresWithTheirOriginalOperation()
    {
        var outer = new InvalidOperationException("outer");
        var inner = new ApplicationException("inner");
        var secondary = new NotSupportedException("secondary");
        using var outerScope = new Win32CallbackErrors.Scope();
        Win32CallbackErrors.Capture(outer);
        using (new Win32CallbackErrors.Scope())
        {
            Assert.IsFalse(Win32CallbackErrors.HasPending);
            Win32CallbackErrors.Capture(inner);
            Assert.AreSame(inner, Assert.ThrowsExactly<ApplicationException>(() => Win32CallbackErrors.ThrowPending()));
        }

        Win32CallbackErrors.Capture(secondary);
        Assert.AreSame(outer, Assert.ThrowsExactly<InvalidOperationException>(() => Win32CallbackErrors.ThrowPending()));
        var failures = (List<Exception>)outer.Data[Win32CallbackErrors.SecondaryFailuresKey]!;
        Assert.AreSame(secondary, failures.Single());
        Assert.IsFalse(Win32CallbackErrors.HasPending);
    }
}
