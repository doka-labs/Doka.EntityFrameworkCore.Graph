namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelValidator
{
    /// <summary>Validates the canonical identity and endpoint requirements of one declared source kind.</summary>
    private static void ValidateSourceIdentity(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        if (GraphSourceScope.IsAuxiliary(source.Kind))
        {
            _ = GraphSourceScope.Resolve(definition, source);
        }

        if (definition.FixedInstanceKey is null
            && (source.GraphKey is not null || !GraphSourceScope.IsAuxiliary(source.Kind)))
        {
            Key(source.GraphKey, definition.GraphKeyType, "graph instance");
        }

        switch (source.Kind)
        {
            case GraphSourceKind.Instance:
                // WHY: The graph-key role already checked instance identity; shared role validation must still run.
                break;
            case GraphSourceKind.Node:
            case GraphSourceKind.HostNode:
                Key(source.Key, definition.NodeKeyType, "node identity");
                break;
            case GraphSourceKind.Edge:
                Key(source.SourceKey, definition.NodeKeyType, "source endpoint");
                Key(source.TargetKey, definition.NodeKeyType, "target endpoint");

                if (definition.IsMultigraph)
                {
                    Key(source.Key, definition.EdgeKeyType, "edge identity");
                }
                else if (source.Key is not null)
                {
                    throw new GraphMappingException(
                        "Independent named edge identities require explicit multigraph mode.");
                }

                if (definition.Kind is GraphKind.Mixed
                    && source.EdgeKind is null)
                {
                    throw new GraphMappingException(
                        "A mixed graph requires an explicit mapped edge-kind discriminator.");
                }

                if (source.Declaration.Edge?.EdgeKind is { } discriminator
                    && Equals(discriminator.Directed.UntypedValue, discriminator.Undirected.UntypedValue))
                {
                    throw new GraphMappingException("Directed and undirected discriminator values must differ.");
                }

                break;
            case GraphSourceKind.Window:
                ValidateWindow(definition, source);
                break;
            case GraphSourceKind.Recurrence:
                ValidateRecurrence(definition, source);
                break;
            case GraphSourceKind.DurationSection:
                ValidateSection(definition, source);
                break;
            default:
                // WHY: Every source kind must select its declared identity or feature validation.
                throw new GraphMappingException("A graph source declares an unknown source kind.");
        }
    }

    /// <summary>Prevents explicit feature assignments from overwriting structural or nonwritable roles.</summary>
    private static void ValidateSourceAssignments(
        GraphBoundSource source
    )
    {
        var controlled = ControlledProperties(source);

        // WHY: Keep ordered index access to validate selected coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
        {
            var role = source.Roles[roleIndex];

            ValidateOwnerKeyLayout(role.KeyBinding);

            if (role.Kind is GraphRoleKind.DataAssignment
                or GraphRoleKind.CostWrite
                or GraphRoleKind.DurationWrite
                or GraphRoleKind.RecurrenceClear)
            {
                // WHY: Keep ordered index access to validate selected coordinates in their existing order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var propertyIndex = 0; propertyIndex < role.Properties.Count; propertyIndex++)
                {
                    var property = role.Properties[propertyIndex];

                    if (controlled.Contains(property))
                    {
                        throw new GraphMappingException(
                            GraphMappingFailureReason.ProtectedWrite,
                            $"Assignment '{source.EntityType.Name}.{property.Name}' overwrites a protected role.");
                    }

                    if (property.GetBeforeSaveBehavior() != PropertySaveBehavior.Save)
                    {
                        throw new GraphMappingException(
                            GraphMappingFailureReason.ProtectedWrite,
                            $"Destination '{source.EntityType.Name}.{property.Name}' is not writable before save.");
                    }

                    if (role.Constant?.Value is null
                        && role.Constant is not null
                        && !property.IsNullable)
                    {
                        throw new GraphMappingException(
                            GraphMappingFailureReason.RequiredValueMissing,
                            "A nonnullable mapped destination cannot receive an explicit null constant.");
                    }
                }
            }
        }
    }
}
