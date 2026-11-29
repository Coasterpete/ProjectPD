using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform;
using PD.Platform.Windows;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Tests;

[TestClass]
public sealed class DisplayScalingTests
{
    [TestMethod]
    public void PixelSizeHasValueEqualityAndAllowsEmptyMeasurements()
    {
        Assert.AreEqual(default, new PixelSize(0, 0));
        Assert.AreEqual(new PixelSize(0, int.MaxValue), new PixelSize(0, int.MaxValue));
        Assert.AreEqual(new PixelSize(17, 0).GetHashCode(), new PixelSize(17, 0).GetHashCode());
        Assert.AreNotEqual(new PixelSize(17, 0), new PixelSize(0, 17));
    }

    [TestMethod]
    [DataRow(-1, 0, "width")]
    [DataRow(0, -1, "height")]
    public void PixelSizeRejectsNegativeDimensions(int width, int height, string parameterName)
    {
        Assert.AreEqual(parameterName, Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new PixelSize(width, height)).ParamName);
    }

    [TestMethod]
    public void ScaleChangeEventArgsExposeBothFactors()
    {
        var args = new WindowScaleChangedEventArgs(1.25, 1.75);
        Assert.AreEqual(1.25, args.PreviousScaleFactor);
        Assert.AreEqual(1.75, args.NewScaleFactor);
    }

    [TestMethod]
    [DataRow(0.0)]
    [DataRow(-1.0)]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void InvalidScaleFactorsAreRejected(double invalid)
    {
        Assert.AreEqual("previousScaleFactor", Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new WindowScaleChangedEventArgs(invalid, 1)).ParamName);
        Assert.AreEqual("newScaleFactor", Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new WindowScaleChangedEventArgs(1, invalid)).ParamName);
        Assert.AreEqual("scaleFactor", Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.ToNativeDimension(120, invalid, "width")).ParamName);
        Assert.AreEqual("scaleFactor", Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.ToLogicalSize(default, invalid)).ParamName);
    }

    [TestMethod]
    [DataRow(96u, 1.00, 1280, 720)]
    [DataRow(120u, 1.25, 1600, 900)]
    [DataRow(144u, 1.50, 1920, 1080)]
    [DataRow(168u, 1.75, 2240, 1260)]
    [DataRow(192u, 2.00, 2560, 1440)]
    public void WindowsDpiMapsLogicalSizeToPixelsAndBack(uint dpi, double expectedScale, int width, int height)
    {
        double scale = Win32DisplayScaling.GetScaleFactor(dpi);
        Assert.AreEqual(expectedScale, scale);
        Assert.AreEqual(dpi, Win32DisplayScaling.ReadMessageDpi((dpi << 16) | dpi));
        Assert.AreEqual(width, Win32DisplayScaling.ToNativeDimension(1280, scale, "width"));
        Assert.AreEqual(height, Win32DisplayScaling.ToNativeDimension(720, scale, "height"));
        Assert.AreEqual(new WindowSize(1280, 720), Win32DisplayScaling.ToLogicalSize(new PixelSize(width, height), scale));
    }

    [TestMethod]
    public void ZeroNativeDpiIsRejected()
    {
        Assert.AreEqual("dpi", Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.GetScaleFactor(0)).ParamName);
    }

    [TestMethod]
    [DataRow(0u, 0u)]
    [DataRow(0u, 96u)]
    [DataRow(120u, 0u)]
    [DataRow(144u, 96u)]
    public void DpiMessagesRequireTwoMatchingPositiveAxes(uint horizontal, uint vertical)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.ReadMessageDpi((vertical << 16) | horizontal));
    }

    [TestMethod]
    [DataRow(101.99, 1.25, 127)]
    [DataRow(102.00, 1.25, 128)]
    [DataRow(102.01, 1.25, 128)]
    [DataRow(3.0, 1.50, 5)]
    [DataRow(2.0, 1.75, 4)]
    [DataRow(double.Epsilon, 0.5, 1)]
    public void FractionalRequestsRoundAfterScaling(double logical, double scale, int expected)
    {
        Assert.AreEqual(expected, Win32DisplayScaling.ToNativeDimension(logical, scale, "width"));
    }

    [TestMethod]
    public void MeasuredLogicalDimensionsAreUnroundedAndCanBeZero()
    {
        Assert.AreEqual(new WindowSize(0, 81.6), Win32DisplayScaling.ToLogicalSize(new PixelSize(0, 102), 1.25));
        Assert.AreEqual(new WindowSize(0.5, 0), Win32DisplayScaling.ToLogicalSize(new PixelSize(1, 0), 2));
        Assert.AreEqual(default, Win32DisplayScaling.ToLogicalSize(default, 1.75));
    }

    [TestMethod]
    public void ConversionAndFrameOverflowAreRejected()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.ToNativeDimension(int.MaxValue, 1.25, "width"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.ToNativeDimension(double.MaxValue, 2, "width"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.ToLogicalSize(new PixelSize(1, 0), double.Epsilon));
        Assert.AreEqual(int.MaxValue, Win32DisplayScaling.AddFrame(int.MaxValue - 2, -1, 1, "width"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Win32DisplayScaling.AddFrame(int.MaxValue, -1, 1, "width"));
    }

    [TestMethod]
    public void NativeRectanglesUseWiderArithmeticAndAllowZeroOnlyForMeasurements()
    {
        var offset = new Rect { Left = -500, Top = -80, Right = -499, Bottom = -80 };
        Assert.AreEqual(new PixelSize(1, 0), Win32DisplayScaling.MeasureRectangle(offset, allowEmpty: true));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Win32DisplayScaling.MeasureRectangle(offset, allowEmpty: false));
        var overflow = new Rect { Left = int.MinValue, Right = int.MaxValue, Bottom = 1 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Win32DisplayScaling.MeasureRectangle(overflow, allowEmpty: true));
        var reversed = new Rect { Top = 1 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Win32DisplayScaling.MeasureRectangle(reversed, allowEmpty: true));
    }
}
