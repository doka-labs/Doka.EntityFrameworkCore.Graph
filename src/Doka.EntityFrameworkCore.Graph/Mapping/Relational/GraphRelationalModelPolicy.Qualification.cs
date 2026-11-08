namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalModelPolicy
{
    /// <inheritdoc />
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
            // WHY: Use indexed traversal of the component list to qualify every frozen source before completing native
            // model validation.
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
            QualifyAdjacency(adjacency);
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

        // WHY: Keep ordered index access to qualify every frozen source before completing native model validation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];

            // WHY: Validate each existing identity binding and stop at the first nullable native identity coordinate.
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
            if (Mappings.FindMapping(typeof(Guid)) is null)
            {
                throw Unsupported("The selected native provider cannot map private proof token columns.");
            }
        }
    }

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
                        && !StringComparer.Ordinal.Equals(first.Collation, second.Collation))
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
                : Mappings.FindMapping(left.ClrType);

            var rightMapping = right.Property is { } rp
                ? Mapping(rp)
                : Mappings.FindMapping(right.ClrType);

            if (left.ClrType != right.ClrType
                || leftMapping is null
                || rightMapping is null
                || !StringComparer.OrdinalIgnoreCase.Equals(
                    leftMapping.StoreTypeNameBase,
                    rightMapping.StoreTypeNameBase)
                || (leftMapping.Converter?.ProviderClrType ?? leftMapping.ClrType)
                != (rightMapping.Converter?.ProviderClrType ?? rightMapping.ClrType)
                || !ConvertersMatch(leftMapping.Converter, rightMapping.Converter)
                || (left.Property is { } a
                    && right.Property is { } b
                    && Collations(a)
                        .Any(collation => Collations(b)
                            .Any(other =>
                                collation is not null
                                && other is not null
                                && !StringComparer.Ordinal.Equals(collation, other)))))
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
            var leftCollations = Collations(first[index]);
            var rightCollations = Collations(second[index]);

            if (!StringComparer.OrdinalIgnoreCase.Equals(left.StoreTypeNameBase, right.StoreTypeNameBase)
                || (left.Converter?.ProviderClrType ?? left.ClrType)
                != (right.Converter?.ProviderClrType ?? right.ClrType)
                || !ConvertersMatch(left.Converter, right.Converter)
                || leftCollations.Any(collation => rightCollations.Any(other =>
                    collation is not null && other is not null && !StringComparer.Ordinal.Equals(collation, other))))
            {
                throw Unsupported(
                    "Canonical graph identity components have incompatible native conversions or equality.");
            }
        }
    }

    private GraphTimePrecision TimePrecision(
        GraphBoundDefinition definition
    )
    {
        GraphTimePrecision? result = null;

        foreach (var property in TimeProperties(definition))
        {
            var mapping = Mapping(property);
            var precision = (mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(long)
                && mapping.Converter is DateTimeToTicksConverter or DateTimeToBinaryConverter
                    ? GraphTimePrecision.Ticks
                    : QualifyTimeMapping(mapping);

            if (result is not null
                && result != precision)
            {
                throw Unsupported("Active graph time fields require a single qualified stored precision.");
            }

            result = precision;
        }

        return result ?? DefaultTimePrecision;
    }

    /// <summary>Selects graph instant fields independently of duration or calendar-local scalar fields.</summary>
    internal static IEnumerable<IConventionProperty> TimeProperties(
        GraphBoundDefinition definition
    ) => definition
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

    /// <summary>Seals private scalars independently of Host codecs and preserves actual column domains.</summary>
    protected virtual void QualifyAdjacency(
        GraphBoundAdjacency adjacency
    )
    {
        foreach (var entity in adjacency.Tables.Values)
        {
            foreach (var property in entity
                .GetProperties()
                .Where(property =>
                    property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                        ?.Value is true))
            {
                var mapping = OperationalMapping(property);

                var mutable = (IMutableProperty)property;
                mutable.SetValueConverter(mapping.Converter);
                mutable.SetProviderClrType(mapping.Converter?.ProviderClrType ?? mapping.ClrType);
                mutable.SetColumnType(mapping.StoreType);
                mutable.SetMaxLength(mapping.Size);
                mutable.SetPrecision(mapping.Precision);
                mutable.SetScale(mapping.Scale);
                mutable.SetIsUnicode(mapping.IsUnicode);
                mutable.SetIsFixedLength(mapping.IsFixedLength);
                mutable.SetTypeMapping(mapping);
                ConfigureOperationalIdentity(property);
            }
        }

        // WHY: Use indexed traversal of the column list to copy native facets into selected adjacency columns in their
        // stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var columnIndex = 0; columnIndex < adjacency.Columns.Count; columnIndex++)
        {
            var (conventionProperty, source) = adjacency.Columns[columnIndex];

            var entity = (IConventionEntityType)source.DeclaringType;
            var facts = CaptureProperty(entity, source)
                .Single();

            var mapping = Mapping(source);
            GraphModelValidator.ValidateSelectedMapping(source, mapping);
            var mutable = (IMutableProperty)conventionProperty;
            mutable.SetColumnType(mapping.StoreType);
            mutable.SetCollation(facts.Collation);
            mutable.SetTypeMapping(mapping);
        }
    }

    /// <summary>Seals a private protocol scalar without allowing Host default codecs to replace its type.</summary>
    internal void SealOperationalMapping(
        IConventionProperty property
    )
    {
        var mapping = OperationalMapping(property);

        var mutable = (IMutableProperty)property;

        // WHY: Workset operation, scope and sequence values are supplied by Graph. Key discovery
        // can restore conventional OnAdd after their declaration; none is a server allocator.
        mutable.ValueGenerated = ValueGenerated.Never;
        mutable.SetValueConverter(mapping.Converter);
        mutable.SetProviderClrType(mapping.Converter?.ProviderClrType ?? mapping.ClrType);
        mutable.SetColumnType(mapping.StoreType);
        mutable.SetMaxLength(mapping.Size);
        mutable.SetPrecision(mapping.Precision);
        mutable.SetScale(mapping.Scale);
        mutable.SetIsUnicode(mapping.IsUnicode);
        mutable.SetIsFixedLength(mapping.IsFixedLength);
        mutable.SetTypeMapping(mapping);
        ConfigureOperationalIdentity(property);
    }

    /// <summary>Returns the native private scalar codec independently of Host domain defaults.</summary>
    protected virtual RelationalTypeMapping OperationalMapping(
        IConventionProperty property
    ) => Mappings.FindMapping(Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
        ?? throw Unsupported("A private operational field has no native scalar mapping.");

    /// <summary>Identifies only the generated private adjacency counters with sole primary keys.</summary>
    protected static bool IsOperationalAllocator(
        IConventionProperty property
    )
    {
        var key = (property.DeclaringType as IReadOnlyEntityType)?.FindPrimaryKey();

        return property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                ?.Value is true
            && property.ClrType == typeof(ulong)
            && property.ValueGenerated is ValueGenerated.OnAdd
            && key?.Properties.Count == 1
            && key.Properties[0] == property;
    }

    /// <summary>Lets a native provider explicitly mark the common private allocator column.</summary>
    protected virtual void ConfigureOperationalIdentity(
        IConventionProperty property
    ) { }

    private static bool NeedsFixedAddress(
        GraphBoundDefinition definition
    ) => definition.FixedInstanceKey is not null
        && (definition.PrivateInstanceProofs is not null
            || definition.Sources.Any(source => source.PrivateProofs is not null));

    private GraphNativeValueFacts? FixedAddress(
        GraphBoundDefinition definition
    ) => GraphIndexOwnership
        .ProofEntities(definition)
        .Select(entity => entity.FindProperty("GraphAddress0"))
        .OfType<IConventionProperty>()
        .FirstOrDefault(property => property.ClrType == definition.GraphKeyType) is { } address
        ? CaptureFixedAddress(address)
        : null;
}
