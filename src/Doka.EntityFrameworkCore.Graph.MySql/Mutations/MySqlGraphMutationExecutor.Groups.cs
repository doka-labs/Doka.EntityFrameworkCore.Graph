namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    internal MySqlGraphMutationGroup? ActiveGroup { get; set; }

    internal override GraphSupport InspectGroup<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? delta,
        bool direct
    ) => GraphQueryQualification.Combine(
        InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(binding, GraphEdgeMutationOperation.Ensure, null, null),
        MySqlGraphEdgeWriter.Inspect(binding, requireOriginalSource: false));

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
        cancellationToken.ThrowIfCancellationRequested();
        writer.Binding.HostBinding.ValidateReferenceAddress();
        delta?.RequireBinding(writer.Binding);
        delta?.Binding.RequireSameGraph(writer.Binding);
        GraphQueryQualification.EnsureExecutable(
            InspectGroup<TGraphKey, TNodeKey, TEdgeKey>(writer.Binding, delta, direct));

        if (ActiveGroup is not null)
        {
            throw new InvalidOperationException("An explicit mutation group cannot nest inside another group.");
        }

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new GroupUnit<TGraphKey, TNodeKey, TEdgeKey>(
                writer,
                work,
                consume,
                delta,
                direct,
                saved,
                cancellationToken),
            cancellationToken);
    }

    private sealed class
        GroupUnit<TGraphKey, TNodeKey, TEdgeKey> : MySqlGraphEdgeWriter.Unit<TGraphKey, GraphGroupReceipt>,
        MySqlGraphMutationGroup.ICapture
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly Func<GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task>? _consume;
        private readonly GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? _delta;
        private readonly bool _exposeDirect;
        private readonly bool _saved;
        private readonly Func<GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task> _work;
        private readonly GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> _writer;
        private MySqlGraphMutationDelta<TGraphKey, TNodeKey, TEdgeKey>? _capture;
        private MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>? _direct;
        private MySqlGraphWriteProtection.MaintenanceScope? _inspection;

        internal GroupUnit(
            GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> writer,
            Func<GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task> work,
            Func<GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task>? consume,
            GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? delta,
            bool direct,
            bool saved,
            CancellationToken cancellationToken
        ) : base(
            writer.Binding,
            cancellationToken,
            delta is null
                ? null
                : new GraphExecutionScope(
                    GraphQueryOptions.Resolve(delta.Options, writer.Binding.Options, writer.Binding.Options),
                    cancellationToken))
        {
            _writer = writer;
            _work = work;
            _consume = consume;
            _delta = delta;
            _exposeDirect = direct;
            _saved = saved && delta is not null;

            // WHY: The delta of a saved group derives the old view from the verified direct changes.
            CaptureDirect = direct || _saved;
        }

        public bool CaptureDirect { get; }

        private GraphSourceDescriptor[] GroupSources() => Binding
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge)
            .ToArray();

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<GraphGroupReceipt> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            if (_delta is not null
                && SourceGuard is null)
            {
                scope.Journal = await MySqlGraphJournalLease
                    .TryBindAsync(scope, OperationBinding, _delta, cancellationToken)
                    .ConfigureAwait(false);

                if (_saved && scope.Journal is null)
                {
                    scope.SavedChanges = await MySqlGraphJournalLease
                        .TryBindSavedAsync(scope, OperationBinding, _delta, cancellationToken)
                        .ConfigureAwait(false);
                }

                // WHY: The first range check can sample transaction activity and inspect
                // the complete source layout together. Never lend that sample to a child.
                scope.BatchSourceInventory = scope.Journal is null
                    && scope.Execution is
                    {
                        Observations: null, RemainingTransitions: null, RemainingRetainedRecords: null,
                        HasElapsedTimeLimit: false,
                    };
            }

            _inspection = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    OperationBinding.Graph.Key,
                    GroupSources(),
                    SourceGuard,
                    cancellationToken)
                .ConfigureAwait(false);

            Protection = _inspection.Protection;
            await RequireGroupVersionAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            var group = Active(scope);

            if (CaptureDirect)
            {
                _direct = await MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>
                    .OpenAsync(OperationBinding, scope, cancellationToken, allowBuffer: _delta is not null)
                    .ConfigureAwait(false);

                group.AttachDirect(_direct);
            }

            if (_delta is not null)
            {
                _capture = await MySqlGraphMutationDelta<TGraphKey, TNodeKey, TEdgeKey>
                    .OpenAsync(_delta, OperationBinding, scope, Protection, cancellationToken)
                    .ConfigureAwait(false);
            }

            await _work(_writer, cancellationToken)
                .ConfigureAwait(false);

            group.ThrowIfFailed();
            scope.Validate(cancellationToken);
            GraphReachabilityDelta<TGraphKey, TNodeKey>? reachability = null;

            if (scope.SavedChanges is { } saved
                && _direct is { } changes)
            {
                await saved
                    .StageAsync(
                        (events, stageCancellationToken) => changes.AppendEventsAsync(
                            saved,
                            events,
                            stageCancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_capture is not null)
            {
                reachability = await _capture
                    .FinishAsync(group.ValidateEffects, group.EffectLifetime, cancellationToken)
                    .ConfigureAwait(false);
            }

            var direct = _direct is null || !_exposeDirect
                ? null
                : await _direct
                    .PublishAsync(
                        group.ValidateEffects,
                        group.EffectLifetime,
                        _capture is { RequiresCombinedTable: true },
                        cancellationToken)
                    .ConfigureAwait(false);

            var receipt = group.Receipt;

            if (_consume is not null)
            {
                group.BeginHanding();

                Exception? consumptionFailure = null;

                try
                {
                    await _consume(
                            new GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>(
                                receipt,
                                reachability,
                                direct,
                                group.EffectLifetime,
                                CombinedReader(receipt)),
                            cancellationToken)
                        .ConfigureAwait(false);

                    scope.Validate(cancellationToken);
                }
                catch (Exception primary)
                {
                    consumptionFailure = primary;
                }

                try
                {
                    await group
                        .EndHandingAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    if (consumptionFailure is null)
                    {
                        consumptionFailure = cleanup;
                    }
                    else
                    {
                        scope.Boundary.RecordCleanup(cleanup);
                    }
                }

                GraphReadCleanup.Throw(consumptionFailure);
            }

            return receipt;
        }

        private Func<CancellationToken, Task<GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>>>? CombinedReader(
            GraphGroupReceipt receipt
        )
        {
            if (!_exposeDirect
                || _capture?.PublishedJournalTable is not { } pairs
                || _direct?.PublishedScalarTable is not { } edges)
            {
                return null;
            }

            // WHY: PublishedScalarTable proves the exact closed generic types. Specializing the reader
            // avoids boxing a simple edge key on every row of a large import.
            return MySqlGraphCombinedEffects.Bind<TGraphKey, TNodeKey, TEdgeKey>(
                _direct.Scope,
                OperationBinding.Graph,
                receipt,
                pairs,
                edges);
        }

        public override async ValueTask DisposeAsync()
        {
            Exception? failure = null;

            if (_direct is { } direct)
            {
                _direct = null;
                failure = await GraphReadCleanup
                    .CaptureAsync(direct, failure)
                    .ConfigureAwait(false);
            }

            if (_capture is { } capture)
            {
                _capture = null;

                try
                {
                    await capture
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    failure = cleanup;
                }
            }

            try
            {
                await base
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                failure ??= cleanup;
            }

            if (_inspection is { } inspection)
            {
                _inspection = null;
                failure = GraphReadCleanup.Capture(inspection, failure);
            }

            GraphReadCleanup.Throw(failure);
        }

        private static MySqlGraphMutationGroup Active(
            MySqlGraphMutationScope scope
        ) => MySqlGraphMutationGroup.Find(scope.Binding)
            ?? throw new InvalidOperationException("The mutation group lost its actual scoped owner.");
    }
}
