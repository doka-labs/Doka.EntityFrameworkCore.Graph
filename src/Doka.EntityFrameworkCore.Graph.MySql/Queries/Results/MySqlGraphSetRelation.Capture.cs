namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
{
    internal string? SplitJournalTable => Tables.SplitJournalTable;
    internal MySqlGraphPairProjection? PairProjectionReceipt => Tables.PairProjectionReceipt;
    internal bool NoAdditions => Tables.NoAdditions;
    internal bool NoRemovals => Tables.NoRemovals;

    protected override async ValueTask<GraphRelationalSetAdjacency?> AdjacencyAsync(
        CancellationToken cancellationToken
    )
    {
        var adjacency = await _source
            .AdjacencyAsync(cancellationToken)
            .ConfigureAwait(false);

        return adjacency is null
            ? null
            : new AdjacencyAdapter(adjacency);
    }

    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> CaptureAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphMutationScope frame,
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken,
        GraphPairSnapshot snapshotPairs = GraphPairSnapshot.None
    )
    {
        var session = await MySqlGraphSession
            .BorrowAsync(frame, request.Binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        return await OpenAsync(request, session, cancellationToken, protection, snapshotPairs)
            .ConfigureAwait(false);
    }

    /// <summary>Publishes the journal delta before the native marker is released.</summary>
    internal static async Task<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> FromJournalAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphMutationScope frame,
        MySqlGraphJournalLease journal,
        bool inline,
        CancellationToken cancellationToken
    )
    {
        var session = await MySqlGraphSession
            .BorrowAsync(frame, request.Binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        source.Borrow(session);
        var relation = new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);

        try
        {
            var address = await relation
                .Tables
                .CaptureJournalAsync(journal, inline, cancellationToken)
                .ConfigureAwait(false);

            relation.PublishPairedDelta(address);

            return relation;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(relation, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    /// <summary>Reconstructs old selected pairs from captured native facts under the same mutation owner.</summary>
    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> FromSnapshotAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphMutationScope frame,
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> nodes,
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> steps,
        CancellationToken cancellationToken,
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>? finalFacts = null,
        bool inline = false
    )
    {
        var session = await MySqlGraphSession
            .BorrowAsync(frame, request.Binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        source.Borrow(session);
        var relation = new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);

        try
        {
            relation.Tables.InlineSnapshot = inline
                && finalFacts is not null
                && !session.Descriptor.Workset.IsInstalled
                && session.RuntimeFacts.IsMariaDb;

            var longOffsets = session.Context.GetService<IQueryCompilationContextFactory>()
                is MySqlGraphPagingCompilationContextFactory { IsQualified: true };

            await relation
                .InitializeSnapshotAsync(nodes, steps, session.Validate, longOffsets, cancellationToken, finalFacts)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(relation, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    /// <summary>Publishes an empty final relation only after actual same-frame instance retirement proof.</summary>
    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> CaptureEmptyAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphMutationScope frame,
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationScope.EndedInstance evidence,
        CancellationToken cancellationToken
    )
    {
        await evidence
            .RequireCurrentAsync(
                frame,
                request.Binding.HostBinding,
                request.Binding.GraphInstance,
                cancellationToken)
            .ConfigureAwait(false);

        protection.ValidateSourceOperand(frame);
        var session = await MySqlGraphSession
            .BorrowAsync(frame, request.Binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        source.Borrow(session);
        var relation = new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);

        try
        {
            await relation
                .InitializeEmptyAsync(cancellationToken)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup
                .CaptureAsync(relation, primary)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }
}
