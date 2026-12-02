namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ResultLookupNode<TKey>
    where TKey : notnull
{
    public long StorageId { get; set; }
    public TKey Key { get; set; } = default!;
    public long Part { get; set; }
    public Guid GuidPart { get; set; }
}
