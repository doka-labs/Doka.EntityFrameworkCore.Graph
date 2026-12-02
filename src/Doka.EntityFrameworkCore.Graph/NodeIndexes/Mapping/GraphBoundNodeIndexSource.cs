namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Holds convention-stage source bindings until native properties have been captured.</summary>
internal sealed record GraphBoundNodeIndexSource(
    GraphBoundSource Source,
    GraphNodeIndexDeclaration Declaration,
    GraphBoundKey? SortKey,
    IReadOnlyList<IConventionProperty> Properties
);
