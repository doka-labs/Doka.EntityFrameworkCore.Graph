namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes exact and exploratory minimum-cost terminals for one mapped role and graph view.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
/// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
[PublicAPI]
public sealed class GraphSignedCostQuery<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    private readonly string _name;
    private readonly GraphScope<TGraphKey, TNodeKey, TEdgeKey> _scope;
    private readonly TNodeKey _source;
    private readonly TNodeKey _target;

    internal GraphSignedCostQuery(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        string name,
        TNodeKey source,
        TNodeKey target
    )
    {
        _scope = scope;
        _name = name;
        _source = source;
        _target = target;
    }

    /// <summary>Proves the exact cost minimum and minimum hops beneath that cost.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The existing Core signed three-outcome result.</returns>
    public Task<GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>> MinimumAsync(
        CancellationToken cancellationToken
    ) => ExecuteAsync<GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>(false, cancellationToken);

    /// <summary>Returns an owned admissible candidate and a separate completed proof when available.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The candidate, proved result and explicit budget stop reason.</returns>
    public Task<GraphCostPathExploration<GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
        GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>> ExploreMinimumAsync(
        CancellationToken cancellationToken
    ) => ExecuteAsync<GraphCostPathExploration<GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
        GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>>(true, cancellationToken);

    /// <summary>Inspects the same selected terminal request consumed by execution without data IO.</summary>
    /// <param name="operation">The exact or explicitly exploratory terminal.</param>
    /// <returns>The accumulated common and native prerequisites.</returns>
    public GraphSupport InspectSupport(
        CostQueryOperation operation = CostQueryOperation.Minimum
    )
    {
        var request = CreateRequest(operation);

        return request
            .Read
            .Binding
            .ResolveExecutor()
            .QualifyCost(request);
    }

    private Task<TResult> ExecuteAsync<TResult>(
        bool exploratory,
        CancellationToken cancellationToken
    )
    {
        var request = CreateRequest(
            exploratory
                ? CostQueryOperation.ExploreMinimum
                : CostQueryOperation.Minimum);

        return request
            .Read
            .Binding
            .ResolveExecutor()
            .ExecuteCostAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TResult>(request, cancellationToken);
    }

    private GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> CreateRequest(
        CostQueryOperation operation
    ) => new(_scope.CaptureReadRequest(), _name, true, _source, _target, operation);
}
