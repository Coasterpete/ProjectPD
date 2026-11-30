using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using static PD.Tests.RetainedVisualTests;

namespace PD.Tests;

[TestClass]
public sealed class RetainedPropertyTests
{
    [TestMethod]
    public void DiscoveryInitializesTheHierarchyAndIncludesRegisteredAttachedProperties()
    {
        _ = Canvas.LeftProperty;
        PropertyDefinition[] definitions = PropertyDefinition.GetRegisteredProperties(typeof(Inspectable)).ToArray();
        CollectionAssert.Contains(definitions, Inspectable.TestProperty);
        CollectionAssert.Contains(definitions, LayoutElement.HeightProperty);
        CollectionAssert.Contains(definitions, Visual.ClipProperty);
        CollectionAssert.Contains(definitions, Canvas.LeftProperty);
        Assert.AreEqual(typeof(LayoutElement), Canvas.LeftProperty.TargetType);
        Assert.AreEqual(typeof(double), Canvas.LeftProperty.ValueType);
        Assert.IsTrue(Canvas.LeftProperty.IsAttached);

        Assert.ThrowsExactly<ArgumentException>(() => new Visual().SetValue(Canvas.LeftProperty, 7));
        Assert.ThrowsExactly<InvalidOperationException>(() => Property<int>.Register<Inspectable>("Test", new(0)));
    }

    [TestMethod]
    public void ExplicitDefaultsReadOnlyKeysAndAuthoredOrderArePreserved()
    {
        var item = new Inspectable();
        List<PropertyChange> changes = [];
        item.PropertyChanged += (_, change) => changes.Add(change);
        item.SetValue(Visual.ZIndexProperty, 0);
        item.SetValue(Inspectable.TestProperty, 5);
        item.WriteStatus("busy");
        Canvas.SetLeft(item, 0);
        Assert.IsTrue(item.TryGetLocalValue(Inspectable.TestProperty, out int value));
        Assert.AreEqual(5, value);
        Assert.AreEqual("busy", item.GetValue(Inspectable.StatusProperty));
        Assert.IsTrue(Inspectable.StatusProperty.IsReadOnly);
        Assert.ThrowsExactly<InvalidOperationException>(() => item.SetValue(Inspectable.StatusProperty, "outside"));
        Assert.ThrowsExactly<InvalidOperationException>(() => item.ClearValue(Inspectable.StatusProperty));
        CollectionAssert.AreEqual(new[] { "ZIndex", "Left", "Test" },
            item.GetAuthoredValues().Select(entry => entry.Property.Name).ToArray());

        item.ClearValue(Inspectable.TestProperty);
        Assert.IsFalse(item.TryGetLocalValue(Inspectable.TestProperty, out _));
        Assert.AreEqual(5, item.GetValue(Inspectable.TestProperty));
        Assert.AreEqual(new(Inspectable.TestProperty, 5, 5, false, true), changes[1]);
        Assert.AreEqual(new(Inspectable.TestProperty, 5, 5, true, false), changes[^1]);
    }

    [TestMethod]
    public void FailedValidationLeavesValueNotificationAndSnapshotUnchanged()
    {
        var item = new Inspectable { MaxWidth = 10 };
        using var tree = new VisualTree(new TestDispatcher()) { Root = item };
        VisualSnapshot initial = tree.Update(new(40, 40));
        int changes = 0;
        item.PropertyChanged += (_, _) => changes++;

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => item.SetValue(Inspectable.TestProperty, -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => item.MinWidth = 11);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => item.Width = double.NaN);
        Assert.AreEqual(0d, item.MinWidth);
        Assert.IsNull(item.Width);
        Assert.AreEqual(0, changes);
        Assert.AreSame(initial, tree.Update(new(40, 40)));
    }

    [TestMethod]
    public void ReentrantNotificationsAreFifoAndThrowingObserversDoNotStrandChanges()
    {
        var first = new Inspectable();
        var second = new Inspectable();
        var failure = new ApplicationException("observer");
        List<string> events = [];
        first.PropertyChanged += (_, change) =>
        {
            events.Add($"first A {change.NewValue}");
            if ((int)change.NewValue! == 6)
            {
                second.SetValue(Inspectable.TestProperty, 8);
                first.SetValue(Inspectable.TestProperty, 9);
                throw failure;
            }
        };
        first.PropertyChanged += (_, change) => events.Add($"first B {change.NewValue}");
        second.PropertyChanged += (_, change) => events.Add($"second {change.NewValue}");

        Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(
            () => first.SetValue(Inspectable.TestProperty, 6)));
        first.SetValue(Inspectable.TestProperty, 10);
        CollectionAssert.AreEqual(new[]
        {
            "first A 6", "first B 6", "second 8", "first A 9", "first B 9", "first A 10", "first B 10"
        }, events);
    }

    [TestMethod]
    public void CascadeLimitRejectsTheNextCommitAndAllowsAnotherDrain()
    {
        var item = new Inspectable();
        int delivered = 0;
        Action<PropertyObject, PropertyChange> repeat = (_, change) =>
        {
            delivered++;
            item.SetValue(Inspectable.TestProperty, (int)change.NewValue! + 1);
        };
        item.PropertyChanged += repeat;
        Assert.ThrowsExactly<InvalidOperationException>(() => item.SetValue(Inspectable.TestProperty, 100));
        Assert.AreEqual(256, delivered);
        Assert.AreEqual(355, item.GetValue(Inspectable.TestProperty));
        item.PropertyChanged -= repeat;
        item.SetValue(Inspectable.TestProperty, 42);
        Assert.AreEqual(42, item.GetValue(Inspectable.TestProperty));
    }

    [TestMethod]
    public void ValidatorCannotMutateRetainedState()
    {
        var item = new Inspectable();
        item.DuringValidation = () => item.ZIndex = 3;
        Assert.ThrowsExactly<InvalidOperationException>(() => item.SetValue(Inspectable.TestProperty, 12));
        Assert.AreEqual(0, item.ZIndex);
        Assert.IsFalse(item.TryGetLocalValue(Inspectable.TestProperty, out _));
    }

    [TestMethod]
    public void PropertyRegistrationCanInitializeAnotherTypeDuringValidation()
    {
        var item = new LazyValidation();
        item.SetValue(Visual.ZIndexProperty, 7);
        Assert.AreEqual(7, item.ZIndex);
    }

    private sealed class LazyValidation : Visual
    {
        protected override void ValidatePropertyValue<T>(Property<T> property, T value) =>
            Assert.AreEqual(12, LazyDefinitions.Number.DefaultValue is int number ? number : -1);
    }

    private static class LazyDefinitions
    {
        static LazyDefinitions() { }
        internal static readonly Property<int> Number = Property<int>.Register<LazyValidation>("Number", new(12));
    }

    private sealed class Inspectable : LayoutElement
    {
        internal static readonly Property<int> TestProperty = Property<int>.Register<Inspectable>(
            "Test", new(5, PropertyEffects.Render, value => value >= 0));
        private static readonly PropertyKey<string> StatusKey = Property<string>.RegisterReadOnly<Inspectable>(
            "Status", new("ready"));
        internal static readonly Property<string> StatusProperty = StatusKey.Property;

        internal Action? DuringValidation { get; set; }
        internal void WriteStatus(string status) => SetValue(StatusKey, status);

        protected override void ValidatePropertyValue<T>(Property<T> property, T value)
        {
            base.ValidatePropertyValue(property, value);
            DuringValidation?.Invoke();
        }
    }
}
