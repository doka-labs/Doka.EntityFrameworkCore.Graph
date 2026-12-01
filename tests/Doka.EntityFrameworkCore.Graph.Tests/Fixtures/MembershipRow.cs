namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class MembershipRow
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public MembershipId Id { get; set; }
    public byte MemberKind { get; set; }
    public long MemberLocalId { get; set; }
    public byte GroupKind { get; set; }
    public long GroupLocalId { get; set; }
    public ResourceRow Member { get; set; } = null!;
    public ResourceRow Group { get; set; } = null!;
    public string Origin { get; set; } = string.Empty;
    public string? Note { get; set; }
    public decimal? Cost { get; set; }
    public long Adjustment { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
}
