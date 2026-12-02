namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Describes maintenance of the complete graph instance without changing traversal restrictions.</summary>
    /// <returns>An immutable maintenance facade borrowing the same rental and resolved Host budgets.</returns>
    public GraphMaintenance<TGraphKey, TNodeKey, TEdgeKey> Maintenance()
    {
        Binding.ValidateReferenceAddress();
        var restricted = _nodePredicates.Count != 0
            || _edgePredicates.Count != 0
            || _nodeDataPredicates.Count != 0
            || _edgeDataPredicates.Count != 0;

        return new GraphMaintenance<TGraphKey, TNodeKey, TEdgeKey>(
            new GraphMutationBinding<TGraphKey>(
                Binding,
                _identity,
                _options,
                _explicitStructural,
                restricted));
    }

    /// <summary>Validates the configured areas through the same complete maintenance facade.</summary>
    /// <param name="cancellationToken">The token controlling qualified inspection.</param>
    /// <returns>The facade's explicit-scope validation report.</returns>
    public Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync(
        CancellationToken cancellationToken
    ) => Maintenance()
        .ValidateAsync(cancellationToken);

    /// <summary>Previews the default rebuild through the same complete maintenance facade.</summary>
    /// <param name="cancellationToken">The token controlling preview work.</param>
    /// <returns>A non-executable rebuild preview.</returns>
    public Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync(
        CancellationToken cancellationToken
    ) => Maintenance()
        .PlanRebuildAsync(cancellationToken);

    /// <summary>Rebuilds configured derived state through the same maintenance facade.</summary>
    /// <param name="cancellationToken">The token controlling forward work.</param>
    /// <returns>The completed work receipt without an outer-commit claim.</returns>
    public Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync(
        CancellationToken cancellationToken
    ) => Maintenance()
        .RebuildAsync(cancellationToken);
}
