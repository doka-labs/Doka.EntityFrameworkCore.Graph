namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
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
}
