namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns mapped physical coordinates and parameterized SQL without deciding graph semantics.</summary>
internal sealed class GraphRelationalMutationTable
{
    private readonly ISqlGenerationHelper _sql;

    internal GraphRelationalMutationTable(
        IEntityType metadata,
        ISqlGenerationHelper sql
    )
    {
        Metadata = metadata;
        _sql = sql;
        Store = StoreObjectIdentifier.Table(
            metadata.GetTableName()
            ?? throw Invariant("A graph mutation requires a mapped native table."),
            metadata.GetSchema());

        Properties = metadata
            .GetProperties()
            .Where(property => property.GetColumnName(Store) is not null)
            .ToArray();

        Locator = metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("A graph mutation requires a complete native primary locator.");

        Address = sql.DelimitIdentifier(Store.Name, Store.Schema);
    }

    internal IEntityType Metadata { get; }
    internal StoreObjectIdentifier Store { get; }
    internal IReadOnlyList<IProperty> Properties { get; }
    internal IReadOnlyList<IProperty> Locator { get; }
    internal string Address { get; }

    /// <summary>Names only a column mapped to this exact native table.</summary>
    internal string Column(
        IProperty property,
        string? alias = null
    ) => $$"""
        {{
            (alias is null
                ? string.Empty
                : $$"""{{_sql.DelimitIdentifier(alias)}}.""")
        }}{{
            _sql.DelimitIdentifier(
                property.GetColumnName(Store)
                ?? throw Invariant("A mutation component is not mapped to its actual native table."))
        }}
        """;

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Captures complete physical locator values independently of canonical identity.</summary>
    internal IReadOnlyDictionary<IProperty, object?> AddressValues(
        GraphRelationalMutationRow row
    )
    {
        var values = new Dictionary<IProperty, object?>(Locator.Count);

        // WHY: Capture locator values directly from the indexed complete physical locator description.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Locator.Count; index++)
        {
            values.Add(Locator[index], row.Value(Locator[index]));
        }

        return values;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Binds mapped native values exactly once, retaining their actual codec, type and facets.</summary>
    internal string Bind(
        DbCommand command,
        IProperty property,
        object? value
    )
    {
        if (!Properties.Contains(property))
        {
            throw Invariant("A mutation parameter is not an actual mapped component of its physical table.");
        }

        var name = "dg" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
        var snapshot = GraphRelationalProjection.Snapshot(property, value);
        var parameter = property
            .GetRelationalTypeMapping()
            .CreateParameter(
                command,
                name,
                snapshot,
                property.IsNullable);

        command.Parameters.Add(parameter);

        return _sql.GenerateParameterName(name);
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Builds a complete native conjunction, preserving NULL and actual database equality.</summary>
    internal string Match(
        DbCommand command,
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var parts = new List<string>(values.Count);

        // WHY: Bind nonnull dictionary claims while constructing their matching native equality clauses.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var pair in values)
        {
            parts.Add(
                pair.Value is null
                    ? $$"""{{Column(pair.Key)}} IS NULL"""
                    : $$"""{{Column(pair.Key)}} = {{Bind(command, pair.Key, pair.Value)}}""");
        }

        return parts.Count == 0
            ? "1 = 1"
            : string.Join(" AND ", parts);
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
