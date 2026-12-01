using PD.Core;
using PD.Geometry;

namespace PD.Layout;

public enum DockSide { Left, Top, Right, Bottom }

public sealed class DockPanel : LayoutElement
{
    public static readonly Property<bool> LastChildFillProperty =
        Property<bool>.Register<DockPanel>(nameof(LastChildFill), new(true, PropertyEffects.Measure));
    public static readonly Property<DockSide> DockProperty = Property<DockSide>.RegisterAttached<DockPanel, LayoutElement>(
        "Dock", new(DockSide.Left, PropertyEffects.Measure, Enum.IsDefined));

    public bool LastChildFill { get => GetValue(LastChildFillProperty); set => SetValue(LastChildFillProperty, value); }
    public static DockSide GetDock(LayoutElement child) =>
        (child ?? throw new ArgumentNullException(nameof(child))).GetValue(DockProperty);
    public static void SetDock(LayoutElement child, DockSide value) =>
        (child ?? throw new ArgumentNullException(nameof(child))).SetValue(DockProperty, value);

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        LayoutElement[] children = ActiveChildren();
        double usedX = 0, usedY = 0, width = 0, height = 0;
        for (int index = 0; index < children.Length; index++)
        {
            LayoutElement child = children[index];
            Size2D desired = MeasureChild(child,
                new(LayoutMath.Remaining(available.Width, usedX), LayoutMath.Remaining(available.Height, usedY)));
            width = Math.Max(width, LayoutMath.Add(usedX, desired.Width));
            height = Math.Max(height, LayoutMath.Add(usedY, desired.Height));
            if (LastChildFill && index == children.Length - 1) { break; }
            if (GetDock(child) is DockSide.Left or DockSide.Right) { usedX = LayoutMath.Add(usedX, desired.Width); }
            else { usedY = LayoutMath.Add(usedY, desired.Height); }
        }
        return new(width, height);
    }

    protected override void ArrangeOverride(Rect2D content)
    {
        LayoutElement[] children = ActiveChildren();
        for (int index = 0; index < children.Length; index++)
        {
            LayoutElement child = children[index];
            if (LastChildFill && index == children.Length - 1)
            {
                ArrangeChild(child, content);
                break;
            }
            Size2D desired = GetChildDesiredSize(child);
            double width = Math.Min(desired.Width, content.Width), height = Math.Min(desired.Height, content.Height);
            double remX = content.Width - width, remY = content.Height - height;
            Rect2D slot;
            switch (GetDock(child))
            {
                case DockSide.Left:
                    slot = new(content.X, content.Y, width, content.Height);
                    content = new(content.X + width, content.Y, remX, content.Height);
                    break;
                case DockSide.Right:
                    slot = new(content.X + remX, content.Y, width, content.Height);
                    content = new(content.X, content.Y, remX, content.Height);
                    break;
                case DockSide.Top:
                    slot = new(content.X, content.Y, content.Width, height);
                    content = new(content.X, content.Y + height, content.Width, remY);
                    break;
                default:
                    slot = new(content.X, content.Y + remY, content.Width, height);
                    content = new(content.X, content.Y, content.Width, remY);
                    break;
            }
            ArrangeChild(child, slot);
        }
    }

    private LayoutElement[] ActiveChildren() => ChildNodes.OfType<LayoutElement>()
        .Where(child => child.Visibility != Visibility.Collapsed).ToArray();
}

