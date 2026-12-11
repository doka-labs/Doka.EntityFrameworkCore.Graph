namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Withdraws incident compact-node dependencies inside an admitted retiring generation.</summary>
internal interface IGraphAdjacencyNodeWithdrawal
{
    /// <summary>Removes one incoming or outgoing incident relation using the native endpoint coordinate.</summary>
    ValueTask RemoveIncidentAsync(
        ulong node,
        string endpoint,
        CancellationToken cancellationToken
    );

    /// <summary>Removes the node map only after both incident directions were withdrawn.</summary>
    ValueTask RemoveNodeMapAsync(
        ulong node,
        CancellationToken cancellationToken
    );
}
