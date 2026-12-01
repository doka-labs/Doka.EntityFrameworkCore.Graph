namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyMember
{
    public FamilyId FamilyTreeId { get; set; }
    public PersonId UserId { get; set; }
    public FamilyUser User { get; set; } = null!;
}
