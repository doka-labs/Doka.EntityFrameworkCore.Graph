namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RouteNode
{
    public Guid GraphId { get; set; }
    public Guid Id { get; set; }
    public bool HasAvailability { get; set; }
    public DateTime? OpenFromUtc { get; set; }
    public DateTime? OpenUntilUtc { get; set; }
    public TimeSpan MinimumTransfer { get; set; }
    public TimeSpan? MaximumWait { get; set; }
}
