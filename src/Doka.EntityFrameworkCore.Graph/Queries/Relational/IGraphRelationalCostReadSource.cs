namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns selected native costs and the structural source in the same qualified read view.</summary>
internal interface IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
    : IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct;
