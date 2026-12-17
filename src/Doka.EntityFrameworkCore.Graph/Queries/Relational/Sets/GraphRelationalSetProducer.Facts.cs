namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
{
    private string? _journalPairs;
    private bool _privatePairs;

    /// <summary>Qualifies whole-population reads whose structural identity is the physical primary key.</summary>
    private bool CanProjectFacts(
        bool borrow,
        bool snapshot
    ) => Request is
        {
            IsUnfilteredStatic: true,
            Anchors.Count: 0,
            AnchorPredicate.Body: ConstantExpression { Value: true },
            CommonExistential: false,
            Binding.Descriptor.Adjacency: null,
        }
        && (Request.Kind is GraphSetKind.OrientedEdges
            || (Request is { Kind: GraphSetKind.Connections, CyclicSelfPairs: true }
                && Tables is GraphRelationalSetTable { SupportsRecursiveClosure: true }))
        && Execution is { RemainingTransitions: null, RemainingRetainedRecords: null, Observations: null }
        && HasDirectOrientation
        && GraphKey?.Components.Count == Identity.Nodes[0].GraphKey?.Components.Count
        && (Request.Binding.Descriptor.IsMultigraph
            ? (borrow || snapshot) && GraphRelationalFactLayout.CoversNamedPairs(Identity.Nodes[0], EdgeSources[0])
            : GraphRelationalFactLayout.Covers(Identity.Nodes[0], EdgeSources[0]));

    /// <summary>Transfers all original facts without materializing either endpoint or edge rows in the host.</summary>
    private async Task<bool> TryProjectFactsAsync(
        GraphPairSnapshot snapshotPairs,
        bool borrow,
        Func<GraphSourceDescriptor, string>? beforeSource,
        CancellationToken cancellationToken
    )
    {
        var source = EdgeSources[0];
        var oriented = Request.Kind is GraphSetKind.OrientedEdges;
        var pairs = Columns("O")
            .Concat(Columns("K"))
            .ToArray();

        // WHY: Only changed-origin reconstruction reads just the endpoints. Explicit old-view
        // reconstruction and public edge projections still require the complete edge layout.
        if (oriented
            && !borrow
            && snapshotPairs is not GraphPairSnapshot.None)
        {
            if (await Tables
                    .TryCapturePairsAsync(
                        snapshotPairs,
                        Identity.Nodes[0],
                        source,
                        Request.Direction,
                        pairs,
                        EndpointStepsProjection(source),
                        cancellationToken)
                    .ConfigureAwait(false) is { } facts)
            {
                _visited = facts;
                _privatePairs = true;

                return true;
            }
        }

        var journal = borrow && Request.Binding.Descriptor.PreferImageJournal;

        if (await SuspectFactsProbe(source, journal)
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        var projection = FactsProjection(source, oriented, borrow, beforeSource);

        if (borrow)
        {
            BorrowFacts(source, projection, journal, beforeSource);

            return true;
        }

        // WHY: The edge result supports both forward and reverse lookup without a node frontier.
        _visited = await Tables
            .CreateLookupAsync(
                oriented
                    ? [pairs, Columns("K")]
                    : [pairs],
                cancellationToken)
            .ConfigureAwait(false);

        if (oriented)
        {
            // WHY: A snapshot of a multigraph consumes only the positive endpoint relation. Parallel
            // edges share one pair, so the copy needs neither their identities nor their number.
            var named = Request.Binding.Descriptor.IsMultigraph;
            await Tables
                .AppendSelectAsync(
                    _visited,
                    named
                        ? pairs
                        : EdgeColumns(true),
                    named
                        ? EndpointPairsProjection(source)
                        : projection,
                    cancellationToken)
                .ConfigureAwait(false);

            return true;
        }

        // WHY: A projected edge snapshot has no frontier. Iterative reverse discovery creates
        // its own lookup on the old snapshot only if a later comparison needs one.
        _next = await Tables
            .CreateLookupAsync([pairs], cancellationToken)
            .ConfigureAwait(false);

        var count = await Tables
            .AppendSelectAsync(Next, pairs, projection, cancellationToken)
            .ConfigureAwait(false);

        await ((GraphRelationalSetTable)Tables)
            .CloseAsync(Next, _visited, null, pairs, cancellationToken)
            .ConfigureAwait(false);

        await Tables
            .ClearAsync(Next, count, cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <summary>Selects one marker per edge row whose projection a join would drop or misclassify.</summary>
    private IQueryable<int> SuspectFactsProbe(
        GraphSourceDescriptor source,
        bool journal
    )
    {
        var row = Expression.Parameter(source.Metadata.ClrType, "original");
        var opposite = Request.Direction is GraphTraversalDirection.Forward
            ? source.TargetKey!
            : source.SourceKey!;

        Expression invalid = Expression.Not(
            Identity.Endpoint(opposite, row)
                .Exists);

        if (journal)
        {
            // WHY: Raw keys are valid comparison operands only if both joins would retain every
            // row. A dangling origin would otherwise enter the journal but not the admitted facts.
            var origin = Request.Direction is GraphTraversalDirection.Forward
                ? source.SourceKey!
                : source.TargetKey!;

            invalid = Expression.OrElse(
                invalid,
                Expression.Not(
                    Identity.Endpoint(origin, row)
                        .Exists));
        }

        if (!Request.Binding.Descriptor.Rules.AllowSelfLoops)
        {
            invalid = Expression.OrElse(
                invalid,
                GraphRelationalCanonicalIdentity.Equal(source.SourceKey!, row, source.TargetKey!, row));
        }

        // WHY: An inner join would silently discard a dangling destination. On any suspect row let the
        // normal ordered scan determine whether it is reachable and which integrity failure takes precedence.
        var suspects = GraphRelationalSourceQuery.Where(Identity.Root(source), Expression.Lambda(invalid, row));

        return GraphRelationalSourceQuery.Select<int>(suspects, Expression.Lambda(Expression.Constant(1), row));
    }

    /// <summary>Projects the endpoints of each original edge and exposes a missing endpoint.</summary>
    private string EndpointStepsProjection(
        GraphSourceDescriptor source
    ) => GraphRelationalFactLayout.Projection(
        Tables,
        Identity.Nodes[0],
        source,
        Request.Direction,
        oriented: false,
        exposeMissing: true);

    /// <summary>Projects each endpoint pair once, independently of the number of parallel edges.</summary>
    private string EndpointPairsProjection(
        GraphSourceDescriptor source
    ) => GraphRelationalFactLayout.Projection(
        Tables,
        Identity.Nodes[0],
        source,
        Request.Direction,
        oriented: false,
        distinct: true);

    private string FactsProjection(
        GraphSourceDescriptor source,
        bool oriented,
        bool borrow,
        Func<GraphSourceDescriptor, string>? beforeSource
    ) => GraphRelationalFactLayout.Projection(
        Tables,
        Identity.Nodes[0],
        source,
        Request.Direction,
        oriented && !borrow,
        beforeSource: borrow
            ? beforeSource
            : null,
        principalJoin: borrow
            ? ((GraphRelationalSetTable)Tables).BorrowedPairJoin
            : "JOIN");

    private void BorrowFacts(
        GraphSourceDescriptor source,
        string projection,
        bool journal,
        Func<GraphSourceDescriptor, string>? beforeSource
    )
    {
        // WHY: The group already owns immutable rollback images. After its callback completes,
        // the protected live rows supply the final side until both closures are materialized.
        // Neither side publishes an edge identity or uses the original row sequence.
        if (journal)
        {
            _journalPairs = GraphRelationalFactLayout.ComparisonProjection(
                Tables,
                Identity.Nodes[0],
                source,
                Request.Direction,
                beforeSource);
        }

        _visited = ((GraphRelationalSetTable)Tables).BorrowPairs(projection);
        _privatePairs = true;
    }
}
