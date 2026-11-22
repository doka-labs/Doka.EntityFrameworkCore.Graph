namespace Doka.EntityFrameworkCore.Graph;

[PublicAPI]
public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Selects the mapped exact nonnegative cost destination for this edge.</summary>
    /// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
    /// <param name="costs">The named cost role with its explicit sign contract.</param>
    /// <returns>A typed cost setter preserving this address and version preconditions.</returns>
    public GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost> WithCosts<TCost>(
        GraphCosts<TCost> costs
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(costs);
        ValidateOperand();

        return new GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost>(this, costs.Name, false);
    }

    /// <summary>Selects the mapped exact signed cost destination for this edge.</summary>
    /// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
    /// <param name="costs">The named cost role with its explicit sign contract.</param>
    /// <returns>A typed cost setter preserving this address and version preconditions.</returns>
    public GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost> WithCosts<TCost>(
        GraphSignedCosts<TCost> costs
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(costs);
        ValidateOperand();

        return new GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost>(this, costs.Name, true);
    }
}

/// <summary>Sets one exact mapped edge cost under the existing atomic data mutation boundary.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
/// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
[PublicAPI]
public sealed class GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    private readonly GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> _edge;
    private readonly string _name;
    private readonly bool _signed;

    internal GraphEdgeCostMutation(
        GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> edge,
        string name,
        bool signed
    )
    {
        _edge = edge;
        _name = name;
        _signed = signed;
    }

    /// <summary>Sets the exact value under Host transaction ownership without synchronizing entities.</summary>
    /// <param name="value">The explicit typed cost, preserving the selected role's sign contract.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged data receipt.</returns>
    public Task<GraphChangeReceipt> SetAsync(
        TCost value,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = new GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost>(
            _edge.CreateRemoveRequest(),
            _name,
            _signed,
            value);

        return _edge
            .Binding
            .ResolveExecutor()
            .ExecuteCostChangeAsync(request, cancellationToken);
    }

    /// <summary>Inspects the same addressed writable cost role consumed by SetAsync.</summary>
    /// <returns>Metadata prerequisites without reading the current value.</returns>
    public GraphSupport InspectSupport() => GraphQueryQualification.Combine(
        _edge.InspectReferenceOperand(),
        _edge.Binding.FindExecutor() is { } executor
            ? executor.QualifyCostChange<TGraphKey, TNodeKey, TEdgeKey, TCost>(_edge.Binding, _name, _signed)
            : new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("NativeCostMutationExecutorRequired")]));
}

internal sealed record GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost>(
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    string Name,
    bool Signed,
    TCost Value
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct;
