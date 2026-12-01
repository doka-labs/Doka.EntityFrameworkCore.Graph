namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderBulkInput
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Correlation { get; set; } = string.Empty;
}
