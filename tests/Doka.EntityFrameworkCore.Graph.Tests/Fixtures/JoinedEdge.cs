namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedEdge
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public Guid PublicId { get; set; }
    public long FromStorageId { get; set; }
    public long ToStorageId { get; set; }
    public JoinedNode Source { get; set; } = null!;
    public JoinedNode Target { get; set; } = null!;
}
