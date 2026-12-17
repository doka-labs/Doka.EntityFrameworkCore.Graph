namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Produces native population and multi-origin frontier relations through qualified provider IO.</summary>
/// <remarks>The native adapter owns source proofs, physical workspaces, scalar transport and bounded scans.</remarks>
internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    // WHY: Matches the scan batch, so one window yields about one page for a sparse frontier.
    private const int FrontierWindow = 128;

    private readonly IQueryable<Dictionary<string, object>>? _descriptionRoot;
    private readonly GraphRelationalSetStorage? _ownedTables;
    private long _currentCount;
    private bool _disposed;
    private string? _liveNodes;
    private string? _next;
    private long _nextCount;
    private string _visited = null!;

    protected GraphRelationalSetProducer(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalSetStorage? tables
    )
    {
        Request = request;
        _ownedTables = tables;
        RowMetadata = tables?.Metadata ?? request.Binding.Descriptor.Workset.RequireResult(request.Binding.Descriptor);
        NodeKey = request.Binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Node
                or GraphSourceKind.HostNode)
            .Key!;

        if (tables is null)
        {
            _descriptionRoot = request
                .Binding
                .Context
                .Set<Dictionary<string, object>>(RowMetadata.Name)
                .AsNoTracking();
        }
    }

    protected GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> Request { get; }

    protected abstract GraphExecutionScope Execution { get; }
    protected virtual bool AscendingNullsFirst => true;
    protected abstract GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey> Identity { get; }
    protected abstract IReadOnlyList<GraphSourceDescriptor> EdgeSources { get; }

    private GraphRelationalSetStorage Tables => _ownedTables
        ?? throw new InvalidOperationException("A metadata-only result has no native workspace owner.");

    protected GraphRelationalSetStorage Storage => Tables;
    protected string CurrentAddress { get; private set; } = null!;

    /// <summary>The next-frontier workspace, which exists only after a production path created it.</summary>
    private string Next => _next
        ?? throw new InvalidOperationException("The set producer has not created its next-frontier workspace.");

    internal IReadOnlySet<Expression> KnownRoots => Tables.KnownRoots;
    private GraphKeyDescriptor NodeKey { get; }
    internal IEntityType RowMetadata { get; }

    private GraphKeyDescriptor? GraphKey => Request.Binding.Descriptor.Sources
        .FirstOrDefault(source => source.GraphKey is not null)
        ?.GraphKey;

    private IQueryable<Dictionary<string, object>> Pairs => _descriptionRoot ?? Tables.Root(_visited);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = await GraphReadCleanup
            .CaptureAsync(_ownedTables, null)
            .ConfigureAwait(false);

        try
        {
            await DisposeSourceAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            failure = failure is null
                ? cleanup
                : new AggregateException(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }

    protected abstract ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

    protected abstract ValueTask<GraphRelationalSetAdjacency?> AdjacencyAsync(
        CancellationToken cancellationToken
    );

    protected abstract Expression NativeValue(
        Expression value,
        RelationalTypeMapping mapping
    );

    protected virtual Expression DefaultOrderValue(
        Expression value,
        GraphPropertyDescriptor property
    ) => value;

    protected abstract Expression DifferentClaim(
        GraphSourceDescriptor source,
        Expression row
    );

    protected abstract Expression EqualEndpoint(
        GraphKeyDescriptor first,
        Expression firstRow,
        GraphKeyDescriptor second,
        Expression secondRow
    );

    protected abstract (Expression Directed, Expression Undirected) Kinds(
        GraphSourceDescriptor source,
        Expression row
    );

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    protected abstract Task ScanAsync(
        GraphSourceDescriptor source,
        IQueryable original,
        LambdaExpression projection,
        bool transitions,
        Func<IReadOnlyList<object?[]>, CancellationToken, Task> consume,
        CancellationToken cancellationToken
    );

    // WHY: Overrides forward IAsyncDisposable.DisposeAsync of their source, whose contract is ValueTask.
    protected abstract ValueTask DisposeSourceAsync();

    /// <summary>Creates finite roles and publishes only the completed producer's actual SQL roots.</summary>
    protected async Task InitializeAsync(
        CancellationToken cancellationToken,
        GraphPairSnapshot snapshotPairs = GraphPairSnapshot.None,
        Func<GraphSourceDescriptor, string>? beforeSource = null
    )
    {
        // WHY: Ordinary primary-key pages must use the caller's read view. INSERT ... SELECT
        // can take current locks on InnoDB. Leave ordering and seek predicates on the live source.
        // Old-view captures include their anchors and must remain materialized across the callback.
        if (Request is
            {
                Kind: GraphSetKind.Nodes, IsUnfilteredStatic: true, AnchorPredicate: null, IncludeAnchor: false,
            }
            && Execution is { RemainingTransitions: null, RemainingRetainedRecords: null, Observations: null }
            && Identity.Nodes is [var node]
            && GraphKey?.Components.Count == node.GraphKey?.Components.Count
            && GraphRelationalFactLayout.CoversNodes(node))
        {
            _liveNodes = GraphRelationalFactLayout.Nodes(Tables, node);
            Tables.Publish();

            return;
        }

        if (Request is
            {
                Kind: GraphSetKind.Neighbors, Anchors.Count: 1, AnchorPredicate: null,
                Binding.Descriptor: { IsMultigraph: false, Adjacency: null },
            }
            && HasDirectOrientation
            && Execution.RemainingRetainedRecords is null)
        {
            await ProduceNeighborsAsync(cancellationToken)
                .ConfigureAwait(false);

            Tables.Publish();

            return;
        }

        var borrow = Tables is GraphRelationalSetTable { CanBorrowPairs: true }
            && (snapshotPairs is GraphPairSnapshot.Final
                || (snapshotPairs is GraphPairSnapshot.Initial && beforeSource is not null));

        if (CanProjectFacts(borrow, snapshotPairs is not GraphPairSnapshot.None)
            && await TryProjectFactsAsync(snapshotPairs, borrow, beforeSource, cancellationToken)
                .ConfigureAwait(false))
        {
            Tables.Publish();

            return;
        }

        await CreateProductionRolesAsync(cancellationToken)
            .ConfigureAwait(false);

        await ProduceAsync(cancellationToken)
            .ConfigureAwait(false);

        Tables.Publish();
    }

    /// <summary>Allocates the same complete pair identities for live production and old-view reconstruction.</summary>
    private async Task CreateProductionRolesAsync(
        CancellationToken cancellationToken
    )
    {
        var transitive = Request.Kind is GraphSetKind.Reachable
            or GraphSetKind.ReachableConnections
            or GraphSetKind.Connections;

        var pairs = Columns("O")
            .Concat(Columns("K"))
            .ToArray();

        // WHY: Reverse discovery joins on the destination. Forward expansion joins on the origin.
        // A physical edge identity starts with neither canonical lookup prefix.
        IReadOnlyList<IReadOnlyList<string>> visited = transitive switch
        {
            true => true switch
            {
                _ when Request.Kind is GraphSetKind.Connections => [pairs],
                _ => [pairs, Columns("K")],
            },
            _ when Request.Kind is GraphSetKind.OrientedEdges => [pairs, Columns("K")],
            _ => [OutputIdentity()],
        };

        IReadOnlyList<IReadOnlyList<string>> current = Request.Kind is GraphSetKind.Nodes or GraphSetKind.Edges
            ? []
            : [Columns("K")];

        _visited = await Tables
            .CreateLookupAsync(visited, cancellationToken)
            .ConfigureAwait(false);

        CurrentAddress = await Tables
            .CreateLookupAsync(current, cancellationToken)
            .ConfigureAwait(false);

        _next = await Tables
            .CreateLookupAsync(
                [
                    Request.Kind switch
                    {
                        GraphSetKind.OrientedEdges => Columns("K"),
                        _ when transitive => pairs,
                        _ => OutputIdentity(),
                    },
                ],
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Publishes an empty relation after the provider establishes its explicit empty-state proof.</summary>
    protected async Task InitializeEmptyAsync(
        CancellationToken cancellationToken
    )
    {
        _visited = await Tables
            .CreateAsync(cancellationToken)
            .ConfigureAwait(false);

        Tables.Publish();
    }
}
