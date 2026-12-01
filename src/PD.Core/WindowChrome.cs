using PD.Platform;

namespace PD.Core;

public static class WindowChrome
{
    private sealed class ChromeProperties : PropertyObject;
    public static readonly Property<WindowChromeHitRole> HitRoleProperty =
        Property<WindowChromeHitRole>.RegisterAttached<ChromeProperties, Visual>("WindowChromeHitRole",
            new(WindowChromeHitRole.Default, PropertyEffects.HitTest, Enum.IsDefined));

    public static WindowChromeHitRole GetHitRole(Visual visual) => visual.GetValue(HitRoleProperty);
    public static void SetHitRole(Visual visual, WindowChromeHitRole value) => visual.SetValue(HitRoleProperty, value);
}
