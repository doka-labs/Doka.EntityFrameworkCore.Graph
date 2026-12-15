namespace Doka.EntityFrameworkCore.Graph;

// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
/// <summary>Owns one native structural source until Core releases its cursors and search state.</summary>
/// <remarks>
/// The owner borrows the Host context and transaction; disposing it never disposes either Host owner.
/// </remarks>
internal interface
    IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> : IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>,
    IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
