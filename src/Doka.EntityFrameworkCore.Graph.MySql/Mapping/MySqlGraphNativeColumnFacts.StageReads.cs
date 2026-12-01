namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphNativeColumnFacts
{
    /// <summary>Adopts one genuine temporary table after fresh domain and complete index observations.</summary>
    internal static ValueTask<StageDomains> ReadStageAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphObservedTable table,
        GraphObservedRelationLayout layout,
        ProtectedColumns sourceColumns,
        CancellationToken cancellationToken
    ) => StageDomains.ReadAsync(
        frame,
        binding,
        table,
        layout,
        sourceColumns,
        cancellationToken);

    private static async ValueTask<ShownColumn[]> ReadStageColumnsAsync(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphObservedTable table,
        StagePlan plan,
        CancellationToken cancellationToken
    )
    {
        var result = new ShownColumn[plan.Names.Length];
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RelationalDataReader? reader = null;
        Exception? primary = null;
        try
        {
            var dispatched = await owner
                .ReadAsync($$"""SHOW FULL COLUMNS FROM {{table.Address}}""", [], cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            RequireHeader(
                data,
                [
                    "Field", "Type", "Collation", "Null", "Key", "Default", "Extra",
                    "Privileges", "Comment",
                ]);

            var count = 0;
            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (count >= result.Length
                    || !StringComparer.Ordinal.Equals(data.GetString(0), plan.Names[count])
                    || data.GetString(3) is not ("YES" or "NO")
                    || data.IsDBNull(6))
                {
                    throw Unsupported("The original staging header has an unexpected field or native producer.");
                }

                var extra = data.GetString(6);

                // WHY: MySQL 8.4/9.7 SHOW on genuine TEMP tables reports literal NULL for no producer.
                // Native AUTO_INCREMENT/on-update/generated flags remain unchanged and are rejected below.
                extra = !facts.IsMariaDb && extra == "NULL"
                    ? string.Empty
                    : extra;

                var column = new ShownColumn(
                    data.GetString(0),
                    data.GetString(1),
                    data.IsDBNull(2)
                        ? null
                        : data.GetString(2),
                    data.GetString(3) == "YES",
                    data.IsDBNull(5)
                        ? null
                        : data.GetString(5),
                    extra);

                plan.RequireProducer(count, column, cancellationToken);
                result[count++] = column;
            }

            if (count != result.Length
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The actual staging header is missing fields or has an additional result.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        owner.Validate(cancellationToken);

        return result;
    }

    private static async ValueTask<(string[] Members, NativeFiniteHex? NativeHex)> ReadStageFiniteAsync(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphObservedTable table,
        string name,
        Column column,
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    )
    {
        if (!MySqlGraphFiniteTextFacetReader.TryReadCatalog(column.ColumnType, out var set, out var count)
            || set != StringComparer.OrdinalIgnoreCase.Equals(column.DataType, "set"))
        {
            throw Unsupported("The actual staging finite column has no complete declaration count.");
        }

        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!facts.IsMariaDb)
        {
            return await ReadMySqlFiniteAsync(
                    owner,
                    table.Address,
                    helper.DelimitIdentifier(name),
                    column,
                    count,
                    set,
                    frame,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var countText = count.ToString(CultureInfo.InvariantCulture);

        var identifierSql = helper.DelimitIdentifier(name);
        var addressSql = table.Address;
        var countTextSql = countText;
        var conditionSql = set
            ? "CAST(1 AS UNSIGNED) << (n-1)"
            : "n";

        var countTextSql2 = countText;
        var sql = $$"""
            BEGIN NOT ATOMIC DECLARE c CURSOR FOR SELECT {{identifierSql}} AS x
             FROM {{addressSql}}; BEGIN DECLARE v ROW TYPE OF c; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n
             <= {{countTextSql}} DO SET v.x={{conditionSql}}; SELECT n,CAST(v.x ^ 0 AS UNSIGNED),HEX(CONVERT(v.x USING
             utf8mb4)),CHARSET(v.x),COLLATION(v.x),HEX(v.x); SET n=n+1; END WHILE; END; SELECT {{countTextSql2}},
            @@in_transaction,DATABASE(),CONNECTION_ID(); END
            """;

        return await ReadFiniteCoreAsync(
                owner,
                column,
                count,
                set,
                sql,
                frame,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task ReadStageIndexesAsync(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphObservedTable table,
        StagePlan plan,
        CancellationToken cancellationToken
    )
    {
        var seen = new ulong[plan.Indexes.Count];
        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RelationalDataReader? reader = null;
        Exception? primary = null;
        try
        {
            var dispatched = await owner
                .ReadAsync($$"""SHOW INDEX FROM {{table.Address}}""", [], cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            RequireIndexHeader(data, facts.IsMariaDb);
            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);
                var index = plan.Indexes.FindIndex(candidate => candidate.Name == data.GetString(2));
                var position = data.GetInt32(3) - 1;
                if (index < 0
                    || !StringComparer.Ordinal.Equals(
                        helper.DelimitIdentifier(data.GetString(0)),
                        table.Address))
                {
                    throw Unsupported("The actual staging inventory has an unknown index or native table address.");
                }

                var expected = plan.Indexes[index];

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (position < 0
                    || position >= expected.Columns.Length
                    || position >= 32
                    || (seen[index] & (1UL << position)) != 0
                    || data.GetInt32(1)
                    != (expected.Unique
                        ? 0
                        : 1)
                    || data.IsDBNull(4)
                    || data.GetString(4) != expected.Columns[position]
                    || data.IsDBNull(5)
                    || data.GetString(5) != "A"
                    || !data.IsDBNull(7)
                    || data.GetString(10) != "BTREE"
                    || !IsUsableShownIndex(data, facts.IsMariaDb))
                {
                    throw Unsupported("An actual staging index is not its complete ordered full-value native tuple.");
                }

                seen[index] |= 1UL << position;
            }

            if (await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false)
                || plan
                    .Indexes
                    .Where((index, ordinal) => seen[ordinal] != (1UL << index.Columns.Length) - 1)
                    .Any())
            {
                throw Unsupported("The actual staging inventory is missing a complete required native index.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        owner.Validate(cancellationToken);
    }

    /// <summary>Checks each family's complete SHOW INDEX shape, including MySQL expression indexes.</summary>
    private static void RequireIndexHeader(
        MySqlDataReader reader,
        bool mariaDb
    )
    {
        if (mariaDb)
        {
            RequireHeader(
                reader,
                [
                    "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation",
                    "Cardinality", "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment", "Ignored",
                ]);

            return;
        }

        RequireHeader(
            reader,
            [
                "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation",
                "Cardinality", "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment", "Visible",
                "Expression",
            ]);
    }

    private static bool IsUsableShownIndex(
        MySqlDataReader reader,
        bool mariaDb
    ) => mariaDb
        ? reader.GetString(13) == "NO"
        : reader.GetString(13) == "YES" && reader.IsDBNull(14);

    private static void RequireHeader(
        MySqlDataReader reader,
        IReadOnlyList<string> names
    )
    {
        if (reader.FieldCount != names.Count)
        {
            throw Unsupported("The original staging metadata has an unexpected native field count.");
        }

        // WHY: RequireHeader checks names in stored order and stops at the first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < names.Count; index++)
        {
            if (reader.GetName(index) != names[index])
            {
                throw Unsupported("The original staging metadata has an unexpected native field name.");
            }
        }
    }

    private static void AppendStageType(
        StringBuilder sql,
        Column column,
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    )
    {
        if (IsFinite(column))
        {
            if (column.NativeFiniteMemberHex is not { } bytes
                || column.FiniteMembers is not { } members
                || bytes.Count != members.Count)
            {
                throw Unsupported("A staged finite declaration requires its complete original native member bytes.");
            }

            sql
                .Append(column.DataType)
                .Append('(');

            for (var index = 0; index < bytes.Count; index++)
            {
                frame.Execution.Checkpoint(cancellationToken);
                if (index != 0)
                {
                    sql.Append(',');
                }

                sql
                    .Append("X'")
                    .Append(bytes[index])
                    .Append('\'');
            }

            sql.Append(')');
        }
        else
        {
            sql.Append(column.ColumnType);
        }

        if (column.CharacterSet is { } charset)
        {
            RequireDomainIdentifier(charset);
            sql
                .Append(" CHARACTER SET ")
                .Append(charset);
        }

        if (column.Collation is { } collation)
        {
            RequireDomainIdentifier(collation);
            sql
                .Append(" COLLATE ")
                .Append(collation);
        }
    }

    private static void RequireDomainIdentifier(
        string value
    )
    {
        if (value.Length == 0
            || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw Unsupported("The observed native character domain has no closed identifier spelling.");
        }
    }

    private sealed record ShownColumn(
        string Name,
        string Type,
        string? Collation,
        bool Nullable,
        string? Default,
        string Extra
    );

    private sealed record StageIndex(
        string Name,
        bool Unique,
        string[] Columns
    );
}
