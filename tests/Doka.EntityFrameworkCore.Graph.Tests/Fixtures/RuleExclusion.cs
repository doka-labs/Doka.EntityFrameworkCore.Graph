namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RuleExclusion
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid RuleId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}
