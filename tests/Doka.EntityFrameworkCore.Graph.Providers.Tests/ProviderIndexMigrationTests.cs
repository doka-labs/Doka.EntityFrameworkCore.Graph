namespace Doka.Graph.Providers.Tests;

/// <summary>Executes genuine EF migrations and checks ordered native index and constraint coordinates.</summary>
public sealed class ProviderIndexMigrationTests
{
    private static readonly string[] s_expectedProviderIndexMigration1 = ["OperationId", "K0"];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderIndexMigrationTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the selected native targets for ordinary and installed-workspace models.</summary>
    public static TheoryData<string, bool> Targets
    {
        get
        {
            var data = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

    /// <summary>Preserves native index order, uniqueness, primary keys and foreign keys through migrations.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteNonQueryAsync_GeneratedMigration_InstallsOrderedIndexesAndConstraints(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using DbContext host = installed
            ? database.CreateContext<CollatedIdentityContext>(options => new CollatedIdentityContext(options))
            : database.CreateContext();

        var model = host.GetService<IDesignTimeModel>()
            .Model;

        var relational = model.GetRelationalModel();
        var operations = host
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, relational);

        var commands = host
            .GetService<IMigrationsSqlGenerator>()
            .Generate(operations, model);

        var expectedIndexes = ExpectedIndexes(relational);
        var primaryKeys = ExpectedPrimaryKeys(relational);
        var foreignKeys = ExpectedForeignKeys(relational);

        // Act
        await host
            .GetService<IMigrationCommandExecutor>()
            .ExecuteNonQueryAsync(
                commands,
                host.GetService<IRelationalConnection>(),
                new MigrationExecutionState(),
                commitTransaction: true,
                isolationLevel: null,
                cancellationToken: cancellationToken);

        await host.Database.OpenConnectionAsync(cancellationToken);
        var indexes = await ReadIndexesAsync(host, database.Target, relational, cancellationToken);
        var actualForeignKeys = await ReadForeignKeysAsync(host, database.Target, relational, cancellationToken);

        // Assert
        Assert.NotEmpty(operations.OfType<CreateTableOperation>());
        Assert.NotEmpty(operations.OfType<CreateIndexOperation>());
        Assert.NotEmpty(expectedIndexes);
        AssertIndexesInstalled(expectedIndexes, primaryKeys, indexes);
        Assert.Equal(foreignKeys, actualForeignKeys.Order(StringComparer.Ordinal));

        // WHY: An existing primary key already supplies uniqueness; a multigraph must not require
        // a redundant unique secondary index when its independently identified edges may coexist.
        Assert.Contains(indexes, index => index.Unique);
        Assert.Contains(expectedIndexes, index => index.Columns.Length > 1);
        AssertEndpointIndexes(installed, indexes);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static NativeIndex[] ExpectedIndexes(
        IRelationalModel relational
    ) => relational
        .Tables
        .SelectMany(table => table.Indexes.Select(index => new NativeIndex(
            table.Name,
            index.Name,
            index.IsUnique,
            false,
            index
                .Columns
                .Select(column => column.Name)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray())))
        .ToArray();

    private static NativeIndex[] ExpectedPrimaryKeys(
        IRelationalModel relational
    ) => relational
        .Tables
        .Where(table => table.PrimaryKey is not null)
        .Select(table => new NativeIndex(
            table.Name,
            table.PrimaryKey!.Name,
            true,
            true,
            table
                .PrimaryKey
                .Columns
                .Select(column => column.Name)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()))
        .ToArray();

    private static string[] ExpectedForeignKeys(
        IRelationalModel relational
    ) => relational
        .Tables
        .SelectMany(table => table.ForeignKeyConstraints.Select(key => ForeignKeySignature(
            table.Name,
            key.Columns.Select(column => column.Name),
            key.PrincipalTable.Name,
            key.PrincipalColumns.Select(column => column.Name))))
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static void AssertIndexesInstalled(
        NativeIndex[] expectedIndexes,
        NativeIndex[] primaryKeys,
        IReadOnlyList<NativeIndex> indexes
    )
    {
        foreach (var expected in expectedIndexes)
        {
            var actual = Assert.Single(indexes, index => index.Table == expected.Table && index.Name == expected.Name);
            Assert.Equal(expected.Unique, actual.Unique);
            Assert.Equal(expected.Columns, actual.Columns);
        }

        foreach (var expected in primaryKeys)
        {
            var actual = Assert.Single(indexes, index => index.Table == expected.Table && index.Primary);
            Assert.True(actual.Unique);
            Assert.Equal(expected.Columns, actual.Columns);
        }
    }

    private static void AssertEndpointIndexes(
        bool installed,
        IReadOnlyList<NativeIndex> indexes
    )
    {
        if (installed)
        {
            Assert.Contains(indexes, index => index.Table == "CollatedEdges" && index.Columns[0] == "From");
            Assert.Contains(indexes, index => index.Table == "CollatedEdges" && index.Columns[0] == "To");
            var visited = Assert.Single(indexes, index => index is { Table: "CollationWorkVisited", Primary: true });
            Assert.Equal(s_expectedProviderIndexMigration1, visited.Columns);
        }
        else
        {
            Assert.Contains(indexes, index => index.Table == "ProviderEdges" && index.Columns[0] == "Source");
            Assert.Contains(indexes, index => index.Table == "ProviderEdges" && index.Columns[0] == "Target");
        }
    }

    private static string IndexCatalogSql(
        ProviderTarget target
    ) => target.IsPostgres
        ? """
        SELECT t.relname::text, i.relname::text, x.indisunique, x.indisprimary,
        k.ordinality::int, a.attname::text
        FROM pg_catalog.pg_index x
        JOIN pg_catalog.pg_class t ON t.oid = x.indrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = t.relnamespace
        JOIN pg_catalog.pg_class i ON i.oid = x.indexrelid
        CROSS JOIN LATERAL unnest(x.indkey) WITH ORDINALITY k(attnum, ordinality)
        JOIN pg_catalog.pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
        WHERE n.nspname = current_schema() AND k.ordinality <= x.indnkeyatts
        """
        : """
        SELECT t.name, i.name, i.is_unique, i.is_primary_key, ic.key_ordinal, c.name
        FROM sys.tables t
        JOIN sys.indexes i ON i.object_id = t.object_id
        JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id =
        i.index_id
        JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE t.is_ms_shipped = 0 AND ic.key_ordinal > 0
        """;

    private static NativeIndex[] GroupIndexes(
        List<IndexColumn> rows
    ) => rows
        .GroupBy(row => (row.Table, row.Name, row.Unique, row.Primary))
        .Select(group => new NativeIndex(
            group.Key.Table,
            group.Key.Name,
            group.Key.Unique,
            group.Key.Primary,
            group
                .OrderBy(row => row.Ordinal)
                .Select(row => row.Column)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()))
        .ToArray();

    private static async Task<IReadOnlyList<NativeIndex>> ReadIndexesAsync(
        DbContext host,
        ProviderTarget target,
        IRelationalModel model,
        CancellationToken cancellationToken
    )
    {
        List<IndexColumn> rows = [];

        if (target.IsSqlite)
        {
            foreach (var table in model.Tables)
            {
                await using var command = host
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                command.CommandText = """
                SELECT il.name, il.[unique], ix.seqno, ix.name
                FROM pragma_index_list(@table) AS il
                JOIN pragma_index_info(il.name) AS ix
                WHERE il.origin <> 'pk'
                ORDER BY il.name, ix.seqno
                """;

                Parameter(command, "table", table.Name);
                await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
                {
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        rows.Add(
                            new IndexColumn(
                                table.Name,
                                reader.GetString(0),
                                reader.GetBoolean(1),
                                false,
                                reader.GetInt32(2),
                                reader.GetString(3)));
                    }
                }

                command.CommandText = "SELECT name, pk FROM pragma_table_xinfo(@table) WHERE pk > 0 ORDER BY pk";
                await using var primary = await command.ExecuteReaderAsync(cancellationToken);

                while (await primary.ReadAsync(cancellationToken))
                {
                    rows.Add(
                        new IndexColumn(table.Name, "primary", true, true, primary.GetInt32(1), primary.GetString(0)));
                }
            }
        }
        else
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = IndexCatalogSql(target);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(
                    new IndexColumn(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetBoolean(2),
                        reader.GetBoolean(3),
                        Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture),
                        reader.GetString(5)));
            }
        }

        return GroupIndexes(rows);
    }

    private static async Task<IReadOnlyList<string>> ReadForeignKeysAsync(
        DbContext host,
        ProviderTarget target,
        IRelationalModel model,
        CancellationToken cancellationToken
    )
    {
        List<ForeignKeyColumn> rows = [];

        if (target.IsSqlite)
        {
            foreach (var table in model.Tables)
            {
                await using var command = host
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                command.CommandText = "SELECT id, seq, [table], [from], [to] FROM pragma_foreign_key_list(@table)";
                Parameter(command, "table", table.Name);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    rows.Add(
                        new ForeignKeyColumn(
                            table.Name,
                            reader
                                .GetInt32(0)
                                .ToString(CultureInfo.InvariantCulture),
                            reader.GetInt32(1),
                            reader.GetString(3),
                            reader.GetString(2),
                            reader.GetString(4)));
                }
            }
        }
        else
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = target.IsPostgres
                ? """
                SELECT t.relname::text, f.conname::text, k.ordinality::int, a.attname::text,
                p.relname::text, b.attname::text
                FROM pg_catalog.pg_constraint f
                JOIN pg_catalog.pg_class t ON t.oid = f.conrelid
                JOIN pg_catalog.pg_namespace n ON n.oid = t.relnamespace
                JOIN pg_catalog.pg_class p ON p.oid = f.confrelid
                CROSS JOIN LATERAL unnest(f.conkey, f.confkey) WITH ORDINALITY k(dependent, principal,
                ordinality)
                JOIN pg_catalog.pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.dependent
                JOIN pg_catalog.pg_attribute b ON b.attrelid = p.oid AND b.attnum = k.principal
                WHERE f.contype = 'f' AND n.nspname = current_schema()
                """
                : """
                SELECT t.name, f.name, k.constraint_column_id, a.name, p.name, b.name
                FROM sys.foreign_keys f
                JOIN sys.tables t ON t.object_id = f.parent_object_id
                JOIN sys.tables p ON p.object_id = f.referenced_object_id
                JOIN sys.foreign_key_columns k ON k.constraint_object_id = f.object_id
                JOIN sys.columns a ON a.object_id = k.parent_object_id AND a.column_id =
                k.parent_column_id
                JOIN sys.columns b ON b.object_id = k.referenced_object_id AND b.column_id =
                k.referenced_column_id
                """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(
                    new ForeignKeyColumn(
                        reader.GetString(0),
                        reader.GetString(1),
                        Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture),
                        reader.GetString(3),
                        reader.GetString(4),
                        reader.GetString(5)));
            }
        }

        return rows
            .GroupBy(row => (row.Table, row.Name, row.Principal))
            .Select(group => ForeignKeySignature(
                group.Key.Table,
                group
                    .OrderBy(row => row.Ordinal)
                    .Select(row => row.Column),
                group.Key.Principal,
                group
                    .OrderBy(row => row.Ordinal)
                    .Select(row => row.PrincipalColumn)))
            .ToArray();
    }

    private static string ForeignKeySignature(
        string table,
        IEnumerable<string> columns,
        string principal,
        IEnumerable<string> principalColumns
    ) => table + "(" + string.Join(",", columns) + ")->" + principal + "(" + string.Join(",", principalColumns) + ")";

    private static void Parameter(
        DbCommand command,
        string name,
        string value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private sealed record NativeIndex(
        string Table,
        string Name,
        bool Unique,
        bool Primary,
        string[] Columns
    );

    private sealed record IndexColumn(
        string Table,
        string Name,
        bool Unique,
        bool Primary,
        int Ordinal,
        string Column
    );

    private sealed record ForeignKeyColumn(
        string Table,
        string Name,
        int Ordinal,
        string Column,
        string Principal,
        string PrincipalColumn
    );
}
