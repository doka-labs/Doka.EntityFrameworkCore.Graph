namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <summary>Withdraws an exact page from the already protected and snapshotted source.</summary>
    internal async Task DeleteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphIndependentEdgePlan plan,
        GraphRelationalRows<GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>> page,
        TGraphKey graph,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        Validate(cancellationToken);
        RequireSource(plan.Source);
        RequireProtection();

        // WHY: The complete database before-image owns every frozen locator before the first
        // effect. Without that image an individual undo record would be required for each row.
        if (!_owner._databaseImagesReady || !_owner._databaseImageMode)
        {
            throw Invariant("A selected delete requires the complete protected rollback image.");
        }

        var table = Table(plan.Source);
        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var graphSlot = table.Bind(command, plan.Graph, graph);
        var keys = new string[page.Count];

        for (var index = 0; index < keys.Length; index++)
        {
            keys[index] = table.Bind(command, plan.Edge, page[index].Edge.Key);
        }

        var predicate = $$"""
            {{table.Column(plan.Graph)}} = {{graphSlot}}
            AND {{table.Column(plan.Edge)}} IN ({{string.Join(", ", keys)}})
            """;

        command.CommandText = _dialect.DeleteCountSql(table.Address, predicate);
        var affected = await ExecuteEffectCountAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (affected != page.Count)
        {
            throw Invariant("A selected delete did not remove the complete set of protected original owners.");
        }

        await this
            .RecordChangedAsync<TEdgeKey>(GraphSourceKind.Edge, cancellationToken)
            .ConfigureAwait(false);
    }
}
