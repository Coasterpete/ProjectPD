using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform.Windows;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Tests;

[TestClass]
public sealed class Win32WindowingTests
{
    [TestMethod]
    public void RectMatchesWin32Layout()
    {
        AssertLayout<Rect>(16,
            (nameof(Rect.Left), 0), (nameof(Rect.Top), 4),
            (nameof(Rect.Right), 8), (nameof(Rect.Bottom), 12));
    }

    [TestMethod]
    public void WindowClassMatchesNativePointerLayout()
    {
        bool is64Bit = IntPtr.Size == 8;
        AssertLayout<WndClassEx>(is64Bit ? 80 : 48,
            (nameof(WndClassEx.Size), 0),
            (nameof(WndClassEx.Style), 4),
            (nameof(WndClassEx.WindowProcedure), 8),
            (nameof(WndClassEx.ClassExtra), is64Bit ? 16 : 12),
            (nameof(WndClassEx.WindowExtra), is64Bit ? 20 : 16),
            (nameof(WndClassEx.Instance), is64Bit ? 24 : 20),
            (nameof(WndClassEx.Icon), is64Bit ? 32 : 24),
            (nameof(WndClassEx.Cursor), is64Bit ? 40 : 28),
            (nameof(WndClassEx.Background), is64Bit ? 48 : 32),
            (nameof(WndClassEx.MenuName), is64Bit ? 56 : 36),
            (nameof(WndClassEx.ClassName), is64Bit ? 64 : 40),
            (nameof(WndClassEx.SmallIcon), is64Bit ? 72 : 44));
    }

    [TestMethod]
    public void CreateStructMatchesNativePointerLayout()
    {
        bool is64Bit = IntPtr.Size == 8;
        AssertLayout<CreateStruct>(is64Bit ? 80 : 48,
            (nameof(CreateStruct.CreateParams), 0),
            (nameof(CreateStruct.Instance), is64Bit ? 8 : 4),
            (nameof(CreateStruct.Menu), is64Bit ? 16 : 8),
            (nameof(CreateStruct.Parent), is64Bit ? 24 : 12),
            (nameof(CreateStruct.Height), is64Bit ? 32 : 16),
            (nameof(CreateStruct.Width), is64Bit ? 36 : 20),
            (nameof(CreateStruct.Y), is64Bit ? 40 : 24),
            (nameof(CreateStruct.X), is64Bit ? 44 : 28),
            (nameof(CreateStruct.Style), is64Bit ? 48 : 32),
            (nameof(CreateStruct.Name), is64Bit ? 56 : 36),
            (nameof(CreateStruct.ClassName), is64Bit ? 64 : 40),
            (nameof(CreateStruct.ExtendedStyle), is64Bit ? 72 : 44));
    }

    [TestMethod]
    public void WindowProcedureUsesWin32CallbackSignature()
    {
        MethodInfo? procedure = typeof(Win32Window)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .SingleOrDefault(method => method.IsDefined(typeof(UnmanagedCallersOnlyAttribute)));
        Assert.IsNotNull(procedure);
        var attribute = procedure.GetCustomAttribute<UnmanagedCallersOnlyAttribute>();
        Assert.IsNotNull(attribute);
        CollectionAssert.AreEqual(new[] { typeof(CallConvStdcall) }, attribute.CallConvs);
        Assert.AreEqual(typeof(nint), procedure.ReturnType);
        CollectionAssert.AreEqual(new[] { typeof(nint), typeof(uint), typeof(nuint), typeof(nint) },
            procedure.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
    }

    [TestMethod]
    [DataRow(true, 0x00CF0000u)]
    [DataRow(false, 0x00CA0000u)]
    public void WindowStylesSelectResizeFrameAndStartHidden(bool isResizable, uint expected)
    {
        uint style = Win32Window.GetWindowStyle(isResizable);
        Assert.AreEqual(expected, style);
        Assert.AreEqual(0u, style & WsVisible);
    }

    [TestMethod]
    [DataRow(0.1, 1)]
    [DataRow(320.49, 320)]
    [DataRow(320.5, 321)]
    [DataRow(2147483647.0, int.MaxValue)]
    public void DimensionConversionAtOneHundredPercentRoundsToPositiveNativeCoordinates(double logical, int expected)
    {
        Assert.AreEqual(expected, Win32DisplayScaling.ToNativeDimension(logical, 1.0, "dimension"));
    }

    [TestMethod]
    [DataRow(0.0)]
    [DataRow(-1.0)]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(2147483648.0)]
    public void OutOfRangeDimensionsFailBeforeNativeConversion(double logical)
    {
        var failure = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.ToNativeDimension(logical, 1.0, "dimension"));
        Assert.AreEqual("dimension", failure.ParamName);
    }

    private static void AssertLayout<T>(int size, params (string Field, int Offset)[] fields) where T : struct
    {
        Assert.AreEqual(size, Marshal.SizeOf<T>(), typeof(T).Name);
        foreach ((string field, int offset) in fields)
        {
            Assert.AreEqual(offset, Marshal.OffsetOf<T>(field).ToInt32(), $"{typeof(T).Name}.{field}");
        }
    }
}
