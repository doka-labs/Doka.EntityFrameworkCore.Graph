namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderUtcRule
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public TimeSpan Period { get; set; }
    public long? Count { get; set; }
}
