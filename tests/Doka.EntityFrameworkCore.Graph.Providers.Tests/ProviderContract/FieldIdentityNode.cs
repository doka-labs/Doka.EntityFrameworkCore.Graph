namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class FieldIdentityNode
{
    private long _identity;

    private FieldIdentityNode() { }

    internal FieldIdentityNode(
        long storageId,
        long identity
    )
    {
        StorageId = storageId;
        _identity = identity;
    }

    public long StorageId { get; private set; }

    internal long ReadIdentity() => _identity;
}
