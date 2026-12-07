namespace PD.Designer;

/// <summary>Counters that tests use to observe realization work, such as full rebuilds and recoveries.</summary>
internal sealed class RealizationDiagnostics
{
    [ThreadStatic] internal static RealizationDiagnostics? Current;

    internal Action<string>? Probe { get; init; }
    internal int Visuals;
    internal int InspectorRebuilds;
    internal int FullCandidates;
    internal int Recoveries;
}
