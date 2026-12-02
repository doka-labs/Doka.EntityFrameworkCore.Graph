namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Exposes already qualified source identity expressions to one shared native set producer.</summary>

// WHY: The key types bind this identity to its set producer and the producer's adapters.
// ReSharper disable UnusedTypeParameter
internal abstract class GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull

// ReSharper restore UnusedTypeParameter
{
    internal abstract IReadOnlyList<GraphSourceDescriptor> Nodes { get; }

    internal abstract IQueryable Root(
        GraphSourceDescriptor source
    );

    internal abstract Expression GraphReference(
        GraphSourceDescriptor source,
        Expression row
    );

    internal abstract Expression NodeAdmission(
        GraphSourceDescriptor source,
        Expression row
    );

    internal abstract GraphRelationalSetEndpoint Endpoint(
        GraphKeyDescriptor endpoint,
        Expression row
    );

    /// <summary>Optionally transports both endpoint admissions in one native scalar projection.</summary>
    internal virtual Expression? EndpointAdmissionMask(
        GraphSourceDescriptor source,
        Expression row
    ) => null;

    internal abstract Expression EdgeAdmission(
        GraphSourceDescriptor source,
        Expression row,
        Expression from,
        Expression to,
        Expression key,
        Expression kind
    );
}
