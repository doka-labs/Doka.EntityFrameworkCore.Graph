namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    private static async Task RequireInstalledIndexesAsync(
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

    private static async Task RequireInstalledOwnerAsync(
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

    private static async Task RequireInstalledConstraintsAsync(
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
}
