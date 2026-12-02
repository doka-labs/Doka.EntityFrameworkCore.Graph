namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Supplies two bound populations without changing the actual A fixture implementation.</summary>
    private sealed class ScopedSource
        : IGraphJourneyReadSource<string, string, int>
    {
        private readonly GraphJourneyReadSourceFixture<string> _inner;

        public ScopedSource(
            string graphKey,
            GraphJourneyReadSourceFixture<string> inner
        )
        {
            _inner = inner;
            Graph = new GraphReference<string>(graphKey);
        }

        /// <inheritdoc />
        public GraphReference<string> Graph { get; }

        /// <inheritdoc />
        public GraphRules Rules => _inner.Rules;

        /// <inheritdoc />
        public IEqualityComparer<string> NodeComparer => _inner.NodeComparer;

        /// <inheritdoc />
        public IEqualityComparer<int> EdgeComparer => _inner.EdgeComparer;

        /// <inheritdoc />
        public bool IsTimeTranslationInvariant => _inner.IsTimeTranslationInvariant;

        /// <inheritdoc />
        public ValueTask<GraphNodeInspection<string>> InspectNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.InspectNodeAsync(key, execution, cancellationToken);

        /// <inheritdoc />
        public ValueTask<IGraphEdgeCursor<string, int>> OpenEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.OpenEdgesAsync(canonicalNode, direction, execution, cancellationToken);

        /// <inheritdoc />
        public ValueTask<GraphJourneyNodeFacts<string>> InspectJourneyNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.InspectJourneyNodeAsync(key, execution, cancellationToken);

        /// <inheritdoc />
        public ValueTask<IGraphJourneyEdgeCursor<string, int>> OpenJourneyEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.OpenJourneyEdgesAsync(canonicalNode, direction, execution, cancellationToken);
    }
}
