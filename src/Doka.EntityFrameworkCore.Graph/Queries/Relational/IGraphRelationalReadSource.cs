namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns one native structural source until Core releases its cursors and search state.</summary>
/// <remarks>
/// The owner borrows the Host context and transaction; disposing it never disposes either Host owner.
/// </remarks>
internal interface IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
