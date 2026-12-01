namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    /// <summary>Forwards canonical identity/read semantics and records actual OUTER adjacency calls only.</summary>
    internal sealed class RecordingSource : IGraphJourneyReadSource<string, string, int>
    {
        private readonly Recorder _recorder;

        internal RecordingSource(
            GraphJourneyReadSourceFixture<string> inner,
            Recorder recorder
        )
        {
            Inner = inner;
            _recorder = recorder;
        }

        internal GraphJourneyReadSourceFixture<string> Inner { get; }
        public GraphReference<string> Graph => Inner.Graph;
        public GraphRules Rules => Inner.Rules;
        public IEqualityComparer<string> NodeComparer => Inner.NodeComparer;
        public IEqualityComparer<int> EdgeComparer => Inner.EdgeComparer;
        public bool IsTimeTranslationInvariant => Inner.IsTimeTranslationInvariant;

        public ValueTask<GraphNodeInspection<string>> InspectNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => Inner.InspectNodeAsync(key, execution, cancellationToken);

        public ValueTask<IGraphEdgeCursor<string, int>> OpenEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => Inner.OpenEdgesAsync(canonicalNode, direction, execution, cancellationToken);

        public ValueTask<GraphJourneyNodeFacts<string>> InspectJourneyNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => Inner.InspectJourneyNodeAsync(key, execution, cancellationToken);

        public async ValueTask<IGraphJourneyEdgeCursor<string, int>> OpenJourneyEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            var source = new Address(SourceKind.Edges, canonicalNode, 0);
            long cursor = 0;
            var call = _recorder.Begin(source, CallStage.Open, null, direction, 0, ref cursor);

            try
            {
                var inner = await Inner.OpenJourneyEdgesAsync(canonicalNode, direction, execution, cancellationToken);
                _recorder.Finish(call, source, CallStage.Open, CallStatus.Success);

                return new RecordingEdges(inner, _recorder, source, cursor, direction);
            }
            catch
            {
                _recorder.Finish(call, source, CallStage.Open, CallStatus.Failure);

                throw;
            }
        }
    }
}
