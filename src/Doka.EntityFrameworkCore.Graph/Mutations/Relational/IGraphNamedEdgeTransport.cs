namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Transports bounded named writes within the provider's existing protected mutation frame.</summary>
internal interface IGraphNamedEdgeTransport
{
    /// <summary>Gets whether native point claims resolve stored principals before comparing structures.</summary>
    bool ResolveStoredEndpoints { get; }

    /// <summary>Reads the protected current state before the next write or readback.</summary>
    Task ReadNamedAsync(
        GraphNamedEdgeCommand statement,
        Action<DbDataReader> capture,
        CancellationToken cancellationToken
    );

    /// <summary>Records dispatch at the rollback boundary and reports the affected owner count.</summary>
    Task<int> InsertNamedAsync(
        GraphNamedEdgeCommand statement,
        CancellationToken cancellationToken
    );
}
