namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns one native structural source until Core releases its cursors and search state.</summary>
/// <remarks>
/// The owner borrows the Host context and transaction; disposing it never disposes either Host owner.
/// </remarks>
internal interface IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull { }

/// <summary>Owns selected native costs and the structural source in the same qualified read view.</summary>
internal interface IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
    : IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct { }

/// <summary>Owns selected temporal facts and the structural source in the same qualified read view.</summary>
internal interface IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull { }
