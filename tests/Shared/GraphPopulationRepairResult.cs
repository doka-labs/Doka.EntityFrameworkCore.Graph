namespace Doka.Graph.Testing;

internal sealed record GraphPopulationRepairResult(
    bool BeforeValid,
    bool AfterValid,
    int? Hops,
    long Originals
);
