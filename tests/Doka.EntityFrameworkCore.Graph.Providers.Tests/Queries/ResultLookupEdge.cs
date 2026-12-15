namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ResultLookupEdge<TKey>
    where TKey : notnull
{
    public long Id { get; set; }
    public long FromId { get; set; }
    public long ToId { get; set; }
    public ResultLookupNode<TKey> From { get; set; } = null!;
    public ResultLookupNode<TKey> To { get; set; } = null!;
}
