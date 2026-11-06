namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphQueryExecutor
{
    /// <inheritdoc />
    protected override IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
        CreateJourneySource<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
        ) => new GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>(
        request,
        new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request.Read));
}
