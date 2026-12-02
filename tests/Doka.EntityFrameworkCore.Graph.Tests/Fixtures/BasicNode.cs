namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BasicNode
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public long Id { get; set; }
    public int Rank { get; set; }
    public long TenantId { get; set; }
    public bool IsActive { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
}
