namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class JoinedIdentityEdge
{
    public long Id { get; set; }
    public long FromStorageId { get; set; }
    public long ToStorageId { get; set; }
    public JoinedIdentityNode From { get; set; } = null!;
    public JoinedIdentityNode To { get; set; } = null!;
}
