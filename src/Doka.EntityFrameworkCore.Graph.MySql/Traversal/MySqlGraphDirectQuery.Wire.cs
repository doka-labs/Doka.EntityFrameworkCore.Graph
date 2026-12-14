namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphDirectQuery
{
    /// <summary>Retains every integral bit and fixes the original result's 64-bit width.</summary>
    internal static string IntegralWireSql(
        string expression,
        bool unsigned
    )
    {
        // WHY: MariaDB chooses integer CAST metadata from operand precision. The exact decimal
        // envelope preserves all 64-bit integers while fixing that width before native extraction.
        return $$"""
            CAST(CAST({{expression}} AS DECIMAL(20,0)) AS {{
                (unsigned
                    ? "UNSIGNED"
                    : "SIGNED")
            }})
            """;
    }

    internal static (Carrier Kind, Type Wire) Wire(
        IProperty property
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var unsigned = mapping.DbType is DbType.Byte or DbType.UInt16 or DbType.UInt32 or DbType.UInt64;
        var provider = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
        provider = Nullable.GetUnderlyingType(provider) ?? provider;

        return MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) switch
        {
            "tinyint" or "bool" or "boolean" => (Carrier.Int64, typeof(long)),
            "smallint" => (Carrier.Native, unsigned
                ? typeof(ushort)
                : typeof(short)),
            "mediumint" or "int" or "integer" => (Carrier.Native, unsigned
                ? typeof(uint)
                : typeof(int)),
            "bigint" => (Carrier.Native, unsigned
                ? typeof(ulong)
                : typeof(long)),
            "decimal" or "numeric" => (Carrier.Native, typeof(decimal)),
            "char"
                or "varchar"
                or "tinytext"
                or "text"
                or "mediumtext"
                or "longtext"
                or "enum"
                or "set"
                or "json"
                or "uuid" => (Carrier.Text, typeof(string)),
            "binary" or "varbinary" or "tinyblob" or "blob" or "mediumblob" or "longblob" =>
                (Carrier.Native, provider == typeof(Guid)
                    ? typeof(Guid)
                    : typeof(byte[])),
            "date" or "datetime" or "timestamp" => (Carrier.Native, typeof(DateTime)),
            "time" => (Carrier.Native, typeof(TimeSpan)),
            "float" => (Carrier.Native, typeof(float)),
            "double" => (Carrier.Native, typeof(double)),
            "year" => (Carrier.Native, typeof(int)),
            "bit" => (Carrier.Native, typeof(ulong)),
            _ => throw Invalid("The actual native source field has no closed wire carrier qualification."),
        };
    }

    private static void Validate(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IQueryable ordinaryRoot
    )
    {
        frame.Validate(frame.Execution.CancellationToken);

        if (ordinaryRoot.ElementType != source.Metadata.ClrType
            || !ReferenceEquals(definition.Workset.Model, frame.Lease.Context.Model)
            || !ReferenceEquals(source.Metadata.Model, frame.Lease.Context.Model)
            || definition.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Invalid("A direct source query requires its actual definition, ordinary root and current model.");
        }
    }

    private static StoreObjectIdentifier SingleTable(
        GraphSourceDescriptor source
    )
    {
        var tables = MySqlGraphIdentityFacts
            .PhysicalTables(source.Metadata)
            .ToArray();

        return tables.Length == 1
            ? tables[0]
            : throw Invalid("A direct source query requires one actual qualified physical source table.");
    }

    private static string Select(
        MySqlGraphMutationScope frame,
        StoreObjectIdentifier table,
        IEnumerable<(string Column, string Alias)> fields
    )
    {
        var helper = frame.Lease.Context.GetService<ISqlGenerationHelper>();

        return MySqlGraphSourceQuery.SqlRootLiteral(
            $$"""
            SELECT {{
                string.Join(
                    ", ",
                    fields.Select(field =>
                        $$"""
                        p.{{helper.DelimitIdentifier(field.Column)}} AS
                         {{helper.DelimitIdentifier(field.Alias)}}
                        """))
            }} FROM {{
                helper.DelimitIdentifier(table.Name, table.Schema)
            }} AS p
            """);
    }

    private static Expression Match(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
        Expression original,
        Expression address
    )
    {
        Expression match = Expression.Constant(true);

        var locatorProperties = MySqlGraphSourceQuery.Locator(source);

        // WHY: Fold locator and copied-carrier equalities in physical key order without changing query composition.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < locatorProperties.Count; propertyIndex++)
        {
            var property = locatorProperties[propertyIndex];

            var carrier = fields.Single(field => ReferenceEquals(field.Origin, property))
                .Carrier;

            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(original, property),
                    MySqlGraphProjection.Property(address, carrier)));
        }

        return match;
    }
}
