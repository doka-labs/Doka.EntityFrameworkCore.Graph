namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Qualifies SQLite affinity and ROWID generation without inventing CLR collation equivalence.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqliteGraphModelPolicy
    : GraphRelationalModelPolicy
{
    public SqliteGraphModelPolicy(
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql
    )
        : base(mappings, sql) { }

    /// <inheritdoc />
    protected override GraphRelationalWorkspaceDialect WorkspaceDialect => SqliteGraphWorkspaceDialect.Instance;

    /// <inheritdoc />
    public override string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";

    /// <inheritdoc />
    protected override GraphTimePrecision DefaultTimePrecision => GraphTimePrecision.Ticks;

    /// <inheritdoc />
    public override bool IsServerIdentity(
        IConventionProperty property
    )
    {
        var type = Mapping(property)
                .Converter?.ProviderClrType
            ?? Mapping(property)
                .ClrType;

        var key = (property.DeclaringType as IReadOnlyEntityType)?.FindPrimaryKey();

        return property.ValueGenerated is ValueGenerated.OnAdd
            && key?.Properties.Count == 1
            && key.Properties[0] == property
            && (type == typeof(int) || type == typeof(long) || type == typeof(short))
            && StringComparer.OrdinalIgnoreCase.Equals(
                Mapping(property)
                    .StoreType,
                "INTEGER");
    }

    // WHY: An INTEGER PRIMARY KEY is an alias for the rowid, and "an INSERT statement may provide a value to use as
    // the rowid for each row inserted".
    // https://www.sqlite.org/lang_createtable.html#rowid
    /// <inheritdoc />
    public override bool RejectsSuppliedIdentity(
        IConventionProperty property
    ) => false;

    /// <inheritdoc />
    protected override GraphTimePrecision QualifyTimeMapping(
        RelationalTypeMapping mapping
    )
    {
        if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) != typeof(DateTime)
            || !StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreType, "TEXT"))
        {
            throw Unsupported("Graph instants require SQLite's exact DateTime TEXT mapping or a ticks codec.");
        }

        return GraphTimePrecision.Ticks;
    }

    /// <inheritdoc />
    protected override RelationalTypeMapping JoinAddressMappings(
        IReadOnlyList<RelationalTypeMapping> mappings
    ) => GraphRelationalMappingFamily.RequireIdenticalStoreTypes(mappings);

    /// <inheritdoc />
    protected override RelationalTypeMapping OperationalMapping(
        IConventionProperty property
    )
    {
        // WHY: SQLite INTEGER affinity alone does not make EF translate ulong ordering.
        // Private allocator and reference columns share a checked signed codec and native capacity.
        return (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(ulong)
            ? SignedCounterMapping()
            : base.OperationalMapping(property);
    }

    /// <inheritdoc />
    protected override void ConfigureOperationalIdentity(
        IConventionProperty property
    )
    {
        if (IsOperationalAllocator(property))
        {
            property.SetColumnType("INTEGER");
            property.SetAnnotation("Sqlite:Autoincrement", true);
        }
    }
}
