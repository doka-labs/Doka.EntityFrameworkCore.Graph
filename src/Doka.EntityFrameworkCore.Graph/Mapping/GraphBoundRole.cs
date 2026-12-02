namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains a closed role's native tuple during schema reconciliation.</summary>
internal sealed record GraphBoundRole(
    GraphRoleKind Kind,
    IReadOnlyList<IConventionProperty> Properties,
    string? Name = null,
    LambdaExpression? Expression = null,
    GraphBoundSource? RelatedSource = null,
    Type? ValueType = null,
    GraphConstantValue? Constant = null,
    GraphRoleFlags Flags = GraphRoleFlags.None,
    IConventionNavigation? Navigation = null,
    GraphBoundKey? KeyBinding = null
);
