namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Shares generation lifecycle semantics between spatial and ordered access without a second write engine.
/// </summary>
internal static class GraphNodeIndexAccessOperations<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal static async Task<TSnapshot> RefreshAsync<TSnapshot>(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphMutationBinding<TGraphKey> mutation,
        Func<GraphNodeIndexBinding<TGraphKey, TNodeKey>, GraphRelationalReadSession,
            CancellationToken, ValueTask<TSnapshot>> build,
        Action<TSnapshot> invalidate,
        CancellationToken cancellationToken
    )
        where TSnapshot : class
    {
        binding.Validate();
        TSnapshot? produced = null;

        if (binding.Descriptor is
            { Storage: GraphNodeIndexStorage.Process, Visibility: GraphNodeIndexVisibility.Fixed })
        {
            var slot = GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Get(binding);
            var previous = slot.Generation;
            var previousRevision = slot.Revision;

            try
            {
                var execution = new GraphExecutionScope(binding.Execution.Options, cancellationToken);

                return await GraphNodeIndexReadOperation
                    .RunAsync(
                        binding.Host,
                        binding.Platform,
                        execution,
                        async (session, operationCancellationToken) =>
                        {
                            produced = await build(binding, session, operationCancellationToken)
                                .ConfigureAwait(false);

                            return produced;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                slot.Generation = previous;
                slot.Revision = previousRevision;
                ReleaseFailed();

                throw;
            }
        }

        try
        {
            return await GraphNodeIndexLifecycle
                .RunAsync(
                    mutation,
                    binding.Descriptor,
                    async (session, _, operationCancellationToken) =>
                    {
                        if (binding.Descriptor is
                            {
                                Storage: GraphNodeIndexStorage.Process,
                                Visibility: GraphNodeIndexVisibility.Synchronous,
                            })
                        {
                            await new GraphNodeIndexRevision<TGraphKey, TNodeKey>(binding, session)
                                .InitializeAsync(operationCancellationToken)
                                .ConfigureAwait(false);
                        }

                        produced = await build(binding, session, operationCancellationToken)
                            .ConfigureAwait(false);

                        return produced;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            ReleaseFailed();

            throw;
        }

        void ReleaseFailed()
        {
            if (produced is { } failed)
            {
                invalidate(failed);
                (failed as IDisposable)?.Dispose();
            }
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static async Task<TSnapshot> OpenAsync<TSnapshot>(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Func<GraphNodeIndexBinding<TGraphKey, TNodeKey>, GraphRelationalReadSession,
            CancellationToken, ValueTask<TSnapshot>> build,
        Func<GraphNodeIndexBinding<TGraphKey, TNodeKey>, GraphNodeIndexStoredGeneration, TSnapshot> stored,
        Func<GraphNodeIndexBinding<TGraphKey, TNodeKey>, TSnapshot, TSnapshot> rebind,
        CancellationToken cancellationToken
    )
        where TSnapshot : class
    {
        binding.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        if (binding.Descriptor is
            { Storage: GraphNodeIndexStorage.Process, Visibility: GraphNodeIndexVisibility.Fixed })
        {
            return Process(binding, rebind);
        }

        var execution = new GraphExecutionScope(binding.Execution.Options, cancellationToken);
        var slot = binding.Descriptor.Storage is GraphNodeIndexStorage.Process
            ? GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Get(binding)
            : null;

        var previous = slot?.Generation;
        var previousRevision = slot?.Revision;
        TSnapshot? opened = null;
        var inactiveOwner = false;

        try
        {
            return await GraphNodeIndexReadOperation
                .RunAsync(
                    binding.Host,
                    binding.Platform,
                    execution,
                    async (session, operationCancellationToken) =>
                    {
                        if (binding.Descriptor.Storage is GraphNodeIndexStorage.Database)
                        {
                            var store = new GraphNodeIndexGenerationStore<TNodeKey>(
                                binding.Host,
                                binding.Descriptor,
                                binding.GraphInstance,
                                session);

                            var generation = await store
                                    .ReadActiveAsync(operationCancellationToken)
                                    .ConfigureAwait(false)
                                ?? throw Inactive();

                            opened = stored(binding, generation);

                            return opened;
                        }

                        var owner = slot ?? throw new InvalidOperationException("The process index owner is missing.");
                        var revision = await new GraphNodeIndexRevision<TGraphKey, TNodeKey>(binding, session)
                            .ReadAsync(operationCancellationToken)
                            .ConfigureAwait(false);

                        if (revision is null)
                        {
                            owner.Generation = null;
                            owner.Revision = null;
                            inactiveOwner = true;

                            throw Inactive();
                        }

                        if (owner.Generation is null
                            || owner.Revision != revision)
                        {
                            // WHY: Transactional revision tokens rewind on Host rollback and detect other coordinated
                            // writers.
                            // Catch-up replaces only this context's cache, never another reader's captured generation.
                            opened = await build(binding, session, operationCancellationToken)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            opened = Process(binding, rebind);
                        }

                        return opened;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            if (slot is not null
                && !inactiveOwner)
            {
                slot.Generation = previous;
                slot.Revision = previousRevision;
            }

            (opened as IDisposable)?.Dispose();

            throw;
        }
    }

    private static TSnapshot Process<TSnapshot>(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Func<GraphNodeIndexBinding<TGraphKey, TNodeKey>, TSnapshot, TSnapshot> rebind
    )
        where TSnapshot : class
    {
        var current = GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Get(binding)
            .Generation;

        return current is TSnapshot snapshot
            ? rebind(binding, snapshot)
            : throw Inactive();
    }

    internal static async Task RetireAsync(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphMutationBinding<TGraphKey> mutation,
        Guid generation,
        CancellationToken cancellationToken
    )
    {
        binding.Validate();

        if (binding.Descriptor.Storage is not GraphNodeIndexStorage.Database)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Process snapshots have caller-owned lifetimes; explicit retirement applies to persisted generations.");
        }

        await GraphNodeIndexLifecycle
            .RunAsync(
                mutation,
                binding.Descriptor,
                async (session, _, operationCancellationToken) =>
                {
                    GraphNodeIndexReaderPins<TGraphKey, TNodeKey>.RequireQuiescent(binding, generation);
                    var store = new GraphNodeIndexGenerationStore<TNodeKey>(
                        binding.Host,
                        binding.Descriptor,
                        binding.GraphInstance,
                        session);

                    await store
                        .RemoveGenerationAsync(generation, operationCancellationToken)
                        .ConfigureAwait(false);

                    return true;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task DropAsync(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphMutationBinding<TGraphKey> mutation,
        CancellationToken cancellationToken
    )
    {
        binding.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        if (binding.Descriptor is
            { Storage: GraphNodeIndexStorage.Process, Visibility: GraphNodeIndexVisibility.Fixed })
        {
            GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Get(binding)
                .Generation = null;

            return;
        }

        await GraphNodeIndexLifecycle
            .RunAsync(
                mutation,
                binding.Descriptor,
                async (session, _, operationCancellationToken) =>
                {
                    if (binding.Descriptor.Storage is GraphNodeIndexStorage.Database)
                    {
                        GraphNodeIndexReaderPins<TGraphKey, TNodeKey>.RequireQuiescent(binding, null);
                        var store = new GraphNodeIndexGenerationStore<TNodeKey>(
                            binding.Host,
                            binding.Descriptor,
                            binding.GraphInstance,
                            session);

                        await store
                            .DropAsync(operationCancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await new GraphNodeIndexRevision<TGraphKey, TNodeKey>(binding, session)
                            .DropAsync(operationCancellationToken)
                            .ConfigureAwait(false);

                        GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Clear(binding, session);
                    }

                    return true;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static GraphQueryException Inactive() => new(
        GraphQueryFailureReason.InvalidRequest,
        "The selected node index has no explicitly initialized active generation.");
}
