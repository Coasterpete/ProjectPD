using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Platform;

namespace PD.Tests;

[TestClass]
public sealed class PlatformWindowingTests
{
    [TestMethod]
    public void WindowOptionsHaveApprovedDefaults()
    {
        var options = new WindowOptions();

        Assert.AreEqual(string.Empty, options.Title);
        Assert.AreEqual(new WindowSize(800, 600), options.InitialClientSize);
        Assert.IsTrue(options.IsResizable);
    }

    [TestMethod]
    [DataRow("", DisplayName = "Empty title")]
    [DataRow("ProjectPD", DisplayName = "Nonempty title")]
    public void WindowOptionsAcceptExplicitSettings(string title)
    {
        var size = new WindowSize(640.5, 480.25);
        var options = new WindowOptions
        {
            Title = title,
            InitialClientSize = size,
            IsResizable = false
        };

        Assert.AreEqual(title, options.Title);
        Assert.AreEqual(size, options.InitialClientSize);
        Assert.IsFalse(options.IsResizable);
    }

    [TestMethod]
    public void WindowOptionsRejectNullTitle()
    {
        var exception = Assert.ThrowsExactly<ArgumentNullException>(
            () => new WindowOptions { Title = null! });

        Assert.AreEqual("value", exception.ParamName);
    }

    [TestMethod]
    public void WindowOptionsRejectDefaultClientSize()
    {
        var exception = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new WindowOptions { InitialClientSize = default });

        Assert.AreEqual("value", exception.ParamName);
    }

    [TestMethod]
    [DataRow(0.0, 600.0)]
    [DataRow(800.0, 0.0)]
    public void WindowOptionsRequireBothClientDimensionsToBePositive(double width, double height)
    {
        var size = new WindowSize(width, height);

        var exception = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new WindowOptions { InitialClientSize = size });

        Assert.AreEqual("value", exception.ParamName);
        Assert.AreEqual(size, exception.ActualValue);
    }

    [TestMethod]
    public void DefaultWindowSizeIsZero()
    {
        WindowSize size = default;

        Assert.AreEqual(0.0, size.Width);
        Assert.AreEqual(0.0, size.Height);
        Assert.AreEqual(new WindowSize(0, 0), size);
    }

    [TestMethod]
    [DataRow(0.0, 81.5)]
    [DataRow(123.25, 0.0)]
    [DataRow(double.MaxValue, double.Epsilon)]
    public void WindowSizePreservesFiniteNonnegativeDimensions(double width, double height)
    {
        var size = new WindowSize(width, height);

        Assert.AreEqual(width, size.Width);
        Assert.AreEqual(height, size.Height);
    }

    [TestMethod]
    [DataRow(-1.0)]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void WindowSizeRejectsInvalidValuesOnEitherAxis(double invalidValue)
    {
        var widthException = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new WindowSize(invalidValue, 600));
        var heightException = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new WindowSize(800, invalidValue));

        Assert.AreEqual("width", widthException.ParamName);
        Assert.AreEqual("height", heightException.ParamName);
    }

    [TestMethod]
    public void WindowSizeEqualityAndHashingUseBothDimensions()
    {
        var size = new WindowSize(640.5, 480.25);
        var equalSize = new WindowSize(640.5, 480.25);

        Assert.AreEqual(size, equalSize);
        Assert.IsTrue(size == equalSize);
        Assert.AreEqual(size.GetHashCode(), equalSize.GetHashCode());
        Assert.AreNotEqual(size, new WindowSize(640.0, 480.25));
        Assert.AreNotEqual(size, new WindowSize(640.5, 480.0));
    }

    [TestMethod]
    public void WindowSizeTreatsSignedZerosAsEqual()
    {
        WindowSize zero = default;
        var signedZero = new WindowSize(-0.0, -0.0);

        Assert.AreEqual(zero, signedZero);
        Assert.AreEqual(zero.GetHashCode(), signedZero.GetHashCode());
    }

    [TestMethod]
    public void WindowStateDefinesNormalMinimizedAndMaximized()
    {
        Assert.HasCount(3, Enum.GetValues<WindowState>());
        Assert.AreEqual("Normal", Enum.GetName((WindowState)0));
        Assert.AreEqual("Minimized", Enum.GetName((WindowState)1));
        Assert.AreEqual("Maximized", Enum.GetName((WindowState)2));
    }

    [TestMethod]
    public void SizeChangedEventArgsPreserveBothLogicalSizes()
    {
        var previousSize = new WindowSize(800, 600);
        var newSize = new WindowSize(1024.5, 768.25);
        var args = new WindowSizeChangedEventArgs(previousSize, newSize);

        Assert.AreEqual(previousSize, args.PreviousSize);
        Assert.AreEqual(newSize, args.NewSize);
    }

    [TestMethod]
    public void ClosingEventArgsAllowHandlersToChangeCancellation()
    {
        var args = new WindowClosingEventArgs();

        Assert.IsFalse(args.Cancel);
        args.Cancel = true;
        Assert.IsTrue(args.Cancel);
        args.Cancel = false;
        Assert.IsFalse(args.Cancel);
    }
}
