namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps semantic endpoint positions separate from native column order and the root kind.</summary>
internal sealed record GraphSimpleOwnerLayout(
    IReadOnlyList<IConventionProperty> First,
    IReadOnlyList<IConventionProperty> Second,
    IConventionProperty Kind,
    bool RequiresLiteralIntegrity = false
);
