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
