namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWorksetModelPolicy
{
    private static IReadOnlyList<MySqlGraphParameter> TableParameters(
        MySqlGraphSession session,
        IEntityType entity
    )
    {
        var text = session
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("Installed schema qualification requires a mapped text parameter.");

        return
        [
            new MySqlGraphParameter("schema", text, entity.GetSchema(), true),
            new MySqlGraphParameter("table", text, entity.GetTableName(), false),
        ];
    }

    private static async ValueTask<int> CharacterWidthAsync(
        MySqlGraphSession session,
        GraphNativePropertyFacts? facts,
        CancellationToken cancellationToken,
        bool referenceFallback = false
    )
    {
        if (referenceFallback
            && session.MutationOwner is { } owner
            && facts is { TableName: { } table, ColumnName: { } column }
            && (facts.Collation is not null || facts.CharacterSet is null))
        {
            var address = new MySqlGraphNativeColumnFacts.Address(facts.Schema, table, column);
            var observed = owner
                .GetNativeTableFactsCache()
                .SourceWidth(address, cancellationToken);

            if (observed > 0)
            {
                session.Validate(cancellationToken);

                return observed;
            }
        }

        var mapping = session
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("Native character-set qualification requires a mapped text parameter.");

        if (CharacterWidthQuery(mapping, facts, referenceFallback) is not { } query)
        {
            return 0;
        }

        var (sql, parameters) = query;

        var width = 0;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                if (!referenceFallback)
                {
                    throw Unsupported("The native character set did not provide a finite indexed character width.");
                }
            }
            else
            {
                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                width = referenceFallback && reader.DbDataReader.IsDBNull(0)
                    ? 0
                    : reader.DbDataReader.GetInt32(0);
            }
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Preserve failed native qualification together with any independent reader cleanup failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        session.Validate(cancellationToken);

        return true switch
        {
            _ when width > 0 => width,
            _ when referenceFallback => 0,
            _ => throw Unsupported("The native character set returned an invalid indexed character width."),
        };
    }

    private static (string Sql, IReadOnlyList<MySqlGraphParameter>? Parameters)? CharacterWidthQuery(
        RelationalTypeMapping mapping,
        GraphNativePropertyFacts? facts,
        bool referenceFallback
    )
    {
        if (facts is { TableName: not null, ColumnName: not null }
            && (facts.Collation is not null || facts.CharacterSet is null))
        {
            // WHY: Explicit collations override defaults, including UCA names that do not identify a charset.
            return ("""
                SELECT cs.MAXLEN FROM information_schema.COLUMNS AS c INNER JOIN
                 information_schema.CHARACTER_SETS AS cs ON cs.CHARACTER_SET_NAME = c.CHARACTER_SET_NAME WHERE
                 c.TABLE_SCHEMA = COALESCE(@schema, DATABASE()) AND c.TABLE_NAME = @table AND c.COLUMN_NAME =
                 @column
                """,
            [
                new MySqlGraphParameter("schema", mapping, facts.Schema, true),
                new MySqlGraphParameter("table", mapping, facts.TableName, false),
                new MySqlGraphParameter("column", mapping, facts.ColumnName, false),
            ]);
        }

        if (facts?.Collation is not null)
        {
            if (referenceFallback)
            {
                return null;
            }

            throw Unsupported("A collated native component has no physical column for charset qualification.");
        }

        if (facts?.CharacterSet is { } charset)
        {
            return ("SELECT MAXLEN FROM information_schema.CHARACTER_SETS WHERE CHARACTER_SET_NAME = @charset",
                [new MySqlGraphParameter("charset", mapping, charset.Value, false)]);
        }

        // WHY: The private UUID uses this CREATE's database default rather than a host entity's defaults.
        return ("""
            SELECT MAXLEN FROM information_schema.CHARACTER_SETS WHERE CHARACTER_SET_NAME =
             @@character_set_database
            """,
            null);
    }
}
