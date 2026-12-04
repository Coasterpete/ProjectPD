using PD.Controls;
using PD.Core;
using PD.Input;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private Control? _activePlot;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> _configuredPlots = new();

    private void ConfigurePlot(Control control)
    {
        if (_configuredPlots.TryGetValue(control, out _)) { return; }
        _configuredPlots.Add(control, new object());
        var pointSnap = Enum.Parse<PlotPointSnap>(_preferences.GraphSnap);
        var navigation = new PlotNavigationOptions(true, _preferences.PlotWheelStep, _preferences.InvertPlotWheel,
            _preferences.FramePadding, pointSnap, _preferences.GraphSnapX, _preferences.GraphSnapY, _preferences.NudgeLarge);
        if (control is GraphEditor graph) { graph.Navigation = navigation; }
        if (control is TimelineEditor timeline) { timeline.Navigation = navigation; }
        control.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (args.Handled || args.Input.IsRepeat) { return; }
            foreach (string id in new[] { "plot.frameAll", "plot.frameSelection" })
            {
                if (!_keymap.Matches(id, DesignerCommandContext.Plot, args.Input)) { continue; }
                _activePlot = control;
                try { _commandRegistry[id].Command.Execute(null); }
                finally { _activePlot = null; }
                args.Handled = true;
                return;
            }
        }, RoutingPhase.Bubble);
    }

    private static bool FramePlot(Control? control, bool selection) => control switch
    {
        GraphEditor graph => graph.Frame(selection),
        TimelineEditor timeline => timeline.Frame(selection),
        _ => false
    };
}
