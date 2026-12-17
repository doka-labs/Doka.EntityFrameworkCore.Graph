namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    internal override GraphSupport InspectGroup<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? delta,
        bool direct
    )
    {
        binding.Validate();
        delta?.RequireBinding(binding);

        return QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(binding);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal override Task<GraphGroupReceipt> ExecuteGroupAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> writer,
        Func<GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task> work,
        Func<GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task>? consume,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? delta,
        bool direct,
        bool saved,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(work);
        delta?.RequireBinding(writer.Binding);
        GraphQueryQualification.EnsureExecutable(
            InspectGroup<TGraphKey, TNodeKey, TEdgeKey>(writer.Binding, delta, direct));

        if (_active is not null)
        {
            throw new InvalidOperationException("An explicit mutation group cannot nest inside another frame.");
        }

        return RunAsync(
            writer.Binding,
            async (store, callbackCancellationToken) =>
            {
                // WHY: One save verifies every changed row against its own image. Only a group of arbitrary work
                // needs a copy of the whole graph, both for its old view and for its rollback.
                var derived = saved
                    && delta is not null
                    && await GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey>
                        .TryPrepareSavedAsync(delta, writer.Binding, store, callbackCancellationToken)
                        .ConfigureAwait(false);

                if (!derived)
                {
                    await store
                        .PrepareDatabaseBeforeImagesAsync(callbackCancellationToken)
                        .ConfigureAwait(false);
                }

                var frame = _active ?? throw GraphRelationalMutationRows.Invariant("The actual group frame is absent.");
                GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>? directEffects = null;
                GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey>? capture = null;

                if (direct || derived)
                {
                    directEffects = await OwnAsync(
                            await GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>
                                .OpenAsync(
                                    writer.Binding,
                                    store.ReadSession,
                                    store.ReadPlatform,
                                    callbackCancellationToken)
                                .ConfigureAwait(false))
                        .ConfigureAwait(false);

                    frame.Direct = directEffects;
                }

                if (delta is not null)
                {
                    // WHY: Exact deltas evaluate their own requested initial relation. Admission needs
                    // the current publication tuple, not an unrelated full population maintenance audit.
                    await GraphRelationalAdjacencyState
                        .PrepareInsertAsync(store, callbackCancellationToken)
                        .ConfigureAwait(false);

                    capture = await OwnAsync(
                            derived && directEffects is not null
                                ? GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey>.OpenSaved(
                                    delta,
                                    writer.Binding,
                                    store,
                                    directEffects)
                                : await GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey>
                                    .OpenAsync(delta, writer.Binding, store, callbackCancellationToken)
                                    .ConfigureAwait(false))
                        .ConfigureAwait(false);
                }

                await work(writer, callbackCancellationToken)
                    .ConfigureAwait(false);

                GraphReadCleanup.Throw(frame.Failure);
                var receipt = new GraphGroupReceipt(frame.Completed, frame.Changed);

                if (consume is not null)
                {
                    var lifetime = frame.EffectLifetime ??= new GraphEffectLifetime();
                    frame.Handing = true;

                    try
                    {
                        var reachable = capture is null
                            ? null
                            : await capture
                                .FinishAsync(
                                    currentCancellationToken => ValidateEffects(frame, currentCancellationToken),
                                    lifetime,
                                    callbackCancellationToken,
                                    frame.Ended)
                                .ConfigureAwait(false);

                        var changes = directEffects is null || !direct
                            ? null
                            : await directEffects
                                .PublishDirectAsync(
                                    currentCancellationToken => ValidateEffects(frame, currentCancellationToken),
                                    lifetime,
                                    callbackCancellationToken)
                                .ConfigureAwait(false);

                        await consume(
                                new GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>(
                                    receipt,
                                    reachable,
                                    changes,
                                    lifetime),
                                callbackCancellationToken)
                            .ConfigureAwait(false);
                    }
                    finally
                    {
                        frame.Handing = false;
                    }
                }

                return receipt;
            },
            cancellationToken,
            allowChildren: true);
    }
}
