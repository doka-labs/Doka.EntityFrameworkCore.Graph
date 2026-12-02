namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    private static GraphBoundKey? BindEndpoint(
        GraphBoundDefinition definition,
        GraphBoundSource source,
        GraphSelection? selection
    )
    {
        if (selection is not GraphNavigationEndpointSelection reference)
        {
            return BindKey(source, selection);
        }

        var navigation = EndpointNavigation(source, reference);

        var nodes = definition
            .Sources
            .Where(item => item.EntityType == navigation.TargetEntityType
                && item.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        var nodeKey = EndpointNodeKey(definition, nodes);

        var foreignKey = navigation.ForeignKey;

        ValidateEndpointScope(definition, source, nodes[0], foreignKey);

        var (properties, direct) = DirectProperties(nodeKey, foreignKey);
        var read = EndpointRead(nodes[0], nodeKey, reference, properties, direct);

        if (!direct)
        {
            var scope = source.GraphKey?.Properties;
            properties = foreignKey
                .Properties
                .Where(property => scope is null || !scope.Contains(property))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToList();
        }

        return new GraphBoundKey(
            nodeKey.CanonicalType,
            properties.AsReadOnly(),
            nodeKey.CanonicalPaths,
            reference,
            navigation,
            navigation.TargetEntityType,
            read,
            nodeKey.Split,
            nodeKey.Compose,
            direct
                ? GraphEndpointBindingKind.Direct
                : GraphEndpointBindingKind.PrincipalJoin,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(foreignKey.Properties.ToArray()),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(foreignKey.PrincipalKey.Properties.ToArray()),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(nodeKey.Properties.ToArray()),
            nodes[0],
            Array.AsReadOnly(
                nodeKey
                    .Components
                    .Select(component => component with
                    {
                        Property = direct && component.Property is { } property

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            ? properties[Array.IndexOf(nodeKey.Properties.ToArray(), property)]
                            : component.Property,
                    })

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()));
    }

    private static IConventionNavigation EndpointNavigation(
        GraphBoundSource source,
        GraphNavigationEndpointSelection reference
    )
    {
        var body = StripConvert(reference.Navigation.Body);
        var navigation = body is MemberExpression member && member.Expression == reference.Navigation.Parameters[0]
            ? source.EntityType.FindNavigation(member.Member.Name)
            : null;

        if (navigation is null
            || !navigation.IsOnDependent
            || navigation.IsCollection
            || navigation.TargetEntityType.ClrType != reference.TargetEntityType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.EndpointIdentityMismatch,
                "An endpoint reference must select an existing dependent-to-principal node navigation.");
        }

        return navigation;
    }

    private static GraphBoundKey EndpointNodeKey(

        // WHY: The definition supplies the node key type that the single endpoint population must match.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        GraphBoundDefinition definition,
        GraphBoundSource[] nodes
    )
    {
        if (nodes.Length != 1
            || nodes[0].Key is not { } nodeKey)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.EndpointIdentityMismatch,
                "An endpoint navigation must identify one declared node population with a complete key.");
        }

        if (nodeKey.CanonicalType != definition.NodeKeyType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                "The endpoint node declaration differs from its canonical access-key type.");
        }

        return nodeKey;
    }

    /// <summary>Maps each node key coordinate to its foreign-key column, or reports that a join is required.</summary>
    private static (List<IConventionProperty> Properties, bool Direct) DirectProperties(
        GraphBoundKey nodeKey,
        IConventionForeignKey foreignKey
    )
    {
        List<IConventionProperty> properties = [];

        // WHY: Keep ordered index access to preserve the existing endpoint-coordinate binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < nodeKey.Properties.Count; componentIndex++)
        {
            var component = nodeKey.Properties[componentIndex];

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            var position = Array.IndexOf(foreignKey.PrincipalKey.Properties.ToArray(), component);

            if (position < 0)
            {
                return (properties, false);
            }

            properties.Add(foreignKey.Properties[position]);
        }

        return (properties, true);
    }

    private static LambdaExpression? EndpointRead(
        GraphBoundSource node,
        GraphBoundKey nodeKey,
        GraphNavigationEndpointSelection reference,
        List<IConventionProperty> properties,
        bool direct
    )
    {
        if (nodeKey.Read is not { } canonicalRead)
        {
            return null;
        }

        var canonicalBody = direct
            ? new GraphDirectEndpointRead(
                    node.EntityType,
                    canonicalRead.Parameters[0],
                    reference.Navigation.Parameters[0],
                    nodeKey.Properties,
                    properties)
                .Visit(canonicalRead.Body)
            : new GraphParameterSubstitution(canonicalRead.Parameters[0], reference.Navigation.Body)
                .Visit(canonicalRead.Body);

        return Expression.Lambda(canonicalBody, reference.Navigation.Parameters);
    }

    /// <summary>Checks that an existing endpoint navigation preserves every declared graph coordinate.</summary>
    private static void ValidateEndpointScope(
        GraphBoundDefinition definition,
        GraphBoundSource source,
        GraphBoundSource principal,
        IConventionForeignKey foreignKey
    )
    {
        if (principal.GraphKey is { } principalScope
            && source.GraphKey is { } dependentScope)
        {
            if (principalScope.CanonicalType != definition.GraphKeyType
                || dependentScope.CanonicalType != definition.GraphKeyType
                || principalScope.Components.Count != dependentScope.Components.Count)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "The endpoint context declaration differs from its canonical access-key type.");
            }

            // WHY: Keep ordered index access to preserve the existing endpoint-coordinate binding order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < principalScope.Components.Count; index++)
            {
                var component = principalScope.Components[index];
                var local = dependentScope.Components.SingleOrDefault(candidate =>
                        candidate.Path.SequenceEqual(component.Path))
                    ?? throw new GraphMappingException(
                        GraphMappingFailureReason.EndpointIdentityMismatch,
                        "The endpoint graph scope omits a declared canonical coordinate.");

                if (component.Literal is { } fixedScope
                    && local.Literal is { } localScope
                    && fixedScope != localScope)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.EndpointIdentityMismatch,
                        "The endpoint navigation selects a different fixed canonical graph coordinate.");
                }

                if (component.Property is not { } principalProperty)
                {
                    continue;
                }

                var position = Array.IndexOf(

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    foreignKey.PrincipalKey.Properties.ToArray(),
                    principalProperty);

                // WHY: An existing global principal key may omit graph scope; the schema pass
                // adds the complete scoped FK. A declared scope component pointing elsewhere
                // cannot be repaired by retaining an incorrectly bound navigation.
                if (position >= 0
                    && foreignKey.Properties[position] != local.Property)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.EndpointIdentityMismatch,
                        "The endpoint navigation FK selects a different declared graph context.");
                }
            }
        }
    }
}
