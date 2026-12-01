namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Retains original input facts without implementing any search or arithmetic algorithm.</summary>
internal readonly record struct CoreCostEdge<TCost>(
    int Id,
    int Source,
    int Target,
    TCost Cost
)
    where TCost : struct;
