namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps physical before-image facts separate from the shared withdrawal order.</summary>
internal readonly record struct GraphAdjacencyWithdrawal<TState>(
    bool Present,
    TState State
);
