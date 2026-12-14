namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Binds one actual native table and its scalar SQL without owning a transaction or identity policy.</summary>
internal sealed partial class MySqlGraphMutationTable
{
    private readonly ISqlGenerationHelper _sql;

    internal MySqlGraphMutationTable(
        IEntityType metadata,
        ISqlGenerationHelper sql
    )
    {
        _sql = sql;
        Metadata = metadata;
        Store = StoreObjectIdentifier.Table(
            metadata.GetTableName()
            ?? throw Invariant("A protected source requires an actual table."),
            metadata.GetSchema());

        Properties = metadata
            .GetProperties()
            .Where(property => property.GetColumnName(Store) is not null)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        Address = sql.DelimitIdentifier(Store.Name, Store.Schema);
    }

    /// <summary>Gets the actual immutable model entity represented by this native table.</summary>
    internal IEntityType Metadata { get; }

    /// <summary>Gets the complete physical store address, independently of canonical component order.</summary>
    internal StoreObjectIdentifier Store { get; }

    /// <summary>Gets the ordered actual scalar columns used by bounded native readers.</summary>
    internal IProperty[] Properties { get; }

    /// <summary>Gets the native provider-delimited physical address.</summary>
    internal string Address { get; }

    /// <summary>Gets the immutable metadata presence plan, independently of native fact authority.</summary>
    internal GraphModelFactSelection.PresenceCondition Presence => field ??= GraphModelFactSelection
        .ImplicitPresence(Metadata);

    /// <summary>Gets an actual required model component without reconstructing a column mapping.</summary>
    internal IProperty Property(
        string name
    ) => Metadata.FindProperty(name)
        ?? throw Invariant("An installed adjacency role lost a required actual mapped component.");

    /// <summary>
    /// Delimits an actual physical column and optional qualified alias through the existing provider.
    /// </summary>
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
                ?? throw Invariant("A protected physical component has no actual column."))
        }}
        """;

    /// <summary>Gets the ordered expression used on both sides of a physical page boundary.</summary>
    internal string LocatorColumn(
        IProperty property,
        string alias
    ) => MySqlGraphIdentityFacts.LocatorSql(property, Column(property, alias));

    /// <summary>Renders native equality/NULL predicates with each actual mapped parameter exactly once.</summary>
    internal string Match(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias = null
    ) => MatchCore(values, parameters, alias, indexed: false);

    /// <summary>Uses indexed FromSql slots while preserving the same native mapped equality predicates.</summary>
    internal string MatchSqlRoot(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias = null
    ) => MatchCore(values, parameters, alias, indexed: true);

    private string MatchCore(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias,
        bool indexed
    )
    {
        if (values.Count == 0)
        {
            return "1 = 1";
        }

        var parts = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var column = Column(property, alias);

            if (indexed)
            {
                column = MySqlGraphSourceQuery.SqlRootLiteral(column);
            }

            if (value is null)
            {
                parts.Add($$"""{{column}} IS NULL""");
            }
            else
            {
                var ordinal = parameters.Count.ToString(CultureInfo.InvariantCulture);
                var name = "guard" + ordinal;
                parameters.Add(
                    MySqlGraphParameter.ForComparison(name, property.GetRelationalTypeMapping(), value, false));

                // WHY: EF can rename a DbParameter when the same root is nested. Indexed
                // slots let EF render that actual name instead of leaving stale SQL tokens.
                parts.Add(
                    $$"""
                    {{column}} = {{
                        (indexed
                            ? $$"""{{{ordinal}}}"""
                            : $$"""@{{name}}""")
                    }}
                    """);
            }
        }

        return string.Join(" AND ", parts);
    }

    /// <summary>Renders the existing mutation assignments through the same native parameter authority.</summary>
    internal string Assign(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters
    )
    {
        var assignments = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "set" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    property.IsNullable));

            assignments.Add($$"""{{Column(property)}} = @{{name}}""");
        }

        return string.Join(", ", assignments);
    }

    /// <summary>Updates only explicitly selected values at a protected complete physical locator.</summary>
    internal ValueTask<int> UpdateAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> address,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);

        if (address.Count == 0
            || values.Count == 0)
        {
            throw Invariant("An update requires a complete protected locator and explicit values.");
        }

        var parameters = new List<MySqlGraphParameter>(address.Count + values.Count);
        var assignments = Assign(values, parameters);
        var predicate = Match(address, parameters);
        protection.BeforeEffect();

        return MySqlGraphCommand.ExecuteAsync(
            protection.Frame.Lease,
            protection.Frame.Execution,
            $$"""UPDATE {{Address}} SET {{assignments}} WHERE {{predicate}}""",
            parameters,
            cancellationToken);
    }

    /// <summary>Deletes an exact native tuple on the existing frame without acquiring transaction ownership.</summary>
    internal ValueTask<int> DeleteAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        // WHY: Deleting a logical optional dependent need not delete its physical principal row.
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);

        if (values.Count == 0)
        {
            throw Invariant("A derived mutation requires its complete protected native address.");
        }

        var parameters = new List<MySqlGraphParameter>(values.Count);
        var predicate = Match(values, parameters);
        protection.BeforeEffect();

        return MySqlGraphCommand.ExecuteAsync(
            protection.Frame.Lease,
            protection.Frame.Execution,
            $$"""DELETE FROM {{Address}} WHERE {{predicate}}""",
            parameters,
            cancellationToken);
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
