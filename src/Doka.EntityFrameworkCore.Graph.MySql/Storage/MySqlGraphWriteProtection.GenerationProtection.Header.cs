namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    internal sealed partial class GenerationProtection
    {
        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        /// <summary>Acquires and decodes the actual scope header before protected generation admission.</summary>
        internal async Task LockHeaderAsync(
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
                        && HasSingleIdentity(table))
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

        private static bool HasSingleIdentity(
            MySqlGraphMutationTable table
        ) => table
                .Metadata
                .GetIndexes()
                .All(candidate => !candidate.IsUnique)
            && table
                .Metadata
                .GetKeys()
                .Count()
            == 1;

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
