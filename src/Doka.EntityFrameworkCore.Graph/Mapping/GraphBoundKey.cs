namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Holds native components only while conventions may reconcile keys and foreign keys.</summary>
internal sealed record GraphBoundKey(
    Type CanonicalType,
    IReadOnlyList<IConventionProperty> Properties,
    IReadOnlyList<IReadOnlyList<string>> CanonicalPaths,
    GraphSelection? Selection = null,
    IConventionNavigation? Navigation = null,
    IConventionEntityType? PrincipalEntityType = null,
    LambdaExpression? Read = null,
    LambdaExpression? Split = null,
    LambdaExpression? Compose = null,
    GraphEndpointBindingKind BindingKind = GraphEndpointBindingKind.Direct,
    IReadOnlyList<IConventionProperty>? DependentForeignKey = null,
    IReadOnlyList<IConventionProperty>? PrincipalKey = null,
    IReadOnlyList<IConventionProperty>? CanonicalPrincipalKey = null,
    GraphBoundSource? PrincipalSource = null,

    // WHY: The compiler supplies these components, and the Components initializer below consumes them.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    IReadOnlyList<GraphBoundKeyComponent>? CanonicalComponents = null
)
{
    internal IReadOnlyList<GraphBoundKeyComponent> Components { get; } = CanonicalComponents
        ?? Array.AsReadOnly(
            Properties
                .Select((property, index) => new GraphBoundKeyComponent(
                    index,
                    CanonicalPaths[index],
                    property.ClrType,
                    property,
                    null))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
}
