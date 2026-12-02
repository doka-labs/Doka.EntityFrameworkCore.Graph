namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderEdge
{
    public long Id { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Label { get; set; } = string.Empty;
    public long Cost { get; set; } = 1;
    public decimal Fare { get; set; } = 1m;
    public long Balance { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(1);
    public GraphEdgeAvailabilityRule AvailabilityRule { get; set; }
}
