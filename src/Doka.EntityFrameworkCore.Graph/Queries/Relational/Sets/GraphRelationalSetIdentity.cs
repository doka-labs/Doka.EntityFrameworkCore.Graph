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

/// <summary>Keeps native endpoint existence, canonical identity, admission and ambiguity together.</summary>
internal sealed record GraphRelationalSetEndpoint(
    Expression Key,
    Expression Exists,
    Expression Admitted,
    Expression Claims
);

/// <summary>Augments an original-edge relation with a qualified maintained-adjacency predicate.</summary>
internal abstract class GraphRelationalSetAdjacency
{
    internal abstract Expression IncidentOriginal(
        GraphSourceDescriptor source,
        Expression edge,
        IReadOnlyList<Expression> anchor,
        GraphTraversalDirection direction
    );
}

// WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
// that type.
// https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
/// <summary>Retains an origin frontier row alongside its correlated original edge during EF translation.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalSetJoin<TEntity>(
    Dictionary<string, object> Current,
    TEntity Original
);
