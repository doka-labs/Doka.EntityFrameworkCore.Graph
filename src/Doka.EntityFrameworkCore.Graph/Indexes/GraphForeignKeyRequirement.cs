namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves both complete native tuples of a scoped relationship.</summary>
internal sealed record GraphForeignKeyRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    IConventionEntityType PrincipalEntityType,
    IReadOnlyList<IConventionProperty> PrincipalProperties,
    bool CreateWhenMissing,
    DeleteBehavior DeleteBehavior = DeleteBehavior.Restrict
);
