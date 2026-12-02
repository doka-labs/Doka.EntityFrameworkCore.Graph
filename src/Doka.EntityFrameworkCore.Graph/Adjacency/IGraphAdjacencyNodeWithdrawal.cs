namespace Doka.EntityFrameworkCore.Graph;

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
