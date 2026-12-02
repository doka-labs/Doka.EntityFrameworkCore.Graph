namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SeekIdentityEdge<TLocator>
    where TLocator : notnull
{
    public TLocator StorageId { get; set; } = default!;
    public long Id { get; set; }
    public long From { get; set; }
    public long To { get; set; }
}
