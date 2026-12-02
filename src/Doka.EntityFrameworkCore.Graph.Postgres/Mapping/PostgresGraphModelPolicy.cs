namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Qualifies PostgreSQL scalar, generation, collation and index access-method facts.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PostgresGraphModelPolicy
    : GraphRelationalModelPolicy
{
    public PostgresGraphModelPolicy(
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql
    )
        : base(mappings, sql) { }

    /// <inheritdoc />
    protected override GraphRelationalWorkspaceDialect WorkspaceDialect => PostgresGraphWorkspaceDialect.Instance;

    /// <inheritdoc />
    public override string ProviderName => "Npgsql.EntityFrameworkCore.PostgreSQL";

    /// <inheritdoc />
    protected override GraphTimePrecision DefaultTimePrecision => GraphTimePrecision.Microseconds;

    /// <inheritdoc />
    public override bool IsServerIdentity(
        IConventionProperty property
    ) => property.GetValueGenerationStrategy() is
        NpgsqlValueGenerationStrategy.IdentityAlwaysColumn
        or NpgsqlValueGenerationStrategy.IdentityByDefaultColumn
        or NpgsqlValueGenerationStrategy.SerialColumn
        or NpgsqlValueGenerationStrategy.Sequence;

    // WHY: A GENERATED ALWAYS identity accepts a supplied value only with OVERRIDING SYSTEM VALUE; BY DEFAULT,
    // serial and sequence columns take the supplied value.
    // https://www.postgresql.org/docs/current/sql-insert.html
    /// <inheritdoc />
    public override bool RejectsSuppliedIdentity(
        IConventionProperty property
    ) => property.GetValueGenerationStrategy() is NpgsqlValueGenerationStrategy.IdentityAlwaysColumn;

    /// <inheritdoc />
    protected override GraphTimePrecision QualifyTimeMapping(
        RelationalTypeMapping mapping
    )
    {
        if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) != typeof(DateTime)
            || mapping.StoreTypeNameBase.ToLowerInvariant() is not ("timestamp with time zone"
                or "timestamp without time zone"
                or "timestamp"
                or "timestamptz")
            || mapping.Precision is not (null or 6))
        {
            throw Unsupported("Graph instants require PostgreSQL timestamp precision six or an exact ticks codec.");
        }

        return GraphTimePrecision.Microseconds;
    }

    /// <inheritdoc />
    protected override RelationalTypeMapping JoinAddressMappings(
        IReadOnlyList<RelationalTypeMapping> mappings
    )
    {
        var storeBase = GraphRelationalMappingFamily.RequireSameStoreBase(mappings);

        return storeBase switch
        {
            "character varying" or "varchar" => GraphRelationalMappingFamily.JoinSized(mappings, storeBase, "text"),
            "numeric" or "decimal" => GraphRelationalMappingFamily.JoinDecimal(mappings, storeBase, 1000, "numeric"),
            _ => GraphRelationalMappingFamily.RequireIdenticalStoreTypes(mappings),
        };
    }

    /// <inheritdoc />
    protected override RelationalTypeMapping OperationalMapping(
        IConventionProperty property
    )
    {
        if ((Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) != typeof(ulong))
        {
            return base.OperationalMapping(property);
        }

        // WHY: PostgreSQL identity is an integer domain. A checked private codec keeps allocator
        // and reference columns compatible; values beyond the native counter capacity cannot wrap.
        return SignedCounterMapping();
    }

    /// <inheritdoc />
    protected override void ConfigureOperationalIdentity(
        IConventionProperty property
    )
    {
        if (IsOperationalAllocator(property))
        {
            property.SetAnnotation(
                "Npgsql:ValueGenerationStrategy",
                NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);
        }
    }

    /// <inheritdoc />
    protected override GraphNativeIndexFacts CaptureIndex(
        IConventionEntityType entity,
        string name,
        IReadOnlyList<IConventionProperty> properties,
        IEnumerable<IAnnotation> annotations,
        bool unique,
        IReadOnlyList<bool>? descending,
        string? filter,
        bool principal
    )
    {
        // WHY: Callers supply EF metadata annotations; synchronous index capture does not change that metadata.
        // ReSharper disable once PossibleMultipleEnumeration
        var facts = base.CaptureIndex(
            entity,
            name,
            properties,
            annotations,
            unique,
            descending,
            filter,
            principal);

        // WHY: The same unchanged EF annotation set is repeatable; this lookup selects the native access method.
        // ReSharper disable once PossibleMultipleEnumeration
        var method = annotations.FirstOrDefault(annotation => annotation.Name == "Npgsql:IndexMethod")
            ?.Value;

        // WHY: Inspect the unchanged EF annotation set separately for options that invalidate complete tuple access.
        // ReSharper disable once PossibleMultipleEnumeration
        var incomplete = annotations.Any(annotation =>
            annotation.Name is "Npgsql:IndexExpression" or "Npgsql:IndexOperators"
            && annotation.Value is not null);

        if (method is null or "btree"
            && !incomplete)
        {
            return facts;
        }

        return facts with
        {
            SupportsLeftPrefix = false,
            HasUnsupportedOptions = true,
            Reason = "The required complete ordered graph tuple needs a qualified PostgreSQL B-tree index.",
        };
    }
}
