namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphRelationalMutationExecutor
{
    /// <summary>Separates qualified local readback bundling from online, proof and direct-group publication.</summary>
    private bool CanBundleGenerated<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationStore store
    )
        where TGraphKey : notnull => binding.Options.Algorithms?.MutationComparison?.GeneratedCapture
            is GraphGeneratedCaptureStrategy.BundledReadback
        && store.SupportsBundledGeneratedReadback
        && GraphGeneratedBatchQualification.IsLocal(binding.HostBinding, binding.VersionPreconditions.Count)
        && _active?.Direct is null;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Retains actual insert receipts and resolves complete originals in bounded native batches.</summary>
    private async ValueTask<long> CreateBundledAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphRelationalMutationStore store,
        GraphRelationalMutationInputStage stage,
        GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> layout,
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>? outputs,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        const int maximum = 16;
        var pending = new List<(GraphGeneratedLocator Locator, PreparedEdge Prepared)>(maximum);
        var count = 0L;
        store.Execution.Retain(1);

        try
        {
            await foreach (var row in stage
                .ReadAsync(cancellationToken)

                // WHY: ReadAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                var normalized = layout.Restore(row.Values, default!);
                var input = layout.Input(row.Values);
                var kind = request.Binding.ResolveKind(normalized.Structure);
                using var from = await RequiredNodeAsync(
                        store,
                        request.Binding.GraphInstance,
                        normalized.SourceCarrier,
                        cancellationToken)
                    .ConfigureAwait(false);

                using var to = await RequiredNodeAsync(
                        store,
                        request.Binding.GraphInstance,
                        normalized.TargetCarrier,
                        cancellationToken)
                    .ConfigureAwait(false);

                var first = await store
                    .ReadKeyAsync(from, from.Source.Key!, cancellationToken)
                    .ConfigureAwait(false);

                var second = await store
                    .ReadKeyAsync(to, to.Source.Key!, cancellationToken)
                    .ConfigureAwait(false);

                var self = await GraphRelationalMutationRows
                    .KeyMatchesAsync(store, to, to.Source.Key!, first, cancellationToken)
                    .ConfigureAwait(false);

                request.Binding.Descriptor.Rules.ValidateEdge(kind, self);
                var prepared = await PrepareEdgeAsync(
                        store,
                        request.Binding.GraphInstance,
                        null,
                        first,
                        second,
                        kind,
                        input,
                        cancellationToken)
                    .ConfigureAwait(false);

                GraphGeneratedLocator? locator = null;
                var adopted = false;

                try
                {
                    var physical = prepared.Source.Metadata.FindPrimaryKey()
                            ?.Properties
                        ?? throw GraphRelationalMutationRows.Invariant("Generated output has no full locator.");

                    var actual = await store
                        .InsertAsync(prepared.Source, prepared.Values, physical, cancellationToken)
                        .ConfigureAwait(false);

                    locator = new GraphGeneratedLocator(row.Ordinal, actual, store.Execution);
                    pending.Add((locator, prepared));
                    locator = null;
                    adopted = true;
                }
                finally
                {
                    locator?.Dispose();

                    if (!adopted)
                    {
                        prepared.Dispose();
                    }
                }

                if (pending.Count == maximum)
                {
                    count = checked(count
                        + await FlushBundledAsync(
                                store,
                                request.Binding,
                                outputs,
                                pending,
                                cancellationToken)
                            .ConfigureAwait(false));
                }
            }

            count = checked(count
                + await FlushBundledAsync(
                        store,
                        request.Binding,
                        outputs,
                        pending,
                        cancellationToken)
                    .ConfigureAwait(false));

            return count;
        }
        finally
        {
            ClearPending(pending);
            store.Execution.Release(1);
        }
    }

    /// <summary>Reads the pending originals back in one native batch and records each as an added edge.</summary>
    private async ValueTask<long> FlushBundledAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>? outputs,
        List<(GraphGeneratedLocator Locator, PreparedEdge Prepared)> pending,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (pending.Count == 0)
        {
            return 0;
        }

        var count = 0L;
        var locators = Locators(pending);

        store.Execution.Retain(locators.Length + 1L);

        try
        {
            var source = pending[0].Prepared.Source;

            await foreach (var output in store
                .ReadGeneratedBatchAsync(source, locators, cancellationToken)

                // WHY: ReadGeneratedBatchAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using var original = output.Row;
                var selected = pending.FindIndex(item => item.Locator.Ordinal == output.Ordinal);

                if (selected < 0)
                {
                    throw GraphRelationalMutationRows.Invariant("Generated output lost its actual input.");
                }

                var claims = pending[selected].Prepared.Claims;

                if (claims is not null
                    && !await store
                        .MatchAsync(original, claims.Values, cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw GraphRelationalMutationRows.Invariant("A generated original changed its mapped claims.");
                }

                var reference = await GraphRelationalMutationRows
                    .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                        store,
                        binding,
                        original,
                        cancellationToken)
                    .ConfigureAwait(false);

                await store
                    .FinishDerivedStateAsync(null, original, cancellationToken)
                    .ConfigureAwait(false);

                await store
                    .RecordChangedAsync<TEdgeKey>(GraphSourceKind.Edge, cancellationToken)
                    .ConfigureAwait(false);

                Changed();
                await RecordDirectAsync(GraphDirectEdgeChangeKind.Added, reference, cancellationToken)
                    .ConfigureAwait(false);

                if (outputs is not null)
                {
                    await outputs
                        .RecordDirectAsync(
                            new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                                output.Ordinal,
                                GraphDirectEdgeChangeKind.Added,
                                reference),
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                count = checked(count + 1);
            }
        }
        finally
        {
            store.Execution.Release(locators.Length + 1L);
        }

        ClearPending(pending);

        return count;
    }

    private static GraphGeneratedLocator[] Locators(
        List<(GraphGeneratedLocator Locator, PreparedEdge Prepared)> pending
    )
    {
        var locators = new GraphGeneratedLocator[pending.Count];

        for (var index = 0; index < locators.Length; index++)
        {
            locators[index] = pending[index].Locator;
        }

        return locators;
    }

    private static void ClearPending(
        List<(GraphGeneratedLocator Locator, PreparedEdge Prepared)> pending
    )
    {
        for (var index = 0; index < pending.Count; index++)
        {
            pending[index]
                .Locator
                .Dispose();

            pending[index]
                .Prepared
                .Dispose();
        }

        pending.Clear();
    }
}
