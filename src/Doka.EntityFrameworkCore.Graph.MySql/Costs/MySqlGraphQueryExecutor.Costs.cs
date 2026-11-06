namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphQueryExecutor
{
    /// <inheritdoc />
    protected override IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
        CreateCostSource<TGraphKey, TNodeKey, TEdgeKey, TCost>(
            GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request
        ) => new GraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        request,
        new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request.Read));
}
