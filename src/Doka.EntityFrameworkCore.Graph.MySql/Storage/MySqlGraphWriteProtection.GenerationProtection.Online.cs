namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    internal sealed partial class GenerationProtection
    {
        /// <summary>Allocates only the new target, preserving every complete active/retained relation.</summary>
        internal async Task AllocateOnlineTargetAsync(
            CancellationToken cancellationToken
        )
        {
            Validate();

            if (_owner._acquisitionKind is not AcquisitionKind.Online
                || TargetGeneration is not null)
            {
                throw Invariant("Online preparation requires its short barrier and no unfinished target.");
            }

            var previous = await ObserveOnlineAsync(null, cancellationToken)
                .ConfigureAwait(false);

            if (!GraphAdjacencyMaintenance.CanPrepareOnline(previous))
            {
                // WHY: Activated is still unfinished while cleanup is outstanding. Replacing its token
                // would strand the prior job's durable cleanup ownership even though Target is null.
                throw Invariant("Recover the previous online operation before preparing another replacement.");
            }

            await AllocateTargetAsync(cancellationToken)
                .ConfigureAwait(false);

            _onlineTarget = true;
        }

        /// <summary>Identifies only the checked incomplete online target; retained coverage remains strict.</summary>
        internal bool IsPartialOnlineGeneration(
            ulong generation
        ) => _onlineTarget && TargetGeneration == generation;

        /// <summary>Requires actual coherent cleanup ownership before addressing obsolete dependencies.</summary>
        internal void RequireRetiringOnlineGeneration(
            ulong generation
        )
        {
            Validate();

            if (!_onlineCleanup
                || generation == ActiveGeneration
                || _retiringOnlineGenerations?.Contains(generation) is not true)
            {
                throw Invariant("Obsolete dependency withdrawal requires this owner's retiring generation.");
            }
        }

        /// <summary>Retires writer participation only after the replacement is durably active.</summary>
        private bool ReadOnlineCleanup(
            NativeRow header
        )
        {
            if (_owner.Descriptor.Adjacency?.Declaration.OnlineRebuild is not true
                || header.Value("OnlinePhase") is not (byte)GraphOnlineRebuildStage.Cleaning)
            {
                return false;
            }

            var observed = OnlineObservation(header, null);

            if (!GraphAdjacencyMaintenance.IsRetiringOnlineOwnership(observed))
            {
                throw Invariant("Retired online cleanup requires the complete current activation ownership tuple.");
            }

            return true;
        }

        /// <summary>Reads the current complete receipt while retaining the same short header barrier.</summary>
        internal async ValueTask<GraphOnlineRebuildObservation> ObserveOnlineAsync(
            GraphOnlineRebuildOperation? operation,
            CancellationToken cancellationToken
        )
        {
            Validate();

            var table = _owner.Table(GraphAdjacencyTableRole.Scope);
            using var header = await _owner
                    .ReadSingleAsync(table, _owner.ScopeValues(table), true, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invariant("The online scope disappeared inside its native phase.");

            return OnlineObservation(header, operation);
        }

        /// <summary>Decodes one actual receipt without treating an unrelated generation as this operation.</summary>
        private static GraphOnlineRebuildObservation OnlineObservation(
            NativeRow row,
            GraphOnlineRebuildOperation? operation
        ) => GraphAdjacencyOnlineState.TryObserve(new NativeOnlineValues(row), operation, out var observation)
            ? observation
            : default;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Publishes a distinct receipt even when another bounded Build remains in Capturing.</summary>
        internal async Task AdvanceOnlineRevisionAsync(
            GraphOnlineRebuildOperation operation,
            ulong previous,
            CancellationToken cancellationToken
        )
        {
            Validate();

            if (!GraphAdjacencyMaintenance.TryNextOnlineRevision(previous, ulong.MaxValue, out var next))
            {
                throw Invariant("The online phase receipt counter is absent or exhausted.");
            }

            var header = _owner.Table(GraphAdjacencyTableRole.Scope);
            var identity = _owner.ScopeValues(header);
            GraphAdjacencyMaintenance.AddOnlineOwnership(identity, new MySqlGraphAdjacencyColumns(header), operation);
            identity.Add(header.Property("OnlineRevision"), previous);

            // WHY: Capturing can span several commits with the same generation and stage. A unique
            // durable revision distinguishes a committed batch from a rolled-back or still-open phase.
            if (await header
                    .UpdateAsync(
                        _owner,
                        identity,
                        new Dictionary<IProperty, object?>
                        {
                            [header.Property("OnlineRevision")] = next,
                        },
                        cancellationToken)
                    .ConfigureAwait(false)
                != 1)
            {
                throw Invariant("The online phase lost its exact predecessor receipt.");
            }
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Updates the exact owned receipt; native CHECK constraints govern its publication tuple.</summary>
        internal async Task SetOnlineAsync(
            GraphOnlineRebuildOperation operation,
            IReadOnlyDictionary<IProperty, object?> assignments,
            bool preparing,
            CancellationToken cancellationToken
        )
        {
            Validate();

            var header = _owner.Table(GraphAdjacencyTableRole.Scope);
            var identity = _owner.ScopeValues(header);

            if (!preparing)
            {
                GraphAdjacencyMaintenance.AddOnlineOwnership(
                    identity,
                    new MySqlGraphAdjacencyColumns(header),
                    operation);
            }

            if (await header
                    .UpdateAsync(_owner, identity, assignments, cancellationToken)
                    .ConfigureAwait(false)
                != 1)
            {
                throw Invariant("The native online transition lost its complete durable ownership.");
            }
        }

        /// <summary>Admits capture only from the complete durable ownership tuple under the header lock.</summary>
        private bool ReadOnlineTarget(
            NativeRow header,
            ulong? target
        )
        {
            if (target is null
                || _owner.Descriptor.Adjacency?.Declaration.OnlineRebuild is not true)
            {
                return false;
            }

            if (!GraphAdjacencyOnlineState.TryCapture(
                new NativeOnlineValues(header),
                header.Value("TargetShape") as byte[],
                _owner.Shape.Digest,
                out _))
            {
                throw Invariant("An online target has an incomplete or incompatible durable ownership tuple.");
            }

            _onlineTarget = true;

            return true;
        }

        /// <summary>Reads the native row without turning its value accessor into a delegate.</summary>
        private readonly struct NativeOnlineValues : IGraphAdjacencyOnlineValues
        {
            private readonly NativeRow _row;

            public NativeOnlineValues(
                NativeRow row
            )
            {
                _row = row;
            }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            /// <inheritdoc />
            public object? Read(
                GraphAdjacencyOnlineCoordinate coordinate
            ) => _row.Value(GraphAdjacencyOnlineState.ColumnName(coordinate));
        }
    }
}
