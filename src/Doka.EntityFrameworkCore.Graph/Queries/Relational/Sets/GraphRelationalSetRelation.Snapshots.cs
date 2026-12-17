namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Derives the paired delta of one completed save from its verified edge changes.</summary>
    internal static ValueTask<GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>> FromSavedAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession session,
        GraphRelationalSetStorage changes,
        string address,
        CancellationToken cancellationToken
    ) => BorrowAsync(
        request,
        platform,
        dialect,
        session,
        relation => relation.InitializeSavedAsync(
            changes,
            address,
            callbackCancellationToken => session.Validate(session.Execution, callbackCancellationToken),
            cancellationToken));

    /// <summary>Reconstructs a selected old relation without reopening changed original populations.</summary>
    internal static ValueTask<GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>> FromSnapshotAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession session,
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> nodes,
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> steps,
        CancellationToken cancellationToken,
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? finalFacts = null
    ) => BorrowAsync(
        request,
        platform,
        dialect,
        session,
        relation => relation.InitializeSnapshotAsync(
            nodes,
            steps,
            callbackCancellationToken => session.Validate(session.Execution, callbackCancellationToken),
            dialect.SupportsLongOffsets(session.Context),
            cancellationToken,
            finalFacts));

    /// <summary>Publishes a relation over the borrowed session only after its initialization completes.</summary>
    private static async ValueTask<GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>> BorrowAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession session,
        Func<GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>, Task> initialize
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

            await initialize(relation)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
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

    protected override Expression DefaultOrderValue(
        Expression value,
        GraphPropertyDescriptor property
    ) => _defaultOrderCollations?.TryGetValue(property.Metadata, out var collation) is true
        ? Expression.Call(
            typeof(RelationalDbFunctionsExtensions),
            nameof(RelationalDbFunctionsExtensions.Collate),
            [value.Type],
            Expression.Constant(EF.Functions),
            value,
            Expression.Constant(collation))
        : value;

    private async Task PrepareDefaultOrderAsync(
        CancellationToken cancellationToken
    )
    {
        if (!_dialect.RequiresScalarOrderCollation
            || Request.Kind is GraphSetKind.Edges or GraphSetKind.OrientedEdges or GraphSetKind.Connections)
        {
            return;
        }

        var session = _session as GraphRelationalOwnedReadSession
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Native default ordering requires its actual qualified column owner.");

        // WHY: Inspect the indexed node populations for the exact collation terms required by this relation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < _identity.Nodes.Count; sourceIndex++)
        {
            var source = _identity.Nodes[sourceIndex];

            // WHY: Check indexed source order terms while preserving their coordinate and collation associations.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var orderIndex = 0; orderIndex < source.Order.Count; orderIndex++)
            {
                var property = source.Order[orderIndex].Property.Metadata;
                var mapping = property.GetRelationalTypeMapping();

                if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) != typeof(string)
                    || (_identity.Nodes.Count == 1
                        && source.Key!.Components.Any(component => ReferenceEquals(
                            component.Property?.Metadata,
                            property))))
                {
                    continue;
                }

                var facts = await session
                    .CapturePhysicalCoordinateAsync(Request.Binding.Descriptor, property, cancellationToken)
                    .ConfigureAwait(false);

                var collation = facts.Value.Collation
                    ?? throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "A native scalar text order has no observed column collation.");

                (_defaultOrderCollations ??= []).TryAdd(property, collation);
            }
        }
    }
}
