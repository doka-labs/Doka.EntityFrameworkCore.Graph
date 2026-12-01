namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedNode
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public Guid PublicId { get; set; }
}
