namespace Doka.EntityFrameworkCore.Graph;

// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
/// <summary>Owns selected native costs and the structural source in the same qualified read view.</summary>
internal interface
    IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> :
    IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct;
