namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAddressQuery
{
    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IQueryable<Dictionary<string, object>> Root(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters
    )
    {
        return _session
            .Context
            .Set<Dictionary<string, object>>(_shape.Metadata.Name)
            .FromSqlRaw(sql, MySqlGraphSourceQuery.NativeParameters(_session, parameters))
            .AsNoTracking();
    }

    private Expression Match(
        Expression original,
        Expression address
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0; index < _shape.Properties.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(original, _shape.Properties[index]),
                    MySqlGraphProjection.Property(
                        address,
                        _shape.Metadata.FindProperty("L" + index.ToString(CultureInfo.InvariantCulture))!)));
        }

        return match;
    }

    private string Select(
        string sequence
    )
    {
        var sql = new StringBuilder("SELECT ")
            .Append(sequence)
            .Append(" AS ")
            .Append(Quote("Sequence"));

        for (var index = 0; index < _shape.Properties.Count; index++)
        {
            sql
                .Append(", ")
                .Append(Column(index))
                .Append(" AS ")
                .Append(Quote("L" + index.ToString(CultureInfo.InvariantCulture)));
        }

        return sql.ToString();
    }

    private string Column(
        int index
    ) => $$"""{{Quote("p")}}.{{Quote(_shape.Columns[index])}}""";

    private string Table() => _session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(_shape.Table.Name, _shape.Table.Schema);

    private string From(
        List<MySqlGraphParameter> parameters
    ) => _currentRoot is null
        ? Table()
        : $$"""
        ({{
            _currentRoot.CurrentLocatorSql(_session, _source, _shape.Properties, parameters)
        }})
        """;

    private string Quote(
        string identifier
    ) => _session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(identifier);

    private static Shape? Qualify(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source
    )
    {
        if (source.Kind is not (GraphSourceKind.Edge or GraphSourceKind.Node or GraphSourceKind.HostNode)
            || source.Metadata.BaseType is not null
            || source
                .Metadata
                .GetDerivedTypes()
                .Any()
            || source.Metadata.FindPrimaryKey() is not { } key)
        {
            return null;
        }

        var tables = MySqlGraphIdentityFacts
            .PhysicalTables(source.Metadata)
            .ToArray();

        if (tables.Length != 1
            || descriptor.NativeFacts is not { } facts
            || facts.Indexes.All(index => !(index.EntityName == source.Metadata.Name
                && index is
                {
                    IsPrincipalKey: true,
                    IsUnique: true,
                    SupportsLeftPrefix: true,
                    HasPrefixLengths: false,
                    HasUnsupportedOptions: false,
                }
                && index.Properties.SequenceEqual(key.Properties.Select(property => property.Name)))))
        {
            return null;
        }

        var table = tables[0];
        var columns = new string[key.Properties.Count];

        for (var index = 0; index < key.Properties.Count; index++)
        {
            var property = key.Properties[index];
            var mapping = property.GetRelationalTypeMapping();

            // WHY: An arbitrary codec's stored-to-model-to-stored round trip is not proved by its CLR type.
            // OFFSET remains the working reference for that source instead of weakening its graph contract.
            if (property.IsNullable
                || !MySqlGraphIdentityFacts.PhysicalSeekMapping(mapping)
                || property.GetColumnName(table) is not { } column)
            {
                return null;
            }

            columns[index] = column;
        }

        var metadata = descriptor.Workset.Model.FindEntityType(
            descriptor.Workset.AddressEntityName(source.Metadata.Name));

        return metadata is null
            ? null
            : new Shape(metadata, table, key.Properties, columns);
    }

    private sealed record Shape(
        IEntityType Metadata,
        StoreObjectIdentifier Table,
        IReadOnlyList<IProperty> Properties,
        string[] Columns
    );
}
