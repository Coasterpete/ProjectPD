using System.Diagnostics.CodeAnalysis;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Tests;

[TestClass]
public sealed class ControlTests
{
    private static readonly SolidBrush Navy = new(new(18, 42, 61));
    private static readonly SolidBrush White = new(new(250, 250, 250));

    [TestMethod]
    public void AuthoredNullAndExplicitDefaultWinOverScopedStyles()
    {
        var button = new Button();
        var panel = new StackPanel();
        panel.AddChild(button);
        var theme = new ControlTheme(ResourceDictionary.Empty, Sheet(typeof(Button),
            StyleSetter.Value(Control.BackgroundProperty, Navy), StyleSetter.Value(LayoutElement.PaddingProperty, new Thickness(5))));
        Styling.SetTheme(panel, theme);
        Assert.AreSame(Navy, button.Background);
        Assert.AreEqual(PropertyValueSource.Theme, button.GetValueSource(Control.BackgroundProperty));
        Styling.SetStyleSheet(panel, Sheet(typeof(Button), StyleSetter.Value(Control.BackgroundProperty, White)));
        Assert.AreSame(White, button.Background);
        button.Background = null;
        button.Padding = default;
        Assert.IsNull(button.Background);
        Assert.AreEqual(default(Thickness), button.Padding);
        Assert.AreEqual(PropertyValueSource.Local, button.GetValueSource(Control.BackgroundProperty));
        Assert.IsTrue(button.GetAuthoredValues().Any(entry => entry.Property == Control.BackgroundProperty));
        button.ClearValue(Control.BackgroundProperty);
        button.ClearValue(LayoutElement.PaddingProperty);
        Assert.AreSame(White, button.Background);
        Assert.AreEqual(new Thickness(5), button.Padding);
        Styling.SetStyleSheet(panel, null);
        Assert.AreSame(Navy, button.Background);
        Styling.SetTheme(panel, null);
        Assert.IsNull(button.Background);
        Assert.AreEqual(PropertyValueSource.Default, button.GetValueSource(Control.BackgroundProperty));
    }

    [TestMethod]
    public void ResourcesResolveThroughScopeAndRollbackInvalidValues()
    {
        var radius = new ResourceKey<double>("Radius");
        var parent = new ControlRoot();
        var panel = new OverlayPanel();
        var button = new Button();
        parent.Content = panel;
        panel.AddChild(button);
        var theme = new ControlTheme(ResourceDictionary.Empty.With(radius, 3d),
            Sheet(typeof(Button), StyleSetter.FromResource(Control.CornerRadiusProperty, radius)));
        Styling.SetTheme(parent, theme);
        Assert.AreEqual(3, button.CornerRadius);
        Styling.SetResources(panel, ResourceDictionary.Empty.With(radius, 8d));
        Assert.AreEqual(8, button.CornerRadius);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Styling.SetResources(panel, ResourceDictionary.Empty.With(radius, -2d)));
        Assert.AreEqual(8, button.CornerRadius);
        Assert.IsTrue(Styling.TryFindResource(button, radius, out double value));
        Assert.AreEqual(8, value);
        Styling.SetResources(panel, null);
        Assert.AreEqual(3, button.CornerRadius);
    }

    [TestMethod]
    public void InheritanceCrossesPanelsAndReparentingRefreshesTheSource()
    {
        var first = new ControlRoot { Foreground = Navy, Content = new StackPanel() };
        var second = new ControlRoot { Foreground = White, Content = new StackPanel() };
        var child = new Button();
        first.Content!.AddChild(child);
        Assert.AreSame(Navy, child.Foreground);
        Assert.AreEqual(PropertyValueSource.Inherited, child.GetValueSource(Control.ForegroundProperty));
        child.Reparent(second.Content!, 0);
        Assert.AreSame(White, child.Foreground);
        second.Foreground = null;
        Assert.IsNull(child.Foreground);
        Assert.AreEqual(PropertyValueSource.Inherited, child.GetValueSource(Control.ForegroundProperty));
    }

    [TestMethod]
    public void LargeThemeCommitPublishesAllValuesBeforeDeliveringCallbacks()
    {
        var panel = new StackPanel();
        Button[] buttons = Enumerable.Range(0, 320).Select(_ => new Button()).ToArray();
        foreach (Button button in buttons) { panel.AddChild(button); }
        int callbacks = 0;
        foreach (Button button in buttons)
        {
            button.PropertyChanged += (_, change) =>
            {
                if (change.Property != Control.BackgroundProperty) { return; }
                callbacks++;
                Assert.AreSame(Navy, buttons[^1].Background);
            };
        }
        Styling.SetTheme(panel, new(ResourceDictionary.Empty, Sheet(typeof(Button),
            StyleSetter.Value(Control.BackgroundProperty, Navy))));
        Assert.AreEqual(buttons.Length, callbacks);
    }

    [TestMethod]
    public void TemplateReplacementPreservesContentFocusAndState()
    {
        var text = new TextBlock { Text = "Toggle" };
        var toggle = new ToggleButton { Content = text, IsChecked = true };
        using var scene = new ControlScene(toggle);
        Assert.IsTrue(toggle.TryFocus());
        var first = new ControlTemplate(_ => new FlatAppearance());
        var second = new ControlTemplate(_ => new FlatAppearance());
        toggle.Template = first;
        toggle.Template = second;
        scene.Publish();
        Assert.AreSame(text, toggle.Content);
        Assert.IsTrue(toggle.IsChecked);
        Assert.AreSame(toggle, scene.Input.FocusedVisual);
        Assert.AreEqual("Toggle", toggle.GetAccessibility().Name);
        const StyleStates expected = StyleStates.Checked | StyleStates.Focused;
        Assert.AreEqual(expected, toggle.GetAccessibility().States & expected);
        toggle.RequestActivation();
        Assert.IsFalse(toggle.IsChecked);
    }

    [TestMethod]
    public void ReusedAppearanceAndStructuralMutationInFactoryAreRejected()
    {
        var first = new Button();
        var second = new Button();
        var appearance = new FlatAppearance();
        var template = new ControlTemplate(_ => appearance);
        first.Template = template;
        Assert.ThrowsExactly<InvalidOperationException>(() => second.Template = template);
        Assert.IsNull(second.Template);
        Assert.ThrowsExactly<InvalidOperationException>(() => second.Template = new(control =>
        {
            ((Button)control).Content = new TextBlock();
            return new FlatAppearance();
        }));
        Assert.IsNull(second.Content);
        Assert.IsNull(second.Template);
    }

    [TestMethod]
    public void FrameworkPresenterProtectsContentAndRejectsReuse()
    {
        var content = new TextBlock();
        var first = new Button { Content = content };
        var second = new Button();
        Visual presenter = first.Children[0];
        Assert.ThrowsExactly<InvalidOperationException>(() => first.RemoveChild(presenter));
        Assert.ThrowsExactly<InvalidOperationException>(() => presenter.RemoveChild(content));
        Assert.ThrowsExactly<InvalidOperationException>(() => content.Reparent(new OverlayPanel(), 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => second.Content = content);
        first.Content = null;
        Assert.IsNull(content.Parent);
        second.Content = content;
        Assert.AreSame(content, second.Content);
    }

    [TestMethod]
    public void PointerKeyboardAndCommandsActivateOnce()
    {
        var button = new Button();
        var command = new TestCommand();
        button.Command = command;
        int activated = 0;
        button.AddHandler(ButtonBase.ActivatedEvent, (_, _) => activated++);
        using var scene = new ControlScene(button);
        scene.Press(10, 10);
        Assert.IsTrue(button.IsPressed);
        Assert.IsTrue(button.IsPointerOver);
        scene.Release(10, 10);
        Assert.IsFalse(button.IsPressed);
        Assert.AreEqual(1, activated);
        scene.Key(Key.Space);
        scene.Key(Key.Space, repeat: true);
        scene.Key(Key.Space, pressed: false);
        scene.Key(Key.Enter);
        scene.Key(Key.Enter, repeat: true);
        Assert.AreEqual(3, activated);
        Assert.AreEqual(3, command.Runs);
    }

    [TestMethod]
    public void DisabledTopHitCancelsInteractionAndBlocksButtonsBehind()
    {
        var panel = new OverlayPanel();
        var behind = new Button();
        var front = new Button { Content = new TextBlock() };
        panel.AddChild(behind);
        panel.AddChild(front);
        using var scene = new ControlScene(panel);
        int count = 0;
        behind.AddHandler(ButtonBase.ActivatedEvent, (_, _) => count++);
        front.AddHandler(ButtonBase.ActivatedEvent, (_, _) => count++);
        scene.Press(20, 20);
        Assert.AreSame(front, scene.Input.GetPointerState(InputFixture.Mouse)?.Captured);
        front.IsEnabled = false;
        Assert.IsFalse(front.Content!.IsEffectivelyEnabled);
        Assert.IsFalse(front.IsPressed);
        Assert.IsNull(scene.Input.FocusedVisual);
        Assert.IsNull(scene.Input.GetPointerState(InputFixture.Mouse)?.Captured);
        scene.Release(20, 20);
        scene.Press(20, 20);
        scene.Release(20, 20);
        Assert.AreEqual(0, count);
        Assert.IsNotNull(scene.Snapshot.HitTest(new(20, 20)));
    }

    [TestMethod]
    public void ActivationRechecksCommandAndCleanupSurvivesExceptions()
    {
        var button = new Button();
        var command = new TestCommand();
        button.Command = command;
        using var scene = new ControlScene(button);
        EventHandler<ActivatingEventArgs> veto = (_, _) => command.SetAvailable(false);
        button.AddHandler(ButtonBase.ActivatingEvent, veto);
        scene.Press(10, 10);
        scene.Release(10, 10);
        Assert.AreEqual(0, command.Runs);
        Assert.IsFalse(button.IsPressed);
        button.RemoveHandler(ButtonBase.ActivatingEvent, veto);
        command.SetAvailable(true);
        command.Throw = true;
        scene.Press(10, 10);
        Assert.ThrowsExactly<InvalidOperationException>(() => scene.Release(10, 10));
        Assert.AreEqual(1, command.Runs);
        Assert.IsFalse(button.IsPressed);
        Assert.IsNull(scene.Input.GetPointerState(InputFixture.Mouse)?.Captured);
    }

    [TestMethod]
    public void RadioGroupCommitsBothMembersBeforeNotification()
    {
        var group = new RadioGroup();
        var first = new RadioButton { Group = group };
        var second = new RadioButton { Group = group };
        first.RequestActivation();
        Assert.IsTrue(first.IsChecked);
        first.CheckedChanged += (_, _) =>
        {
            Assert.IsTrue(second.IsChecked);
            Assert.AreSame(second, group.SelectedButton);
        };
        second.RequestActivation();
        Assert.IsFalse(first.IsChecked);
        Assert.IsTrue(second.IsChecked);
        group.ClearSelection();
        Assert.IsFalse(second.IsChecked);
    }

    [TestMethod]
    public void GraphemeEditingAndHistoryRestoreTextAndSelection()
    {
        var editor = new TextBox { Text = "x\u0301😀B" };
        using var scene = new ControlScene(editor);
        Assert.IsTrue(editor.TryFocus());
        editor.Select(4, 4);
        scene.Key(Key.Backspace);
        Assert.AreEqual("x\u0301B", editor.Text);
        Assert.AreEqual(2, editor.Selection.Caret.Utf16Index);
        Assert.IsTrue(editor.Undo());
        Assert.AreEqual("x\u0301😀B", editor.Text);
        Assert.AreEqual(4, editor.Selection.Caret.Utf16Index);
        Assert.IsTrue(editor.Redo());
        Assert.AreEqual("x\u0301B", editor.Text);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => editor.Select(1, 1));
        editor.Text = "next";
        Assert.IsFalse(editor.CanUndo);
    }

    [TestMethod]
    public void TextEditorClipboardFailureAndReentryPreserveDocument()
    {
        var clipboard = new FakeClipboard { CanWrite = false };
        var editor = new TextBox { Clipboard = clipboard, Text = "original" };
        editor.SelectAll();
        Assert.IsFalse(editor.Cut());
        Assert.AreEqual("original", editor.Text);
        clipboard.CanWrite = true;
        Assert.IsTrue(editor.Cut());
        Assert.AreEqual("original", clipboard.Text);
        Assert.AreEqual("", editor.Text);
        Assert.IsTrue(editor.Undo());
        clipboard.OnRead = () => editor.Text = "replacement";
        Assert.IsFalse(editor.Paste());
        Assert.AreEqual("replacement", editor.Text);
        editor.IsReadOnly = true;
        editor.SelectAll();
        Assert.IsTrue(editor.Copy());
        Assert.IsFalse(editor.Paste());
        Assert.IsFalse(editor.Cut());
    }

    [TestMethod]
    public void MultilineInputAndReentrantNotificationsKeepEditStateCoherent()
    {
        var editor = new TextBox { IsMultiline = true, Text = "before" };
        using var scene = new ControlScene(editor);
        editor.TextChanged += (_, e) =>
        {
            if (e.NewValue == "\na") { editor.Text = "observer"; }
        };
        Assert.IsTrue(editor.TryFocus());
        editor.SelectAll();
        scene.Key(Key.Enter);
        scene.Text("a");
        Assert.AreEqual("observer", editor.Text);
        Assert.IsFalse(editor.CanUndo);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => editor.Text = "\uD800");
        editor.Clipboard = new FakeClipboard { Text = "one\r\ntwo" };
        editor.SelectAll();
        Assert.IsTrue(editor.Paste());
        Assert.AreEqual("one\ntwo", editor.Text);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => editor.IsMultiline = false);
        Assert.IsTrue(editor.IsMultiline);
    }

    [TestMethod]
    public void CaretMapDistinguishesBidiOrderLigaturesAndLineBreaks()
    {
        ControlTextServices text = TestText();
        TextLayout layout = text.Engine.Layout("abc אבג ffi\nlast", text.Fonts, text.DefaultFormat);
        TextCaretMap map = layout.CreateCaretMap();
        Assert.AreEqual(2, layout.Lines.Count);
        Assert.IsTrue(layout.Lines[0].Runs.Any(run => (run.BidiLevel & 1) != 0));
        Assert.IsTrue(map.GetCaretBounds(new(4)).X > map.GetCaretBounds(new(5)).X);
        Assert.AreNotEqual(map.GetCaretBounds(new(8)).X, map.GetCaretBounds(new(9)).X);
        Assert.IsGreaterThanOrEqualTo(2, map.GetSelectionBounds(new(2, 3)).Count);
        TextCaret next = map.MoveVertical(new(1), 1, map.GetCaretBounds(new(1)).X);
        Assert.IsGreaterThanOrEqualTo(12, next.Utf16Index);
    }

    [TestMethod]
    public void PointerRejectsStalePresentedEditorTextUntilNextFrame()
    {
        var editor = new TextBox { Text = "editable text", TextServices = TestText(), Foreground = Navy };
        using var scene = new ControlScene(editor);
        editor.Text = "replacement";
        editor.SelectAll();
        scene.Press(5, 5);
        scene.Release(5, 5);
        Assert.AreEqual("replacement".Length, editor.Selection.Range.Length);
        scene.Publish();
        scene.Press(5, 5);
        scene.Release(5, 5);
        Assert.AreEqual(0, editor.Selection.Range.Length);
    }

    [TestMethod]
    public void NumericRangeEditsAreAtomicAndBinary64()
    {
        var slider = new Slider { Value = 99.999999999998 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => slider.Maximum = 2);
        Assert.AreEqual(100, slider.Maximum);
        slider.ValueChanged += (_, e) =>
        {
            Assert.AreEqual(1.125, slider.Minimum);
            Assert.AreEqual(2.25, slider.Maximum);
            Assert.AreEqual(2.25, e.NewValue);
        };
        slider.SetRange(1.125, 2.25);
        Assert.AreEqual(2.25, slider.Value);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => slider.SetRange(-double.MaxValue, double.MaxValue));
        var extreme = new Slider();
        extreme.SetRange(double.MaxValue / 2, double.MaxValue);
        extreme.Value = double.MaxValue;
        Assert.AreEqual(double.MaxValue, extreme.Value);
    }

    [TestMethod]
    public void SliderEscapeRestoresPreviewButAuthoredValuesSupersedeIt()
    {
        var slider = new Slider { Value = 25, Step = 5, SnapToStep = true };
        using var scene = new ControlScene(slider);
        scene.Press(130, 30);
        Assert.AreNotEqual(25d, slider.Value);
        Assert.AreEqual(0d, slider.Value % 5);
        scene.Key(Key.Escape);
        Assert.AreEqual(25d, slider.Value);
        scene.Release(130, 30);
        scene.Publish();
        scene.Press(120, 30);
        slider.Value = 41.25;
        scene.Key(Key.Escape);
        Assert.AreEqual(41.25, slider.Value);
    }

    [TestMethod]
    public void NumericEditorKeepsUncommittedInputSeparate()
    {
        var numeric = new NumericUpDown { Value = 12.5 };
        using var scene = new ControlScene(numeric);
        Assert.IsTrue(numeric.TryFocus());
        scene.Key(Key.A, modifiers: KeyModifiers.Control);
        scene.Text("-");
        Assert.AreEqual(NumericInputStatus.Incomplete, numeric.InputStatus);
        Assert.AreEqual(12.5, numeric.Value);
        Assert.IsFalse(numeric.CommitEdit());
        scene.Key(Key.Escape);
        Assert.AreEqual(NumericInputStatus.Valid, numeric.InputStatus);
        scene.Key(Key.A, modifiers: KeyModifiers.Control);
        scene.Text("88.0625");
        scene.Key(Key.Enter);
        Assert.AreEqual(88.0625, numeric.Value);
    }

    [TestMethod]
    public void UntouchedNumericEditorPreservesEveryStoredBitAcrossFormattingAndFocus()
    {
        foreach (double original in new[] { 12.5, BitConverter.Int64BitsToDouble(long.MinValue), double.Epsilon, double.MaxValue, double.MinValue })
        {
            var numeric = new NumericUpDown { SnapToStep = true };
            numeric.SetRange(Math.Min(0, original), original < 0 ? 0 : double.MaxValue);
            // Use a fresh local assignment for signed zero, since +0 equals -0 as a range value.
            numeric.ClearLocalValue(RangeControl.ValueProperty);
            numeric.Value = original;
            int changes = 0;
            numeric.ValueChanged += (_, _) => changes++;
            using var scene = new ControlScene(numeric);
            Assert.IsTrue(numeric.TryFocus());
            foreach (string format in new[] { "F0", "e2", "G3", "R" })
            {
                numeric.DisplayFormat = format;
                Assert.IsTrue(numeric.CommitEdit());
            }
            Assert.IsTrue(scene.Input.TryFocus(null));
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(original), BitConverter.DoubleToInt64Bits(numeric.Value));
            Assert.AreEqual(0, changes);
        }
    }

    [TestMethod]
    public void NumericDraftUsesLocaleAndFineAdjustmentRespectsInspectorScrolling()
    {
        var numeric = new NumericUpDown { CultureName = "de-DE", DisplayFormat = "E2", Value = 12.5,
            SnapToStep = true, FineStep = 0.125, Height = 25, IsWheelAdjustmentEnabled = true };
        var form = new StackPanel();
        form.AddChild(numeric);
        form.AddChild(new Border { Height = 210 });
        var scroll = new ScrollViewer { Content = form, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        using var scene = new ControlScene(scroll);
        scene.Wheel(15, 10, -1);
        scene.Publish();
        Assert.IsGreaterThan(0d, scroll.Metrics.Offset.Y);
        Assert.AreEqual(12.5, numeric.Value);
        Assert.IsTrue(scroll.ScrollTo(0, 0));
        scene.Publish();
        Assert.IsTrue(numeric.TryFocus());
        scene.Key(Key.Up, modifiers: KeyModifiers.Shift);
        Assert.AreEqual(12.625, numeric.Value);
        scene.Wheel(15, 10, 1);
        Assert.AreEqual(14d, numeric.Value);
        scene.Key(Key.A, modifiers: KeyModifiers.Control);
        scene.Text("1,75e1");
        Assert.AreEqual(NumericInputStatus.Valid, numeric.InputStatus);
        Assert.IsTrue(numeric.CommitEdit());
        Assert.AreEqual(18d, numeric.Value);
        scene.Key(Key.A, modifiers: KeyModifiers.Control);
        scene.Text("falsch");
        Assert.IsFalse(numeric.CommitEdit());
        Assert.AreEqual(NumericInputStatus.Invalid, numeric.InputStatus);
        Assert.AreEqual(18d, numeric.Value);
        Assert.IsTrue(scene.Input.TryFocus(null));
        Assert.AreEqual(NumericInputStatus.Valid, numeric.InputStatus);
    }

    [TestMethod]
    public void ScrollViewerClampsOffsetsAndPublishesMetricsWithBars()
    {
        var target = new TextBlock { Width = 290, Height = 190 };
        var viewer = new ScrollViewer { Content = target };
        using var scene = new ControlScene(viewer);
        Assert.AreEqual(new Size2D(166, 86), viewer.Metrics.Viewport);
        Assert.IsTrue(viewer.ScrollTo(900, 900));
        scene.Publish();
        Assert.AreEqual(new Vector2D(124, 104), viewer.Metrics.Offset);
        var bar = viewer.Children.OfType<ScrollBar>().Single(candidate => candidate.Orientation == Orientation.Vertical);
        Assert.AreEqual(104, bar.Value);
        Assert.AreEqual(86, bar.ViewportSize);
        var hit = scene.Snapshot.HitTest(new(165, 85));
        Assert.AreSame(target, hit?.Visual);
        Assert.AreNotSame(target, scene.Snapshot.HitTest(new(170, 90))?.Visual);
    }

    [TestMethod]
    public void SelectionReplacementClearsInspectorsAndListKeyboardScrolls()
    {
        var list = new ListBox { Items = [new("A"), new("A"), new("C"), new("D"), new("E"), new("F")] };
        using var scene = new ControlScene(list);
        Assert.IsTrue(list.TryFocus());
        scene.Key(Key.End);
        scene.Publish();
        Assert.AreEqual(5, list.SelectedIndex);
        Assert.AreEqual("F", list.SelectedItem?.Text);
        Assert.IsGreaterThan(0d, list.VerticalOffset);
        list.Items = [new("New")];
        Assert.AreEqual(-1, list.SelectedIndex);
        Assert.IsNull(list.SelectedItem);
        Assert.IsFalse(list.IsSelected);
    }

    [TestMethod]
    public void ComboPreviewDismissalAndOutsideClickPreserveFocusAndSuppressClickThrough()
    {
        var combo = new ComboBox { Items = [new("First"), new("Second")], SelectedIndex = 0, Width = 80, Height = 20 };
        var button = new Button { Width = 35, Height = 20 };
        var content = new Canvas();
        Canvas.SetTop(combo, 12);
        Canvas.SetLeft(combo, 22);
        Canvas.SetLeft(button, 120);
        content.AddChild(combo);
        content.AddChild(button);
        using var scene = new ControlScene(content);
        int clicks = 0;
        button.AddHandler(ButtonBase.ActivatedEvent, (_, _) => clicks++);
        Assert.IsTrue(combo.TryFocus());
        Assert.IsTrue(combo.TryOpenDropDown());
        scene.Publish();
        Assert.AreSame(combo, scene.Input.FocusedVisual);
        scene.Key(Key.Down);
        scene.Key(Key.Escape);
        Assert.AreEqual(0, combo.SelectedIndex);
        Assert.IsFalse(combo.IsDropDownOpen);
        scene.Publish();
        Assert.IsTrue(combo.TryOpenDropDown());
        scene.Publish();
        scene.Press(125, 10);
        scene.Release(125, 10);
        Assert.AreEqual(0, clicks);
        Assert.IsFalse(combo.IsDropDownOpen);
        Assert.AreSame(combo, scene.Input.FocusedVisual);
        scene.Press(125, 10);
        scene.Release(125, 10);
        Assert.AreEqual(1, clicks);
    }

    [TestMethod]
    public void DropdownUsesTransformedAnchorAndClipsInTheCoherentFrame()
    {
        var combo = new ComboBox { Items = [new("One"), new("Two"), new("Three")], Width = 70, Height = 20,
            LocalTransform = Affine2D.CreateTranslation(16, 0) };
        var canvas = new Canvas { ClipToBounds = true };
        Canvas.SetTop(combo, 75);
        Canvas.SetLeft(combo, 20);
        canvas.AddChild(combo);
        using var scene = new ControlScene(canvas);
        Assert.IsTrue(combo.TryFocus());
        Assert.IsTrue(combo.TryOpenDropDown());
        scene.Publish();
        Visual layer = scene.Root.Children[^1];
        Visual popup = layer.Children.Single();
        Assert.IsTrue(scene.Snapshot.TryGetPlacement(popup, out VisualPlacement placement));
        Assert.AreEqual(36, placement.LocalToViewport.OffsetX);
        Assert.IsLessThanOrEqualTo(75d, placement.LocalToViewport.OffsetY + placement.LocalBounds.Height);
        combo.LocalTransform = Affine2D.CreateTranslation(300, 0);
        scene.Publish();
        Assert.IsFalse(combo.IsDropDownOpen);
        Assert.IsNull(popup.Parent);
    }

    [TestMethod]
    public void PopupReopenUsesAFreshVisualAndViewportLossDismissesIt()
    {
        var combo = new ComboBox { Items = [new("One"), new("Two")], Width = 70, Height = 25 };
        var panel = new Canvas();
        panel.AddChild(combo);
        using var scene = new ControlScene(panel);
        Assert.IsTrue(combo.TryFocus());
        Assert.IsTrue(combo.TryOpenDropDown());
        scene.Publish();
        Visual layer = scene.Root.Children[^1];
        Visual original = layer.Children.Single();
        bool reopened = false;
        combo.DropDownChanged += (_, e) =>
        {
            if (!e.NewValue && !reopened)
            {
                reopened = true;
                Assert.IsTrue(combo.TryOpenDropDown());
            }
        };
        Assert.IsTrue(combo.CloseDropDown());
        Assert.IsTrue(combo.IsDropDownOpen);
        Assert.IsNull(original.Parent);
        Assert.AreNotSame(original, layer.Children.Single());
        scene.Publish();
        scene.InvalidatePresentation(viewportChanged: true);
        Assert.IsFalse(combo.IsDropDownOpen);
        Assert.AreSame(combo, scene.Input.FocusedVisual);
        Assert.IsEmpty(layer.Children);
    }

    [TestMethod]
    public void DropdownCannotSelectFromAReplacedPresentedGeneration()
    {
        var combo = new ComboBox { Items = [new("One"), new("Two")], Width = 100, Height = 22 };
        var panel = new Canvas();
        panel.AddChild(combo);
        using var scene = new ControlScene(panel);
        Assert.IsTrue(combo.TryFocus());
        Assert.IsTrue(combo.TryOpenDropDown());
        scene.Publish();
        scene.Press(10, 31);
        combo.Items = [new("Replacement")];
        Assert.IsTrue(combo.TryOpenDropDown());
        scene.Release(10, 31);
        Assert.AreEqual(-1, combo.SelectedIndex);
        scene.Publish();
        scene.Press(10, 31);
        scene.Release(10, 31);
        Assert.AreEqual(0, combo.SelectedIndex);
    }

    [TestMethod]
    public void DisabledThemeStatePersistsAcrossPresentationRecovery()
    {
        var button = new Button { Content = new TextBlock { Text = "Hover" } };
        using var scene = new ControlScene(button);
        Styling.SetStyleSheet(scene.Root, new(
            new Style(new(typeof(Button), requiredStates: StyleStates.Hovered),
                StyleSetter.Value(Control.BackgroundProperty, Navy)),
            new Style(new(typeof(Button), requiredStates: StyleStates.Disabled),
                StyleSetter.Value(Control.BackgroundProperty, White))));
        scene.Move(14, 14);
        Assert.AreSame(Navy, button.Background);
        scene.InvalidatePresentation(viewportChanged: false);
        Assert.IsFalse(button.IsPointerOver);
        button.IsEnabled = false;
        scene.Publish();
        Assert.AreSame(White, button.Background);
        Assert.IsFalse(button.IsPointerOver);
        button.IsEnabled = true;
        scene.Publish();
        scene.Move(14, 14);
        Assert.AreSame(Navy, button.Background);
    }

    [TestMethod]
    public void AppearanceDrawingOrderAndCpuSurfaceCleanup()
    {
        var child = new DrawCell { Background = White };
        var button = new Button { Content = child, Template = new(_ => new LayeredAppearance()) };
        using var scene = new ControlScene(button);
        Assert.IsTrue(button.TryFocus());
        scene.Publish();
        DrawingCommand[] commands = scene.Snapshot.Commands.Commands.ToArray();
        DrawingBrush[] brushes = commands.OfType<DrawingCommand.Rectangle>().Select(command => command.Brush).ToArray();
        CollectionAssert.AreEqual(new DrawingBrush[] { Navy, Navy, White }, brushes);
        SkiaCpuRenderer.Surface surface = new SkiaCpuRenderer().CreateSurface(180, 100);
        try
        {
            surface.Draw(new(scene.Snapshot.Commands, new(0, 0, 0)), new(180, 100, 180, 100, 1));
            Assert.AreEqual(255, surface.GetPixels()[3]);
            Assert.IsTrue(surface.GetPixels().Length >= 180 * 100 * 4);
        }
        finally { surface.Dispose(); }
        Assert.ThrowsExactly<ObjectDisposedException>(() => surface.GetPixels());
    }

    [TestMethod]
    public void TextViewportClipsSelectionAndScrollsCaretInBothAxes()
    {
        var editor = new TextBox { Height = 34, Width = 80, TextServices = TestText(),
            IsMultiline = true, Foreground = Navy, SelectionBrush = White, CaretBrush = Navy,
            Text = "first\nsecond\nthird line with a long segment beyond the viewport" };
        using var scene = new ControlScene(editor);
        Assert.IsTrue(editor.TryFocus());
        editor.SelectAll();
        scene.Publish();
        Assert.IsGreaterThan(0d, editor.HorizontalOffset);
        Assert.IsGreaterThan(0d, editor.VerticalOffset);
        Assert.IsTrue(scene.Snapshot.Commands.Commands.ToArray().Any(command =>
            command is DrawingCommand.ClipRectangle { Bounds.Width: 80, Bounds.Height: 34 }));
        Assert.IsTrue(editor.ScrollTo(0, 0));
        scene.Publish();
        Assert.AreEqual(0d, editor.HorizontalOffset);
        Assert.AreEqual(0d, editor.VerticalOffset);
    }

    [TestMethod]
    public void NestedWheelReachesOuterViewerAtInnerBoundary()
    {
        var inner = new ScrollViewer { Width = 110, Height = 50, Content = new TextBlock { Height = 80 } };
        var stack = new StackPanel();
        stack.AddChild(inner);
        stack.AddChild(new TextBlock { Height = 140 });
        var outer = new ScrollViewer { Content = stack };
        using var scene = new ControlScene(outer);
        scene.Wheel(20, 20, -1);
        scene.Publish();
        Assert.IsGreaterThan(0d, inner.Metrics.Offset.Y);
        Assert.AreEqual(0d, outer.Metrics.Offset.Y);
        scene.Wheel(20, 20, -1);
        scene.Publish();
        Assert.IsGreaterThan(0d, outer.Metrics.Offset.Y);
    }

    [TestMethod]
    public void SliderSmallStepsAndFixedRangeStayFinite()
    {
        var slider = new Slider { Step = double.Epsilon, SnapToStep = true };
        slider.SetRange(1e200, 2e200);
        double initial = slider.Value;
        using var scene = new ControlScene(slider);
        Assert.IsTrue(slider.TryFocus());
        scene.Key(Key.Right);
        Assert.AreEqual(initial, slider.Value);
        scene.Key(Key.End);
        Assert.AreEqual(2e200, slider.Value);
        slider.SetRange(4, 4);
        scene.Publish();
        scene.Press(60, 12);
        scene.Key(Key.Left);
        Assert.AreEqual(4, slider.Value);
        Assert.IsNull(scene.Input.GetPointerState(InputFixture.Mouse)?.Captured);
    }

    private static StyleSheet Sheet(Type target, params StyleSetter[] setters) => new(new Style(new(target), setters));

    private static ControlTextServices TestText()
    {
        AssetServices assets = SkiaAssetServices.Create();
        FontFace Load(string name)
        {
            using Stream stream = typeof(ControlTests).Assembly.GetManifestResourceStream($"ProjectPD.Fonts.{name}.ttf")!;
            return assets.Fonts.Load(stream);
        }
        FontFace primary = Load("NotoSans-Regular");
        FontFace hebrew = Load("NotoSansHebrew-Regular");
        return new(assets.Text, assets.CreateFontCollection([primary, hebrew]), new(new(primary, 16), [hebrew.Family]));
    }

    private sealed class FlatAppearance : ControlAppearance;

    private sealed class LayeredAppearance : ControlAppearance
    {
        public override Thickness GetContentInsets(Control owner) => new(2);
        public override void DrawBackground(DrawingContext context, Control owner, Rect2D bounds, Rect2D contentBounds) =>
            context.FillRectangle(bounds, Navy);
        public override void DrawForeground(DrawingContext context, Control owner, Rect2D bounds, Rect2D contentBounds)
        {
            if (owner.IsFocused) { context.StrokeRectangle(bounds, Navy, new(1)); }
        }
    }

    private sealed class DrawCell : Control;

    private sealed class TestCommand : IControlCommand
    {
        internal int Runs;
        internal bool Throw;
        private bool _available = true;
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => _available;
        public void Execute(object? parameter)
        {
            Runs++;
            if (Throw) { throw new InvalidOperationException("command error"); }
        }
        internal void SetAvailable(bool value)
        {
            _available = value;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class FakeClipboard : ITextClipboard
    {
        internal bool CanWrite = true;
        internal string? Text;
        internal Action? OnRead;
        public bool TryReadText([NotNullWhen(true)] out string? text)
        {
            text = Text;
            OnRead?.Invoke();
            return text is not null;
        }
        public bool TryWriteText(string text)
        {
            if (CanWrite) { Text = text; }
            return CanWrite;
        }
    }

    private sealed class ControlScene : IDisposable
    {
        private readonly InputFixture.TestPeer _peer = new();
        internal readonly ControlRoot Root;
        internal readonly VisualTree Tree;
        internal readonly InputManager Input;
        internal VisualSnapshot Snapshot => Input.PresentedSnapshot!;

        internal ControlScene(LayoutElement content)
        {
            Root = new() { Content = content };
            Tree = new(new RetainedVisualTests.TestDispatcher()) { Root = Root };
            Input = new(Tree);
            Input.Bind(_peer);
            Input.SetKeyboardActive(_peer, true);
            Publish();
        }

        internal void Publish() => Input.SetPresented(_peer, Tree.Update(new(180, 100)));
        internal void Press(double x, double y) => Pointer(PointerPacketKind.Press, x, y, PointerButtons.Primary);
        internal void Release(double x, double y) => Pointer(PointerPacketKind.Release, x, y, PointerButtons.None);
        internal void Move(double x, double y) => Input.ReceivePointer(_peer, new(new(InputFixture.Mouse,
            PointerDeviceKind.Mouse, x, y, PointerButtons.None, KeyModifiers.None, true), PointerPacketKind.Move));
        internal void Wheel(double x, double y, double detents) => Input.ReceivePointer(_peer,
            new(new(InputFixture.Mouse, PointerDeviceKind.Mouse, x, y, PointerButtons.None,
                KeyModifiers.None, true), PointerPacketKind.Wheel, WheelDeltaY: detents));
        internal void InvalidatePresentation(bool viewportChanged) => Input.InvalidatePresentation(_peer, viewportChanged);
        internal void Text(string text) => Input.ReceiveText(_peer, text, 1);
        internal void Key(Key key, bool pressed = true, bool repeat = false, KeyModifiers modifiers = KeyModifiers.None) =>
            Input.ReceiveKey(_peer, new(key, key, modifiers, 1, repeat), pressed);

        private void Pointer(PointerPacketKind kind, double x, double y, PointerButtons buttons) =>
            Input.ReceivePointer(_peer, new(new(InputFixture.Mouse, PointerDeviceKind.Mouse,
                x, y, buttons, KeyModifiers.None, true), kind, PointerButton.Primary));

        public void Dispose()
        {
            Input.Dispose();
            Tree.Dispose();
        }
    }
}
