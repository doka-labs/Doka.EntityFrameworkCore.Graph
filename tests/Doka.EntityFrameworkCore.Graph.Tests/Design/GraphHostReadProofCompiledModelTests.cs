namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Compiles real native generated models and validates closed coverage before typed graph access.</summary>
public sealed partial class GraphHostReadProofCompiledModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExists =
    [
        "EndpointIntegrityValid", "GraphExists", "Reachable", "SourceExists", "TargetExists",
    ];

    private static readonly string[] s_namesG0G1K0OperationIdSequence = ["G0", "G1", "K0", "OperationId", "Sequence"];

    private static readonly string[] s_namesL0ObservedInputMatch0ObservedInputMatch1P0P1P2P3Sequence =
    [
        "L0", "ObservedInputMatch0", "ObservedInputMatch1", "P0", "P1", "P2", "P3", "Sequence",
    ];
}
