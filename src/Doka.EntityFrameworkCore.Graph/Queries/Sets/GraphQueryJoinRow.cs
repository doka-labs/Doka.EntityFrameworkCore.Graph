namespace Doka.EntityFrameworkCore.Graph;

internal sealed class GraphQueryJoinRow<TOuter, TInner>
{
    [UsedImplicitly]
    public TOuter Outer { get; init; } = default!;

    [UsedImplicitly]
    public TInner Inner { get; init; } = default!;
}
