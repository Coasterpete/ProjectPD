using System.Collections.Immutable;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Vector;
using PD.Themes;

namespace PD.Controls;

public enum AppearanceSlot { Background, Foreground, Focus }
public enum AppearanceTarget { ControlBounds, ContentBounds }
public enum AppearanceScale { Fixed, Proportional, Stretch }

public sealed record AppearanceLayer(
    AppearanceSlot Slot, VectorAsset Artwork, AppearanceTarget Target, AppearanceScale Scale,
    LayoutAlignment HorizontalAnchor, LayoutAlignment VerticalAnchor, bool ClipToTarget = true);

public sealed record AppearanceVariant(
    StyleStates Required, StyleStates Excluded, ImmutableArray<AppearanceLayer> Layers);

public sealed record ControlAppearanceDefinition(
    Thickness ContentInsets, ImmutableArray<AppearanceVariant> Variants,
    bool ReplaceDefaultBackground = true, bool ReplaceDefaultFocus = false);

internal sealed class DeclarativeAppearance(ControlAppearanceDefinition definition) : ControlAppearance
{
    internal ControlAppearanceDefinition Definition => definition;

    public override Thickness GetContentInsets(Control owner) => definition.ContentInsets;

    internal static void Validate(ControlAppearanceDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Variants.IsDefault) { throw new ArgumentException("Initialize appearance variants.", nameof(definition)); }
        const StyleStates states = StyleStates.Disabled | StyleStates.Hovered | StyleStates.Pressed |
            StyleStates.Focused | StyleStates.Selected | StyleStates.Checked | StyleStates.ReadOnly |
            StyleStates.Expanded | StyleStates.CommandUnavailable;
        foreach (var variant in definition.Variants)
        {
            if (variant is null || ((variant.Required | variant.Excluded) & ~states) != 0 ||
                (variant.Required & variant.Excluded) != 0 || variant.Layers.IsDefault)
            {
                throw new ArgumentException("An appearance variant needs valid, noncontradictory state flags and layers.", nameof(definition));
            }
            foreach (var layer in variant.Layers)
            {
                if (layer is null || layer.Artwork is null || !Enum.IsDefined(layer.Slot) ||
                    !Enum.IsDefined(layer.Target) || !Enum.IsDefined(layer.Scale) ||
                    !IsAnchor(layer.HorizontalAnchor) || !IsAnchor(layer.VerticalAnchor))
                {
                    throw new ArgumentException("Invalid artwork, bounds, scale, or anchor in an appearance layer.", nameof(definition));
                }
            }
        }
    }

    internal AppearanceVariant? Select(StyleStates states)
    {
        for (int index = definition.Variants.Length - 1; index >= 0; index--)
        {
            var variant = definition.Variants[index];
            if ((states & variant.Required) == variant.Required && (states & variant.Excluded) == 0) { return variant; }
        }
        return null;
    }

    internal static void Draw(DrawingContext context, AppearanceVariant? variant, AppearanceSlot slot,
        Rect2D bounds, Rect2D content)
    {
        if (variant is null) { return; }
        foreach (var layer in variant.Layers)
        {
            if (layer.Slot != slot) { continue; }
            var (target, destination) = GetPlacement(layer, bounds, content);
            if (target.Width == 0 || target.Height == 0) { continue; }
            if (layer.ClipToTarget) { context.PushClip(target); }
            context.DrawVectorAsset(layer.Artwork, destination, VectorFit.Stretch);
            if (layer.ClipToTarget) { context.Pop(); }
        }
    }

    internal static (Rect2D Target, Rect2D Destination) GetPlacement(AppearanceLayer layer, Rect2D bounds, Rect2D content)
    {
        Rect2D target = layer.Target == AppearanceTarget.ControlBounds ? bounds : content;
        if (target.Width == 0 || target.Height == 0) { return (target, target); }
        Rect2D viewport = layer.Artwork.Viewport;
        double scale = layer.Scale == AppearanceScale.Proportional
            ? Math.Min(target.Width / viewport.Width, target.Height / viewport.Height) : 1;
        double width = layer.Scale == AppearanceScale.Stretch ? target.Width : viewport.Width * scale;
        double height = layer.Scale == AppearanceScale.Stretch ? target.Height : viewport.Height * scale;
        return (target, new(target.X + Anchor(target.Width - width, layer.HorizontalAnchor),
            target.Y + Anchor(target.Height - height, layer.VerticalAnchor), width, height));
    }

    private static bool IsAnchor(LayoutAlignment alignment) =>
        alignment is LayoutAlignment.Start or LayoutAlignment.Center or LayoutAlignment.End;

    private static double Anchor(double space, LayoutAlignment alignment) => alignment switch
    {
        LayoutAlignment.Center => space / 2,
        LayoutAlignment.End => space,
        _ => 0
    };
}
