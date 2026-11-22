namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes exact or explicitly exploratory reachability for one required typed node pair.</summary>
[PublicAPI]
public sealed class GraphReachabilityQuery
{
    private readonly Operation _operation;

    internal GraphReachabilityQuery(
        Operation operation
    )
    {
        _operation = operation;
    }

    /// <summary>Executes an exact proof after rechecking current host and native prerequisites.</summary>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>The proved reachability value; a required missing endpoint is a reference failure.</returns>
    public Task<bool> ExecuteAsync(
        CancellationToken cancellationToken
    ) => _operation.ExecuteAsync(cancellationToken);

    /// <summary>Executes exploration whose undecided budget stop is distinct from proved false.</summary>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>The existing core exploration result with its explicit proof and stop state.</returns>
    public Task<GraphReachabilityExploration> ExploreAsync(
        CancellationToken cancellationToken
    ) => _operation.ExploreAsync(cancellationToken);

    /// <summary>Inspects the complete requested combination without opening a connection or probing rows.</summary>
    /// <param name="exploratory">Whether to inspect the explicitly exploratory terminal.</param>
    /// <returns>Metadata qualification and remaining machine-readable prerequisites.</returns>
    public GraphSupport InspectSupport(
        bool exploratory = false
    ) => _operation.InspectSupport(exploratory);

    /// <summary>Retains closed typed operands behind the accepted non-generic public query shape.</summary>
    internal abstract class Operation
    {
        internal abstract Task<bool> ExecuteAsync(
            CancellationToken cancellationToken
        );

        internal abstract Task<GraphReachabilityExploration> ExploreAsync(
            CancellationToken cancellationToken
        );

        internal abstract GraphSupport InspectSupport(
            bool exploratory
        );
    }

    internal sealed class TypedOperation<TGraphKey, TNodeKey, TEdgeKey> : Operation
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphScope<TGraphKey, TNodeKey, TEdgeKey> _scope;
        private readonly TNodeKey _source;
        private readonly TNodeKey _target;

        internal TypedOperation(
            GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
            TNodeKey source,
            TNodeKey target
        )
        {
            _scope = scope;
            _source = source;
            _target = target;
        }

        internal override Task<bool> ExecuteAsync(
            CancellationToken cancellationToken
        )
        {
            var request = _scope.CreateRequest(GraphStructuralOperation.Reachability, _source, _target, false);

            return request
                .Binding
                .ResolveExecutor()
                .ReachabilityAsync(request, cancellationToken);
        }

        internal override Task<GraphReachabilityExploration> ExploreAsync(
            CancellationToken cancellationToken
        )
        {
            var request = _scope.CreateRequest(GraphStructuralOperation.Reachability, _source, _target, true);

            return request
                .Binding
                .ResolveExecutor()
                .ExploreReachabilityAsync(request, cancellationToken);
        }

        internal override GraphSupport InspectSupport(
            bool exploratory
        )
        {
            var request = _scope.CreateRequest(GraphStructuralOperation.Reachability, _source, _target, exploratory);

            return request
                .Binding
                .ResolveExecutor()
                .Qualify(request);
        }
    }
}
