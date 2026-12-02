namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class PeriodicRow
{
    public Guid GraphId { get; set; }
    public Guid Id { get; set; }
    public Guid EdgeId { get; set; }
    public DateTime? FirstFromUtc { get; set; }
    public DateTime? FirstUntilUtc { get; set; }
    public TimeSpan Period { get; set; }
    public DateTime? UntilUtc { get; set; }
    public long? Count { get; set; }
}
