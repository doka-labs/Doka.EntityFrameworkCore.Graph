namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Owns retained generations, decoder/header evidence and online receipts for one protected
    /// operation.</summary>
    /// <remarks>Native IO borrows the operation's existing frame; this owner never releases Host locks or source
    /// rows.</remarks>
    internal sealed class GenerationProtection
    {
        private readonly List<GenerationObservation>? _generationObservations;
        private readonly List<ulong> _generations = [];
        private readonly MySqlGraphWriteProtection _owner;
        private HeaderObservation? _headerObservation;
        private bool _onlineCleanup;
        private bool _onlineTarget;
        private List<ulong>? _retiringOnlineGenerations;

        internal GenerationProtection(
            MySqlGraphWriteProtection owner
        )
        {
            _owner = owner;
            _generationObservations = owner._acquisitionKind is AcquisitionKind.Inspection
                or AcquisitionKind.Rebuild
                or AcquisitionKind.Online
                ? []
                : null;
        }

        /// <summary>Gets the compatible retained identities in the native primary-index scan order.</summary>
        internal IReadOnlyList<ulong> Generations => _generations;

        /// <summary>Gets the locked header's active identity, separately from retained generations.</summary>
        internal ulong? ActiveGeneration { get; private set; }

        /// <summary>Gets this operation's actual target, which remains unactivated until validation.</summary>
        internal ulong? TargetGeneration { get; private set; }

        /// <summary>Gets whether rollback would remove an inserted header or target anchor.</summary>
        internal bool BootstrapChangedState { get; private set; }

        /// <summary>Gets the observed maintenance header without granting publication authority.</summary>
        internal HeaderObservation Header => _headerObservation ?? HeaderObservation.Missing;

        /// <summary>Gets retained shape/coverage observations, separately from usable generations.</summary>
        internal IReadOnlyList<GenerationObservation> ObservedGenerations => _generationObservations
            ?? (IReadOnlyList<GenerationObservation>)Array.Empty<GenerationObservation>();

        /// <summary>Gets obsolete generations for withdrawal only, never publication or coverage proof.</summary>
        internal IReadOnlyList<ulong> RetiringOnlineGenerations => _retiringOnlineGenerations
            ?? (IReadOnlyList<ulong>)Array.Empty<ulong>();

        /// <summary>Requires this operation's single generation authority and its still-current native frame.</summary>
        private void Validate()
        {
            _owner.Validate();

            // WHY: Separating generation state must not turn a second state holder into acquired authority.
            if (!ReferenceEquals(_owner._generationState, this))
            {
                throw new InvalidOperationException("The generation evidence does not belong to this operation.");
            }
        }

        /// <summary>Releases only owned reservation accounting and decoded client evidence.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            failure = MySqlGraphMutationCleanup.Release(
                _owner.Frame.Boundary,
                _owner.Frame.Execution,
                (long)_generations.Count
                + (_generationObservations?.Count ?? 0)
                + (_retiringOnlineGenerations?.Count ?? 0),
                failure);

            _generations.Clear();
            _generationObservations?.Clear();
            _retiringOnlineGenerations?.Clear();
            _headerObservation = null;

            return failure;
        }

        /// <summary>Acquires and decodes the actual scope header before protected generation admission.</summary>
        internal async ValueTask LockHeaderAsync(
            bool bootstrap,
            CancellationToken cancellationToken
        )
        {
            Validate();

            if (bootstrap != _owner._acquisitionKind is AcquisitionKind.Bootstrap or AcquisitionKind.Rebuild)
            {
                throw Invariant("Scope initialization must match the acquired native operation kind.");
            }

            var table = _owner._tables[GraphAdjacencyTableRole.Scope];
            var scope = _owner.ScopeValues(table);
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    _owner.Frame,
                    table,
                    scope.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            if (index != "PRIMARY")
            {
                throw Invariant("The adjacency scope must be protected by its complete actual primary index.");
            }

            var maintenance = _owner._acquisitionKind is AcquisitionKind.Inspection
                or AcquisitionKind.Rebuild
                or AcquisitionKind.Online;

            using var initial = await _owner
                .ReadSingleAsync(table, scope, bootstrap || maintenance, cancellationToken)
                .ConfigureAwait(false);

            // WHY: Only the actual table read holds metadata stable. A pre-read catalog sample
            // cannot rule out a newly installed unique constraint before header insertion.
            await MySqlGraphNativeIndexQualification
                .EnsureHeaderUniqueAsync(_owner.Frame, table, cancellationToken)
                .ConfigureAwait(false);

            NativeRow? created = null;
            var headerCreated = false;

            try
            {
                var header = initial;

                if (header is null && bootstrap)
                {
                    // WHY: A missing header is created only inside this frame's marker. No placeholder
                    // owner/arc may be inserted before its real original satisfies the witness FKs.
                    var values = new Dictionary<IProperty, object?>(scope)
                    {
                        [table.Property("NextGeneration")] = 1UL,
                    };

                    BootstrapChangedState = true;
                    MySqlException? duplicate = null;

                    try
                    {
                        await _owner
                            .InsertAsync(table, values, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (MySqlException failure) when (failure.Number == 1062
                        && table
                            .Metadata
                            .GetIndexes()
                            .All(candidate => !candidate.IsUnique)
                        && table
                            .Metadata
                            .GetKeys()
                            .Count()
                        == 1)
                    {
                        // WHY: This closed header has exactly one unique identity. A PK collision is
                        // accepted only after the current complete-key reread below finds that header.
                        duplicate = failure;
                    }

                    created = await _owner
                        .ReadSingleAsync(table, scope, update: true, cancellationToken)
                        .ConfigureAwait(false);

                    header = created;
                    headerCreated = duplicate is null && created is not null;

                    if (header is null
                        && duplicate is not null)
                    {
                        ExceptionDispatchInfo
                            .Capture(duplicate)
                            .Throw();
                    }
                }

                if (header is null)
                {
                    if (_owner._acquisitionKind is AcquisitionKind.Inspection)
                    {
                        _headerObservation = HeaderObservation.Missing;
                        await ReadGenerationsAsync(null, cancellationToken)
                            .ConfigureAwait(false);

                        return;
                    }

                    throw Invariant("The adjacency scope is uninitialized; a protected rebuild is required.");
                }

                CaptureHeaderState(table, header, maintenance, bootstrap, headerCreated);

                await ReadGenerationsAsync(allowTarget: TargetGeneration, cancellationToken)
                    .ConfigureAwait(false);

                if (!maintenance
                    && ActiveGeneration is { } active
                    && !_generations.Contains(active))
                {
                    throw Invariant("The active adjacency generation is absent from the protected retained set.");
                }
            }
            finally
            {
                created?.Dispose();
            }
        }

        /// <summary>Validates active, target and cleanup header roles before traversing generations.</summary>
        private void CaptureHeaderState(
            MySqlGraphMutationTable table,
            NativeRow header,
            bool maintenance,
            bool bootstrap,
            bool headerCreated
        )
        {
            ActiveGeneration = (ulong?)header.Value("ActiveGeneration");

            if (_owner._acquisitionKind is AcquisitionKind.Host)
            {
                // WHY: Different input spellings can address the same native scope. Reuse the
                // actual stored representatives for operation-local deduplication, never CLR aliases.
                var components = table.Metadata.FindPrimaryKey()!.Properties;

                for (var component = 0; component < components.Count; component++)
                {
                    _owner._scope[component] = components[component]
                        .GetKeyValueComparer()
                        .Snapshot(header.Value(components[component].Name));
                }
            }

            var activeShape = (byte[]?)header.Value("ActiveShape");
            var activeProof = (byte?)header.Value("ActiveProof");
            var target = (ulong?)header.Value("TargetGeneration");

            if (maintenance)
            {
                _headerObservation = new HeaderObservation(
                    true,
                    ActiveGeneration,
                    activeShape?.ToArray(),
                    activeProof,
                    target,
                    ((byte[]?)header.Value("TargetShape"))?.ToArray(),
                    headerCreated,
                    header.Snapshot());
            }

            var onlineTarget =
                _owner._acquisitionKind is not (AcquisitionKind.Inspection or AcquisitionKind.Rebuild)
                && ReadOnlineTarget(header, target);

            _onlineCleanup = ReadOnlineCleanup(header);

            if (target is not null
                && !onlineTarget
                && _owner._acquisitionKind is not AcquisitionKind.Inspection)
            {
                throw Invariant("An unfinished adjacency target requires its coordinated rebuild or recovery.");
            }

            if ((!maintenance || _owner._acquisitionKind is AcquisitionKind.Online)
                && (!bootstrap || ActiveGeneration is not null)
                && (ActiveGeneration is null
                    || activeProof != 1
                    || activeShape is null
                    || !activeShape
                        .AsSpan()
                        .SequenceEqual(_owner.Shape.Digest)))
            {
                throw Invariant("The adjacency scope has no complete active coverage tuple for this shape.");
            }

            TargetGeneration = onlineTarget
                ? target
                : null;
        }

        private async ValueTask ReadGenerationsAsync(
            ulong? allowTarget,
            CancellationToken cancellationToken
        )
        {
            var table = _owner._tables[GraphAdjacencyTableRole.Generation];
            var scope = _owner.ScopeValues(table);
            await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    _owner.Frame,
                    table,
                    scope.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphParameter> parameters = [];
            var sql = $$"""
                SELECT {{
                    Column(table, table.Property("Generation"))
                }}, {{
                    Column(table, table.Property("ShapeFormat"))
                }}, {{
                    Column(table, table.Property("ShapeDigest"))
                }}, {{
                    Column(table, table.Property("CoverageValidated"))
                }}, OCTET_LENGTH({{
                    Column(table, table.Property("ShapeDocument"))
                }}), {{
                    Column(table, table.Property("ShapeDocument"))
                }} FROM {{TableAddress(table)}}
                 FORCE INDEX ({{_owner.Quote("PRIMARY")}}) WHERE {{Match(table, scope, parameters)}} ORDER BY
                 {{
                     Column(table, table.Property("Generation"))
                 }} LOCK IN SHARE MODE
                """;

            var shape = _owner.Shape;
            var buffer = new byte[1024];
            _owner.Frame.Execution.Release(
                (long)_generations.Count
                + (_generationObservations?.Count ?? 0)
                + (_retiringOnlineGenerations?.Count ?? 0));

            _generations.Clear();
            _generationObservations?.Clear();
            _retiringOnlineGenerations?.Clear();

            RelationalDataReader? reader = null;
            Exception? failure = null;

            try
            {
                reader = await MySqlGraphCommand
                    .ReadAsync(
                        _owner.Frame.Lease,
                        _owner.Frame.Execution,
                        sql,
                        parameters,
                        cancellationToken)
                    .ConfigureAwait(false);

                while (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    _owner.Frame.Execution.AcquireTransition();
                    CaptureGeneration(reader.DbDataReader, shape, buffer, allowTarget, cancellationToken);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(_owner.Frame.Boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);

            _owner.Frame.Validate(cancellationToken);
        }

        /// <summary>Classifies one retained generation and captures only its actually admitted participation.</summary>
        private void CaptureGeneration(
            DbDataReader reader,
            GraphRelationalAdjacencyShape shape,
            byte[] buffer,
            ulong? allowTarget,
            CancellationToken cancellationToken
        )
        {
            var generation = reader.GetFieldValue<ulong>(0);
            var format = reader.GetInt32(1);
            var coverage = reader.GetByte(3);
            var length = Convert.ToInt64(reader.GetValue(4), CultureInfo.InvariantCulture);

            // WHY: Cleaning owns every retired row after committed activation. Those rows may
            // already be partially deleted and cannot remain complete writer/validation targets.
            // The active generation still passes every original shape and coverage check below.
            if (GraphAdjacencyMaintenance.ClassifyGeneration(
                    generation,
                    allowTarget,
                    _onlineCleanup
                        ? ActiveGeneration
                        : null) is GraphAdjacencyGenerationParticipation.Retiring)
            {
                _owner.Frame.Execution.Retain(1);
                (_retiringOnlineGenerations ??= []).Add(generation);

                return;
            }

            // WHY: Check the complete document and format, not a self-consistent digest. Its
            // expected byte length also bounds this consumer's explicit document materialization.
            var shapeMatches = format == shape.Format
                && length == _owner.Shape.Document.Length
                && SameStoredBytes(reader, 2, _owner.Shape.Digest, buffer, cancellationToken)
                && SameStoredBytes(reader, 5, _owner.Shape.Document, buffer, cancellationToken);

            if (_owner._acquisitionKind is AcquisitionKind.Online
                && (generation == 0
                    || !shapeMatches
                    || (coverage != 1 && (generation != allowTarget || coverage != 0))))
            {
                throw Invariant("An online generation lost its shape or complete retained coverage.");
            }

            if (_owner._acquisitionKind is AcquisitionKind.Inspection
                or AcquisitionKind.Rebuild
                or AcquisitionKind.Online)
            {
                _owner.Frame.Execution.Retain(1);
                (_generationObservations ?? throw Invariant("Maintenance observation ownership is absent."))
                    .Add(new GenerationObservation(generation, shapeMatches, coverage));

                if (generation == 0
                    || !shapeMatches)
                {
                    return;
                }
            }
            else if (generation == 0
                || !shapeMatches
                || (coverage != 1 && (generation != allowTarget || coverage != 0)))
            {
                throw Invariant(
                    "A retained adjacency generation has incompatible shape or incomplete coverage.");
            }

            _owner.Frame.Execution.Retain(1);
            _generations.Add(generation);
        }

        private bool SameStoredBytes(
            DbDataReader reader,
            int ordinal,
            byte[] expected,
            byte[] buffer,
            CancellationToken cancellationToken
        )
        {
            if (reader.GetBytes(ordinal, 0, null, 0, 0) != expected.LongLength)
            {
                return false;
            }

            var offset = 0;

            while (offset < expected.Length)
            {
                _owner.Frame.Execution.Checkpoint(cancellationToken);
                var maximum = Math.Min(buffer.Length, expected.Length - offset);
                var read = checked((int)reader.GetBytes(ordinal, offset, buffer, 0, maximum));

                if (read <= 0
                    || read > maximum
                    || !buffer
                        .AsSpan(0, read)
                        .SequenceEqual(expected.AsSpan(offset, read)))
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        /// <summary>Allocates one fresh unvalidated target using the locked native counter and exact
        /// predecessor.</summary>
        internal async ValueTask AllocateTargetAsync(
            CancellationToken cancellationToken
        )
        {
            Validate();

            if (_owner._acquisitionKind is not (AcquisitionKind.Bootstrap
                or AcquisitionKind.Rebuild
                or AcquisitionKind.Online))
            {
                throw Invariant("Target allocation requires its native rebuild or online acquisition.");
            }

            if (_owner.Descriptor.Adjacency is null)
            {
                throw Unsupported("A protected adjacency rebuild requires an explicitly configured adjacency layout.");
            }

            var header = _owner._tables[GraphAdjacencyTableRole.Scope];
            var scope = _owner.ScopeValues(header);
            using var current = await _owner
                    .ReadSingleAsync(header, scope, update: true, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invariant("The protected bootstrap lost its actual scope anchor.");

            var generation = (ulong)current.Value("NextGeneration")!;

            GraphAdjacencyMaintenance.RequireGenerationCounter(generation, ulong.MaxValue);

            // WHY: Check the candidate allocation against every retained generation before writing the new target.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var generationIndex = 0; generationIndex < _generations.Count; generationIndex++)
            {
                var retained = _generations[generationIndex];

                GraphAdjacencyMaintenance.RequireAllocationAfterRetained(retained, generation);
            }

            var target = _owner._tables[GraphAdjacencyTableRole.Generation];
            var values = GraphAdjacencyMaintenance.GenerationRow(
                _owner.ScopeValues(target),
                new MySqlGraphAdjacencyColumns(target),
                generation,
                _owner.Shape);

            BootstrapChangedState = true;
            await _owner
                .InsertAsync(target, values, cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphParameter> parameters = [];
            var assignments = GraphAdjacencyMaintenance.TargetAllocation(
                new MySqlGraphAdjacencyColumns(header),
                generation,
                _owner.Shape,
                _owner.Descriptor.Adjacency.Declaration.OnlineRebuild);

            var set = Assign(header, assignments, parameters);
            scope.Add(header.Property("NextGeneration"), generation);
            scope.Add(header.Property("TargetGeneration"), null);
            var sql = $$"""
                UPDATE {{TableAddress(header)}} SET {{set}} WHERE {{Match(header, scope, parameters)}}
                """;

            _owner.BeforeEffect();
            var affected = await MySqlGraphCommand
                .ExecuteAsync(
                    _owner.Frame.Lease,
                    _owner.Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw Invariant("The protected bootstrap could not acquire its exact target tuple.");
            }

            TargetGeneration = generation;
            await ReadGenerationsAsync(generation, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Rejects a generation that is not in this handle's actual validated retained/owned-target
        /// set.</summary>
        internal void RequireGeneration(
            ulong generation
        )
        {
            Validate();

            if (generation == 0
                || !_generations.Contains(generation))
            {
                throw Invariant("The requested generation does not belong to this actual protected operation.");
            }
        }

        /// <summary>Allocates only the new target, preserving every complete active/retained relation.</summary>
        internal async ValueTask AllocateOnlineTargetAsync(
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
        internal async ValueTask AdvanceOnlineRevisionAsync(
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
        internal async ValueTask SetOnlineAsync(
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

        /// <summary>Describes an actually observed retained generation without granting coverage.</summary>
        internal sealed record GenerationObservation(
            ulong Generation,
            bool ShapeMatches,
            byte Coverage
        );

        /// <summary>Owns the original observed header scalars used by inspection and conditional publication.</summary>
        internal sealed class HeaderObservation
        {
            // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core
            // and ADO.NET exchange them as object.
            public HeaderObservation(
                bool exists,
                ulong? activeGeneration,
                byte[]? activeShape,
                byte? activeProof,
                ulong? targetGeneration,
                byte[]? targetShape,
                bool createdHere,
                IReadOnlyDictionary<IProperty, object?> beforeValues
            )
            {
                Exists = exists;
                CreatedHere = createdHere;
                BeforeValues = beforeValues;
                ActiveGeneration = activeGeneration;
                ActiveShape = activeShape;
                ActiveProof = activeProof;
                TargetGeneration = targetGeneration;
                TargetShape = targetShape;
            }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            internal static HeaderObservation Missing { get; } = new(
                false,
                null,
                null,
                null,
                null,
                null,
                false,
                new Dictionary<IProperty, object?>());

            internal bool Exists { get; }

            internal bool CreatedHere { get; }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            internal IReadOnlyDictionary<IProperty, object?> BeforeValues { get; }
            internal ulong? ActiveGeneration { get; }
            internal ReadOnlyMemory<byte>? ActiveShape { get; }
            internal byte? ActiveProof { get; }

            internal ulong? TargetGeneration { get; }

            // WHY: Capturing the value reads and casts the native TargetShape column, which rejects a malformed
            // header; the retained copy itself has no reader yet.
            // ReSharper disable once UnusedAutoPropertyAccessor.Global
            internal ReadOnlyMemory<byte>? TargetShape { get; }
        }
    }
}
