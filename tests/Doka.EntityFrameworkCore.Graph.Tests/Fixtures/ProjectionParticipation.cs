namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ProjectionParticipation
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid OtherGraphId { get; set; }
    public long Id { get; set; }
    public long TargetId { get; set; }
    public ProjectionTarget Entity { get; set; } = null!;
}
