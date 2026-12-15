namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: Only an unmetered journal inspection owns the same anchor, source mapping and
    // transaction across the entire local operation. A previous local writer cannot lend facts.
    private bool IsJournalChild => _acquisitionKind is AcquisitionKind.Local
        && _sourceGuard is null
        && Frame is
        {
            Journal: { } journal,
            LocalScopeOwner:
            {
                _acquisitionKind: AcquisitionKind.Inspection, _disposed: false, _invalidated: false,
            } inspection,
            Execution:
            {
                HasElapsedTimeLimit: false, Observations: null, RemainingTransitions: null,
                RemainingRetainedRecords: null,
            },
        }
        && ReferenceEquals(inspection._binding, _binding)
        && Equals(GraphKey.UntypedValue, journal.GraphKey);

    /// <summary>Acquires actual current graph/endpoints/originals and complete logical addition guards.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => LocalCoreAsync(frame, request, null, cancellationToken, acquired);

    /// <summary>Consumes the real already protected closure before reading current source participants.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(guard);

        return LocalCoreAsync(frame, request, guard, cancellationToken, acquired);
    }

    private static async ValueTask<MySqlGraphWriteProtection> LocalCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                request.Binding.HostBinding,
                request.Binding.GraphInstance,
                request,
                AcquisitionKind.Local,
                cancellationToken,
                guard,
                acquired: acquired)
            .ConfigureAwait(false);

        var transferred = acquired is not null;

        try
        {
            protection._additionKey = request.KeyCarrier;
            protection.From = await protection
                .RequireNodeAsync(request.SourceCarrier, cancellationToken)
                .ConfigureAwait(false);

            protection.To = await protection
                .RequireNodeAsync(request.TargetCarrier, cancellationToken)
                .ConfigureAwait(false);

            var kind = request.Binding.ResolveKind(request.Structure);
            var sameOperands = protection.CanReuseEndpoints<TNodeKey>()
                && request.Key is SimpleEdgeKey<TNodeKey> simple
                && EqualityComparer<TNodeKey>.Default.Equals(simple.First, request.Structure.Source)
                && EqualityComparer<TNodeKey>.Default.Equals(simple.Second, request.Structure.Target);

            await protection
                .ResolveOriginalsAsync<TNodeKey, TEdgeKey>(request.Key, kind, sameOperands, cancellationToken)
                .ConfigureAwait(false);

            await protection
                .LockLogicalAsync(request.Key, cancellationToken)
                .ConfigureAwait(false);

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            if (!transferred)
            {
                var cleanup = GraphReadCleanup.Capture(protection, null);

                if (cleanup is not null)
                {
                    frame.Boundary.RecordCleanup(cleanup);
                }
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    /// <summary>Protects a complete logical removal even when no participating original is found.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => LocalCoreAsync(frame, request, null, cancellationToken, acquired);

    /// <summary>Consumes the real already protected closure before reading current source participants.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(guard);

        return LocalCoreAsync(frame, request, guard, cancellationToken, acquired);
    }

    private static async ValueTask<MySqlGraphWriteProtection> LocalCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                request.Binding.HostBinding,
                request.Binding.GraphInstance,
                request,
                AcquisitionKind.Local,
                cancellationToken,
                guard,
                acquired: acquired)
            .ConfigureAwait(false);

        var transferred = acquired is not null;

        try
        {
            EdgeKind? kind = null;

            if (!protection.Descriptor.IsMultigraph)
            {
                if (request.Key is not SimpleEdgeKey<TNodeKey> simple)
                {
                    throw Invariant("A simple writer requires its complete structural edge key.");
                }

                simple.EnsureValid();
                protection.From = await protection
                    .RequireNodeAsync(GraphSourceKey.Of(simple.First), cancellationToken)
                    .ConfigureAwait(false);

                protection.To = await protection
                    .RequireNodeAsync(GraphSourceKey.Of(simple.Second), cancellationToken)
                    .ConfigureAwait(false);

                kind = simple.Kind;
            }

            await protection
                .ResolveOriginalsAsync<TNodeKey, TEdgeKey>(
                    request.Key,
                    kind,
                    protection.CanReuseEndpoints<TNodeKey>(),
                    cancellationToken)
                .ConfigureAwait(false);

            await protection
                .LockLogicalAsync(request.Key, cancellationToken)
                .ConfigureAwait(false);

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            if (!transferred)
            {
                var cleanup = GraphReadCleanup.Capture(protection, null);

                if (cleanup is not null)
                {
                    frame.Boundary.RecordCleanup(cleanup);
                }
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }
}
