namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Binds the shared set producer to bounded native EF projections and actual workspace ownership.</summary>
internal sealed partial class GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
    : GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private readonly GraphRelationalWorkspaceDialect _dialect;
    private readonly IdentityAdapter _identity;
    private readonly GraphRelationalReadSession? _session;
    private readonly GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private Dictionary<IProperty, string>? _defaultOrderCollations;

    private GraphRelationalSetRelation(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession? session,
        GraphRelationalSetStorage? table
    ) : base(request, table)
    {
        _source = source;
        _session = session;
        _dialect = dialect;
        _identity = new IdentityAdapter(source.Identity);
    }

    internal IReadOnlySet<Expression>? TemporalRoots => _source.TemporalRoots;

    internal IReadOnlySet<Expression>? NativeDomainRoots => _source.Identity.NativeDomainRoots;

    protected override bool AscendingNullsFirst => _dialect.AscendingNullsFirst;

    protected override GraphExecutionScope Execution => _session?.Execution
        ?? throw new InvalidOperationException("A result description has no executing native session.");

    protected override GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey> Identity => _identity;
    protected override IReadOnlyList<GraphSourceDescriptor> EdgeSources => _source.EdgeSources;

    internal static GraphQueryRelation<TResult> Describe<TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect
    ) => new GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, platform),
            dialect,
            null,
            null)
        .Result<TResult>();

    internal static async ValueTask<GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken,
        GraphPairSnapshot snapshot = GraphPairSnapshot.None,
        Func<GraphSourceDescriptor, string>? beforeSource = null
    )
    {
        var source = new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, platform);
        GraphRelationalSetTable? table = null;
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? relation = null;

        try
        {
            source.Borrow(session);
            table = new GraphRelationalSetTable(
                request.Binding.HostBinding,
                request.Binding.GraphInstance,
                session,
                session.Execution,
                dialect);

            relation = new GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                source,
                dialect,
                session,
                table);

            await source
                .InitializeAsync(session.Execution, cancellationToken)
                .ConfigureAwait(false);

            await relation
                .PrepareDefaultOrderAsync(cancellationToken)
                .ConfigureAwait(false);

            await relation
                .InitializeAsync(cancellationToken, snapshot, beforeSource)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            // WHY: A failed constructor has no published relation owner. Retain the actual
            // partial resources here so source qualification cannot leak a workspace reservation.
            var failure = relation is not null
                ? await GraphReadCleanup
                    .CaptureAsync(relation, primary)
                    .ConfigureAwait(false)
                : await GraphReadCleanup
                    .CaptureAsync(table, primary)
                    .ConfigureAwait(false);

            if (relation is null)
            {
                failure = await GraphReadCleanup
                    .CaptureAsync(source, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    protected override ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source.InspectNodeAsync(key, execution, cancellationToken);

    protected override async ValueTask<GraphRelationalSetAdjacency?> AdjacencyAsync(
        CancellationToken cancellationToken
    ) => await _source
        .AdjacencyAsync(cancellationToken)
        .ConfigureAwait(false);

    protected override Expression NativeValue(
        Expression value,
        RelationalTypeMapping mapping
    ) => value;

    protected override Expression DifferentClaim(
        GraphSourceDescriptor source,
        Expression row
    ) => GraphRelationalOriginalIdentity.DifferentClaim(Request.Binding.Descriptor, source, row, Identity.Root);

    protected override Expression EqualEndpoint(
        GraphKeyDescriptor first,
        Expression firstRow,
        GraphKeyDescriptor second,
        Expression secondRow
    ) => GraphRelationalOriginalIdentity.EqualEndpoint(
        Request.Binding.Descriptor,
        first,
        firstRow,
        second,
        secondRow,
        Identity.Root);

    protected override (Expression Directed, Expression Undirected) Kinds(
        GraphSourceDescriptor source,
        Expression row
    ) => GraphRelationalOriginalIdentity.Kinds(Request.Binding.Descriptor, source, row);

    protected override ValueTask DisposeSourceAsync() => _source.DisposeAsync();
}
