namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerWindow
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long FromLocalId { get; set; }
    public byte TargetKind { get; set; }
    public long ToLocalId { get; set; }
    public EdgeKind Direction { get; set; }
    public bool Participates { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}
