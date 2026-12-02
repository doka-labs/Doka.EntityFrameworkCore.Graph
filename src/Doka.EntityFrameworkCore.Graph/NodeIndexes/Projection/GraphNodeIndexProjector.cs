namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Resolves bounded reference batches through native scope and identity predicates.</summary>
internal sealed partial class GraphNodeIndexProjector<TResult, TEntity, TProjection>
    where TEntity : class
{
    private readonly GraphNodeIndexProjectionBinding<TResult> _binding;
    private readonly Expression<Func<TEntity, TProjection>> _projection;
    private readonly GraphSourceDescriptor[] _sources;

    internal GraphNodeIndexProjector(
        GraphNodeIndexProjectionBinding<TResult> binding,
        Expression<Func<TEntity, TProjection>> projection
    )
    {
        _binding = binding;
        _projection = projection;

        _sources = binding
            .Index
            .Sources
            .Select(input => binding.Host.Descriptor.Sources
                .Single(source => source.Path == input.SourcePath))
            .Where(source => typeof(TEntity).IsAssignableFrom(source.Metadata.ClrType))

            // WHY: Preserve the LINQ iterator's specialized ToArray materialization and existing allocation strategy.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        if (_sources.Length is 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The requested Host entity type does not participate in this node index.");
        }
    }

    internal IAsyncEnumerable<GraphNodeIndexResolution<TResult, TProjection>> ReadAsync(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => GraphNodeIndexReadOperation.ReadAsync(
        _binding.Host,
        _binding.Platform,
        execution,
        (session, operationCancellationToken) => ReadInSessionAsync(
            session,
            execution,
            operationCancellationToken),
        cancellationToken);

    /// <summary>Requires the bound session and collects every Host root and projection dependency.</summary>
    private GraphRelationalSourceDependencies ReadDependencies(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        _binding.Host.ValidateReferenceAddress();
        session.Validate(execution, cancellationToken);

        if (!ReferenceEquals(session.Context, _binding.Host.Context))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Current Host resolution requires its original bound native session.");
        }

        var dependencies = new GraphRelationalSourceDependencies(_binding.Host.Context.Model);

        // WHY: Qualify current Host roots and their filters in the same native view as the captured index stream.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _sources.Length; index++)
        {
            var roots = GraphRelationalSourceDependencies.CollectSource(_sources[index]);

            // WHY: Traverse the captured indexed metadata without constructing an interface enumerator.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var rootIndex = 0; rootIndex < roots.Count; rootIndex++)
            {
                dependencies.Add(roots[rootIndex]);
            }
        }

        dependencies.Visit(_projection);

        return dependencies;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal async IAsyncEnumerable<GraphNodeIndexResolution<TResult, TProjection>> ReadInSessionAsync(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var dependencies = ReadDependencies(session, execution, cancellationToken);
        await session
            .RequireReadViewAsync(dependencies.Entities, cancellationToken)
            .ConfigureAwait(false);

        var domains = await GraphRelationalNativeGraphDomains
            .OpenAsync(
                session,
                _binding.Host.Descriptor,
                _binding.GraphKey,
                _binding.Platform,
                cancellationToken)
            .ConfigureAwait(false);

        var capacity = execution.RemainingRetainedRecords is { } remaining
            ? (int)Math.Clamp((remaining - 2) / 4, 1, 32)
            : 32;

        execution.Retain(checked(capacity * 2L), GraphRetainedRole.Scratch);
        List<TResult>? batch = null;
        GraphValue<TProjection>[]? current = null;
        IAsyncEnumerator<TResult>? source = null;
        Exception? failure = null;

        try
        {
            try
            {
                batch = new List<TResult>(capacity);
                current = new GraphValue<TProjection>[capacity];
                source = _binding
                    .ReadInSession(session, execution, cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);

                if (source is null)
                {
                    throw new InvalidOperationException("The captured index source did not supply a reader.");
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            while (failure is null
                && batch is not null
                && current is not null
                && source is not null)
            {
                try
                {
                    session.Validate(execution, cancellationToken);
                    batch.Clear();
                    Array.Clear(current);

                    while (batch.Count < capacity
                        && await source
                            .MoveNextAsync()
                            .ConfigureAwait(false))
                    {
                        execution.Checkpoint(cancellationToken);
                        batch.Add(source.Current);
                    }

                    if (batch.Count > 0)
                    {
                        await ResolveBatchAsync(session, domains, batch, current, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                if (failure is not null
                    || batch.Count is 0)
                {
                    break;
                }

                // WHY: Preserve index order and omission; forward failures are captured before cursor cleanup.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < batch.Count; index++)
                {
                    try
                    {
                        session.Validate(execution, cancellationToken);
                    }
                    catch (Exception primary)
                    {
                        failure = primary;
                    }

                    if (failure is not null)
                    {
                        break;
                    }

                    yield return new GraphNodeIndexResolution<TResult, TProjection>(
                        batch[index],
                        current[index]);
                }
            }
        }
        finally
        {
            failure = await GraphReadCleanup
                .CaptureAsync(source, failure)
                .ConfigureAwait(false);

            batch?.Clear();

            if (current is not null)
            {
                Array.Clear(current);
            }

            failure = GraphReadCleanup.Release(execution, checked(capacity * 2L), failure, GraphRetainedRole.Scratch);
            GraphReadCleanup.Throw(failure);
        }
    }

    private async Task ResolveBatchAsync(
        GraphRelationalReadSession session,
        GraphRelationalNativeGraphDomains? domains,
        List<TResult> batch,
        GraphValue<TProjection>[] current,
        CancellationToken cancellationToken
    )
    {
        // WHY: Each compatible source uses one set-based statement for the bounded batch, never one per node.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceOrdinal = 0; sourceOrdinal < _sources.Length; sourceOrdinal++)
        {
            var query = Project(_sources[sourceOrdinal], domains, batch, session.Execution);
            var rows = GraphNodeIndexReadOperation.ReadInSessionAsync(
                session,
                session.Execution,
                _ => query.AsAsyncEnumerable(),
                row => ApplyCurrent(row, batch.Count, current, session.Execution),
                cancellationToken);

            // WHY: Mapping fills bounded result slots inside the cursor owner so its failures survive cleanup.
            // Keep the demand token explicit even though this source already captures the same token.
            // ReSharper disable once RedundantWithCancellation
            await foreach (var _ in rows
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false)) { }
        }
    }

    private static bool ApplyCurrent(
        GraphNodeIndexProjectionRow<TProjection> row,
        int count,
        GraphValue<TProjection>[] current,
        GraphExecutionScope execution
    )
    {
        var mask = (uint)row.LowerMask | ((ulong)(uint)row.UpperMask << 16);

        while (mask is not 0)
        {
            execution.AcquireTransition();
            var slot = BitOperations.TrailingZeroCount(mask);
            mask &= mask - 1;

            if (slot >= count
                || current[slot].IsSpecified)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A current Host node does not resolve to one unambiguous index reference.");
            }

            current[slot] = GraphValue.Specified(row.Value);
        }

        return true;
    }
}
