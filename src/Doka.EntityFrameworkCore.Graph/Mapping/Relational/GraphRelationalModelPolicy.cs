namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns provider-independent model qualification while preserving native scalar and index facts.</summary>
internal abstract partial class GraphRelationalModelPolicy : IGraphProviderModelPolicy
{
    private static readonly ValueConverter<ulong, long> s_privateSignedCounterConverter = new(
        value => checked((long)value),
        value => checked((ulong)value));

    protected GraphRelationalModelPolicy(
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql
    )
    {
        Mappings = mappings;
        Sql = sql;
    }

    private IRelationalTypeMappingSource Mappings { get; }
    private ISqlGenerationHelper Sql { get; }

    /// <summary>Uses the provider's existing complete-tuple index capacity authority.</summary>
    protected abstract GraphRelationalWorkspaceDialect WorkspaceDialect { get; }

    protected abstract GraphTimePrecision DefaultTimePrecision { get; }

    /// <inheritdoc />
    public bool CanCreateOptionalIndex(
        IReadOnlyList<IConventionProperty> properties
    ) => WorkspaceDialect.CanIndexLookup(
        properties
            .Select(property => GraphRelationalResultLookupLayout.Value(
                Mapping(property),
                property.GetCollation(),
                property.GetMaxLength()))
            .ToArray());

    /// <inheritdoc />
    public abstract string ProviderName { get; }

    /// <inheritdoc />
    public abstract bool IsServerIdentity(
        IConventionProperty property
    );

    /// <inheritdoc />
    public abstract bool RejectsSuppliedIdentity(
        IConventionProperty property
    );

    /// <inheritdoc />
    public virtual string SqlLiteral(
        RelationalTypeMapping mapping,
        object? value
    ) => mapping.GenerateSqlLiteral(value);

    /// <summary>Inserts reconciliation before relational constraints and provider final scalar capture.</summary>
    public virtual void AddFinalizingConvention(
        ConventionSet conventions,
        IModelFinalizingConvention convention
    )
    {
        var index = conventions.ModelFinalizingConventions.FindIndex(candidate =>
            candidate is GraphModelCaptureConvention);

        if (index < 0)
        {
            index = conventions.ModelFinalizingConventions.Count;
        }

        conventions.ModelFinalizingConventions.Insert(index, convention);
    }

    /// <inheritdoc />
    public GraphNativeValueFacts CaptureLiteral(
        GraphConstantValue literal
    )
    {
        if (!GraphKeyExpressionShape.IsLiteral(Expression.Constant(literal.Value, literal.ValueType)))
        {
            throw Unsupported("A virtual canonical component must be a closed immutable native scalar.");
        }

        var mapping = Mappings.FindMapping(literal.ValueType)
            ?? throw Unsupported("A virtual canonical component has no native scalar mapping.");

        if (mapping.Converter is { } converter)
        {
            GraphModelValidator.ValidateSelectedConverter(converter);
        }

        return ValueFacts(mapping, null, false);
    }

    /// <inheritdoc />
    public GraphNativeValueFacts CaptureFixedAddress(
        IConventionProperty property
    )
    {
        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var entity = property.DeclaringType as IConventionEntityType
            ?? throw Unsupported("A private graph address must belong to its actual mapped entity.");

        var columns = CaptureProperty(entity, property)
            .ToArray();

        if (columns.Length != 1)
        {
            throw Unsupported("A fixed graph address requires one actual physical column.");
        }

        return ValueFacts(
            mapping,
            columns[0].Collation,
            property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value is string);
    }

    /// <inheritdoc />
    public GraphNativeValueFacts CaptureAddressFamily(
        IReadOnlyList<GraphBoundKeyComponent> members
    )
    {
        if (members.Count == 0)
        {
            throw Unsupported("A native address family requires at least one actual coordinate.");
        }

        var mappings = new RelationalTypeMapping[members.Count];
        string? collation = null;

        for (var index = 0; index < members.Count; index++)
        {
            var member = members[index];
            var mapping = member.Property is { } property
                ? Mapping(property)
                : (member.NativeValue ?? CaptureLiteral(member.Literal!)).Mapping
                ?? throw Unsupported("A literal address coordinate has no actual mapping.");

            if (mapping.Converter is { } converter)
            {
                GraphModelValidator.ValidateSelectedConverter(converter);
            }

            mappings[index] = mapping;

            if (member.ClrType != members[0].ClrType
                || (index > 0
                    && ((mapping.Converter?.ProviderClrType ?? mapping.ClrType)
                        != (mappings[0].Converter?.ProviderClrType ?? mappings[0].ClrType)
                        || !ConvertersMatch(mapping.Converter, mappings[0].Converter))))
            {
                throw Unsupported("A native address family changed its scalar type or conversion.");
            }

            if (member.Property?.DeclaringType is not IConventionEntityType entity)
            {
                continue;
            }

            foreach (var facts in CaptureProperty(entity, member.Property))
            {
                if (collation is not null
                    && facts.Collation is not null
                    && !StringComparer.Ordinal.Equals(collation, facts.Collation))
                {
                    throw Unsupported("A native address family requires one actual collation domain.");
                }

                collation ??= facts.Collation;
            }
        }

        return ValueFacts(JoinAddressMappings(mappings), collation, true);
    }

    /// <inheritdoc />
    public string ComponentLiteralCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphConstantValue literal
    )
    {
        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var column = Column(entity, property);

        return $"{column} IS NOT NULL AND {column} = {SqlLiteral(mapping, literal.Value)}";
    }

    /// <inheritdoc />
    public string? OwnerKindCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphKind kind
    )
    {
        var directed = KindLiteral(property, EdgeKind.Directed);
        var undirected = KindLiteral(property, EdgeKind.Undirected);

        if (directed is null
            || undirected is null
            || directed == undirected
            || PhysicalTables(entity)
                .Count(table => property.GetColumnName(table) is not null)
            != 1)
        {
            return null;
        }

        var column = Column(entity, property);
        var predicate = kind switch
        {
            GraphKind.Directed => $"{column} = {directed}",
            GraphKind.Undirected => $"{column} = {undirected}",
            GraphKind.Mixed => $"{column} IN ({directed}, {undirected})",
            _ => throw Unsupported("The owner kind rule is unknown."),
        };

        return $"{column} IS NOT NULL AND {predicate}";
    }

    /// <inheritdoc />
    public virtual bool ForeignKeyColumnsMatch(
        IConventionProperty dependent,
        IConventionProperty principal
    ) => true;

    /// <inheritdoc />
    public bool OwnerKindColumnsMatch(
        IConventionProperty owner,
        IConventionProperty principal,
        GraphConstantValue directed,
        GraphConstantValue undirected
    )
    {
        var child = Mapping(owner);
        var parent = Mapping(principal);
        GraphModelValidator.ValidateSelectedMapping(principal, parent);
        var first = KindLiteral(owner, EdgeKind.Directed);
        var second = KindLiteral(owner, EdgeKind.Undirected);

        return first is not null
            && second is not null
            && first != second
            && StringComparer.OrdinalIgnoreCase.Equals(child.StoreTypeNameBase, parent.StoreTypeNameBase)
            && (child.Converter?.ProviderClrType ?? child.ClrType)
            == (parent.Converter?.ProviderClrType ?? parent.ClrType)
            && StringComparer.Ordinal.Equals(first, parent.GenerateSqlLiteral(directed.Value))
            && StringComparer.Ordinal.Equals(second, parent.GenerateSqlLiteral(undirected.Value))
            && Collations(owner)
                .All(left => Collations(principal)
                    .All(right =>
                        StringComparer.Ordinal.Equals(left, right)));
    }

    /// <inheritdoc />
    public IReadOnlyList<GraphAdjacencyCheckRequirement> AdjacencyChecks(
        GraphBoundAdjacency adjacency
    ) => GraphRelationalAdjacencyChecks.Checks(adjacency, Mappings, Sql, SqlLiteral);

    protected abstract GraphTimePrecision QualifyTimeMapping(
        RelationalTypeMapping mapping
    );

    /// <summary>Uses the provider's complete finalized scalar domain for a union address coordinate.</summary>
    protected abstract RelationalTypeMapping JoinAddressMappings(
        IReadOnlyList<RelationalTypeMapping> mappings
    );

    protected RelationalTypeMapping Mapping(
        IConventionProperty property
    ) => Mappings.FindMapping((IProperty)property)
        ?? throw Unsupported(
            "A graph property has no actual native mapping: "
            + property.DeclaringType.Name
            + "."
            + property.Name
            + ".");

    private static HashSet<StoreObjectIdentifier> PhysicalTables(
        IReadOnlyEntityType entity
    )
    {
        var tables = new HashSet<StoreObjectIdentifier>();

        for (var current = entity; current is not null; current = current.BaseType)
        {
            if (StoreObjectIdentifier.Create(current, StoreObjectType.Table) is { } primary)
            {
                tables.Add(primary);
            }

            foreach (var fragment in current.GetMappingFragments(StoreObjectType.Table))
            {
                tables.Add(fragment.StoreObject);
            }
        }

        return tables;
    }

    /// <summary>Maps private positive counters to a native signed integer without allowing wrapping.</summary>
    protected RelationalTypeMapping SignedCounterMapping()
    {
        var mapping = Mappings.FindMapping(typeof(long))
            ?? throw Unsupported("Private counters require the native signed bigint mapping.");

        return (RelationalTypeMapping)mapping.WithComposedConverter(s_privateSignedCounterConverter);
    }

    private static bool ConvertersMatch(
        ValueConverter? first,
        ValueConverter? second
    ) => (first, second) switch
    {
        (null, null) => true,
        (not null, not null) => first.ModelClrType == second.ModelClrType
            && first.ProviderClrType == second.ProviderClrType
            && ExpressionEqualityComparer.Instance.Equals(
                first.ConvertToProviderExpression,
                second.ConvertToProviderExpression)
            && ExpressionEqualityComparer.Instance.Equals(
                first.ConvertFromProviderExpression,
                second.ConvertFromProviderExpression),
        _ => false,
    };

    protected static GraphMappingException Unsupported(
        string message
    ) => new(GraphMappingFailureReason.NativeFacetUnsupported, message);

    private static GraphNativeValueFacts ValueFacts(
        RelationalTypeMapping mapping,
        string? collation,
        bool configured
    ) => new(
        mapping.StoreType,
        mapping.Converter?.ProviderClrType ?? mapping.ClrType,
        mapping.Size,
        mapping.Precision,
        mapping.Scale,
        mapping.IsUnicode,
        collation,
        mapping.Converter)
    {
        IsColumnTypeConfigured = configured,
        Mapping = mapping,
    };

    private string Column(
        IConventionEntityType entity,
        IConventionProperty property
    )
    {
        var table = PhysicalTables(entity)
            .Single(candidate => property.GetColumnName(candidate) is not null);

        return Sql.DelimitIdentifier(
            property.GetColumnName(table)
            ?? throw Unsupported("A native constraint requires its actual physical column."));
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private string? KindLiteral(
        IConventionProperty property,
        EdgeKind kind
    )
    {
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        object value;

        if (type == typeof(EdgeKind))
        {
            value = kind;
        }
        else if (type.IsEnum)
        {
            value = Enum.ToObject(type, (int)kind);
        }
        else if (Type.GetTypeCode(type) is TypeCode.Byte
            or TypeCode.SByte
            or TypeCode.Int16
            or TypeCode.UInt16
            or TypeCode.Int32
            or TypeCode.UInt32
            or TypeCode.Int64
            or TypeCode.UInt64)
        {
            value = Convert.ChangeType((int)kind, type, CultureInfo.InvariantCulture);
        }
        else
        {
            return null;
        }

        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);

        return SqlLiteral(mapping, value);
    }

    private string?[] Collations(
        IConventionProperty property
    ) => property.DeclaringType is IConventionEntityType entity
        ? CaptureProperty(entity, property)
            .Select(fact => fact.Collation)
            .Distinct(StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];
}
