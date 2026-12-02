namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimGroup
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}
