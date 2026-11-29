namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationDatabase
{
    /// <summary>Reads actual schema, ordered index coordinates, and constraints from native catalogs.</summary>
    /// <param name="cancellationToken">Cancels catalog queries and reader consumption.</param>
    /// <returns>Sorted catalog signatures suitable for before-and-after ownership assertions.</returns>
    public async Task<string[]> ReadCatalogAsync(
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(GraphMigrationStage.Baseline);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var rows = new List<string>();

        foreach (var (kind, sql) in CatalogQueries())
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds;
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                var fields = new string[reader.FieldCount + 1];
                fields[0] = kind;

                // WHY: Preserve catalog column order without a per-field projection or iterator allocation.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < reader.FieldCount; index++)
                {
                    fields[index + 1] = reader.IsDBNull(index)
                        ? "<null>"
                        : Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture) ?? string.Empty;
                }

                rows.Add(string.Join('|', fields));
            }
        }

        return rows
            .Order(StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private (string Kind, string Sql)[] CatalogQueries() => Target switch
    {
        var target when GraphMigrationTargets.IsMySql(target) => MySqlCatalogQueries(),
        var target when target.StartsWith("postgres", StringComparison.Ordinal) => PostgresCatalogQueries(),
        var target when target.StartsWith("sqlserver", StringComparison.Ordinal) => SqlServerCatalogQueries(),
        _ => SqliteCatalogQueries(),
    };

    private static (string Kind, string Sql)[] MySqlCatalogQueries() =>
    [
        ("table", """
            SELECT table_name,engine,table_collation FROM information_schema.tables
            WHERE table_schema=DATABASE()
            """),
        ("column", """
            SELECT table_name,column_name,ordinal_position,column_type,is_nullable,column_default,
                character_set_name,collation_name,extra,generation_expression
            FROM information_schema.columns WHERE table_schema=DATABASE()
            """),
        ("index", """
            SELECT table_name,index_name,CASE WHEN non_unique=0 THEN 1 ELSE 0 END,seq_in_index,column_name
            FROM information_schema.statistics WHERE table_schema=DATABASE()
            """),
        ("constraint", """
            SELECT table_name,constraint_name,constraint_type
            FROM information_schema.table_constraints WHERE constraint_schema=DATABASE()
            """),
        ("check", """
            SELECT tc.table_name,cc.constraint_name,cc.check_clause
            FROM information_schema.table_constraints tc
            JOIN information_schema.check_constraints cc
                ON cc.constraint_schema=tc.constraint_schema AND cc.constraint_name=tc.constraint_name
            WHERE tc.constraint_schema=DATABASE() AND tc.constraint_type='CHECK'
            """),
        ("relationship", """
            SELECT table_name,constraint_name,column_name,ordinal_position,
                referenced_table_name,referenced_column_name FROM information_schema.key_column_usage
            WHERE constraint_schema=DATABASE()
            """),
        ("foreign", """
            SELECT table_name,constraint_name,ordinal_position,column_name,
                referenced_table_name,referenced_column_name FROM information_schema.key_column_usage
            WHERE constraint_schema=DATABASE() AND referenced_table_name IS NOT NULL
            """),
    ];

    private static (string Kind, string Sql)[] PostgresCatalogQueries() =>
    [
        ("table", "SELECT table_name,table_schema FROM information_schema.tables WHERE table_schema='public'"),
        ("column", """
            SELECT table_schema,table_name,column_name,ordinal_position,udt_name,is_nullable,column_default
            FROM information_schema.columns WHERE table_schema='public'
            """),
        ("index", """
            SELECT t.relname,i.relname,CASE WHEN x.indisunique THEN 1 ELSE 0 END,o.ordinality,a.attname
            FROM pg_index x JOIN pg_class t ON t.oid=x.indrelid JOIN pg_class i ON i.oid=x.indexrelid
            JOIN pg_namespace n ON n.oid=t.relnamespace
            CROSS JOIN LATERAL unnest(x.indkey) WITH ORDINALITY o(attnum,ordinality)
            JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=o.attnum
            WHERE n.nspname='public'
            """),
        ("constraint", """
            SELECT r.relname,c.conname,pg_get_constraintdef(c.oid) FROM pg_constraint c
            JOIN pg_class r ON r.oid=c.conrelid JOIN pg_namespace n ON n.oid=r.relnamespace
            WHERE n.nspname='public'
            """),
        ("foreign", """
            SELECT t.relname,c.conname,o.ordinality,a.attname,r.relname,ra.attname
            FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid
            JOIN pg_namespace n ON n.oid=t.relnamespace
            JOIN pg_class r ON r.oid=c.confrelid
            CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY o(attnum,ordinality)
            JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=o.attnum
            JOIN pg_attribute ra ON ra.attrelid=r.oid AND ra.attnum=c.confkey[o.ordinality::int]
            WHERE n.nspname='public' AND c.contype='f'
            """),
    ];

    private static (string Kind, string Sql)[] SqlServerCatalogQueries() =>
    [
        ("table", "SELECT t.name,s.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id"),
        ("column", """
            SELECT t.name,c.name,c.column_id,ty.name,c.max_length,c.is_nullable,dc.definition
            FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id
            JOIN sys.types ty ON ty.user_type_id=c.user_type_id
            LEFT JOIN sys.default_constraints dc ON dc.object_id=c.default_object_id
            """),
        ("index", """
            SELECT t.name,i.name,CONVERT(int,i.is_unique),ic.key_ordinal,c.name
            FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id
            JOIN sys.index_columns ic ON ic.object_id=t.object_id AND ic.index_id=i.index_id
            JOIN sys.columns c ON c.object_id=t.object_id AND c.column_id=ic.column_id
            """),
        ("constraint", """
            SELECT t.name,c.name,c.definition FROM sys.check_constraints c
            JOIN sys.tables t ON t.object_id=c.parent_object_id
            """),
        ("key", """
            SELECT t.name,k.name,k.type,ic.key_ordinal,c.name
            FROM sys.key_constraints k JOIN sys.tables t ON t.object_id=k.parent_object_id
            JOIN sys.index_columns ic ON ic.object_id=t.object_id AND ic.index_id=k.unique_index_id
            JOIN sys.columns c ON c.object_id=t.object_id AND c.column_id=ic.column_id
            """),
        ("foreign", """
            SELECT t.name,k.name,f.constraint_column_id,c.name,r.name,rc.name
            FROM sys.foreign_key_columns f JOIN sys.foreign_keys k ON k.object_id=f.constraint_object_id
            JOIN sys.tables t ON t.object_id=f.parent_object_id
            JOIN sys.columns c ON c.object_id=t.object_id AND c.column_id=f.parent_column_id
            JOIN sys.tables r ON r.object_id=f.referenced_object_id
            JOIN sys.columns rc ON rc.object_id=r.object_id AND rc.column_id=f.referenced_column_id
            """),
    ];

    private static (string Kind, string Sql)[] SqliteCatalogQueries() =>
    [
        // WHY: SQLite preserves table constraints and ordered index expressions in its authoritative DDL.
        ("table", "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'"),
        ("schema", "SELECT type,name,tbl_name,sql FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'"),
        ("index", """
            SELECT m.name,il.name,il.[unique],ii.seqno+1,ii.name
            FROM sqlite_master m CROSS JOIN pragma_index_list(m.name) il
            CROSS JOIN pragma_index_info(il.name) ii WHERE m.type='table'
            """),
        ("foreign", """
            SELECT m.name,f.id,f.seq+1,f.[from],f.[table],f.[to]
            FROM sqlite_master m CROSS JOIN pragma_foreign_key_list(m.name) f WHERE m.type='table'
            """),
    ];
}
