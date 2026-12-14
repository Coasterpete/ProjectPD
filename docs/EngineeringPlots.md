# Engineering plots

Use GraphEditor for authored curves and analytical scalar functions. Use `PD.Controls.TelemetryPlot` in C# for recorded or live samples. It is a runtime control. It has no authored resource or toolbox type. The [SDK](SDK.md) includes a [code-only example](../tools/Distribution/examples/Telemetry/Program.cs).

```csharp
var plot = new PD.Controls.TelemetryPlot
{
    ShowCrosshair = true,
    Axes = new(HorizontalUnit: "s", VerticalUnit: "m/s",
        Presentation: new(HorizontalTitle: "Time", VerticalTitle: "Speed",
            ShowLegend: true, ShowRegionHeaders: false))
};
plot.SetSeries("measured", new("Measured", new(20, 105, 175, 255), 2, MarkerRadius: 3));
plot.Append("measured", [new(0, 0), new(.25, 1.8), new(.50, 3.1)]);
plot.Axes = plot.Axes with { Horizontal = new(0, 5), Vertical = null };
plot.CursorChanged += (_, _) =>
{
    if (plot.CursorPosition is { } p) { System.Diagnostics.Debug.WriteLine($"{p.X:R}, {p.Y:R}"); }
};
```

Use a separate stable ID for each channel. Call SetSeries again to change its label, color, width, circular marker radius or visibility. Click a legend entry to hide or show that series. The legend fits entries into one row. Disable it for a custom external list. Use independent linear ranges on the two axes. Null enables fitting across visible data, with fractional Padding from 0 to 1. A fixed horizontal interval does not restrict automatic vertical fitting to just the visible X interval.

Wheel zoom and middle-button pan set manual ranges. Ctrl+wheel zooms X and Ctrl+Shift+wheel zooms Y. Restore automatic framing with `plot.Axes = plot.Axes with { Horizontal = null, Vertical = null };`. TryInspect takes control-local coordinates. Sample returns the actual stored point by index. Crosshair coordinates measure the cursor. Enable IsEditable to drag a point vertically, keeping X fixed. SampleEdited reports committed changes. Escape cancels a drag.

Submit ordered, nondecreasing X batches on the Avalonia UI dispatcher. Queue batches from your producer and drain them at a suitable cadence. Each append validates order before mutating, extends the cached extrema and requests a redraw. No application timer or simulation dependency is required. Samples remain binary64. An ordered binary search clips drawing preparation to visible segments plus boundary neighbors. The plot caches immutable paths and uses the existing 0.25 physical-pixel conversion policy. It never rewrites analytical definitions or decimates stored data. Full-width rendering still scales with visible samples. Editing an ordinate rescans that series for extrema. Storage grows until RemoveSeries releases it. Bound the lifetime of long captures in the application.
