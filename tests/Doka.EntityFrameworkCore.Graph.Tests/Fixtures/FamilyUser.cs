namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyUser
{
    public PersonId Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}
