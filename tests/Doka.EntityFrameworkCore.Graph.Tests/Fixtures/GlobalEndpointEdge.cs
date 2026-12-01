namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GlobalEndpointEdge
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public long FromId { get; set; }
    public long ToId { get; set; }
    public BasicNode Source { get; set; } = null!;
}
