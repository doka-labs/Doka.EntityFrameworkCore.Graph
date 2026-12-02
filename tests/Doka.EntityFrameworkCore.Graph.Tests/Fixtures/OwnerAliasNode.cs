namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerAliasNode
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public EdgeKind Kind { get; set; }
    public long LocalId { get; set; }
}
