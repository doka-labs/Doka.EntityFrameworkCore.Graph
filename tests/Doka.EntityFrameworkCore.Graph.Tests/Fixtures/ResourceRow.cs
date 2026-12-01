namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ResourceRow
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public bool IsActive { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
    public ScimUser? User { get; set; }
    public ScimGroup? Group { get; set; }
}
