namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class SourceScope
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public bool IsActive { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
}
