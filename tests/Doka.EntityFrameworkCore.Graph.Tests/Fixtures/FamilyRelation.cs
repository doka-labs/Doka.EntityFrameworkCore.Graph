namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyRelation
{
    public FamilyId FamilyTreeId { get; set; }
    public PersonId ParentUserId { get; set; }
    public PersonId ChildUserId { get; set; }
}
