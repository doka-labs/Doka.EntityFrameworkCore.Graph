namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderRuleException
{
    public long Id { get; set; }
    public long RuleId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
}
