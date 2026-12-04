using PD.Rendering;

namespace PD.Designer;

internal sealed record DesignerAdornments
{
    internal DrawingBrush SelectionOutline { get; init; } = new SolidBrush(new(29, 95, 170));
    internal DrawingBrush HandleFill { get; init; } = new SolidBrush(new(252, 252, 253));
    internal DrawingBrush HandleOutline { get; init; } = new SolidBrush(new(29, 95, 170));
    internal DrawingBrush Marquee { get; init; } = new SolidBrush(new(29, 95, 170, 32));
    internal DrawingBrush DropRegion { get; init; } = new SolidBrush(new(80, 115, 145));
    internal DrawingBrush InsertionPreview { get; init; } = new SolidBrush(new(16, 131, 117));
    internal DrawingBrush AlignmentGuide { get; init; } = new SolidBrush(new(16, 131, 117));
    internal DrawingBrush LayoutOverlay { get; init; } = new SolidBrush(new(16, 131, 117));
    internal DrawingBrush RulerBackground { get; init; } = new SolidBrush(new(221, 228, 234));
    internal DrawingBrush RulerTick { get; init; } = new SolidBrush(new(57, 74, 91));
    internal DrawingBrush RulerText { get; init; } = new SolidBrush(new(29, 95, 170));
    internal DrawingBrush HintBackground { get; init; } = new SolidBrush(new(239, 246, 250, 220));
    internal DrawingBrush HintText { get; init; } = new SolidBrush(new(65, 86, 107));
}
