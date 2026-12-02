namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PairNode
{
    public long Graph { get; set; }
    public long StorageId { get; set; }
    public string Key { get; set; } = string.Empty;
}
