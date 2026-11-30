namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the logical address whose protected proof was observed.</summary>
internal enum GraphVersionRole { Node, Edge, Instance }

/// <summary>Retains an owned scalar projection without borrowing a context or an entity.</summary>
internal sealed class GraphVersionState
{
    internal GraphVersionState(
        GraphVersionRole role,
        GraphReferenceDomain domain,
        IReadOnlyList<GraphVersionField> graph,
        string source,
        IReadOnlyList<GraphVersionField> address,
        GraphVersionProof version,
        GraphVersionProof incarnation,
        GraphVersionProof? instanceIncarnation = null,
        IReadOnlyList<GraphVersionIdentity>? logicalIdentity = null,
        EdgeKind? kind = null
    )
    {
        Role = role;
        Domain = domain;
        Graph = Copy(graph);
        Source = source;
        Address = Copy(address);
        Version = CopyProof(version);
        Incarnation = CopyProof(incarnation);
        InstanceIncarnation = instanceIncarnation is null
            ? null
            : CopyProof(instanceIncarnation);

        LogicalIdentity = Array.AsReadOnly(
            (logicalIdentity ?? [])
            .Select(identity => identity with
            {
                Values = Copy(identity.Values),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

        Kind = kind;
    }

    internal GraphVersionRole Role { get; }
    internal GraphReferenceDomain Domain { get; }
    internal IReadOnlyList<GraphVersionField> Graph { get; }
    internal string Source { get; }
    internal IReadOnlyList<GraphVersionField> Address { get; }
    internal GraphVersionProof Version { get; }
    internal GraphVersionProof Incarnation { get; }
    internal GraphVersionProof? InstanceIncarnation { get; }
    internal IReadOnlyList<GraphVersionIdentity> LogicalIdentity { get; }
    internal EdgeKind? Kind { get; }

    private static ReadOnlyCollection<GraphVersionField> Copy(
        IReadOnlyList<GraphVersionField> values
    ) => Array.AsReadOnly(
        values
            .Select(value => value with
            {
                Value = GraphScalarValueCodec.Clone(value.Value),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    private static GraphVersionProof CopyProof(
        GraphVersionProof proof
    ) => proof with
    {
        Address = Copy(proof.Address),
        Value = GraphScalarValueCodec.Clone(proof.Value),
    };
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
internal sealed record GraphVersionField(
    string Property,
    object? Value
);

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
internal sealed record GraphVersionProof(
    string Entity,
    string Property,
    IReadOnlyList<GraphVersionField> Address,
    object? Value
);

internal sealed record GraphVersionIdentity(
    string Source,
    IReadOnlyList<GraphVersionField> Values
);

internal sealed record GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey>(
    GraphReference<TGraphKey> Graph,
    GraphValue<TNodeKey> Node,
    GraphValue<TEdgeKey> Edge
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>An owned optimistic proof for one complete node address and incarnation.</summary>
/// <typeparam name="TGraphKey">The graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
[PublicAPI]
public sealed class GraphNodeVersion<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphNodeVersion(
        GraphVersionState state,
        GraphReference<TGraphKey> graph,
        TNodeKey key
    )
    {
        State = state;
        Graph = graph;
        NodeKey = key;
    }

    internal GraphVersionState State { get; }

    /// <summary>Gets the complete graph identity carried by this proof.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the canonical node identity carried by this proof.</summary>
    public TNodeKey NodeKey { get; }

    /// <summary>Exports a new owned UTF-8 JSON buffer without retaining Host state.</summary>
    /// <returns>The versioned closed scalar transport representation.</returns>
    public byte[] Export() => GraphVersionTransport.Export(State);
}

/// <summary>An owned optimistic proof for one complete original-edge address and incarnation.</summary>
/// <typeparam name="TGraphKey">The graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical endpoint-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphEdgeVersion(
        GraphVersionState state,
        GraphReference<TGraphKey> graph,
        TEdgeKey key
    )
    {
        State = state;
        Graph = graph;
        EdgeKey = key;
    }

    internal GraphVersionState State { get; }

    /// <summary>Gets the complete graph identity carried by this proof.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the canonical logical edge identity carried by this proof.</summary>
    public TEdgeKey EdgeKey { get; }

    /// <summary>Exports a new owned UTF-8 JSON buffer without retaining Host state.</summary>
    /// <returns>The versioned closed scalar transport representation.</returns>
    public byte[] Export() => GraphVersionTransport.Export(State);
}

/// <summary>An owned optimistic proof for one complete graph-instance incarnation.</summary>
/// <typeparam name="TGraphKey">The graph-instance key type.</typeparam>
[PublicAPI]
public sealed class GraphInstanceVersion<TGraphKey>
    where TGraphKey : notnull
{
    internal GraphInstanceVersion(
        GraphVersionState state,
        GraphReference<TGraphKey> graph
    )
    {
        State = state;
        Graph = graph;
    }

    internal GraphVersionState State { get; }

    /// <summary>Gets the complete graph identity carried by this proof.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Exports a new owned UTF-8 JSON buffer without retaining Host state.</summary>
    /// <returns>The versioned closed scalar transport representation.</returns>
    public byte[] Export() => GraphVersionTransport.Export(State);
}

/// <summary>Shares one provider registration for role-specific current proofreads.</summary>
internal interface IGraphVersionExecutor
{
    GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> BindVersionIdentity<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    GraphSupport InspectVersionSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphVersionState> ReadVersionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role,
        GraphSourceKey? key,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}

internal static class GraphVersionOperations
{
    internal static GraphNodeVersion<TGraphKey, TNodeKey> Node<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var identity = Identity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

        return new GraphNodeVersion<TGraphKey, TNodeKey>(state, identity.Graph, identity.Node.Value);
    }

    internal static GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey> Edge<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var identity = Identity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

        return new GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey>(state, identity.Graph, identity.Edge.Value);
    }

    internal static GraphInstanceVersion<TGraphKey> Instance<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var identity = Identity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

        return new GraphInstanceVersion<TGraphKey>(state, identity.Graph);
    }

    private static GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> Identity<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => (binding.ResolveExecutor() as IGraphVersionExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The selected provider does not bind transported canonical version identities."))
        .BindVersionIdentity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();

        return binding.FindExecutor() is IGraphVersionExecutor executor
            ? executor.InspectVersionSupport<TGraphKey, TNodeKey, TEdgeKey>(binding, role)
            : new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("VersionExecutorRequired")]);
    }

    internal static Task<GraphVersionState> ReadAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role,
        GraphSourceKey? key,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        binding.HostBinding.ValidateReferenceAddress();
        var executor = binding.ResolveExecutor() as IGraphVersionExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The selected provider does not supply current optimistic proof reads.");

        GraphQueryQualification.EnsureExecutable(
            executor.InspectVersionSupport<TGraphKey, TNodeKey, TEdgeKey>(binding, role));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Version,
            binding.Descriptor.ProviderName,
            (Executor: executor, Binding: binding, Role: role, Key: key),
            static (state, operationCancellationToken) =>
                state.Executor.ReadVersionAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    state.Binding,
                    state.Role,
                    state.Key,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    internal static GraphMutationBinding<TGraphKey> Bind<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state,
        GraphVersionRole role
    )
        where TGraphKey : notnull
    {
        binding.Validate();

        if (state.Role != role
            || !binding.HostBinding.ReferenceDomain.Equals(state.Domain))
        {
            throw new ArgumentException("The version belongs to another role, definition or store.", nameof(state));
        }

        return binding.WithVersion(state);
    }
}
