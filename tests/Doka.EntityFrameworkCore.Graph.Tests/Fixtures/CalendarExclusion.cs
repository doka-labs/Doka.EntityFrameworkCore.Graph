namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class CalendarExclusion
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid EdgeId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}
