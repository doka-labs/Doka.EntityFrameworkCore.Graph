namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ProjectionTarget
{
    public long StorageId { get; set; }
    public Guid PartitionId { get; set; }
    public long Id { get; set; }
}
