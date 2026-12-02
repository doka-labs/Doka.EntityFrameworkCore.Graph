namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class JoinedIdentityNode
{
    public long StorageId { get; set; }
    public JoinedIdentityKind Kind { get; set; }
    public JoinedIdentityId Id { get; set; }

    internal static JoinedIdentityNode Create(
        long storage,
        JoinedIdentityKey key
    ) => new()
    {
        StorageId = storage,
        Kind = key.Kind,
        Id = key.Id,
    };
}
