namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns complete compact map correlation and positive unsigned readback on an existing protection.</summary>
internal static partial class MySqlGraphCompactReferences
{
    /// <summary>Reads a covered node map without allocating or silently repairing missing coverage.</summary>
    internal static ValueTask<ulong> GetNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => NodeAsync(
        protection,
        generation,
        source,
        root,
        row,
        requireExisting: true,
        cancellationToken);

    /// <summary>Observes an uncopied online node without allocating or relaxing a complete generation.</summary>
    internal static async ValueTask<ulong?> FindBeforeNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken
    )
    {
        Validate(protection, generation, node.Source, node.Root);
        var bound = await BindNodeAsync(protection, generation, node.Source, node.Root, node.Values, cancellationToken)
            .ConfigureAwait(false);

        return await FindAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Node",
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves a node map; only this protection's actual unvalidated target permits initial allocation.
    /// </summary>
    internal static ValueTask<ulong> ResolveNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => NodeAsync(
        protection,
        generation,
        source,
        root,
        row,
        requireExisting: generation != protection.GenerationState.TargetGeneration,
        cancellationToken);

    /// <summary>Resolves a complete original map after actual protected original readback.</summary>
    internal static async ValueTask<ulong> ResolveOriginalAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken,
        bool republish = false
    )
    {
        Validate(protection, generation, source, root);

        if (source.Kind is not GraphSourceKind.Edge)
        {
            throw Invalid("A compact original requires an actual declared edge source.");
        }

        if (generation != protection.GenerationState.TargetGeneration)
        {
            await protection
                .RequireOriginalAddressAsync(source, root, row, cancellationToken)
                .ConfigureAwait(false);
        }

        var bound = await BindOriginalAsync(protection, generation, source, root, row, cancellationToken)
            .ConfigureAwait(false);

        // WHY: A verified before-withdrawal removes the obsolete compact map. Actual current
        // readback must then republish it, including a mixed Host save with both old and new rows.
        // Ordinary existing-original lookup still cannot repair missing complete coverage.
        var requireExisting = !republish
            && generation != protection.GenerationState.TargetGeneration
            && protection.Originals.Count != 0;

        return await ResolveAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Original",
                requireExisting,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Populates a node only through the genuine rebuilding acquisition and actual current row.</summary>
    internal static ValueTask<ulong> ResolveRebuildNodeAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        page.RequireRow(scope, row);

        return NodeAsync(
            scope.Protection,
            generation,
            page.Source,
            page.Root,
            row,
            requireExisting: false,
            cancellationToken);
    }

    /// <summary>Populates an original map under the same rebuilding barrier without relaxing local lookup.</summary>
    internal static async ValueTask<ulong> ResolveRebuildOriginalAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        var bound = BindCurrentOriginalAddress(scope, generation, page, row);
        var protection = scope.Protection;
        await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                protection.Frame,
                bound.Table,
                bound.Qualification,
                cancellationToken)
            .ConfigureAwait(false);

        return await GraphAdjacencyMaintenance
            .ResolveCompactAsync(
                new CurrentCompactRows(scope, generation, page, row, bound),
                true,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Observes before ownership without repairing an original not yet copied to an online target.</summary>
    internal static async ValueTask<ulong?> FindBeforeOriginalAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow original,
        CancellationToken cancellationToken
    )
    {
        if (protection.Originals.All(candidate => !ReferenceEquals(candidate, original)))
        {
            throw Invalid("A strict original map read requires this operation's protected-before witness.");
        }

        Validate(protection, generation, original.Source, original.Root);
        var bound = await BindOriginalAsync(
                protection,
                generation,
                original.Source,
                original.Root,
                original.Values,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: A Host transition can already have changed the current endpoint or kind payload.
        // The retained old map is identified by the actual protected BEFORE witness, not by a new
        // post-DML creation correlation. This route never allocates or repairs missing coverage.
        var found = await FindAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Original",
                null,
                cancellationToken)
            .ConfigureAwait(false);

        return found;
    }

    /// <summary>Binds the one complete native original-map identity and selected physical witness.</summary>
    private static async ValueTask<(MySqlGraphMutationTable Table, Dictionary<IProperty, object?> Identity,
        Dictionary<IProperty, object?> Witness)> BindOriginalAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        var bound = BindOriginal(protection, generation, source, root, row);
        await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                protection.Frame,
                bound.Table,
                bound.Qualification,
                cancellationToken)
            .ConfigureAwait(false);

        return (bound.Table, bound.Identity, bound.Witness);
    }

    /// <summary>Shares actual original-map address construction without executing a read or allocating a map.</summary>
    private static MapAddress BindOriginal(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var table = protection.Table(GraphAdjacencyTableRole.CompactOriginal);
        var descriptor = protection.Descriptor.Adjacency!.Originals.SingleOrDefault(original =>
                original.SourcePaths.Contains(source.Path))
            ?? throw Invalid("The actual original source is absent from the selected compact decoder.");

        var identity = Scope(protection, table, generation);

        if (protection.Descriptor.IsMultigraph)
        {
            Canonical(identity, table, "L", source.Key!, root.Components(source.Key!, row));
        }

        if (table.Metadata.FindProperty("Source") is { } selector)
        {
            identity.Add(selector, descriptor.Slot);
        }

        var witness = ReadWitness(
            descriptor.ScopedPrincipalTuple,
            descriptor.WitnessTuple,
            descriptor.PrincipalTable,
            root,
            row);

        var unique = Scope(protection, table, generation);

        if (table.Metadata.FindProperty("Source") is { } sourceSelector)
        {
            unique.Add(sourceSelector, descriptor.Slot);
        }

        foreach (var pair in witness)
        {
            unique.TryAdd(pair.Key, pair.Value);
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return new MapAddress(table, identity, witness, unique.Keys.ToArray(), "Original");
    }

    /// <summary>Binds only an actual maintenance current original for batched native comparison.</summary>
    internal static MapAddress BindCurrentOriginalAddress(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row
    )
    {
        page.RequireRow(scope, row);
        var protection = scope.Protection;
        Validate(protection, generation, page.Source, page.Root);
        var table = protection.Table(GraphAdjacencyTableRole.CompactOriginal);
        var decoder = table.RequireOriginalWitness(page, row);
        var identity = Scope(protection, table, generation);

        if (protection.Descriptor.IsMultigraph)
        {
            Canonical(identity, table, "L", page.Source.Key!, page.Root.Components(page.Source.Key!, row));
        }

        var qualification = Scope(protection, table, generation)
            .Keys
            .ToList();

        if (table.Metadata.FindProperty("Source") is { } selector)
        {
            identity.Add(selector, decoder.Slot);
            qualification.Add(selector);
        }

        qualification.AddRange(decoder.WitnessTuple.Select(property => property.Metadata));

        return MapAddress.FromCurrentOriginal(
            table,
            identity,
            qualification
                .Distinct()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            scope,
            generation,
            page,
            row,
            decoder);
    }

    private static async ValueTask<ulong> NodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        bool requireExisting,
        CancellationToken cancellationToken
    )
    {
        var bound = await BindNodeAsync(protection, generation, source, root, row, cancellationToken)
            .ConfigureAwait(false);

        return await ResolveAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Node",
                requireExisting,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Shares complete node identity/witness binding between allocation and read-only consumers.</summary>
    private static async ValueTask<(MySqlGraphMutationTable Table, Dictionary<IProperty, object?> Identity,
        Dictionary<IProperty, object?> Witness)> BindNodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        var bound = BindNode(protection, generation, source, root, row);
        await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                protection.Frame,
                bound.Table,
                bound.Qualification,
                cancellationToken)
            .ConfigureAwait(false);

        return (bound.Table, bound.Identity, bound.Witness);
    }

    private static MapAddress BindNode(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        Validate(protection, generation, source, root);

        return BindNodeAddress(protection, generation, source, root, row);
    }

    /// <summary>Builds the shared address after the caller proves its distinct generation capability.</summary>
    private static MapAddress BindNodeAddress(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
            || source.Key is null)
        {
            throw Invalid("A compact node requires an actual declared node population.");
        }

        var table = protection.Table(GraphAdjacencyTableRole.CompactNode);
        var descriptor = EndpointDescriptor(protection, source, GraphAdjacencyEndpointSide.Node);

        // WHY: A compiler-deduplicated direct alias can have a different source path. Admission
        // follows its actual metadata/coordinate binding, never a newly invented path-equality rule.
        var identity = Scope(protection, table, generation);
        Canonical(identity, table, "N", source.Key, root.Components(source.Key, row));
        var witness = ReadWitness(
            descriptor.PrincipalTuple,
            descriptor.WitnessTuple,
            descriptor.PrincipalTable,
            root,
            row);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return new MapAddress(table, identity, witness, identity.Keys.ToArray(), "Node");
    }

    /// <summary>Binds only an actual maintenance current node for batched native comparison.</summary>
    internal static MapAddress BindCurrentNodeAddress(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row
    )
    {
        page.RequireRow(scope, row);

        return BindNode(scope.Protection, generation, page.Source, page.Root, row);
    }

    /// <summary>Selects the existing compiler-equivalent endpoint witness for one actual node population.</summary>
    internal static GraphAdjacencyEndpointWitnessDescriptor EndpointDescriptor(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        GraphAdjacencyEndpointSide side
    ) => protection.Descriptor.Adjacency!.Endpoints.SingleOrDefault(endpoint => endpoint.Side == side
            && endpoint.PrincipalEntityName == source.Metadata.Name
            && source.Key is { } key
            && SameDeclaredKey(
                endpoint.CanonicalKey,
                key,
                StoreObjectIdentifier.Table(source.Metadata.GetTableName()!, source.Metadata.GetSchema())))
        ?? throw Invalid("The actual node source has no matching complete endpoint decoder.");

    private static void Validate(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root
    )
    {
        protection.GenerationState.RequireGeneration(generation);

        if (protection.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Invalid("The compact decoder source does not belong to this actual graph definition.");
        }

        root.ValidateOwner(protection.Frame, source, protection.GraphKey, protection);
    }

    private static Dictionary<IProperty, object?> Scope(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation
    )
    {
        var values = protection.ScopeValues(table);
        values.Add(table.Property("Generation"), generation);

        return values;
    }

    private static void Canonical(
        Dictionary<IProperty, object?> values,
        MySqlGraphMutationTable table,
        string prefix,
        GraphKeyDescriptor key,
        object?[] parts
    )
    {
        GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            prefix,
            key.Components.Count,
            parts,
            new CompactColumns(table));
    }

    private static Dictionary<IProperty, object?> ReadWitness(
        IReadOnlyList<GraphPropertyDescriptor> principal,
        IReadOnlyList<GraphPropertyDescriptor> witness,
        StoreObjectIdentifier table,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var values = new Dictionary<IProperty, object?>(principal.Count);
        GraphAdjacencyRowEncoding.AddWitnessExact(values, principal, witness, table, new CompactWitness(root, row));

        return values;
    }

    private static ValueTask<ulong> ResolveAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        Dictionary<IProperty, object?> identity,
        Dictionary<IProperty, object?> witness,
        string generated,
        bool requireExisting,
        CancellationToken cancellationToken
    ) => GraphAdjacencyMaintenance.ResolveCompactAsync(
        new NativeCompactRows(protection, table, identity, witness, generated),
        !requireExisting,
        cancellationToken);

    private static async ValueTask<ulong?> FindCurrentAsync(
        MySqlGraphWriteProtection protection,
        MapAddress address,
        MySqlException? duplicate,
        CancellationToken cancellationToken
    )
    {
        var frame = protection.Frame;
        var boundary = frame.Boundary;
        var cleanupBefore = boundary.CleanupFailures.Count;
        MySqlGraphRows<ulong>? rows = null;
        MySqlGraphMutationScope.NativeObservation? processing = null;
        Exception? failure = duplicate;
        ulong? result = null;

        try
        {
            processing = frame.BeginNativeScalarObservation(cancellationToken);
            protection.Validate();
            address.RequireCurrent();
            var query = address.CurrentQuery();
            address.RequireCurrent();

            // WHY: Cardinality validation must retain its full two-row observation, rather than
            // silently shortening the duplicate check when only one result would fit the budget.
            if (frame.Execution.RemainingRetainedRecords is < 3)
            {
                throw frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            rows = await MySqlGraphRows<ulong>
                .ReadDependencyAsync(
                    query,
                    frame.Execution,
                    2,
                    address.CurrentInputs.Dependency,
                    processing.Value,
                    cancellationToken)
                .ConfigureAwait(false);

            address.RequireCurrent();
            processing.Value.RequireScalarCurrent(frame, cancellationToken);

            if (rows is { Count: > 1 })
            {
                throw Invariant("A complete current original returned multiple native compact mappings.");
            }

            if (rows is { Count: 1 })
            {
                frame.Execution.AcquireTransition();
                result = rows[0];

                if (result == 0)
                {
                    throw Invariant("An actual generated compact identity must be positive.");
                }
            }
        }
        catch (Exception primary)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, failure, primary);
        }

        var cleanup = GraphReadCleanup.Capture(rows, null);

        if (cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
        }

        if (processing is { } observation)
        {
            try
            {
                address.RequireCurrent();
                observation.RequireScalarCurrent(frame, CancellationToken.None);
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, secondary);
            }

            try
            {
                observation.Dispose();
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, secondary);
            }
        }

        if (failure is null
            || (duplicate is not null
                && ReferenceEquals(failure, duplicate)
                && result is not null
                && boundary.CleanupFailures.Count == cleanupBefore))
        {
            try
            {
                protection.Validate();
            }
            catch (Exception validation)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, validation);
            }
        }

        if (duplicate is not null
            && result is not null
            && ReferenceEquals(failure, duplicate)
            && boundary.CleanupFailures.Count == cleanupBefore)
        {
            failure = null;
        }

        GraphReadCleanup.Throw(failure);

        return result;
    }

    private static async ValueTask<ulong?> FindAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        Dictionary<IProperty, object?> identity,
        Dictionary<IProperty, object?> witness,
        string generated,
        MySqlException? duplicate,
        CancellationToken cancellationToken
    )
    {
        var boundary = protection.Frame.Boundary;
        var execution = protection.Frame.Execution;
        var cleanupBefore = boundary.CleanupFailures.Count;
        RelationalDataReader? reader = null;
        Exception? failure = duplicate;
        ulong? result = null;
        var reserved = false;

        try
        {
            protection.Validate();
            var parameters = new List<MySqlGraphParameter>(identity.Count + witness.Count);
            var predicate = $$"""
                {{table.Match(identity, parameters)}} AND {{table.Match(witness, parameters)}}
                """;

            var sql = $$"""
                SELECT {{table.Column(table.Property(generated))}} FROM {{table.Address}} WHERE {{predicate}}
                 LOCK IN SHARE MODE
                """;

            execution.Retain(1);
            reserved = true;
            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                execution.AcquireTransition();

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                var actual = reader.DbDataReader.GetFieldValue<ulong>(0);

                if (actual == 0)
                {
                    throw Invariant("An actual generated compact identity must be positive.");
                }

                if (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    execution.AcquireTransition();

                    throw Invariant("A complete compact identity returned multiple native mappings.");
                }

                result = actual;
            }
        }
        catch (Exception primary)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, failure, primary);
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(boundary, reader, failure)
            .ConfigureAwait(false);

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(boundary, execution, 1, failure);
        }

        if (failure is null
            || (duplicate is not null
                && ReferenceEquals(failure, duplicate)
                && result is not null
                && boundary.CleanupFailures.Count == cleanupBefore))
        {
            try
            {
                protection.Validate();
            }
            catch (Exception validation)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, validation);
            }
        }

        // WHY: A pending native1062 is benign only after full positive correlation, complete
        // validation and clean reader/accounting release. No failure is wrapped or published early.
        if (duplicate is not null
            && result is not null
            && ReferenceEquals(failure, duplicate)
            && boundary.CleanupFailures.Count == cleanupBefore)
        {
            failure = null;
        }

        GraphReadCleanup.Throw(failure);

        return result;
    }

    /// <summary>Admits compiler-equivalent direct bindings without comparing runtime public key values.</summary>
    private static bool SameDeclaredKey(
        GraphKeyDescriptor first,
        GraphKeyDescriptor second,
        StoreObjectIdentifier table
    )
    {
        if (first.CanonicalType != second.CanonicalType
            || first.BindingKind != second.BindingKind
            || first.Components.Count != second.Components.Count)
        {
            return false;
        }

        for (var index = 0; index < first.Components.Count; index++)
        {
            var left = first.Components[index];
            var right = second.Components[index];

            if (!left.Path.SequenceEqual(right.Path)
                || left.ClrType != right.ClrType
                || !Equals(left.Literal, right.Literal)
                || left.Property?.Metadata.GetColumnName(table) != right.Property?.Metadata.GetColumnName(table))
            {
                return false;
            }
        }

        return true;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Retains native unsigned correlation and benign-duplicate cleanup at the SQL boundary.</summary>
    private readonly struct NativeCompactRows : IGraphAdjacencyCompactRows
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly MySqlGraphMutationTable _table;
        private readonly Dictionary<IProperty, object?> _identity;
        private readonly Dictionary<IProperty, object?> _witness;
        private readonly string _generated;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        public NativeCompactRows(
            MySqlGraphWriteProtection protection,
            MySqlGraphMutationTable table,
            Dictionary<IProperty, object?> identity,
            Dictionary<IProperty, object?> witness,
            string generated
        )
        {
            _protection = protection;
            _table = table;
            _identity = identity;
            _witness = witness;
            _generated = generated;
        }

        public ValueTask<ulong?> ReadAsync(
            Exception? conflict,
            CancellationToken cancellationToken
        ) => FindAsync(
            _protection,
            _table,
            _identity,
            _witness,
            _generated,
            (MySqlException?)conflict,
            cancellationToken);

        public async ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
            CancellationToken cancellationToken
        )
        {
            var values = new Dictionary<IProperty, object?>(_identity);

            foreach (var pair in _witness)
            {
                values.TryAdd(pair.Key, pair.Value);
            }

            MySqlException? duplicate = null;

            try
            {
                // WHY: Omit generated keys: signed LastInsertedId cannot correlate unsigned native identities.
                _ = await _table
                    .InsertAsync(_protection, values, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (MySqlException failure) when (failure.Number == 1062)
            {
                duplicate = failure;
            }

            return new GraphAdjacencyCompactAllocation(null, duplicate);
        }

        public Exception Failure(
            string message
        ) => Invariant(message);
    }

    /// <summary>Uses the selected current-source witness without decoding it into model equality values.</summary>
    private readonly struct CurrentCompactRows : IGraphAdjacencyCompactRows
    {
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private readonly ulong _generation;
        private readonly MySqlGraphWriteProtection.CurrentPage _page;
        private readonly object?[] _row;
        private readonly MapAddress _address;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public CurrentCompactRows(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation,
            MySqlGraphWriteProtection.CurrentPage page,
            object?[] row,
            MapAddress address
        )
        {
            _scope = scope;
            _generation = generation;
            _page = page;
            _row = row;
            _address = address;
        }

        public ValueTask<ulong?> ReadAsync(
            Exception? conflict,
            CancellationToken cancellationToken
        ) => FindCurrentAsync(_scope.Protection, _address, (MySqlException?)conflict, cancellationToken);

        public async ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
            CancellationToken cancellationToken
        )
        {
            MySqlException? duplicate = null;

            try
            {
                _ = await _address
                    .Table
                    .InsertRebuildOriginalAsync(
                        _scope,
                        _generation,
                        _page,
                        _row,
                        _address.Identity,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (MySqlException failure) when (failure.Number == 1062)
            {
                duplicate = failure;
            }

            return new GraphAdjacencyCompactAllocation(null, duplicate);
        }

        public Exception Failure(
            string message
        ) => Invariant(message);
    }

    /// <summary>Retains one qualified map address; it conveys neither map existence nor write permission.</summary>
    internal sealed class MapAddress
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly Dictionary<IProperty, object?> _witness;

        private CurrentOriginalWitness? _current;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        public MapAddress(
            MySqlGraphMutationTable table,
            Dictionary<IProperty, object?> identity,
            Dictionary<IProperty, object?> witness,
            IProperty[] qualification,
            string generated
        )
        {
            _witness = witness;
            Table = table;
            Identity = identity;
            Qualification = qualification;
            Generated = generated;
        }

        internal MySqlGraphMutationTable Table { get; }
        internal Dictionary<IProperty, object?> Identity { get; }

        internal Dictionary<IProperty, object?> Witness => _current is null
            ? _witness
            : throw Invariant("A current native address does not expose decoded physical witness values.");

        internal IProperty[] Qualification { get; }
        private string Generated { get; }

        internal MySqlGraphNativeReadDependency.RowInputs CurrentInputs => (_current
            ?? throw Invariant("The map address has no genuine current source inputs.")).Inputs;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal static MapAddress FromCurrentOriginal(
            MySqlGraphMutationTable table,
            Dictionary<IProperty, object?> identity,
            IProperty[] qualification,
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation,
            MySqlGraphWriteProtection.CurrentPage page,
            object?[] row,
            GraphAdjacencyOriginalDescriptor decoder
        ) => new(table, identity, [], qualification, "Original")
        {
            _current = new CurrentOriginalWitness(scope, generation, page, row, decoder),
        };

        internal void RequireCurrent() => _current?.RequireCurrent();

        internal string Match(
            List<MySqlGraphParameter> parameters,
            string? alias = null
        ) => _current is { } current
            ? current.Match(
                Table,
                Identity,
                parameters,
                alias
                ?? throw Invariant("A native map correlation requires its actual table alias."),
                indexed: false)
            : $$"""
            {{Table.Match(Identity, parameters, alias)}} AND {{Table.Match(Witness, parameters, alias)}}
            """;

        internal IQueryable<ulong> CurrentQuery()
        {
            var current = _current ?? throw Invariant("A model map address has no native current query.");
            current.RequireCurrent();
            var protection = current.Protection;
            List<MySqlGraphParameter> parameters = [];
            var predicate = current.Match(Table, Identity, parameters, "p", indexed: true);

            var sqlRootLiteralSql = MySqlGraphSourceQuery.SqlRootLiteral(
                MySqlGraphWriterSourceQuery
                    .SelectSql(Table, Table.Properties)
                    .ToString());

            var predicateSql = predicate;
            var sql = $$"""
                {{sqlRootLiteralSql}} WHERE {{predicateSql}} LOCK IN SHARE MODE
                """;

            var root = MySqlGraphSourceQuery.SqlRoot(
                protection.Binding.Context,
                Table.Metadata,
                sql,
                MySqlGraphSourceQuery.NativeParameters(protection.Frame.Lease, parameters));

            var row = Expression.Parameter(root.ElementType, "currentOriginalMap");

            return MySqlGraphSourceQuery.Select<ulong>(
                root,
                Expression.Lambda(MySqlGraphProjection.Property(row, Table.Property(Generated)), row));
        }

        private sealed class CurrentOriginalWitness
        {
            private readonly GraphAdjacencyOriginalDescriptor _decoder;
            private readonly ulong _generation;
            private readonly MySqlGraphWriteProtection.CurrentPage _page;
            private readonly object?[] _row;
            private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;

            // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange
            // them as object.
            public CurrentOriginalWitness(
                MySqlGraphWriteProtection.MaintenanceScope scope,
                ulong generation,
                MySqlGraphWriteProtection.CurrentPage page,
                object?[] row,
                GraphAdjacencyOriginalDescriptor decoder
            )
            {
                _scope = scope;
                _generation = generation;
                _page = page;
                _row = row;
                _decoder = decoder;
                Inputs = page.NativeInputs(row);
            }

            internal MySqlGraphWriteProtection Protection => _scope.Protection;
            internal MySqlGraphNativeReadDependency.RowInputs Inputs { get; }

            internal void RequireCurrent()
            {
                _page.RequireRow(_scope, _row);
                Protection.GenerationState.RequireGeneration(_generation);
                Inputs.RequireCurrent(Protection.Frame, Protection.Descriptor);
            }

            // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core
            // and ADO.NET exchange them as object.
            internal string Match(
                MySqlGraphMutationTable target,
                Dictionary<IProperty, object?> identity,
                List<MySqlGraphParameter> parameters,
                string alias,
                bool indexed
            )
            {
                RequireCurrent();
                var source = new MySqlGraphMutationTable(
                    _page.Source.Metadata,
                    Protection.Binding.Context.GetService<ISqlGenerationHelper>());

                var primary = _page.Source.Metadata.FindPrimaryKey()
                        ?.Properties
                    ?? throw Invariant("A current original map lost its complete source primary key.");

                var uses = primary
                    .Select((property, index) => (index, property))
                    .ToArray();

                var sourceAlias = StringComparer.OrdinalIgnoreCase.Equals(alias, "currentOriginal")
                    ? "currentOriginalSource"
                    : "currentOriginal";

                var mapped = indexed
                    ? target.MatchSqlRoot(identity, parameters, alias)
                    : target.Match(identity, parameters, alias);

                var point = indexed
                    ? MySqlGraphSourceQuery.NativeInputSqlRootPredicate(source, sourceAlias, Inputs, uses, parameters)
                    : MySqlGraphSourceQuery.NativeInputPredicate(source, sourceAlias, Inputs, uses, parameters);

                var equality = new string[_decoder.WitnessTuple.Count];

                for (var index = 0; index < equality.Length; index++)
                {
                    var pair = $$"""
                        ({{
                            target.Column(_decoder.WitnessTuple[index].Metadata, alias)
                        }} <=> {{
                            source.Column(_decoder.ScopedPrincipalTuple[index].Metadata, sourceAlias)
                        }})
                        """;

                    equality[index] = indexed
                        ? MySqlGraphSourceQuery.SqlRootLiteral(pair)
                        : pair;
                }

                var from = $$"""{{source.Address}} AS `{{sourceAlias}}`""";

                return $$"""
                    {{mapped}} AND EXISTS (SELECT 1 FROM {{
                        (indexed
                            ? MySqlGraphSourceQuery.SqlRootLiteral(from)
                            : from)
                    }} WHERE {{point}} AND
                     {{string.Join(" AND ", equality)}} LOCK IN SHARE MODE)
                    """;
            }
        }
    }

    /// <summary>Resolves compact-map columns without carrying an unrelated source-row capability.</summary>
    private readonly struct CompactColumns : IGraphAdjacencyColumnValues
    {
        private readonly MySqlGraphMutationTable _table;

        public CompactColumns(
            MySqlGraphMutationTable table
        )
        {
            _table = table;
        }

        /// <inheritdoc />
        public IProperty Property(
            string name
        ) => _table.Property(name);
    }

    /// <summary>Reads the exact protected native witness without copying or converting its row.</summary>
    private readonly struct CompactWitness
        : IGraphAdjacencyWitnessValues
    {
        private readonly MySqlGraphWriterSourceQuery.BoundRoot _root;
        private readonly object?[] _row;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public CompactWitness(
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] row
        )
        {
            _root = root;
            _row = row;
        }

        /// <inheritdoc />
        public IProperty WitnessColumn(
            IProperty selected
        ) => selected;

        /// <inheritdoc />
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier table
        ) => _root.Value(_row, property);
    }
}
