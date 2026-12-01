namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedDuration
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public Guid First { get; set; }
    public Guid Second { get; set; }
    public EdgeKind Kind { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
    public GraphDurationSectionKind SectionKind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime OriginUtc { get; set; }
    public long ChangeTicks { get; set; }
    public long ElapsedTicks { get; set; }
}
