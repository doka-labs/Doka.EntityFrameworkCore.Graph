namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderDurationSection
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public GraphDurationSectionKind Kind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime OriginUtc { get; set; }
    public long ChangeTicks { get; set; }
    public long ElapsedTicks { get; set; } = 1;
}
