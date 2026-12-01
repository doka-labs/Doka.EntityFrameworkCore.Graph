namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class DurationRow
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid EdgeId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
    public GraphDurationSectionKind Kind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime OriginUtc { get; set; }
    public long ChangeTicks { get; set; }
    public long ElapsedTicks { get; set; }
}
