namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects a delivered writer operation for metadata-only support inspection.</summary>
[PublicAPI]
public enum GraphMutationOperation
{
    /// <summary>Inspects idempotent single-edge addition with the current mapping and typed claims.</summary>
    EnsureEdge,

    /// <summary>Inspects explicit node participation with the current mapping.</summary>
    EnsureNode,

    /// <summary>Inspects explicit independent creation with mapped native identity generation.</summary>
    CreateEdge,

    /// <summary>Inspects explicit atomic callbacks under one shared Host rollback boundary.</summary>
    AtomicGroup,
}

/// <summary>Selects a delivered operation on one addressed logical edge.</summary>
[PublicAPI]
public enum GraphEdgeMutationOperation
{
    /// <summary>Inspects idempotent addition with explicitly supplied original-edge structure.</summary>
    Ensure,

    /// <summary>Inspects unconditional idempotent removal of the addressed logical edge.</summary>
    Remove,

    /// <summary>Inspects reading an addressed version and incarnation proof.</summary>
    ReadVersion,

    /// <summary>Inspects atomic replacement with an explicitly named independent edge.</summary>
    ReplaceWithNamed,

    /// <summary>Inspects atomic replacement with a newly generated independent edge.</summary>
    ReplaceWithNew,
}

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
        var operand = GraphValue.Specified<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>(reference);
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
            GraphMutationOperation.CreateEdge => GraphMutationExecutor
                .InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(Binding),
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

/// <summary>Addresses one logical edge while retaining any complete-reference operand until execution.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly TEdgeKey _key;
    private readonly GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> _referenceOperand;

    internal GraphEdgeMutation(
        GraphMutationBinding<TGraphKey> binding,
        TEdgeKey key,
        GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> referenceOperand
    )
    {
        Binding = binding;
        _key = key;
        _referenceOperand = referenceOperand;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }

    /// <summary>Ensures the logical edge and claimed structure without updating existing data.</summary>
    /// <param name="structure">The claimed structure, independent of descriptive reference endpoints.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>A single logical addition or already-present receipt.</returns>
    public Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> EnsureAsync(
        EdgeInput<TNodeKey> structure,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = CreateAddRequest(structure);

        return Binding
            .ResolveExecutor()
            .ExecuteAddAsync(request, cancellationToken);
    }

    /// <summary>Removes this logical edge or reports ordinary absence after all binding checks.</summary>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The requested logical key with removed or already-absent outcome.</returns>
    public Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> RemoveAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = CreateRemoveRequest();

        return Binding
            .ResolveExecutor()
            .ExecuteRemoveAsync(request, cancellationToken);
    }

    /// <summary>Derives a typed claim without changing this address or erasing complete-reference provenance.</summary>
    /// <typeparam name="TData">The declared payload or nullable scalar type.</typeparam>
    /// <param name="mapping">The existing named data role.</param>
    /// <returns>A new typed addressed description.</returns>
    public GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData> WithData<TData>(
        GraphData<TData> mapping
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(mapping);

        return new GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>(this, mapping);
    }

    /// <summary>Inspects this operation's prerequisites without checking current edge existence.</summary>
    /// <param name="operation">The delivered addressed operation.</param>
    /// <returns>The same metadata qualification used before terminal execution.</returns>
    public GraphSupport InspectSupport(
        GraphEdgeMutationOperation operation
    )
    {
        var reference = InspectReferenceOperand();

        var support = operation switch
        {
            GraphEdgeMutationOperation.ReadVersion => GraphVersionOperations
                .Inspect<TGraphKey, TNodeKey, TEdgeKey>(Binding, GraphVersionRole.Edge),
            GraphEdgeMutationOperation.ReplaceWithNew => GraphMutationExecutor
                .InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(Binding),
            _ => GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation),
        };

        return GraphQueryQualification.Combine(support, reference);
    }

    internal GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> CreateAddRequest(
        EdgeInput<TNodeKey> structure
    )
    {
        ValidateOperand();
        _ = Binding.ResolveKind(structure);

        return new GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, _key, structure, _referenceOperand);
    }

    internal GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> CreateRemoveRequest()
    {
        ValidateOperand();

        return new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, _key, _referenceOperand);
    }

    internal void ValidateOperand()
    {
        Binding.Validate();

        // WHY: Building an immutable request must not run key converters. The common terminal
        // rechecks the full instance once before invoking its qualified native executor.
        Binding.RequireDomainCompatible(_referenceOperand);
    }

    internal GraphSupport InspectReferenceOperand()
    {
        Binding.Validate();

        return Binding.InspectReference(_referenceOperand);
    }
}

/// <summary>Describes named-edge additions carrying a declared typed data claim.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
/// <typeparam name="TData">The declared typed payload or nullable scalar type.</typeparam>
[PublicAPI]
public sealed partial class GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> _writer;

    internal GraphEdgeDataWriter(
        GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> writer,
        GraphData<TData> mapping
    )
    {
        _writer = writer;
        Mapping = mapping;
    }

    internal GraphMutationBinding<TGraphKey> Binding => _writer.Binding;
    internal GraphData<TData> Mapping { get; }

    /// <summary>Ensures an explicitly named multigraph edge and explicitly supplied mapped values.</summary>
    /// <param name="key">The independent logical edge key.</param>
    /// <param name="structure">The separately claimed original-edge structure.</param>
    /// <param name="values">The supplied typed claim; defaults and declared nullable null remain supplied.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>An addition or matching already-present receipt; differing data is a conflict.</returns>
    public Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> AddNamedEdgeAsync(
        TEdgeKey key,
        EdgeInput<TNodeKey> structure,
        TData values,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        _writer.RequireNamed();

        return _writer
            .Edge(key)
            .WithData(Mapping)
            .EnsureAsync(structure, values, cancellationToken);
    }

    /// <summary>Inspects mapping and typed data without evaluating values or opening a session.</summary>
    /// <param name="operation">The delivered writer operation.</param>
    /// <returns>The accumulated common and native metadata qualification.</returns>
    public GraphSupport InspectSupport(
        GraphMutationOperation operation
    )
    {
        return operation switch
        {
            GraphMutationOperation.EnsureEdge => GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                GraphEdgeMutationOperation.Ensure,
                Mapping.Name,
                typeof(TData)),
            GraphMutationOperation.CreateEdge => GraphMutationExecutor.InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                Mapping.Name,
                typeof(TData)),

            // WHY: Typed edge-data inspection cannot qualify node participation or an atomic group's callback.
            GraphMutationOperation.EnsureNode or GraphMutationOperation.AtomicGroup =>
                throw new ArgumentOutOfRangeException(nameof(operation)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }
}

/// <summary>Retains one addressed edge and its explicit typed data claim without mutable fluent selection.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
/// <typeparam name="TData">The declared typed payload or nullable scalar type.</typeparam>
[PublicAPI]
public sealed partial class GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> _edge;
    private readonly GraphData<TData> _mapping;

    internal GraphEdgeDataMutation(
        GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> edge,
        GraphData<TData> mapping
    )
    {
        _edge = edge;
        _mapping = mapping;
    }

    /// <summary>Ensures the addressed logical edge with structure and matching explicitly claimed data.</summary>
    /// <param name="structure">The independent original-edge structure claim.</param>
    /// <param name="values">The supplied typed payload; omission requires the separate no-data operation.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>An addition or matching already-present receipt without implicit update or merge.</returns>
    public Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> EnsureAsync(
        EdgeInput<TNodeKey> structure,
        TData values,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = CreateAddRequest(structure, values);

        return _edge
            .Binding
            .ResolveExecutor()
            .ExecuteAddAsync(request, cancellationToken);
    }

    /// <summary>Inspects the addressed typed ensure without evaluating any payload getter.</summary>
    /// <param name="operation">The typed data terminal, which must be Ensure.</param>
    /// <returns>The same metadata qualification used by this typed terminal.</returns>
    public GraphSupport InspectSupport(
        GraphEdgeMutationOperation operation
    )
    {
        if (operation is GraphEdgeMutationOperation.ReadVersion)
        {
            return _edge.InspectSupport(operation);
        }

        if (operation is not (GraphEdgeMutationOperation.Ensure
            or GraphEdgeMutationOperation.ReplaceWithNamed
            or GraphEdgeMutationOperation.ReplaceWithNew))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var reference = _edge.InspectReferenceOperand();

        var support = operation is GraphEdgeMutationOperation.ReplaceWithNew
            ? GraphMutationExecutor.InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(
                _edge.Binding,
                _mapping.Name,
                typeof(TData))
            : GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                _edge.Binding,
                operation,
                _mapping.Name,
                typeof(TData));

        return GraphQueryQualification.Combine(support, reference);
    }

    internal GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> CreateAddRequest(
        EdgeInput<TNodeKey> structure,
        TData values
    ) => new(_edge.CreateAddRequest(structure), _mapping, values);
}
