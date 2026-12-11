namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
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
