namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns selected temporal facts and the structural source in the same qualified read view.</summary>
internal interface IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
