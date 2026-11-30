namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    private static void RequireInstalled(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphObservedRelationLayout layout,
        ProtectedColumns source,
        MySqlGraphInstalledObservedClaim pending,
        MySqlGraphMutationTable rows,
        MySqlGraphMutationTable owner,
        MySqlGraphNativeLocator rowLocator,
        MySqlGraphNativeLocator ownerLocator,
        CancellationToken cancellationToken
    )
    {
        RequireDefinition(frame, binding, cancellationToken);
        layout.RequireDefinition(binding.Descriptor);
        pending.RequireDeclarationCurrent(frame, binding);
        source.RequireCurrent(frame);
        rowLocator.RequireCurrent(frame, rows);
        ownerLocator.RequireCurrent(frame, owner);
        var storage = pending.Storage;
        if (!ReferenceEquals(storage.Observed, layout)
            || !ReferenceEquals(rows.Metadata, storage.Rows)
            || !ReferenceEquals(owner.Metadata, storage.Owner))
        {
            throw Invariant("The installed native preparation lost its actual mapped tables or purpose.");
        }

        // WHY: Require every copied field against the same actual source-column owner before installed-stage use.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var fieldIndex = 0; fieldIndex < layout.Fields.Count; fieldIndex++)
        {
            var field = layout.Fields[fieldIndex];

            _ = source.RequireSource(frame, binding.Descriptor, layout.Source, field.Origin);
        }
    }

    private static async ValueTask RequireInstalledProducersAsync(
        MySqlGraphNativeMetadataReader reader,
        GraphExecutionScope execution,
        GraphBinding binding,
        MySqlGraphMutationTable rows,
        MySqlGraphMutationTable owner,
        IReadOnlyList<IProperty> rowProperties,
        IProperty ownerOperation,
        IReadOnlyList<Column> columns,
        CancellationToken cancellationToken
    )
    {
        var text = reader
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("The installed producer inventory has no native text mapping.");

        var expected = rowProperties
            .Select(property => (Table: rows.Store.Name, rows.Store.Schema,
                Name: property.GetColumnName(rows.Store)!))
            .Append(
                (Table: owner.Store.Name, owner.Store.Schema,
                    Name: ownerOperation.GetColumnName(owner.Store)!))
            .ToArray();

        var seen = new bool[expected.Length];
        var parameters = new[]
        {
            new MySqlGraphParameter("rowsSchema", text, rows.Store.Schema, true),
            new MySqlGraphParameter("rowsTable", text, rows.Store.Name, false),
            new MySqlGraphParameter("ownerSchema", text, owner.Store.Schema, true),
            new MySqlGraphParameter("ownerTable", text, owner.Store.Name, false),
        };

        var runtime = await reader
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RelationalDataReader? result = null;
        Exception? primary = null;
        try
        {
            var dispatched = await reader
                .ReadAsync(
                    """
                    SELECT TABLE_SCHEMA,TABLE_NAME,COLUMN_NAME,COLUMN_DEFAULT,EXTRA,GENERATION_EXPRESSION
                     FROM information_schema.COLUMNS WHERE (TABLE_SCHEMA=COALESCE(@rowsSchema,DATABASE())
                     AND TABLE_NAME=@rowsTable) OR (TABLE_SCHEMA=COALESCE(@ownerSchema,DATABASE()) AND
                     TABLE_NAME=@ownerTable)
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            result = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            if (data.FieldCount != 6)
            {
                throw Unsupported("The installed producer inventory has an unexpected shape.");
            }

            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                reader.Validate(cancellationToken);
                var position = Array.FindIndex(
                    expected,
                    column =>
                        (column.Schema ?? runtime.Database) == data.GetString(0)
                        && column.Name == data.GetString(2)
                        && column.Table == data.GetString(1));

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (position < 0
                    || seen[position]
                    || !MySqlGraphStageColumnPolicy.MatchesNativeProducer(
                        columns[position],
                        data.IsDBNull(3)
                            ? null
                            : data.GetString(3),
                        data.IsDBNull(4)
                            ? null
                            : data.GetString(4),
                        data.IsDBNull(5)
                            ? null
                            : data.GetString(5),
                        execution,
                        cancellationToken))
                {
                    throw Unsupported("The installed staging field is extra, ambiguous or has a value producer.");
                }

                var property = position < rowProperties.Count
                    ? rowProperties[position]
                    : ownerOperation;

                var store = position < rowProperties.Count
                    ? rows.Store
                    : owner.Store;

                var captured = binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                        fact.EntityName == property.DeclaringType.Name
                        && fact.PropertyName == property.Name
                        && fact.TableName == store.Name
                        && fact.Schema == store.Schema)
                    ?? throw Unsupported("The installed staging field has no captured native declaration.");

                var expectedDefault = MySqlGraphStageColumnPolicy.RequiredDefaultSql(columns[position]);
                if (property.ValueGenerated != ValueGenerated.Never
                    || property.GetComputedColumnSql() is not null
                    || property.FindAnnotation("Relational:DefaultValue") is not null
                    || captured.ExpectedStagingDefaultSql != expectedDefault
                    || (property.GetDefaultValueSql() is { } declaredDefault && declaredDefault != expectedDefault))
                {
                    throw Unsupported("The installed scratch default differs from its exact model declaration.");
                }

                seen[position] = true;
            }

            if (seen.Any(value => !value)
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The installed producer inventory is incomplete or has extra results.");
            }
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await reader
            .DisposeAsync(result, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        reader.Validate(cancellationToken);
    }

    private static async ValueTask RequireInstalledIndexesAsync(
        MySqlGraphMutationScope frame,
        IEntityType metadata,
        StoreObjectIdentifier store,
        CancellationToken cancellationToken
    )
    {
        List<StageIndex> expected =
        [
            new(
                "PRIMARY",
                true,
                metadata.FindPrimaryKey()!
                    .Properties
                    .Select(property =>
                        property.GetColumnName(store)!)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
        ];

        // WHY: RequireInstalledIndexesAsync appends metadata.GetIndexes() entries directly in their existing
        // traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var index in metadata.GetIndexes())
        {
            expected.Add(
                new StageIndex(
                    index.GetDatabaseName()!,
                    index.IsUnique,
                    index
                        .Properties
                        .Select(property => property.GetColumnName(store)!)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()));
        }

        var seen = new ulong[expected.Count];
        await MySqlGraphNativeIndexFacts
            .ReadAsync(
                frame,
                metadata,
                row =>
                {
                    var index = expected.FindIndex(candidate => candidate.Name == row.Name);
                    if (index < 0)
                    {
                        throw Unsupported("The installed stage has an undeclared actual native index.");
                    }

                    var declaration = expected[index];
                    var position = row.Position - 1;
                    if (declaration.Columns.Length > 32
                        || position < 0
                        || position >= declaration.Columns.Length
                        || (seen[index] & (1UL << position)) != 0
                        || row.Unique != declaration.Unique
                        || row.Column != declaration.Columns[position]
                        || row.Prefix is not null
                        || row.Direction != "A"
                        || row.Type != "BTREE"
                        || row.Ignored != "NO")
                    {
                        throw Unsupported(
                            "The installed stage lost a complete ordered full-value native lookup index.");
                    }

                    seen[index] |= 1UL << position;
                },
                () =>
                {
                    if (expected
                        .Where((index, ordinal) => seen[ordinal] != (1UL << index.Columns.Length) - 1)
                        .Any())
                    {
                        throw Unsupported("The installed stage has an incomplete visible native lookup inventory.");
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask RequireInstalledOwnerAsync(
        MySqlGraphNativeMetadataReader reader,
        GraphInstalledObservedLayout storage,
        MySqlGraphMutationTable rows,
        MySqlGraphMutationTable owner,
        CancellationToken cancellationToken
    )
    {
        var foreign = storage
            .Rows
            .GetForeignKeys()
            .Single();

        var name = foreign.GetConstraintName(rows.Store, owner.Store)
            ?? throw Unsupported("The installed owner relationship has no actual mapped constraint name.");

        var runtime = await reader
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        var expected = new Dictionary<string, MySqlGraphNativeForeignKeyFacts.Expected>(StringComparer.Ordinal)
        {
            [name] = new(
                foreign
                    .Properties
                    .Select(property => property.GetColumnName(rows.Store)!)
                    .ToArray(),
                owner.Store.Schema
                ?? runtime.Database
                ?? throw Unsupported("The installed owner has no actual native database."),
                owner.Store.Name,
                foreign
                    .PrincipalKey
                    .Properties
                    .Select(property => property.GetColumnName(owner.Store)!)
                    .ToArray(),
                MySqlGraphNativeForeignKeyFacts.NativeDeleteRule(foreign.DeleteBehavior)
                ?? throw Unsupported("The installed owner has an unsupported delete rule.")),
        };

        var inventory = new MySqlGraphNativeForeignKeyFacts.Inventory(expected);
        var text = reader
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("The installed relationship inventory has no native text mapping.");

        var parameters = new[]
        {
            new MySqlGraphParameter("schema", text, rows.Store.Schema, true),
            new MySqlGraphParameter("table", text, rows.Store.Name, false),
        };

        RelationalDataReader? result = null;
        Exception? primary = null;
        try
        {
            var dispatched = await reader
                .ReadAsync(
                    MySqlGraphNativeForeignKeyFacts.SelectSql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            result = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                reader.Validate(cancellationToken);
                if (inventory.Observe(MySqlGraphNativeForeignKeyFacts.Decode(data))
                    != MySqlGraphNativeForeignKeyFacts.Agreement.Accepted)
                {
                    throw Unsupported("The installed stage has a different complete native owner relationship.");
                }
            }

            if (!inventory.Complete
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The installed owner relationship has incomplete visible native metadata.");
            }
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await reader
            .DisposeAsync(result, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        reader.Validate(cancellationToken);
    }

    private static async ValueTask RequireInstalledConstraintsAsync(
        MySqlGraphNativeMetadataReader reader,
        MySqlGraphMutationTable table,
        string? foreignName,
        CancellationToken cancellationToken
    )
    {
        var text = reader
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("The installed constraint inventory has no native text mapping.");

        var parameters = new[]
        {
            new MySqlGraphParameter("schema", text, table.Store.Schema, true),
            new MySqlGraphParameter("table", text, table.Store.Name, false),
        };

        var primaryFound = false;
        var foreignFound = false;
        RelationalDataReader? result = null;
        Exception? primary = null;
        try
        {
            var dispatched = await reader
                .ReadAsync(
                    """
                    SELECT CONSTRAINT_NAME,CONSTRAINT_TYPE FROM information_schema.TABLE_CONSTRAINTS WHERE
                     CONSTRAINT_SCHEMA=COALESCE(@schema,DATABASE()) AND TABLE_NAME=@table
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            result = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            if (data.FieldCount != 2)
            {
                throw Unsupported("The actual installed constraint inventory has an unexpected native shape.");
            }

            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                reader.Validate(cancellationToken);
                if (data.GetString(0) == "PRIMARY"
                    && data.GetString(1) == "PRIMARY KEY"
                    && !primaryFound)
                {
                    primaryFound = true;
                }
                else if (foreignName is not null
                    && data.GetString(0) == foreignName
                    && data.GetString(1) == "FOREIGN KEY"
                    && !foreignFound)
                {
                    foreignFound = true;
                }
                else
                {
                    throw Unsupported("The actual installed stage has an undeclared or duplicate native constraint.");
                }
            }

            if (!primaryFound
                || foreignFound != foreignName is not null
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The installed constraint inventory is incomplete or has extra results.");
            }
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await reader
            .DisposeAsync(result, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        reader.Validate(cancellationToken);
    }

    internal sealed partial class StageDomains
    {
        private StageDomains(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            InstalledPreparation preparation
        )
        {
            _frame = frame;
            _binding = binding;
            Table = table;
            _layout = layout;
            _source = source;
            _preparation = preparation;
            _columns = preparation.Fields;
        }

        /// <summary>Observes actual migration-owned schema before adopting its genuine completed claim.</summary>
        internal static async ValueTask<StageDomains> CreateInstalledAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns sourceColumns,
            MySqlGraphInstalledObservedClaim pending,
            CancellationToken cancellationToken
        )
        {
            InstalledPreparation? preparation = null;
            MySqlGraphObservedTable? table = null;
            try
            {
                preparation = await InstalledPreparation
                    .ReadAsync(
                        frame,
                        binding,
                        layout,
                        sourceColumns,
                        pending,
                        cancellationToken)
                    .ConfigureAwait(false);

                await pending
                    .ClaimAsync(preparation, cancellationToken)
                    .ConfigureAwait(false);

                table = MySqlGraphObservedTable.FromInstalled(frame, binding, pending);
                preparation.RequireCurrent(frame, binding, pending);

                return new StageDomains(frame, binding, table, layout, sourceColumns, preparation);
            }
            catch (Exception primary)
            {
                var failure = preparation?.Release(primary) ?? primary;
                GraphReadCleanup.Throw(Release(frame, table, null, null, failure));

                throw;
            }
        }
    }

    /// <summary>Retains actual schema and MDL without granting installed ownership or rows.</summary>
    internal sealed class InstalledPreparation : IDisposable
    {
        private readonly GraphBinding _binding;
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphObservedRelationLayout _layout;
        private readonly Column[] _observed;
        private readonly MySqlGraphMutationTable _owner;
        private readonly MySqlGraphNativeLocator _ownerLocator;
        private readonly MySqlGraphInstalledObservedClaim _pending;
        private readonly long _retained;
        private readonly MySqlGraphNativeLocator _rowLocator;
        private readonly MySqlGraphMutationTable _rows;
        private readonly ProtectedColumns _source;
        private bool _disposed;

        private InstalledPreparation(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            MySqlGraphInstalledObservedClaim pending,
            MySqlGraphMutationTable rows,
            MySqlGraphMutationTable owner,
            MySqlGraphNativeLocator rowLocator,
            MySqlGraphNativeLocator ownerLocator,
            Column[] observed,
            long retained
        )
        {
            _frame = frame;
            _binding = binding;
            _layout = layout;
            _source = source;
            _pending = pending;
            _rows = rows;
            _owner = owner;
            _rowLocator = rowLocator;
            _ownerLocator = ownerLocator;
            _observed = observed;
            _retained = retained;
            Fields = observed
                .Skip(2)
                .Take(layout.Fields.Count)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        internal Column[] Fields { get; }

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        internal static async ValueTask<InstalledPreparation> ReadAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            MySqlGraphInstalledObservedClaim pending,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, binding, cancellationToken);
            layout.RequireDefinition(binding.Descriptor);
            pending.RequireDeclarationCurrent(frame, binding);
            var storage = pending.Storage;
            if (!ReferenceEquals(storage.Observed, layout))
            {
                throw Invariant("The installed preparation belongs to another actual principal purpose.");
            }

            var retained = checked(8L
                + 4L * storage.StoredFields.Count
                + storage
                    .Rows
                    .GetIndexes()
                    .Sum(index => index.Properties.Count + 1));

            frame.Execution.Retain(retained);
            Column[]? observed = null;
            try
            {
                var helper = frame.Lease.Context.GetService<ISqlGenerationHelper>();
                var rows = new MySqlGraphMutationTable(storage.Rows, helper);
                var owner = new MySqlGraphMutationTable(storage.Owner, helper);

                // WHY: Preparation needs MDL and schema identity; empty operation gaps would block unrelated claims.
                var rowLocator = await MySqlGraphWriteProtection
                    .AcquireMetadataLocatorAsync(
                        frame,
                        rows,
                        cancellationToken)
                    .ConfigureAwait(false);

                var ownerLocator = await MySqlGraphWriteProtection
                    .AcquireMetadataLocatorAsync(
                        frame,
                        owner,
                        cancellationToken)
                    .ConfigureAwait(false);

                RequireInstalled(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    cancellationToken);

                using var observation = frame.BeginNativeScalarObservation(cancellationToken);
                var reader = new MySqlGraphNativeMetadataReader(frame);
                var rowProperties = new[] { storage.RowOperationId, storage.RowSequence }
                    .Concat(storage.StoredFields)
                    .ToArray();

                var addresses = rowProperties
                    .Select(property => new Address(
                        rows.Store.Schema,
                        rows.Store.Name,
                        property.GetColumnName(rows.Store)
                        ?? throw Unsupported("An installed staging field lost its physical column.")))
                    .Append(
                        new Address(
                            owner.Store.Schema,
                            owner.Store.Name,
                            storage.OwnerOperationId.GetColumnName(owner.Store)
                            ?? throw Unsupported("The installed owner lost its operation column.")))
                    .ToArray();

                observed = await ReadCoreAsync(reader, addresses, cancellationToken, frame)
                    .ConfigureAwait(false);

                observation.RequireScalarCurrent(frame, cancellationToken);
                RequireInstalled(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    cancellationToken);

                for (var index = 0; index < rowProperties.Length; index++)
                {
                    var property = rowProperties[index];
                    if (!MatchesMappedColumn(observed[index], property, property.IsColumnNullable(rows.Store)))
                    {
                        throw Unsupported("The actual installed field differs from its exact declared native mapping.");
                    }

                    if (index >= 2)
                    {
                        var original = source.RequireSource(
                            frame,
                            binding.Descriptor,
                            layout.Source,
                            layout.Fields[index - 2].Origin);

                        if (observed[index].Nullable != original.Nullable
                            || !SameCopiedDomain(original, observed[index])
                            || (IsFinite(original)
                                && !original.NativeFiniteMemberHex!
                                    .SequenceEqual(observed[index].NativeFiniteMemberHex!)))
                        {
                            throw Unsupported("The installed copied field differs from its protected source domain.");
                        }
                    }
                }

                if (!MatchesMappedColumn(observed[^1], storage.OwnerOperationId, false)
                    || !SameCopiedDomain(observed[0], observed[^1]))
                {
                    throw Unsupported("The installed operation owner and source rows have different native domains.");
                }

                await RequireInstalledProducersAsync(
                        reader,
                        frame.Execution,
                        binding,
                        rows,
                        owner,
                        rowProperties,
                        storage.OwnerOperationId,
                        observed,
                        cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledIndexesAsync(frame, storage.Rows, rows.Store, cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledIndexesAsync(frame, storage.Owner, owner.Store, cancellationToken)
                    .ConfigureAwait(false);

                var foreignName = storage
                        .Rows
                        .GetForeignKeys()
                        .Single()
                        .GetConstraintName(rows.Store, owner.Store)
                    ?? throw Unsupported("The installed stage lost its declared owner constraint name.");

                await RequireInstalledConstraintsAsync(reader, rows, foreignName, cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledConstraintsAsync(reader, owner, null, cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledOwnerAsync(reader, storage, rows, owner, cancellationToken)
                    .ConfigureAwait(false);

                observation.RequireScalarCurrent(frame, cancellationToken);
                RequireInstalled(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    cancellationToken);

                return new InstalledPreparation(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    observed,
                    retained);
            }
            catch (Exception primary)
            {
                primary = ReleaseFiniteStorage(observed, primary) ?? primary;
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));

                throw;
            }
        }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphInstalledObservedClaim pending
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(pending, _pending))
            {
                throw Invariant("The native installed preparation belongs to another actual pending claim.");
            }

            RequireInstalled(
                frame,
                binding,
                _layout,
                _source,
                pending,
                _rows,
                _owner,
                _rowLocator,
                _ownerLocator,
                CancellationToken.None);
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_disposed)
            {
                return primary;
            }

            _disposed = true;
            primary = ReleaseFiniteStorage(_observed, primary);
            Array.Clear(Fields);
            Array.Clear(_observed);

            return MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, _retained, primary);
        }
    }
}
