namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Requires an actual EF principal key; an ordinary unique index does not supply it.</summary>
internal sealed record GraphPrincipalKeyRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    bool CreateWhenMissing,
    bool IsPrimary = false
);
