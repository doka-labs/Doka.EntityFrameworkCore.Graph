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

    private static (string Table, string? Schema, string Name)[] ProducerColumns(
        MySqlGraphMutationTable rows,
        MySqlGraphMutationTable owner,
        IReadOnlyList<IProperty> rowProperties,
        IProperty ownerOperation
    )
    {
        var expected = new (string Table, string? Schema, string Name)[rowProperties.Count + 1];

        for (var index = 0; index < rowProperties.Count; index++)
        {
            expected[index] = (rows.Store.Name, rows.Store.Schema, rowProperties[index]
                .GetColumnName(rows.Store)!);
        }

        expected[^1] = (owner.Store.Name, owner.Store.Schema, ownerOperation.GetColumnName(owner.Store)!);

        return expected;
    }

    private static int ProducerPosition(
        MySqlDataReader data,
        (string Table, string? Schema, string Name)[] expected,
        string? database
    )
    {
        for (var index = 0; index < expected.Length; index++)
        {
            var column = expected[index];

            if ((column.Schema ?? database) == data.GetString(0)
                && column.Name == data.GetString(2)
                && column.Table == data.GetString(1))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Requires one inventory row to name an expected field without any value producer.</summary>
    private static void RequireProducerRow(
        MySqlDataReader data,
        (string Table, string? Schema, string Name)[] expected,
        bool[] seen,
        string? database,
        GraphBinding binding,
        MySqlGraphMutationTable rows,
        MySqlGraphMutationTable owner,
        IReadOnlyList<IProperty> rowProperties,
        IProperty ownerOperation,
        IReadOnlyList<Column> columns,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var position = ProducerPosition(data, expected, database);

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

    private static async Task RequireInstalledProducersAsync(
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

        var expected = ProducerColumns(rows, owner, rowProperties, ownerOperation);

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
                RequireProducerRow(
                    data,
                    expected,
                    seen,
                    runtime.Database,
                    binding,
                    rows,
                    owner,
                    rowProperties,
                    ownerOperation,
                    columns,
                    execution,
                    cancellationToken);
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

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
}
