namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Constrains the canonical owner kind only when the complete table population is owned.</summary>
internal sealed record GraphOwnerKindCheckRequirement(
    IConventionEntityType EntityType,
    IConventionProperty Property,
    GraphKind Kind,
    string Sql
);
