namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalModelPolicy
{
    /// <inheritdoc />
    public void Qualify(
        GraphBoundDefinition definition
    )
    {
        QualifyLiterals(definition);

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

            QualifySource(definition, source, nodeKeys);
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

    private void QualifyLiterals(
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
    }

    private void QualifySource(
        GraphBoundDefinition definition,
        GraphBoundSource source,
        IReadOnlyList<GraphBoundKeyComponent>[] nodeKeys
    )
    {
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

        QualifyRelatedRoles(definition, source);
    }

    private void QualifyRelatedRoles(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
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
}
