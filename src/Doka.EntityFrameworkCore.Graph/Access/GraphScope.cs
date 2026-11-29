namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one graph instance within a qualified definition and the current host context rental.</summary>
/// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural simple-edge key or independent multigraph edge-key type.</typeparam>
/// <remarks>
/// Creating a scope performs no graph-data IO. The scope borrows its host context and supports
/// no overlapping context operations. A copied reference value does not retain the context.
/// Traversal predicates must describe a stable admissible relation throughout each execution,
/// including their captured values, contextual getters and database functions. Separate executions
/// use current values; retaining an expression does not snapshot its dependencies.
/// </remarks>
[PublicAPI]
public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly DateTime? _asOfUtc;
    private readonly IReadOnlyList<GraphTraversalDataPredicate> _edgeDataPredicates = [];
    private readonly IReadOnlyList<LambdaExpression> _edgePredicates = [];
    private readonly bool _explicitStructural;
    private readonly GraphReferenceBinding<TGraphKey> _identity;
    private readonly IReadOnlyList<GraphTraversalDataPredicate> _nodeDataPredicates = [];
    private readonly IReadOnlyList<LambdaExpression> _nodePredicates = [];
    private readonly GraphQueryOptions? _options;

    internal GraphScope(
        GraphBinding binding,
        TGraphKey key
    )
    {
        Binding = binding;
        _identity = new GraphReferenceBinding<TGraphKey>(
            binding.ReferenceDomain,
            key,
            binding.ReferenceProvider.GetGraphReferenceComparison<TGraphKey>(binding.Descriptor));
    }

    /// <summary>Copies an immutable request description while retaining the original borrowed context rental.</summary>
    private GraphScope(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> source,
        bool? explicitStructural = null,
        GraphQueryOptions? options = null,
        IReadOnlyList<LambdaExpression>? nodePredicates = null,
        IReadOnlyList<LambdaExpression>? edgePredicates = null,
        IReadOnlyList<GraphTraversalDataPredicate>? nodeDataPredicates = null,
        IReadOnlyList<GraphTraversalDataPredicate>? edgeDataPredicates = null,
        DateTime? asOfUtc = null,
        bool replaceView = false
    )
    {
        Binding = source.Binding;
        _identity = source._identity;
        _explicitStructural = explicitStructural ?? source._explicitStructural;
        _asOfUtc = replaceView
            ? asOfUtc
            : source._asOfUtc;

        _options = options ?? source._options;
        _nodePredicates = nodePredicates ?? source._nodePredicates;
        _edgePredicates = edgePredicates ?? source._edgePredicates;
        _nodeDataPredicates = nodeDataPredicates ?? source._nodeDataPredicates;
        _edgeDataPredicates = edgeDataPredicates ?? source._edgeDataPredicates;
    }

    internal GraphBinding Binding { get; }

    /// <summary>Gets the complete reference after checking the original rental and configured store address.</summary>
    /// <remarks>The returned value is a pure identity value and performs no existence check or data IO.</remarks>
    /// <exception cref="GraphException">
    /// The original context rental has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    /// <exception cref="InvalidOperationException">The host's configured store address has changed.</exception>
    /// <exception cref="GraphQueryException">The current route has no qualified reference-address profile.</exception>
    public GraphReference<TGraphKey> Reference
    {
        get
        {
            Binding.ValidateReferenceAddress();

            return _identity.Reference;
        }
    }

    internal GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> CaptureReadRequest(
        GraphTraversalDirection direction = GraphTraversalDirection.Forward
    )
    {
        Binding.Validate();

        return new GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey>(
            new GraphExecutionBinding<TGraphKey>(Binding, _identity.Reference, _options),
            _explicitStructural,
            _nodePredicates,
            _edgePredicates,
            _nodeDataPredicates,
            _edgeDataPredicates,
            direction,
            _asOfUtc);
    }
}
