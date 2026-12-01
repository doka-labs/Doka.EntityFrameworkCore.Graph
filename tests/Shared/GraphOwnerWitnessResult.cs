namespace Doka.Graph.Testing;

internal sealed record GraphOwnerWitnessResult(
    int Changed,
    int AfterCount,
    bool IsValid
);
