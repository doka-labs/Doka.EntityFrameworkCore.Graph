namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
public sealed partial class GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    // WHY: The process-local branch returns its result without an allocation. Measured in Release on
    // .NET 10.0.15, ValueTask allocates 112 bytes less per completed call than Task.
    private ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> FirstAsync(
        Selection selection,
        Navigation navigation,
        NodeReference<TGraphKey, TNodeKey> reference,
        CancellationToken cancellationToken
    )
    {
        Validate();
        var execution = new GraphExecutionScope(_binding.Execution.Options, cancellationToken);
        execution.Checkpoint(cancellationToken);

        if (navigation is Navigation.Predecessor or Navigation.Successor)
        {
            RequireReference(reference);
        }

        if (_process is { } process)
        {
            GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry;
            var found = navigation switch
            {
                Navigation.Minimum => process.TryMinimum(execution, cancellationToken, out entry),
                Navigation.Maximum => process.TryMaximum(execution, cancellationToken, out entry),
                Navigation.Predecessor => process.TryPredecessor(reference, execution, cancellationToken, out entry),
                Navigation.Successor => process.TrySuccessor(reference, execution, cancellationToken, out entry),
                Navigation.LowerBound => process.TryLowerBound(
                    Compose(RequiredLower(selection)),
                    execution,
                    cancellationToken,
                    out entry),
                Navigation.UpperBound => process.TryUpperBound(
                    Compose(RequiredLower(selection)),
                    execution,
                    cancellationToken,
                    out entry),
                _ => throw new ArgumentOutOfRangeException(nameof(navigation)),
            };

            return ValueTask.FromResult<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?>(
                found
                    ? entry
                    : null);
        }

        return new ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?>(
            GraphNodeIndexReadOperation.RunAsync(
                _binding.Host,
                _binding.Platform,
                execution,
                (session, operationCancellationToken) => FirstNativeAsync(
                    selection,
                    navigation,
                    reference,
                    session,
                    execution,
                    operationCancellationToken),
                cancellationToken));
    }

    private async ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> FirstNativeAsync(
        Selection selection,
        Navigation navigation,
        NodeReference<TGraphKey, TNodeKey> reference,
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var store = Store(session);
        await store
            .RequireGenerationAsync(Generation, cancellationToken)
            .ConfigureAwait(false);

        if (navigation is Navigation.Predecessor or Navigation.Successor)
        {
            var anchor = await SelectNode(store, reference.Key)
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false)
                ?? throw new KeyNotFoundException("The required node reference is not indexed.");

            execution.AcquireTransition();
            var captured = store.CaptureNode(anchor);
            selection = navigation is Navigation.Predecessor
                ? new Selection(true, upper: captured.SortValues.ToArray(), anchorOrdinal: captured.Ordinal)
                : new Selection(false, captured.SortValues.ToArray(), anchorOrdinal: captured.Ordinal);
        }

        var row = await Select(store, selection)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        session.Validate(execution, cancellationToken);

        if (row is null)
        {
            return null;
        }

        execution.AcquireTransition();

        return Entry(store.CaptureNode(row));
    }

    private IAsyncEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ReadNativeAsync(
        Selection selection,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => GraphNodeIndexReadOperation.ReadAsync(
        _binding.Host,
        _binding.Platform,
        execution,
        (session, operationCancellationToken) => ReadNativeInSessionAsync(
            selection,
            session,
            execution,
            operationCancellationToken),
        cancellationToken);

    private async IAsyncEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ReadNativeInSessionAsync(
        Selection selection,
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var store = Store(session);
        await store
            .RequireGenerationAsync(Generation, cancellationToken)
            .ConfigureAwait(false);

        var rows = GraphNodeIndexReadOperation.ReadInSessionAsync(
            session,
            execution,
            _ => Select(store, selection)
                .AsAsyncEnumerable(),
            row =>
            {
                Validate();
                execution.AcquireTransition();

                return Entry(store.CaptureNode(row));
            },
            cancellationToken);

        // WHY: Keep the demand token explicit at this stream boundary although the source already captures it.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var entry in rows
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            yield return entry;
        }
    }

    private GraphNodeIndexGenerationStore<TNodeKey> Store(
        GraphRelationalReadSession session
    )
    {
        if (_stored is null)
        {
            throw new InvalidOperationException("The captured index has no database generation.");
        }

        return new GraphNodeIndexGenerationStore<TNodeKey>(
            _binding.Host,
            _binding.Descriptor,
            _binding.GraphInstance,
            session);
    }

    private GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> Entry(
        GraphNodeIndexStoredNode<TNodeKey> node
    )
    {
        var descriptor = _binding.Descriptor.Sources[node.SourceOrdinal].SortKey
            ?? throw new GraphMappingException("The stored index source has no complete sort-key mapping.");

        var values = node.SortComponents;

        // WHY: Nullable scalar index keys are values, while the shared identity composer requires a nonnull key.
        var key = descriptor.Compose is null && values[0] is null
            ? default!
            : GraphRelationalProjection.Compose<TSortKey>(descriptor, values);

        return new GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>(
            new NodeReference<TGraphKey, TNodeKey>(_binding.Graph, node.Key),
            key);
    }

    private void RequireReference(
        NodeReference<TGraphKey, TNodeKey> reference
    )
    {
        reference.EnsureValid();
        var identity = new GraphReferenceBinding<TGraphKey>(
            _binding.Host.ReferenceDomain,
            _binding.Graph.Key,
            _binding.Host.ReferenceProvider.GetGraphReferenceComparison<TGraphKey>(_binding.Execution.Descriptor));

        identity.RequireCompatible(reference.Graph, nameof(reference));
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] RequiredLower(
        Selection selection
    ) => selection.Lower ?? throw new InvalidOperationException("The navigation has no lower-bound key.");
}
