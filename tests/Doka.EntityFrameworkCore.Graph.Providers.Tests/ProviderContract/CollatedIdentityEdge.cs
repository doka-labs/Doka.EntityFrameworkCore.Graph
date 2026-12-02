namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class CollatedIdentityEdge
{
    public long Id { get; set; }
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
}
