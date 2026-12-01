namespace Doka.EntityFrameworkCore.Graph.Tests;

public readonly record struct OwnerAliasNodeKey(
    EdgeKind Kind,
    long LocalId
)
{
    public EdgeKind ExtraKind => Kind;
}
