namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies addressed native facts and effects without deciding withdrawal strictness.</summary>
internal interface IGraphAdjacencyWithdrawalRows<TState>
{
    bool IsMultigraph { get; }

    Exception Failure(
        string message
    );

    ValueTask<GraphAdjacencyWithdrawal<TState>> ReadAddressAsync(
        bool retiring,
        CancellationToken cancellationToken
    );

    ValueTask<bool> OwnerExistsAsync(
        TState state,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
        TState state,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
        TState state,
        GraphAdjacencyTableRole role,
        bool observeAbsence,
        CancellationToken cancellationToken
    );

    bool HasOriginalMap(
        TState state
    );

    ValueTask<bool> MapReferencedAsync(
        TState state,
        CancellationToken cancellationToken
    );
}
