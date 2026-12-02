namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Reports structural command and source-owner work; native counters retain their session boundary.
/// </summary>

// WHY: System.Text.Json reads these properties for the diagnostic report.
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record NativeOperationMeasurement(
    string Name,
    int Commands,
    int CommandsStartingWithDml,
    int LockingCommands,
    long Parameters,
    long SqlCharacters,
    int HostConstructions,
    int HostMaterializations,
    IReadOnlyDictionary<string, long> SessionDelta,
    int QueryCompilations
);
