namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Adapts selected native cost values to the existing exact Core traversal authority.</summary>
internal sealed class GraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
    : IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>, IGraphEdgePrefetchSource<TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    private readonly GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> _request;
    private readonly Dictionary<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>> _roles;
    private readonly IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private GraphPathWindow<TNodeKey, TEdgeKey, TCost>? _paths;

    internal GraphRelationalCostReadSource(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        GraphRelationalReadPlatform platform
    )
        : this(request, new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request.Read, platform)) { }

    internal GraphRelationalCostReadSource(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey> structuralSource
    )
    {
        _source = structuralSource;
        _request = request;
        _roles = _source.EdgeSources.ToDictionary(
            source => source,
            source => GraphCostQualificationRules.Role(source, request.Name, typeof(TCost), request.Signed) is { } role
                ? (IReadOnlyList<GraphRoleDescriptor>)[role]
                : []);
    }

    public bool IsPrefetchEnabled => _source is IGraphEdgePrefetchSource<TNodeKey> { IsPrefetchEnabled: true };

    public ValueTask PrefetchEdgesAsync(
        IEnumerable<TNodeKey> nodes,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source is IGraphEdgePrefetchSource<TNodeKey> prefetch
        ? prefetch.PrefetchEdgesAsync(nodes, direction, execution, cancellationToken)
        : ValueTask.CompletedTask;

    public GraphReference<TGraphKey> Graph => _source.Graph;
    public GraphRules Rules => _source.Rules;
    public IEqualityComparer<TNodeKey> NodeComparer => _source.NodeComparer;
    public IEqualityComparer<TEdgeKey> EdgeComparer => _source.EdgeComparer;

    public ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source.InspectNodeAsync(key, execution, cancellationToken);

    public ValueTask<IGraphEdgeCursor<TNodeKey, TEdgeKey>> OpenEdgesAsync(
        TNodeKey node,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source.OpenEdgesAsync(node, direction, execution, cancellationToken);

    public async ValueTask<IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost>> OpenCostEdgesAsync(
        TNodeKey node,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        if (_paths is not null
            && await _paths
                .TryOpenAsync(node, direction, execution, cancellationToken)
                .ConfigureAwait(false) is { } window)
        {
            return window;
        }

        var cursor = await _source
            .OpenFeatureEdgesAsync(node, direction, Roles, execution, cancellationToken)
            .ConfigureAwait(false);

        return new GraphRelationalCostEdgeCursor<TGraphKey, TNodeKey, TEdgeKey, TCost>(cursor, execution);
    }

    public async ValueTask EnsureCostContractAsync(
        GraphCostQualification qualification,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var features = _source.Features(execution, cancellationToken);

        // WHY: Keep ordered index access to validate cost contracts in their stored edge-source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < _source.EdgeSources.Count; sourceIndex++)
        {
            var edge = _source.EdgeSources[sourceIndex];

            // WHY: A successful proof covers every scoped original, including unvisited edges. On any
            // possible violation retain ordered diagnosis and the exact existing error precedence.
            if (features is IGraphCostProofSource proof
                && await proof
                    .ProveCostsAsync(edge, Roles(edge), cancellationToken)
                    .ConfigureAwait(false))
            {
                if (_request is { Signed: false, Exploratory: false }
                    && GraphRelationalCostProof.Property(_request.Read, edge, Roles(edge)) is { } price)
                {
                    _paths ??= GraphPathWindow<TNodeKey, TEdgeKey, TCost>.Create(_request.Read, _source, price);
                }

                continue;
            }

            var owner = new QualificationOwner(execution);
            Exception? failure = null;

            try
            {
                owner.Cursor = features.Open(edge, Roles(edge));

                while (true)
                {
                    execution.Checkpoint(cancellationToken);
                    owner.Page = await owner
                        .Cursor
                        .ReadAsync(128, cancellationToken)
                        .ConfigureAwait(false);

                    if (owner.Page is null)
                    {
                        break;
                    }

                    for (var index = 0; index < owner.Page.Count; index++)
                    {
                        execution.Checkpoint(cancellationToken);
                        var row = owner.Page.Rows[index];
                        var facts = row.EdgeFacts
                            ?? throw new InvalidOperationException(
                                "A complete edge-cost qualification requires native endpoint and admission facts.");

                        if (!facts.SourceExists
                            || !facts.TargetExists)
                        {
                            throw new GraphQueryException(
                                GraphQueryFailureReason.EndpointIntegrityViolation,
                                "A stored edge has no required scoped participating endpoint.");
                        }

                        if (facts.SourceClaims != 1
                            || facts.TargetClaims != 1)
                        {
                            throw new GraphQueryException(
                                GraphQueryFailureReason.SourceIdentityConflict,
                                "A stored endpoint resolves to multiple original graph node claims.");
                        }

                        if (facts is { EdgeAdmitted: true, SourceAdmitted: true, TargetAdmitted: true })
                        {
                            var hasCost = TryCost(
                                row.Values.Length == 0
                                    ? null
                                    : row.Values[0],
                                out var cost);

                            if (!hasCost)
                            {
                                throw new GraphCostContractException(GraphCostFailureReason.MissingValue);
                            }

                            GraphCostConstant.Validate(cost, false);
                        }
                    }

                    var completed = owner.Page;
                    owner.Page = null;
                    GraphReadCleanup.Throw(
                        await qualification
                            .CloseAsync(new PageRetirement(completed), null)
                            .ConfigureAwait(false));
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await qualification
                .CloseAsync(owner, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
        }
    }

    public async ValueTask DisposeAsync()
    {
        var failure = GraphReadCleanup.Capture(_paths, null);
        _paths = null;
        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(_source, failure)
                .ConfigureAwait(false));
    }

    private IReadOnlyList<GraphRoleDescriptor> Roles(
        GraphSourceDescriptor source
    ) => _roles[source];

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    internal static bool TryCost(
        object? value,
        out TCost cost
    )
    {
        if (value is TCost typed)
        {
            cost = typed;

            return true;
        }

        cost = default;

        return value is null
            ? false
            : throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The native cost projection did not preserve its selected exact numeric type.");
    }

    // WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
    // keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
    // offers only DisposeAsync.
    private sealed class PageRetirement : IAsyncDisposable
    {
        private readonly IDisposable _page;

        public PageRetirement(
            IDisposable page
        )
        {
            _page = page;
        }

        public ValueTask DisposeAsync()
        {
            _page.Dispose();

            return ValueTask.CompletedTask;
        }
    }

    // WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
    // keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
    // offers only DisposeAsync.
    private sealed class QualificationOwner : IAsyncDisposable
    {
        private readonly GraphExecutionScope _execution;
        internal IGraphFeatureCursor<TNodeKey>? Cursor;
        internal IGraphFeaturePage<TNodeKey>? Page;
        private bool _disposed;

        internal QualificationOwner(
            GraphExecutionScope execution
        )
        {
            execution.Retain(1);
            _execution = execution;
        }

        public ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            var failure = GraphReadCleanup.Capture(Page, null);
            Page = null;
            failure = GraphReadCleanup.Capture(Cursor, failure);
            Cursor = null;
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, failure));

            return ValueTask.CompletedTask;
        }
    }
}
