namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimGraph : GraphAccess<ScopeKey, ResourceKey, MembershipId>
{
    public static readonly GraphData<RelationValues> Relations = new("relations");
    public static readonly GraphData<OptionalRelationValues> OptionalRelations = new("optional-relations");
    public static readonly GraphData<string?> Note = new("note");
    public static readonly GraphCosts<decimal> Assignment = GraphCosts.Decimal("assignment");
    public static readonly GraphSignedCosts<long> Adjustment = GraphCosts.SignedInt64("adjustment");
}
