namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Describes mutations of stored original edges in this complete graph instance.</summary>
    /// <returns>An immutable writer borrowing the same context rental and effective query budgets.</returns>
    /// <remarks>Construction performs no graph IO, payload evaluation or host save operation.</remarks>
    public GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> Mutations()
    {
        Binding.ValidateReferenceAddress();
        var restricted = _nodePredicates.Count != 0
            || _edgePredicates.Count != 0
            || _nodeDataPredicates.Count != 0
            || _edgeDataPredicates.Count != 0;

        return new GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>(
            new GraphMutationBinding<TGraphKey>(
                Binding,
                _identity,
                _options,
                _explicitStructural,
                restricted,
                _asOfUtc));
    }
}
