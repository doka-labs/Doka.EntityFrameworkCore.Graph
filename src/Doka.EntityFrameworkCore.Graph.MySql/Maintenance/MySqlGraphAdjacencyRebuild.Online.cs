namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphAdjacencyRebuild
{
    /// <summary>Executes one Host-owned phase in the existing native rollback and cleanup boundary.</summary>
    internal static Task<GraphOnlineRebuildObservation> ExecuteOnlineAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind phase,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new OnlineUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            operation,
            phase,
            cancellationToken),
        cancellationToken);

    /// <summary>Deletes at most 64 retired physical rows, with dependencies before their owners.</summary>
    private static async ValueTask<bool> ClearOnlineRetiredBatchAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong active,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;

        if (protection.GenerationState.ActiveGeneration != active)
        {
            throw Invalid("Bounded cleanup cannot address the current active generation.");
        }

        return await GraphAdjacencyMaintenance
            .CleanupOnlineAsync(new NativeCleanupRows(scope, active), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Deletes only the retired generation, never the active publication or an unrelated owner.</summary>
    private static async Task ClearOnlineGenerationAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        await MySqlGraphAdjacencyStore
            .RetireGenerationAsync(scope.Protection, generation, cancellationToken)
            .ConfigureAwait(false);
    }

    private readonly struct NativeCleanupRows : IGraphAdjacencyOnlineCleanupRows
    {
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private readonly ulong _active;

        public NativeCleanupRows(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong active
        )
        {
            _scope = scope;
            _active = active;
        }

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => _scope.Protection.Descriptor.Adjacency!.Tables.Any(table => table.Role == role);

        public async ValueTask<long> DeleteRetiredRoleAsync(
            GraphAdjacencyTableRole role,
            int maximum,
            CancellationToken cancellationToken
        )
        {
            var protection = _scope.Protection;
            var table = protection.Table(role);
            var values = protection.ScopeValues(table);
            _ = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    protection.Frame,
                    table,
                    values.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphParameter> parameters = [];
            var predicate = table.Match(values, parameters);
            parameters.Add(
                new MySqlGraphParameter(
                    "active",
                    table
                        .Property("Generation")
                        .GetRelationalTypeMapping(),
                    _active));

            protection.BeforeEffect();

            return await MySqlGraphCommand
                .ExecuteAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    $$"""
                    DELETE FROM {{table.Address}} WHERE ({{predicate}}) AND
                     {{table.Column(table.Property("Generation"))}} <> @active LIMIT {{
                         maximum.ToString(CultureInfo.InvariantCulture)
                     }}
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private sealed class OnlineUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphOnlineRebuildObservation>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphOnlineRebuildOperation _operation;
        private readonly GraphRebuildPhaseKind _phase;

        public OnlineUnit(
            GraphMutationBinding<TGraphKey> request,
            GraphOnlineRebuildOperation operation,
            GraphRebuildPhaseKind phase,
            CancellationToken cancellationToken
        )
            : base(
                request,
                phase is GraphRebuildPhaseKind.Abort
                    ? null
                    : operation.Execution?.Current,
                cancellationToken)
        {
            _operation = operation;
            _phase = phase;
        }

        public override async ValueTask<GraphOnlineRebuildObservation> ExecuteAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        )
        {
            var required = await PrepareAsync(frame, RebuildAreas, cancellationToken)
                .ConfigureAwait(false);

            var scope = await MySqlGraphWriteProtection
                .AcquireOnlineAsync(
                    frame,
                    Binding,
                    Request.Graph.Key,
                    required,
                    SourceGuard,
                    cancellationToken,
                    PrivateStorage)
                .ConfigureAwait(false);

            RememberAcquisition(scope);
            var protection = scope.Protection;
            var header = protection.Table(GraphAdjacencyTableRole.Scope);

            if (_phase is GraphRebuildPhaseKind.PrepareCapture)
            {
                await protection
                    .GenerationState
                    .AllocateOnlineTargetAsync(cancellationToken)
                    .ConfigureAwait(false);

                _operation.Generation = protection.GenerationState.TargetGeneration
                    ?? throw Invalid("Online preparation did not allocate an actual target.");

                _operation.PreviousGeneration = protection.GenerationState.ActiveGeneration
                    ?? throw Invalid("Online capture requires complete existing active protection.");

                await protection
                    .GenerationState
                    .SetOnlineAsync(
                        _operation,
                        GraphAdjacencyMaintenance.OnlineCapture(new MySqlGraphAdjacencyColumns(header), _operation),
                        true,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var before = await protection
                    .GenerationState
                    .ObserveOnlineAsync(_operation, cancellationToken)
                    .ConfigureAwait(false);

                await GraphAdjacencyMaintenance
                    .ExecuteOnlinePhaseAsync(
                        new NativeOnlineRows(this, scope),
                        before,
                        _phase,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await FinishSourcesAsync(cancellationToken)
                .ConfigureAwait(false);

            return await protection
                .GenerationState
                .ObserveOnlineAsync(_operation, cancellationToken)
                .ConfigureAwait(false);
        }

        private readonly struct NativeOnlineRows : IGraphAdjacencyOnlinePhaseRows
        {
            private readonly OnlineUnit<TGraphKey, TNodeKey, TEdgeKey> _unit;
            private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;

            public NativeOnlineRows(
                OnlineUnit<TGraphKey, TNodeKey, TEdgeKey> unit,
                MySqlGraphWriteProtection.MaintenanceScope scope
            )
            {
                _unit = unit;
                _scope = scope;
            }

            public ValueTask<bool> BuildAsync(
                CancellationToken cancellationToken
            ) => PopulateOnlineBatchAsync(_scope, _unit._operation.Generation, cancellationToken);

            public async ValueTask ActivateAsync(
                CancellationToken cancellationToken
            )
            {
                var protection = _scope.Protection;
                await protection
                    .AcquireOnlineActivationBarrierAsync(cancellationToken)
                    .ConfigureAwait(false);

                using var inspection = await MySqlGraphAdjacencyValidation
                    .ValidateRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(_unit.Request, _scope, cancellationToken)
                    .ConfigureAwait(false);

                inspection.RequireCandidate(_scope);
                await _scope
                    .RecheckInstanceAsync(cancellationToken)
                    .ConfigureAwait(false);

                inspection.ClaimCandidate(_scope);
                await PublishAsync(_scope, cancellationToken)
                    .ConfigureAwait(false);
            }

            public ValueTask WriteStageAsync(
                GraphOnlineRebuildStage stage,
                CancellationToken cancellationToken
            )
            {
                var protection = _scope.Protection;

                return new ValueTask(
                    protection.GenerationState.SetOnlineAsync(
                        _unit._operation,
                        GraphAdjacencyMaintenance.OnlineStage(
                            new MySqlGraphAdjacencyColumns(protection.Table(GraphAdjacencyTableRole.Scope)),
                            stage),
                        false,
                        cancellationToken));
            }

            public ValueTask RetireTargetAsync(
                CancellationToken cancellationToken
            ) => new(ClearOnlineGenerationAsync(_scope, _unit._operation.Generation, cancellationToken));

            public ValueTask<bool> CleanupAsync(
                CancellationToken cancellationToken
            ) => ClearOnlineRetiredBatchAsync(_scope, _unit._operation.Generation, cancellationToken);

            public ValueTask AdvanceRevisionAsync(
                ulong previous,
                CancellationToken cancellationToken
            ) => new(
                _scope.Protection.GenerationState.AdvanceOnlineRevisionAsync(
                    _unit._operation,
                    previous,
                    cancellationToken));

            public Exception Failure(
                string message
            ) => Invalid(message);
        }
    }
}
