namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Qualifies MySQL-family model metadata while leaving graph rules in the shared compiler.</summary>
internal sealed class MySqlGraphModelPolicy : IGraphProviderModelPolicy
{
    private readonly ISqlGenerationHelper _sql;
    private readonly IRelationalTypeMappingSource _typeMappings;

    public MySqlGraphModelPolicy(
        IRelationalTypeMappingSource typeMappings,
        ISqlGenerationHelper sql
    )
    {
        _typeMappings = typeMappings;
        _sql = sql;
    }

    public string ProviderName => "Doka.EntityFrameworkCore.MySql";

    /// <inheritdoc />
    public bool CanCreateOptionalIndex(
        IReadOnlyList<IConventionProperty> properties
    ) => MySqlGraphResultLookupLayout.ModelEligible(properties, _typeMappings);

    public bool IsServerIdentity(
        IConventionProperty property
    )
    {
        // WHY: Doka 10.6.3 exposes the strategy enum publicly, but its property accessor is internal.
        // Keep the pinned annotation bridge here; ValueGenerated also describes client-only generators.
        var value = property.FindAnnotation("Doka:MySql:ValueGenerationStrategy")
            ?.Value;

        if (value is null)
        {
            return false;
        }

        if (value is not MySqlValueGenerationStrategy strategy
            || !Enum.IsDefined(strategy))
        {
            throw Unsupported("The selected native value-generation strategy is not a qualified typed value.");
        }

        return strategy is MySqlValueGenerationStrategy.AutoIncrement;
    }

    public void AddFinalizingConvention(
        ConventionSet conventions,
        IModelFinalizingConvention convention
    )
    {
        var index = MySqlGraphConventionOrder.IndexBudgetBoundary(conventions);

        if (index < 0)
        {
            throw Unsupported("The selected native provider does not expose the qualified index-budget lifecycle.");
        }

        // WHY: The native class is internal. Its pinned identity locates the ordering boundary without replacing it.
        conventions.ModelFinalizingConventions.Insert(index, convention);
    }

    public void Qualify(
        GraphBoundDefinition definition
    )
    {
        foreach (var key in definition
            .Sources
            .SelectMany(source =>
                new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey })
            .OfType<GraphBoundKey>()
            .Concat(
                definition
                    .Sources
                    .SelectMany(source => source.Roles)
                    .Select(role => role.KeyBinding)
                    .OfType<GraphBoundKey>())
            .Concat(
                definition
                    .HostReadProofs
                    .SelectMany(proof => proof.Dependencies)
                    .Where(dependency => !dependency.FixedDomain)
                    .Select(dependency => dependency.DomainKey)))
        {
            // WHY: Capture each configured literal's native value at its existing bound key-component position.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var componentIndex = 0; componentIndex < key.Components.Count; componentIndex++)
            {
                var component = key.Components[componentIndex];

                if (component.Literal is { } literal)
                {
                    component.NativeValue = CaptureLiteral(literal);
                }
            }
        }

        if (definition.Adjacency is { } adjacency)
        {
            MySqlGraphAdjacencyModelPolicy.Qualify(adjacency, _typeMappings, this);
        }

        _ = TimePrecision(definition);
        var graphKeys = definition
            .Sources
            .Select(source => source.GraphKey)
            .OfType<GraphBoundKey>()
            .Concat(
                definition
                    .HostReadProofs
                    .SelectMany(proof => proof.Dependencies)
                    .Where(dependency => !dependency.FixedDomain)
                    .Select(dependency => dependency.DomainKey))
            .Select(key => key.Components)
            .ToArray();

        QualifyFamily(graphKeys);

        foreach (var dependency in definition.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            foreach (var foreignKey in dependency.EntityType.GetForeignKeys())
            {
                QualifyHostForeignKey(foreignKey);
            }
        }

        var nodeKeys = definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .Select(source => source.Key?.Components ?? [])
            .ToArray();

        QualifyFamily(nodeKeys);

        // WHY: Qualify checks definition.Sources in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];

            // WHY: Qualify checks this declared source sequence in stored order and stops at the first invalid
            // coordinate.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var key in new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey })
            {
                if (key is not null
                    && key.Properties.Any(property => property.IsNullable))
                {
                    throw Unsupported("A native graph identity component cannot be nullable.");
                }
            }

            if (source.Kind == GraphSourceKind.Edge
                && nodeKeys.Length > 0)
            {
                if (source.SourceKey is { } first)
                {
                    QualifyEndpoint(nodeKeys[0], first);
                }

                if (source.TargetKey is { } second)
                {
                    QualifyEndpoint(nodeKeys[0], second);
                }
            }

            foreach (var projection in source.Roles.Where(role => role.Kind == GraphRoleKind.EntityProjection))
            {
                if (projection.Navigation is { } navigation)
                {
                    QualifyHostForeignKey(navigation.ForeignKey);
                }
            }

            foreach (var role in source.Roles.Where(role => role.RelatedSource is not null))
            {
                if (role.RelatedSource is not { } owner)
                {
                    continue;
                }

                if (owner.Kind == GraphSourceKind.Edge
                    && !definition.IsMultigraph)
                {
                    var layout = GraphIndexPlanner.SimpleOwnerLayout(role, owner);

                    if (layout is not null
                        && owner is { SourceKey: { } first, TargetKey: { } second })
                    {
                        QualifyPair(GraphIndexPlanner.CanonicalEndpointProperties(first), layout.First);
                        QualifyPair(GraphIndexPlanner.CanonicalEndpointProperties(second), layout.Second);
                    }

                    continue;
                }

                var principal = role.Kind == GraphRoleKind.WindowRuleOwner
                    ? owner.Roles.FirstOrDefault(candidate => candidate.Kind == GraphRoleKind.RecurrenceRuleKey)
                        ?.Properties
                    ?? []
                    : GraphIndexPlanner.CanonicalIdentity(definition, owner);

                if (principal.Count > 0)
                {
                    QualifyPair(principal, role.Properties);
                }
            }
        }

        if (NeedsFixedAddress(definition))
        {
            _ = FixedAddress(definition);
        }

        if (definition.PrivateInstanceProofs is not null
            || definition.Sources.Any(source => source.PrivateProofs is not null))
        {
            if (_typeMappings.FindMapping(typeof(Guid)) is null)
            {
                throw Unsupported("The selected native provider cannot map private proof token columns.");
            }
        }
    }

    public GraphNativeValueFacts CaptureLiteral(
        GraphConstantValue literal
    )
    {
        if (!GraphKeyExpressionShape.IsLiteral(Expression.Constant(literal.Value, literal.ValueType)))
        {
            throw Unsupported("A virtual canonical component must be a closed immutable native scalar.");
        }

        var mapping = _typeMappings.FindMapping(literal.ValueType)
            ?? throw Unsupported("A virtual canonical component has no qualified native scalar mapping.");

        if (mapping.Converter is { } converter)
        {
            GraphModelValidator.ValidateSelectedConverter(converter);
        }

        return new GraphNativeValueFacts(
            mapping.StoreType,
            mapping.Converter?.ProviderClrType ?? mapping.ClrType,
            mapping.Size,
            mapping.Precision,
            mapping.Scale,
            mapping.IsUnicode,
            null,
            mapping.Converter)
        {
            Mapping = mapping,
        };
    }

    public string ComponentLiteralCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphConstantValue literal
    )
    {
        var table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table)
            ?? throw Unsupported("A canonical literal predicate requires its actual physical destination.");

        var column = _sql.DelimitIdentifier(
            property.GetColumnName(table)
            ?? throw Unsupported("A canonical literal destination has no physical column."));

        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var providerValue = mapping.Converter is { } converter
            ? converter.ConvertToProvider(literal.Value)
            : literal.Value;

        var sqlLiteral = mapping.GenerateProviderValueSqlLiteral(providerValue);
        var textualCheck = false;

        if (providerValue is string text)
        {
            // WHY: Stop scanning this literal at the first character that requires an escaped textual CHECK
            // representation.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < text.Length; index++)
            {
                if (text[index] is '\'' or '\\'
                    || char.IsControl(text[index]))
                {
                    textualCheck = true;

                    break;
                }
            }
        }

        if (textualCheck && providerValue is string literalText)
        {
            var facets = CaptureProperty(entity, property)
                .Single(facts => facts.TableName == table.Name
                    && facts.Schema == table.Schema);

            if (facets is { CharacterSet.Value: { } charset, Collation: { } collation })
            {
                if (charset
                        .AsSpan()
                        .IndexOfAnyExcept(
                            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_".AsSpan())
                    >= 0
                    || collation
                        .AsSpan()
                        .IndexOfAnyExcept(
                            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_".AsSpan())
                    >= 0)
                {
                    throw Unsupported("A mapped CHECK text domain requires closed native charset/collation tokens.");
                }

                // WHY: MySQL drops CHAR's USING clause when serializing CHECK and reparses quoted
                // constants differently under NO_BACKSLASH_ESCAPES. Explicit constant conversions retain
                // the bytes and the mapped comparison domain without casting the indexed destination.
                var hexadecimal = Convert.ToHexString(Encoding.UTF8.GetBytes(literalText));
                sqlLiteral = $$"""CONVERT(X'{{hexadecimal}}' USING utf8mb4)""";

                if (!charset.Equals("utf8mb4", StringComparison.OrdinalIgnoreCase))
                {
                    sqlLiteral = $$"""CONVERT({{sqlLiteral}} USING {{charset}})""";
                }

                return $$"""{{column}} IS NOT NULL AND {{column}} = {{sqlLiteral}} COLLATE {{collation}}""";
            }
        }

        var separator = sqlLiteral.IndexOf(' ');

        if (separator > 1
            && sqlLiteral.Length >= separator + 4
            && sqlLiteral[0] == '_'
            && sqlLiteral[^1] == '\''
            && sqlLiteral
                .AsSpan(separator + 1)
                .StartsWith("X'", StringComparison.OrdinalIgnoreCase)
            && sqlLiteral
                .AsSpan(1, separator - 1)
                .IndexOfAnyExcept(
                    "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_".AsSpan())
            < 0
            && sqlLiteral
                .AsSpan(separator + 3, sqlLiteral.Length - separator - 4)
                .IndexOfAnyExcept("0123456789ABCDEFabcdef".AsSpan())
            < 0
            && ((sqlLiteral.Length - separator - 4) & 1) == 0)
        {
            // WHY: CHAR preserves the emitted bytes and literal coercibility through CHECK serialization.
            // A stronger charset cast can change or reject the column's actual comparison domain.
            var hexadecimal = sqlLiteral.AsSpan(separator + 3, sqlLiteral.Length - separator - 4);
            var constant = new StringBuilder("CHAR(");

            if (hexadecimal.Length == 0)
            {
                constant.Append("NULL");
            }
            else
            {
                for (var offset = 0; offset < hexadecimal.Length; offset += 2)
                {
                    if (offset > 0)
                    {
                        constant.Append(',');
                    }

                    var value = byte.Parse(
                        hexadecimal.Slice(offset, 2),
                        NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture);

                    constant.Append(value.ToString(CultureInfo.InvariantCulture));
                }
            }

            sqlLiteral = constant
                .Append(" USING ")
                .Append(sqlLiteral, 1, separator - 1)
                .Append(')')
                .ToString();
        }

        return $$"""{{column}} IS NOT NULL AND {{column}} = {{sqlLiteral}}""";
    }

    /// <summary>Joins actual native coordinate mappings without narrowing a branch's value domain.</summary>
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
        GraphNativeCharacterSetFacts? characterSet = null;

        for (var index = 0; index < members.Count; index++)
        {
            var member = members[index];
            var mapping = member.Property is { } property
                ? Mapping(property)
                : (member.NativeValue ?? CaptureLiteral(member.Literal!)).Mapping
                ?? throw Unsupported("A literal address coordinate has no actual native mapping.");

            if (mapping.Converter is { } converter)
            {
                GraphModelValidator.ValidateSelectedConverter(converter);
            }

            mappings[index] = mapping;

            if (member.Property is { DeclaringType: IConventionEntityType entity } mapped)
            {
                foreach (var facts in CaptureProperty(entity, mapped))
                {
                    if ((collation is not null
                            && facts.Collation is not null
                            && !StringComparer.OrdinalIgnoreCase.Equals(collation, facts.Collation))
                        || (characterSet is not null
                            && facts.CharacterSet is not null
                            && !StringComparer.OrdinalIgnoreCase.Equals(characterSet.Value, facts.CharacterSet.Value)))
                    {
                        throw Unsupported("A native address family requires one compatible charset/collation domain.");
                    }

                    collation ??= facts.Collation;
                    characterSet ??= facts.CharacterSet;
                }
            }
        }

        // WHY: Ordering selects only an equivalent cloning prototype; value-domain and equality
        // decisions below consume every member and never depend on source declaration order.
        var prototype = mappings
            .OrderBy(mapping => mapping.StoreType, StringComparer.Ordinal)
            .First();

        var providerType = prototype.Converter?.ProviderClrType ?? prototype.ClrType;
        var storeBase = prototype.StoreTypeNameBase;

        // WHY: CaptureAddressFamily checks mappings in stored order and stops at the first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < mappings.Length; index++)
        {
            var mapping = mappings[index];

            if (members[index].ClrType != members[0].ClrType
                || !StringComparer.OrdinalIgnoreCase.Equals(storeBase, mapping.StoreTypeNameBase)
                || providerType != (mapping.Converter?.ProviderClrType ?? mapping.ClrType)
                || !MySqlGraphIdentityFacts.ConvertersMatch(prototype.Converter, mapping.Converter))
            {
                throw Unsupported("A native address family changed its qualified scalar type or conversion.");
            }
        }

        var scalar = MySqlGraphIdentityFacts.ScalarTypeNameBase(prototype);

        // WHY: EF's StoreTypeNameBase drops modifiers after a parenthesized facet. Full native
        // StoreType retains UNSIGNED; a signed decimal member requires the signed union domain.
        var modifier = mappings.All(mapping => mapping
            .StoreType
            .AsSpan()
            .TrimEnd()
            .EndsWith(" unsigned", StringComparison.OrdinalIgnoreCase))
            ? " unsigned"
            : "";

        var joined = prototype;
        var size = prototype.Size;
        var precision = prototype.Precision;
        var scale = prototype.Scale;

        if (providerType != typeof(Guid)
            && scalar is "char" or "varchar" or "binary" or "varbinary")
        {
            int? firstSize = null;
            var differentWidths = false;

            foreach (var mapping in mappings)
            {
                var actual = Facets(mapping);
                var width = actual.Size ?? MySqlGraphIdentityFacts.DeclaredSize(actual.StoreType);

                if (width is null)
                {
                    throw Unsupported("An unbounded native value cannot form a complete finite primary-key address.");
                }

                size = Math.Max(size ?? 0, width ?? 0);
                differentWidths |= firstSize is { } initial && initial != width;
                firstSize ??= width;
            }

            if (size is > 0)
            {
                // WHY: Widening fixed storage pads an already stored coordinate again. A variable
                // destination preserves each actual source value, including meaningful trailing bytes
                // and CHAR values under PAD_CHAR_TO_FULL_LENGTH with a NO PAD collation.
                var destination = differentWidths
                    ? scalar switch
                    {
                        "char" => "varchar",
                        "binary" => "varbinary",
                        _ => scalar,
                    }
                    : scalar;

                joined = prototype.WithStoreTypeAndSize(
                    $$"""
                    {{destination}}({{
                        size.Value.ToString(
                            CultureInfo.InvariantCulture)
                    }}){{modifier}}
                    """,
                    size);
            }
        }
        else if (scalar is "decimal" or "numeric" or "fixed")
        {
            var integral = 0;
            var fractional = 0;

            foreach (var mapping in mappings)
            {
                var actual = Facets(mapping);
                var digits = actual.Precision
                    ?? throw Unsupported("A decimal address member has no resolved native precision.");

                var places = actual.Scale ?? 0;
                integral = Math.Max(integral, digits - places);
                fractional = Math.Max(fractional, places);
            }

            precision = checked(integral + fractional);
            scale = fractional;

            if (precision is > 65)
            {
                throw Unsupported(
                    "The complete decimal family requires precision "
                    + precision
                    + ", exceeding the native DECIMAL maximum of 65 digits.");
            }

            // WHY: Max precision alone can lose integer digits when another member has more scale.
            joined = prototype
                .WithPrecisionAndScale(precision, scale)
                .WithStoreTypeAndSize(
                    $$"""
                    {{scalar}}({{
                        precision.Value.ToString(CultureInfo.InvariantCulture)
                    }},{{
                        scale.Value.ToString(CultureInfo.InvariantCulture)
                    }}){{modifier}}
                    """,
                    prototype.Size);
        }
        else if (scalar is "datetime" or "timestamp" or "time")
        {
            precision = mappings.Max(mapping => MySqlGraphIdentityFacts.TemporalPrecision(mapping)
                ?? throw Unsupported("A temporal address member has no resolved native precision."));

            joined = prototype
                .WithPrecisionAndScale(precision, prototype.Scale)
                .WithStoreTypeAndSize(
                    $$"""
                    {{scalar}}({{
                        precision.Value.ToString(CultureInfo.InvariantCulture)
                    }}){{modifier}}
                    """,
                    prototype.Size);
        }
        else if (scalar is "bit")
        {
            size = mappings.Max(mapping => mapping.Size
                ?? MySqlGraphIdentityFacts.DeclaredSize(mapping.StoreType)
                ?? throw Unsupported("A BIT address member has no resolved positive native width."));

            if (size is > 64)
            {
                throw Unsupported("The complete BIT family exceeds the native maximum width of 64 bits.");
            }

            joined = prototype.WithStoreTypeAndSize(
                $$"""bit({{size.Value.ToString(CultureInfo.InvariantCulture)}})""",
                size);
        }
        else if (scalar is "tinyint" or "smallint" or "mediumint" or "int" or "integer" or "bigint" or "year")
        {
            // WHY: Integer display widths do not narrow their value domain. Retain the qualified
            // scalar/sign family while removing display facets that otherwise select an arbitrary branch.
            joined = prototype.WithStoreTypeAndSize($$"""{{scalar}}{{modifier}}""", prototype.Size);
        }
        else if (scalar is "enum" or "set")
        {
            // WHY: Whole declarations contain case-sensitive data. An ENUM union can replace
            // lettercase and a SET union can reorder values and change equality between sources.
            var different = mappings.Any(mapping => !StringComparer.Ordinal.Equals(
                mapping.StoreType,
                prototype.StoreType));

            if (different)
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(characterSet?.Value, "binary")
                    || StringComparer.OrdinalIgnoreCase.Equals(collation, "binary"))
                {
                    throw Unsupported("A binary finite character domain requires a qualified byte/string reader.");
                }

                size = 1;

                // WHY: Fold the maximum finite character width, rejecting a missing facet at its original mapping
                // position.
                // ReSharper disable once LoopCanBeConvertedToQuery
                foreach (var mapping in mappings)
                {
                    var facet = FiniteTextFacet(mapping)
                        ?? throw Unsupported("A finite address family lost its qualified literal-list shape.");

                    size = Math.Max(size.Value, facet.MaximumCharacters);
                }

                joined = prototype.WithStoreTypeAndSize(
                    $$"""
                    varchar({{
                        size.Value.ToString(
                            CultureInfo.InvariantCulture)
                    }})
                    """,
                    size);
            }
        }
        else if (scalar is "tinytext"
            or "text"
            or "mediumtext"
            or "longtext"
            or "tinyblob"
            or "blob"
            or "mediumblob"
            or "longblob")
        {
            throw Unsupported("A native TEXT/BLOB domain cannot form a complete unprefixed primary-key address.");
        }
        else if (mappings.Any(mapping => !StringComparer.OrdinalIgnoreCase.Equals(
            mapping.StoreType,
            prototype.StoreType)))
        {
            throw Unsupported(
                "The native address family has differing store-domain constraints: "
                + string.Join(
                    ", ",
                    mappings
                        .Select(mapping => mapping.StoreType)
                        .Distinct()));
        }

        // WHY: Physical storage determines character metadata: CLR char is text, while a native
        // UUID can use string transport without accepting CHARACTER SET or COLLATE attributes.
        return new GraphNativeValueFacts(
            joined.StoreType,
            providerType,
            size,
            precision,
            scale,
            mappings.Any(mapping => mapping.IsUnicode),
            HasCharacterStorage(joined)
                ? collation
                : null,
            joined.Converter)
        {
            IsColumnTypeConfigured = true,
            CharacterSet = HasCharacterStorage(joined)
                ? characterSet
                : null,
            Mapping = joined,
        };

        RelationalTypeMapping Facets(
            RelationalTypeMapping mapping
        )
        {
            // WHY: The provider can encode implicit defaults in StoreType while leaving mapping
            // facets null. Ask that same mapping source to resolve them; do not parse its SQL text.
            var type = mapping.Converter?.ProviderClrType ?? mapping.ClrType;

            return _typeMappings.FindMapping(type, mapping.StoreType) ?? mapping;
        }
    }

    public GraphProviderModelFacts Capture(
        GraphBoundDefinition definition
    ) => CaptureEntities(
        definition
            .Sources
            .Select(source => source.EntityType)
            .Concat(
                definition
                    .HostReadProofs
                    .SelectMany(proof => proof.Dependencies)
                    .Select(dependency => dependency.EntityType))
            .Concat(
                definition.HostReadProofs.Count == 0
                    ? Enumerable.Empty<IConventionEntityType>()
                    : GraphModelFactSelection
                        .SelectedProperties(definition)
                        .Select(property => property.DeclaringType)
                        .OfType<IConventionEntityType>())
            .Concat(GraphWorksetDescriptor.InstalledObservedEntitiesFor(definition))
            .Concat(GraphWorksetDescriptor.InstalledResultStorageEntitiesFor(definition))
            .Concat(GraphIndexOwnership.ProofEntities(definition))
            .Concat(definition.Adjacency?.Tables.Values ?? Enumerable.Empty<IConventionEntityType>())
            .Distinct()
            .ToArray(),

        // WHY: Ordinary capture and compiled validation consume the same complete selected
        // physical addresses, including independent node/instance PKs and propagated endpoint FKs.
        GraphModelFactSelection.SelectedProperties(definition),
        TimePrecision(definition),
        NeedsFixedAddress(definition)
            ? FixedAddress(definition)
            : null,
        ProjectionFacts(
            definition
                .Sources
                .SelectMany(source => source.Roles)
                .Where(role => role.Kind == GraphRoleKind.EntityProjection)
                .Select(role => role.Navigation)
                .OfType<IConventionNavigation>()),
        GraphWorksetDescriptor
            .InstalledObservedEntitiesFor(definition)
            .Concat(GraphWorksetDescriptor.InstalledResultEntitiesFor(definition))
            .SelectMany(entity => entity.GetProperties())
            .ToHashSet<IReadOnlyProperty>(ReferenceEqualityComparer.Instance));

    public GraphNativeValueFacts CaptureFixedAddress(
        IConventionProperty property
    )
    {
        if (property.DeclaringType is not IConventionEntityType entity)
        {
            throw Unsupported("A private graph address must belong to its actual mapped proof entity.");
        }

        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var columns = CaptureProperty(entity, property)
            .ToArray();

        if (columns.Length != 1)
        {
            throw Unsupported("A private graph address requires one explicit native column mapping.");
        }

        var column = columns[0];

        return new GraphNativeValueFacts(
            mapping.StoreType,
            mapping.Converter?.ProviderClrType ?? mapping.ClrType,
            column.MaxLength,
            column.Precision,
            column.Scale,
            column.Unicode,
            column.Collation,
            mapping.Converter)
        {
            IsColumnTypeConfigured = property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value is string,
            CharacterSet = column.CharacterSet,

            // WHY: Initial model capture precedes EF's published property mapping. Retain the
            // already qualified native mapping for the fixed domain's actual key comparer.
            Mapping = mapping,
        };
    }

    public IReadOnlyList<GraphAdjacencyCheckRequirement> AdjacencyChecks(
        GraphBoundAdjacency adjacency
    ) => MySqlGraphAdjacencyModelPolicy.Checks(adjacency, _typeMappings, _sql);

    public string? OwnerKindCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphKind kind
    )
    {
        var tables = MySqlGraphIdentityFacts
            .PhysicalTables(entity)
            .Where(table => property.GetColumnName(table) is not null)
            .ToArray();

        var directed = KindLiteral(property, EdgeKind.Directed);
        var undirected = KindLiteral(property, EdgeKind.Undirected);

        if (tables.Length != 1
            || directed is null
            || undirected is null
            || directed == undirected)
        {
            return null;
        }

        var column = _sql.DelimitIdentifier(
            property.GetColumnName(tables[0])
            ?? throw Unsupported("An owner kind must map to a native column."));

        var predicate = kind switch
        {
            GraphKind.Directed => $$"""{{column}} = {{directed}}""",
            GraphKind.Undirected => $$"""{{column}} = {{undirected}}""",
            GraphKind.Mixed => $$"""{{column}} IN ({{directed}}, {{undirected}})""",
            _ => throw Unsupported("The owner kind rule is unknown."),
        };

        return $$"""{{column}} IS NOT NULL AND {{predicate}}""";
    }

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
        var childDirected = KindLiteral(owner, EdgeKind.Directed);
        var childUndirected = KindLiteral(owner, EdgeKind.Undirected);

        return childDirected is not null
            && childUndirected is not null
            && childDirected != childUndirected
            && StringComparer.OrdinalIgnoreCase.Equals(child.StoreTypeNameBase, parent.StoreTypeNameBase)
            && (child.Converter?.ProviderClrType ?? child.ClrType)
            == (parent.Converter?.ProviderClrType ?? parent.ClrType)
            && StringComparer.Ordinal.Equals(childDirected, parent.GenerateSqlLiteral(directed.Value))
            && StringComparer.Ordinal.Equals(childUndirected, parent.GenerateSqlLiteral(undirected.Value))
            && PropertyCollations(owner)
                .All(first => PropertyCollations(principal)
                    .All(second => StringComparer.OrdinalIgnoreCase.Equals(first, second)));
    }

    public string Fingerprint(
        GraphModelDescriptor descriptor
    )
    {
        var model = descriptor.Sources.Count == 0
            ? throw Unsupported("A native model fingerprint requires the captured source model.")
            : descriptor.Sources[0].Metadata.Model;

        var selected = GraphModelFactSelection.SelectedProperties(descriptor);
        var selectedSet = selected.ToHashSet();
        var names = descriptor
            .Sources
            .Select(source => source.Metadata.Name)
            .Concat(
                descriptor.HostReadProofs.Count == 0
                    ? Enumerable.Empty<string>()
                    : selected.Select(property => property.DeclaringType.Name))
            .Concat(
                descriptor
                    .Sources
                    .Where(source => source.PrivateProofs is not null)
                    .Select(source => GraphConstraintReconciler.ProofEntityName(descriptor.Identity, source.Path)))
            .Concat(descriptor.Workset.InstalledObservedEntities.Select(entity => entity.Name))
            .Concat(descriptor.Workset.InstalledResultStorageEntities.Select(entity => entity.Name))
            .Concat(descriptor.Adjacency?.Tables.Select(table => table.EntityName) ?? [])
            .Distinct(StringComparer.Ordinal);

        if (descriptor.PrivateInstanceProofs is not null)
        {
            names = names.Append(GraphConstraintReconciler.ProofEntityName(descriptor.Identity, null));
        }

        var entities = names
            .Select(name => model.FindEntityType(name) is IConventionEntityType entity
                ? entity
                : throw Unsupported("A native fingerprint must inspect the original convention model."))
            .ToArray();

        var facts = CaptureEntities(
            entities,
            selected,
            descriptor.NativeFacts?.TimePrecision ?? GraphTimePrecision.Microseconds,
            descriptor.NativeFacts?.FixedInstanceKey,
            ProjectionFacts(
                descriptor
                    .Sources
                    .SelectMany(source => source
                        .Roles
                        .Where(role => role is { Kind: GraphRoleKind.EntityProjection, NavigationName: not null })
                        .Select(role => role.NavigationName is { } name
                            ? source.Metadata.FindNavigation(name)
                            : null))
                    .OfType<IConventionNavigation>()),
            descriptor
                .Workset
                .InstalledObservedEntities
                .Concat(descriptor.Workset.InstalledResultEntities)
                .SelectMany(entity => entity.GetProperties())
                .ToHashSet<IReadOnlyProperty>(ReferenceEqualityComparer.Instance));

        var builder = new StringBuilder();

        foreach (var property in facts
            .Properties
            .OrderBy(property => property.EntityName, StringComparer.Ordinal)
            .ThenBy(property => property.PropertyName, StringComparer.Ordinal)
            .ThenBy(property => property.Schema, StringComparer.Ordinal)
            .ThenBy(property => property.TableName, StringComparer.Ordinal))
        {
            Add(property.EntityName);
            Add(property.PropertyName);
            Add(property.Schema);
            Add(property.TableName);
            Add(property.ColumnName);
            Add(property.ColumnType);
            Add(property.Collation);
            Add(property.CharacterSet?.AnnotationName);
            Add(property.CharacterSet?.Value);
            Add(property.ProviderClrType?.AssemblyQualifiedName);
            Add(property.IsNullable.ToString(CultureInfo.InvariantCulture));
            Add(property.MaxLength?.ToString(CultureInfo.InvariantCulture));
            Add(property.Precision?.ToString(CultureInfo.InvariantCulture));
            Add(property.Scale?.ToString(CultureInfo.InvariantCulture));
            Add(property.Unicode?.ToString(CultureInfo.InvariantCulture));
            Add(property.ExpectedStagingDefaultSql);
            var metadata = model
                    .FindEntityType(property.EntityName)
                    ?.FindProperty(property.PropertyName)
                ?? throw Unsupported("A consumed native graph property was removed after capture.");

            var mapping = Mapping((IConventionProperty)metadata);
            Add(
                selectedSet.Contains(metadata)
                    ? mapping.Converter?.ConvertToProviderExpression.ToString()
                    : null);

            Add(
                selectedSet.Contains(metadata)
                    ? mapping.Converter?.ConvertFromProviderExpression.ToString()
                    : null);
        }

        foreach (var index in facts
            .Indexes
            .OrderBy(index => index.EntityName, StringComparer.Ordinal)
            .ThenBy(index => index.IsPrincipalKey)
            .ThenBy(index => index.Name, StringComparer.Ordinal))
        {
            Add(index.EntityName);
            Add(index.Name);
            Add(index.IsPrincipalKey.ToString(CultureInfo.InvariantCulture));
            Add(index.IsUnique.ToString(CultureInfo.InvariantCulture));
            Add(index.SupportsLeftPrefix.ToString(CultureInfo.InvariantCulture));
            Add(index.HasPrefixLengths.ToString(CultureInfo.InvariantCulture));
            Add(index.HasUnsupportedOptions.ToString(CultureInfo.InvariantCulture));
            Add(index.Reason);
            Add(string.Join("\0", index.Properties));
            Add(
                index.Descending is null
                    ? null
                    : string.Join(
                        ",",
                        index.Descending
                            .Select(value => value.ToString(CultureInfo.InvariantCulture))));

            Add(
                index.PrefixLengths is null
                    ? null
                    : string.Join(
                        ",",
                        index.PrefixLengths
                            .Select(value => value.ToString(CultureInfo.InvariantCulture))));

            Add(index.Filter);
            Add(index.FullText.ToString(CultureInfo.InvariantCulture));
            Add(index.Spatial.ToString(CultureInfo.InvariantCulture));
            Add(index.WithoutOverlaps.ToString(CultureInfo.InvariantCulture));
        }

        Add(facts.RequiresAccessPathQualification.ToString(CultureInfo.InvariantCulture));

        foreach (var check in entities
            .SelectMany(entity => entity.GetCheckConstraints())
            .Where(check => check.ModelName.StartsWith("DGCK_", StringComparison.Ordinal)
                || check.ModelName.StartsWith("DGAC_", StringComparison.Ordinal)
                || check.ModelName.StartsWith("DGCL_", StringComparison.Ordinal))
            .OrderBy(check => check.ModelName, StringComparer.Ordinal))
        {
            Add(check.ModelName);
            Add(check.Name);
            Add(check.Sql);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));

        void Add(
            string? value
        )
        {
            if (value is null)
            {
                builder.Append("-;");

                return;
            }

            builder
                .Append(value.Length.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(value)
                .Append(';');
        }
    }

    private string? KindLiteral(
        IConventionProperty property,
        EdgeKind kind
    )
    {
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        object value;

        if (type.IsAssignableFrom(typeof(EdgeKind)))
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

        // WHY: GenerateSqlLiteral applies the real property's converter; no entity getter or sample key is invoked.
        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var literal = mapping.GenerateSqlLiteral(value);

        return StringComparer.OrdinalIgnoreCase.Equals(literal, "NULL")
            ? null
            : literal;
    }

    private GraphProviderModelFacts CaptureEntities(
        IConventionEntityType[] entities,
        IReadOnlyList<IReadOnlyProperty> selectedProperties,
        GraphTimePrecision timePrecision,
        GraphNativeValueFacts? fixedAddress,
        IReadOnlyList<GraphNativePropertyFacts>? projectionFacts = null,
        HashSet<IReadOnlyProperty>? stagedProperties = null
    )
    {
        var properties = new List<GraphNativePropertyFacts>();

        var indexes = new List<GraphNativeIndexFacts>();
        var requiresQualification = false;
        var selected = selectedProperties.ToHashSet();

        foreach (var entity in entities)
        {
            var tables = MySqlGraphIdentityFacts
                .PhysicalTables(entity)
                .ToArray();

            requiresQualification |= tables.Length == 0
                || tables.Any(table =>
                    !MySqlGraphIdentityFacts.IsInnoDb(entity.Model, table));

            // WHY: Candidate suffix columns are physical width facts, not another seed for index selection.
            var candidates = entity
                .GetIndexes()
                .Where(index => index.Properties.Count > 0
                    && selected.Contains(index.Properties[0]))
                .ToArray();

            var keys = entity
                .GetKeys()
                .Where(key => key.Properties.Count > 0
                    && selected.Contains(key.Properties[0]))
                .ToArray();

            var physical = new HashSet<IReadOnlyProperty>(selected);
            physical.UnionWith(candidates.SelectMany(index => index.Properties));
            physical.UnionWith(keys.SelectMany(key => key.Properties));

            foreach (var property in entity
                .GetProperties()
                .Where(property => physical.Contains(property)))
            {
                properties.AddRange(
                    CapturePropertyCore(
                        entity,
                        property,
                        stagedProperties?.Contains(property) is true));
            }

            // WHY: CaptureEntities appends candidates entries directly in their existing traversal order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var index in candidates)
            {
                indexes.Add(
                    MySqlGraphIdentityFacts.Index(
                        entity,
                        GraphIndexOwnership.IndexFactName(entity, index),
                        index.Properties,
                        index.GetAnnotations(),
                        _typeMappings,
                        index.IsUnique,
                        index.IsDescending,
                        false));
            }

            // WHY: CaptureEntities appends keys entries directly in their existing traversal order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var key in keys)
            {
                indexes.Add(
                    MySqlGraphIdentityFacts.Index(
                        entity,
                        GraphIndexOwnership.KeyFactName(entity, key),
                        key.Properties,
                        key.GetAnnotations(),
                        _typeMappings,
                        true,
                        null,
                        true));
            }
        }

        // WHY: Unknown native table inputs remain conditional; the planner qualifies only its required tuples.
        return new GraphProviderModelFacts(
            ProviderName,
            timePrecision,
            properties
                .Concat(projectionFacts ?? [])
                .Distinct()
                .ToArray(),
            indexes
                .Distinct()
                .ToArray(),
            fixedAddress,
            requiresQualification);
    }

    private GraphNativePropertyFacts[] ProjectionFacts(
        IEnumerable<IConventionNavigation> navigations
    )
    {
        var columns = new List<GraphNativePropertyFacts>();

        foreach (var foreignKey in navigations
            .Select(navigation => navigation.ForeignKey)
            .Distinct())
        {
            // WHY: Collect dependent foreign-key facets in declared property order before collecting principal
            // facets.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < foreignKey.Properties.Count; propertyIndex++)
            {
                var property = foreignKey.Properties[propertyIndex];

                columns.AddRange(CaptureProperty(foreignKey.DeclaringEntityType, property));
            }

            // WHY: Append principal-key facets in their declared property order after the dependent facets.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < foreignKey.PrincipalKey.Properties.Count; propertyIndex++)
            {
                var property = foreignKey.PrincipalKey.Properties[propertyIndex];

                columns.AddRange(CaptureProperty(foreignKey.PrincipalEntityType, property));
            }
        }

        return columns
            .Distinct()
            .ToArray();
    }

    /// <summary>Captures qualified native column facets for both retained facts and copied adjacency columns.</summary>
    internal IEnumerable<GraphNativePropertyFacts> CaptureProperty(
        IConventionEntityType entity,
        IConventionProperty property
    ) => CapturePropertyCore(entity, property, false);

    private IEnumerable<GraphNativePropertyFacts> CapturePropertyCore(
        IConventionEntityType entity,
        IConventionProperty property,
        bool staged
    )
    {
        var mapping = Mapping(property);
        var text = HasCharacterStorage(mapping);
        var finite = FiniteTextFacet(mapping);

        foreach (var table in MySqlGraphIdentityFacts.PhysicalTables(entity))
        {
            if (property.GetColumnName(table) is not { } column)
            {
                continue;
            }

            var explicitCollation = text
                ? property.GetCollation(table)
                : null;

            var columnCharacterSet = text
                ? ColumnCharacterSet(property, table)
                : null;

            var collation = text
                ? MySqlGraphIdentityFacts.Collation(entity, property, table)
                : null;

            var characterSet = text
                ? CharacterSetForColumn(entity, table, explicitCollation, columnCharacterSet)
                : null;

            if (finite is { } facet)
            {
                if (facet.DeclaredCollation is { } declaredCollation)
                {
                    if (explicitCollation is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(explicitCollation, declaredCollation))
                    {
                        throw Unsupported("Inline and mapped finite character collations conflict.");
                    }

                    collation = declaredCollation;

                    // WHY: An explicit collation selects its actual charset; a table default
                    // from another domain must not masquerade as an observed column charset.
                    if (columnCharacterSet is null)
                    {
                        characterSet = null;
                    }
                }

                if (facet.DeclaredCharacterSet is { } declaredSet)
                {
                    if (columnCharacterSet is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(columnCharacterSet, declaredSet))
                    {
                        throw Unsupported("Inline and mapped finite character sets conflict.");
                    }

                    if (facet.DeclaredCollation is null
                        && explicitCollation is null)
                    {
                        throw Unsupported("An inline finite charset requires a qualified explicit column collation.");
                    }

                    characterSet = new GraphNativeCharacterSetFacts(MySqlGraphIdentityFacts.CharacterSet, declaredSet);
                }
            }

            yield return new GraphNativePropertyFacts(
                property.DeclaringType.Name,
                property.Name,
                table.Name,
                table.Schema,
                column,
                property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                    ?.Value as string
                ?? mapping.StoreType,
                collation,
                mapping.Converter?.ProviderClrType ?? mapping.ClrType,
                property.IsColumnNullable(table),
                property.GetMaxLength() ?? mapping.Size,
                property.GetPrecision() ?? mapping.Precision ?? MySqlGraphIdentityFacts.TemporalPrecision(mapping),
                property.GetScale() ?? mapping.Scale,
                property.IsUnicode() ?? mapping.IsUnicode)
            {
                CharacterSet = characterSet,
                SelectedValueConverter = mapping.Converter,
                CollationInColumnType = finite?.DeclaredCollation is not null,
                CharacterSetInColumnType = finite?.DeclaredCharacterSet is not null,
                ExpectedStagingDefaultSql = staged
                    ? MySqlGraphStageColumnPolicy.RequiredDefaultSql(mapping, property.IsColumnNullable(table))
                    : null,
            };
        }
    }

    /// <summary>Reads actual same-column charset intent, including the existing shared-column root.</summary>
    internal static string? ColumnCharacterSet(
        IConventionProperty property,
        StoreObjectIdentifier table
    )
    {
        var annotation = property.FindAnnotation(MySqlGraphIdentityFacts.CharacterSet)
            ?? property
                .FindSharedStoreObjectRootProperty(table)
                ?.FindAnnotation(MySqlGraphIdentityFacts.CharacterSet);

        if (annotation is null)
        {
            return null;
        }

        return annotation.Value as string
            ?? throw Unsupported("An explicit native column charset requires its declared string value.");
    }

    /// <summary>Retains only a charset declared at the effective collation's own or a more specific level.</summary>
    private static GraphNativeCharacterSetFacts? CharacterSetForColumn(
        IConventionEntityType entity,
        StoreObjectIdentifier table,
        string? columnCollation,
        string? columnCharacterSet
    )
    {
        if (columnCharacterSet is not null)
        {
            return new GraphNativeCharacterSetFacts(MySqlGraphIdentityFacts.CharacterSet, columnCharacterSet);
        }

        // WHY: A more specific collation selects its own native charset. Neither a model default
        // nor a charset guessed from the collation's spelling proves that column's charset.
        if (columnCollation is not null)
        {
            return null;
        }

        var tableCharacterSet = MySqlGraphIdentityFacts.TableAnnotation(
            entity.Model,
            table,
            MySqlGraphIdentityFacts.CharacterSet);

        if (tableCharacterSet is not null)
        {
            return new GraphNativeCharacterSetFacts(MySqlGraphIdentityFacts.CharacterSet, tableCharacterSet);
        }

        if (MySqlGraphIdentityFacts.TableAnnotation(
                entity.Model,
                table,
                RelationalAnnotationNames.Collation) is not null
            || MySqlGraphIdentityFacts.TableAnnotation(entity.Model, table, "Doka:MySql:Collation") is not null)
        {
            return null;
        }

        return MySqlGraphIdentityFacts.ModelCharacterSetFacts(entity.Model, typeof(string));
    }

    /// <summary>Uses one closed authority for finite literal capacity and explicit native domain tokens.</summary>
    private static MySqlFiniteTextFacet? FiniteTextFacet(
        RelationalTypeMapping mapping
    )
    {
        if (MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) is not ("enum" or "set"))
        {
            return null;
        }

        if (!MySqlGraphFiniteTextFacetReader.TryRead(mapping.StoreType.AsSpan(), out var facet))
        {
            throw Unsupported("A finite character identity requires a complete qualified native literal-list shape.");
        }

        return facet;
    }

    /// <summary>Identifies physical text domains independently of their model or wire CLR type.</summary>
    private static bool HasCharacterStorage(
        RelationalTypeMapping mapping
    )
        => MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) is "char"
            or "varchar"
            or "tinytext"
            or "text"
            or "mediumtext"
            or "longtext"
            or "enum"
            or "set";

    private void QualifyHostForeignKey(
        IConventionForeignKey foreignKey
    )
    {
        if (foreignKey.Properties.Count != foreignKey.PrincipalKey.Properties.Count)
        {
            throw Unsupported("A host projection foreign key has an incomplete native column tuple.");
        }

        for (var index = 0; index < foreignKey.Properties.Count; index++)
        {
            var dependent = foreignKey.Properties[index];
            var principal = foreignKey.PrincipalKey.Properties[index];
            var left = Mapping(dependent);
            var right = Mapping(principal);
            var leftFacts = CaptureProperty(foreignKey.DeclaringEntityType, dependent)
                .ToArray();

            var rightFacts = CaptureProperty(foreignKey.PrincipalEntityType, principal)
                .ToArray();

            // WHY: This is an existing host relationship, not a graph identity or participation declaration.
            if (leftFacts.Length == 0
                || rightFacts.Length == 0
                || !StringComparer.OrdinalIgnoreCase.Equals(left.StoreTypeNameBase, right.StoreTypeNameBase)
                || (left.Converter?.ProviderClrType ?? left.ClrType)
                != (right.Converter?.ProviderClrType ?? right.ClrType)
                || leftFacts.Any(first => rightFacts.Any(second =>
                    (first.Collation is not null
                        && second.Collation is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(first.Collation, second.Collation))
                    || (first.CharacterSet is not null
                        && second.CharacterSet is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(
                            first.CharacterSet.Value,
                            second.CharacterSet.Value)))))
            {
                throw Unsupported("A host projection foreign key has incompatible native column facets.");
            }
        }
    }

    private void QualifyFamily(
        IReadOnlyList<GraphBoundKeyComponent>[] keys
    )
    {
        for (var index = 1; index < keys.Length; index++)
        {
            QualifyComponents(keys[0], keys[index]);
        }
    }

    private void QualifyEndpoint(
        IReadOnlyList<GraphBoundKeyComponent> canonicalNodeKey,
        GraphBoundKey endpoint
    )
    {
        if (endpoint.Navigation is { } navigation)
        {
            QualifyHostForeignKey(navigation.ForeignKey);
        }

        if (endpoint.BindingKind == GraphEndpointBindingKind.PrincipalJoin)
        {
            var canonical = endpoint.CanonicalPrincipalKey
                ?? throw Unsupported("A joined endpoint must retain its complete canonical principal tuple.");

            if (endpoint.Navigation is null
                || endpoint.DependentForeignKey is null
                || endpoint.PrincipalKey is null
                || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count
                || endpoint.PrincipalSource is null)
            {
                throw Unsupported("A joined endpoint must retain its complete physical relationship.");
            }

            _ = canonical;
            QualifyComponents(canonicalNodeKey, endpoint.Components);

            return;
        }

        QualifyComponents(canonicalNodeKey, endpoint.Components);
    }

    private void QualifyComponents(
        IReadOnlyList<GraphBoundKeyComponent> first,
        IReadOnlyList<GraphBoundKeyComponent> second
    )
    {
        if (first.Count != second.Count)
        {
            throw Unsupported("Canonical identities require the same complete ordered coordinate shape.");
        }

        for (var index = 0; index < first.Count; index++)
        {
            var left = first[index];
            var right = second[index];
            var leftMapping = left.Property is { } lp
                ? Mapping(lp)
                : _typeMappings.FindMapping(left.ClrType);

            var rightMapping = right.Property is { } rp
                ? Mapping(rp)
                : _typeMappings.FindMapping(right.ClrType);

            if (left.ClrType != right.ClrType
                || leftMapping is null
                || rightMapping is null
                || !StringComparer.OrdinalIgnoreCase.Equals(
                    leftMapping.StoreTypeNameBase,
                    rightMapping.StoreTypeNameBase)
                || (leftMapping.Converter?.ProviderClrType ?? leftMapping.ClrType)
                != (rightMapping.Converter?.ProviderClrType ?? rightMapping.ClrType)
                || !MySqlGraphIdentityFacts.ConvertersMatch(leftMapping.Converter, rightMapping.Converter)
                || (left.Property is { } a
                    && right.Property is { } b
                    && PropertyCollations(a)
                        .Any(collation => PropertyCollations(b)
                            .Any(other =>
                                !StringComparer.OrdinalIgnoreCase.Equals(collation, other)))))
            {
                throw Unsupported("Canonical coordinates have incompatible native conversions or equality.");
            }
        }
    }

    private void QualifyPair(
        IReadOnlyList<IConventionProperty> first,
        IReadOnlyList<IConventionProperty> second
    )
    {
        if (first.Count != second.Count)
        {
            throw Unsupported("Canonical graph identities require the same ordered native component shape.");
        }

        for (var index = 0; index < first.Count; index++)
        {
            var left = Mapping(first[index]);
            var right = Mapping(second[index]);
            var leftCollations = PropertyCollations(first[index]);
            var rightCollations = PropertyCollations(second[index]);

            if (!StringComparer.OrdinalIgnoreCase.Equals(left.StoreTypeNameBase, right.StoreTypeNameBase)
                || (left.Converter?.ProviderClrType ?? left.ClrType)
                != (right.Converter?.ProviderClrType ?? right.ClrType)
                || !MySqlGraphIdentityFacts.ConvertersMatch(left.Converter, right.Converter)
                || leftCollations.Any(collation => rightCollations.Any(other =>
                    !StringComparer.OrdinalIgnoreCase.Equals(collation, other))))
            {
                throw Unsupported(
                    "Canonical graph identity components have incompatible native conversions or equality.");
            }
        }
    }

    private string?[] PropertyCollations(
        IConventionProperty property
    ) => property.DeclaringType is IConventionEntityType entity
        ? entity
            .Model
            .GetEntityTypes()
            .Where(owner => owner
                .GetProperties()
                .Contains(property))
            .SelectMany(owner => CaptureProperty(owner, property)
                .Select(fact => fact.Collation))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : [];

    private GraphTimePrecision TimePrecision(
        GraphBoundDefinition definition
    )
    {
        GraphTimePrecision? result = null;
        var properties = definition
            .Sources
            .SelectMany(source => source.Roles)
            .Where(role => role.Kind is GraphRoleKind.ValidityStart
                or GraphRoleKind.ValidityEnd
                or GraphRoleKind.DurationStart
                or GraphRoleKind.DurationEnd
                or GraphRoleKind.DurationOrigin
                or GraphRoleKind.RecurrenceRead)
            .SelectMany(role => role.Properties)
            .Where(property => (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime))
            .Distinct();

        foreach (var property in properties)
        {
            var mapping = Mapping(property);
            var providerType = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
            var precision = true switch
            {
                _ when providerType == typeof(DateTime)
                    && mapping.StoreTypeNameBase.ToLowerInvariant() is "datetime" or "timestamp"
                    && MySqlGraphIdentityFacts.TemporalPrecision(mapping) == 6 => GraphTimePrecision.Microseconds,
                _ when providerType == typeof(long)
                    && mapping.Converter is DateTimeToTicksConverter or DateTimeToBinaryConverter => GraphTimePrecision
                        .Ticks,
                _ => throw Unsupported(
                    "An active graph time field has no qualified lossless native precision."),
            };

            if (result is not null
                && result != precision)
            {
                throw Unsupported("Active graph time fields require a single qualified stored precision.");
            }

            result = precision;
        }

        return result ?? GraphTimePrecision.Microseconds;
    }

    private RelationalTypeMapping Mapping(
        IConventionProperty property
    ) => _typeMappings.FindMapping((IProperty)property)
        ?? throw Unsupported(
            "A selected graph source property has no native relational type mapping: "
            + property.DeclaringType.Name
            + "."
            + property.Name
            + " ("
            + property.ClrType.Name
            + ").");

    private GraphNativeValueFacts? FixedAddress(
        GraphBoundDefinition definition
    ) => GraphIndexOwnership
        .ProofEntities(definition)
        .Select(entity => entity.FindProperty("GraphAddress0"))
        .OfType<IConventionProperty>()
        .FirstOrDefault(property => property.ClrType == definition.GraphKeyType) is { } address
        ? CaptureFixedAddress(address)
        : null;

    private static bool NeedsFixedAddress(
        GraphBoundDefinition definition
    ) => definition.FixedInstanceKey is not null
        && (definition.PrivateInstanceProofs is not null
            || definition.Sources.Any(source => source.PrivateProofs is not null));

    private static GraphMappingException Unsupported(
        string message
    ) => new(GraphMappingFailureReason.NativeFacetUnsupported, message);
}
