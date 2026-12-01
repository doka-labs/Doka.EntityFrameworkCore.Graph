namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
    public void Qualify(
        GraphBoundDefinition definition
    )
    {
        BindLiteralCoordinates(definition);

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
            QualifySource(definition, nodeKeys, definition.Sources[sourceIndex]);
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

    /// <summary>Binds configured literal coordinates before native family qualification consumes them.</summary>
    private void BindLiteralCoordinates(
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
    }

    /// <summary>Qualifies one source's physical identities, endpoint families and Host relationships.</summary>
    private void QualifySource(
        GraphBoundDefinition definition,
        IReadOnlyList<GraphBoundKeyComponent>[] nodeKeys,
        GraphBoundSource source
    )
    {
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
            _ = endpoint.CanonicalPrincipalKey
                ?? throw Unsupported("A joined endpoint must retain its complete canonical principal tuple.");

            if (endpoint.Navigation is null
                || endpoint.DependentForeignKey is null
                || endpoint.PrincipalKey is null
                || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count
                || endpoint.PrincipalSource is null)
            {
                throw Unsupported("A joined endpoint must retain its complete physical relationship.");
            }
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
}
