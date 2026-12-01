namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Projects explicit feature roles from the actual initialized structural read session.</summary>
internal sealed partial class GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphFeatureReadSource<TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private readonly GraphRelationalReadSession _session;
    private readonly GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;

    internal GraphRelationalFeatureReadSource(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphRelationalReadSession session
    )
    {
        _request = request;
        _source = source;
        _session = session;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);

    private static GraphQueryException Changed() => new(
        GraphQueryFailureReason.SessionChanged,
        "The bounded feature relation lost its actual complete native page correspondence.");

    private sealed class CandidateReservation : IDisposable
    {
        private readonly int _count;
        private readonly GraphExecutionScope _execution;
        private bool _transferred;

        internal CandidateReservation(
            GraphExecutionScope execution,
            int count
        )
        {
            execution.Retain(count);
            _execution = execution;
            _count = count;
        }

        public void Dispose()
        {
            if (!_transferred)
            {
                _execution.Release(_count);
            }
        }

        internal void Transfer() => _transferred = true;
    }
}
