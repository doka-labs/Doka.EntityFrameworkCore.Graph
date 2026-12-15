namespace Doka.EntityFrameworkCore.Graph;

// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
/// <summary>Owns selected temporal facts and the structural source in the same qualified read view.</summary>
internal interface
    IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> :
    IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
