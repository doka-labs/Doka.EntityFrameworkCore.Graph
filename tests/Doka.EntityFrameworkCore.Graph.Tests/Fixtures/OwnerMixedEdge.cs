namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerMixedEdge
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte FromKind { get; set; }
    public long FromLocalId { get; set; }
    public byte TargetKind { get; set; }
    public long ToLocalId { get; set; }
    public EdgeKind Direction { get; set; }
}
