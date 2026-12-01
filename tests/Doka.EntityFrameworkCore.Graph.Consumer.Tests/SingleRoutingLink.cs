namespace Doka.Graph.Consumer.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SingleRoutingLink
{
    public long Id { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Label { get; set; } = string.Empty;
    public bool Present { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
}
