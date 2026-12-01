namespace PD.Core;

internal sealed class RealizationDiagnostics
{
    [ThreadStatic] internal static RealizationDiagnostics? Current;

    internal Action<string>? Probe { get; init; }
    internal int Visuals;
    internal int Measures;
    internal int Arranges;
    internal int TextLayouts;
    internal int Recordings;
    internal int InspectorRebuilds;
    internal int FullCandidates;
    internal int Recoveries;
}
