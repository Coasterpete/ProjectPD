namespace PD.Controls;

public sealed class WindowTitleBar : ContentControl
{
    public WindowTitleBar() { }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.TitleBar;
}
