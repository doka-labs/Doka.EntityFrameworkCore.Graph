namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Qualifies SQL Server model facts without changing primary-provider graph contracts.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqlServerGraphModelPolicy
    : GraphRelationalModelPolicy
{
    public SqlServerGraphModelPolicy(
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql
    )
        : base(mappings, sql) { }

    /// <inheritdoc />
    protected override GraphRelationalWorkspaceDialect WorkspaceDialect => SqlServerGraphWorkspaceDialect.Instance;

    /// <inheritdoc />
    public override string ProviderName => "Microsoft.EntityFrameworkCore.SqlServer";

    /// <inheritdoc />
    protected override GraphTimePrecision DefaultTimePrecision => GraphTimePrecision.Ticks;

    /// <inheritdoc />
    public override bool IsServerIdentity(
        IConventionProperty property
    ) => property.GetValueGenerationStrategy() is SqlServerValueGenerationStrategy.IdentityColumn;

    // WHY: An explicit value for an IDENTITY column needs SET IDENTITY_INSERT ON, which requires owning the table
    // or ALTER permission on it and holds for one table per session; EF Core itself fails such inserts by default.
    // https://learn.microsoft.com/sql/t-sql/statements/set-identity-insert-transact-sql
    // https://learn.microsoft.com/ef/core/modeling/generated-properties
    // WHY: EF Core renders a varchar literal without N, and SQL Server reads such a literal in the code page of the
    // database collation. Measured on SQL Server 2022 with SQL_Latin1_General_CP1_CI_AS and a varchar column under
    // Cyrillic_General_100_BIN2 holding U+0416: '\u0416' matched no row, N'\u0416' matched it, and a CHECK with
    // N'\u0416' accepted it. Text outside ASCII therefore takes the N form; ASCII text stays as EF Core renders it.
    // https://learn.microsoft.com/sql/t-sql/data-types/constants-transact-sql
    /// <inheritdoc />
    public override string SqlLiteral(
        RelationalTypeMapping mapping,
        object? value
    )
    {
        var literal = base.SqlLiteral(mapping, value);

        return value is string text
            && text.Any(character => character > '\u007F')
            && literal.StartsWith('\'')
                ? "N" + literal
                : literal;
    }

    /// <inheritdoc />
    public override bool RejectsSuppliedIdentity(
        IConventionProperty property
    ) => IsServerIdentity(property);

    /// <inheritdoc />
    protected override GraphTimePrecision QualifyTimeMapping(
        RelationalTypeMapping mapping
    )
    {
        if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) != typeof(DateTime)
            || !StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreTypeNameBase, "datetime2"))
        {
            throw Unsupported(
                "Graph instants require SQL Server datetime2 precision six/seven "
                + "or an exact ticks codec.");
        }

        return mapping.Precision switch
        {
            null or 7 => GraphTimePrecision.Ticks,
            6 => GraphTimePrecision.Microseconds,
            _ => throw Unsupported("The selected SQL Server time precision is not a qualified graph instant domain."),
        };
    }

    /// <inheritdoc />
    protected override RelationalTypeMapping JoinAddressMappings(
        IReadOnlyList<RelationalTypeMapping> mappings
    )
    {
        var storeBase = GraphRelationalMappingFamily.RequireSameStoreBase(mappings);

        return storeBase switch
        {
            "varchar" or "nvarchar" or "varbinary" =>
                GraphRelationalMappingFamily.JoinSized(mappings, storeBase, $$"""{{storeBase}}(max)"""),
            "decimal" or "numeric" => GraphRelationalMappingFamily.JoinDecimal(mappings, storeBase, 38),
            _ => GraphRelationalMappingFamily.RequireIdenticalStoreTypes(mappings),
        };
    }

    /// <inheritdoc />
    protected override void ConfigureOperationalIdentity(
        IConventionProperty property
    )
    {
        if (IsOperationalAllocator(property))
        {
            property.SetAnnotation(
                "SqlServer:ValueGenerationStrategy",
                SqlServerValueGenerationStrategy.IdentityColumn);
        }
    }
}
