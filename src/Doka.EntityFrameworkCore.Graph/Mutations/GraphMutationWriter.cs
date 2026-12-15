namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes immutable single-edge mutations borrowing the original host context rental.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
/// <remarks>Construction and support inspection neither read graph rows nor evaluate payload getters.</remarks>
[PublicAPI]
public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphMutationWriter(
        GraphMutationBinding<TGraphKey> binding
    )
    {
        Binding = binding;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }

    /// <summary>Gets the isolation level to request when opening the host write transaction.</summary>
    /// <remarks>Does not open a connection, acquire locks or transfer transaction ownership.</remarks>
    public IsolationLevel RequiredIsolation => Binding.ResolveExecutor()
        .RequiredIsolation;

    /// <summary>Gets whether EF migrations own a change journal for this graph.</summary>
    /// <remarks>
    /// This describes model metadata only. Each mutation still verifies installation and eligibility.
    /// A manually activated journal does not change the migration model.
    /// </remarks>
    public bool HasMappedChangeJournal => Binding
        .ResolveExecutor()
        .HasMappedChangeJournal(Binding.Context.Model, Binding.Descriptor.Identity);

    /// <summary>Addresses a local logical edge key, without inferring reference provenance.</summary>
    /// <param name="key">The complete structural or independent edge key; zero is not a generation request.</param>
    /// <returns>A new immutable addressed-edge description.</returns>
    public GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> Edge(
        TEdgeKey key
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(key);

        return new GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>(Binding, key, default);
    }

    /// <summary>Addresses an edge while retaining its complete reference for every terminal recheck.</summary>
    /// <param name="reference">An edge reference from this complete definition, store and graph instance.</param>
    /// <returns>A new description; descriptive endpoints are not an implicit version or structure claim.</returns>
    /// <exception cref="ArgumentException">The reference is relative or belongs to another complete graph.</exception>
    public GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> Edge(
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> reference
    )
    {
        Binding.Validate();
        var operand = GraphValue.Specified(reference);
        Binding.RequireDomainCompatible(operand);

        return new GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>(Binding, reference.Key, operand);
    }

    /// <summary>Selects a declared typed edge-data claim without reading any payload value.</summary>
    /// <typeparam name="TData">The declared typed payload or nullable scalar type.</typeparam>
    /// <param name="mapping">The named existing data role, resolved during support inspection and execution.</param>
    /// <returns>A new typed data writer; this writer remains unchanged.</returns>
    public GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData> WithData<TData>(
        GraphData<TData> mapping
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(mapping);

        return new GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData>(this, mapping);
    }

    /// <summary>Ensures an explicitly named independent multigraph edge without implicit payload replacement.</summary>
    /// <param name="key">The independently mapped logical edge key, including an explicitly supplied default.</param>
    /// <param name="structure">The separately claimed original-edge structure.</param>
    /// <param name="cancellationToken">The host cancellation signal forwarded unchanged.</param>
    /// <returns>One logical addition or already-present receipt; this does not prove host commit.</returns>
    public Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> AddNamedEdgeAsync(
        TEdgeKey key,
        EdgeInput<TNodeKey> structure,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireNamed();

        return Edge(key)
            .EnsureAsync(structure, cancellationToken);
    }

    /// <summary>Inspects metadata prerequisites without opening a native operation or executing user code.</summary>
    /// <param name="operation">The delivered single-edge writer operation.</param>
    /// <returns>The actual registered route's qualification, or unsupported when no executor is registered.</returns>
    public GraphSupport InspectSupport(
        GraphMutationOperation operation
    )
    {
        ValidateOperation(operation);

        return operation switch
        {
            GraphMutationOperation.AtomicGroup => Binding.FindExecutor() is { } executor
                ? executor.InspectGroup<TGraphKey, TNodeKey, TEdgeKey>(Binding, null, false)
                : new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MutationExecutorRequired")]),
            GraphMutationOperation.CreateEdge => GraphMutationExecutor.InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(
                Binding),
            GraphMutationOperation.EnsureNode => Binding.FindExecutor() is IGraphLifecycleExecutor lifecycle
                ? lifecycle.InspectNodeSupport<TGraphKey, TNodeKey, TEdgeKey>(
                    Binding,
                    GraphNodeMutationOperation.Ensure,
                    null,
                    null)
                : new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("NodeLifecycleExecutorRequired")]),
            _ => GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                GraphEdgeMutationOperation.Ensure),
        };
    }

    internal void RequireNamed()
    {
        Binding.Validate();

        if (!Binding.Descriptor.IsMultigraph)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Explicit independently named edge addition requires a multigraph mapping.");
        }
    }

    internal static void ValidateOperation(
        GraphMutationOperation operation
    )
    {
        if (operation is not (GraphMutationOperation.EnsureEdge
            or GraphMutationOperation.EnsureNode
            or GraphMutationOperation.CreateEdge
            or GraphMutationOperation.AtomicGroup))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }
}
