namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderNode
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public TimeSpan MinimumTransfer { get; set; }
    public TimeSpan? MaximumWait { get; set; }
}
