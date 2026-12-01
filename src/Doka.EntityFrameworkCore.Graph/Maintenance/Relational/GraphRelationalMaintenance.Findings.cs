namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalMaintenance
{
    private sealed class Findings<TGraphKey, TNodeKey, TEdgeKey> : IDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly Dictionary<GraphValidationCode, long> _counts;
        private readonly GraphExecutionScope _execution;
        private readonly GraphReference<TGraphKey> _graph;
        private readonly int _maximum;

        private readonly List<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> _sample;
        private long _total;

        public Findings(
            GraphReference<TGraphKey> graph,
            int maximum,
            GraphExecutionScope execution
        )
        {
            _graph = graph;
            _maximum = maximum;
            _execution = execution;
            _sample = [];
            _counts = [];
        }

        public void Dispose()
        {
            _execution.Release(_sample.Count);
            _sample.Clear();
        }

        internal void Add(
            GraphValidationCode code,
            string message
        )
        {
            _total = checked(_total + 1);
            _counts[code] = _counts.GetValueOrDefault(code) + 1;

            if (_sample.Count >= _maximum)
            {
                return;
            }

            _execution.Retain(1);

            try
            {
                _sample.Add(
                    new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                        code,
                        new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(_graph),
                        message));
            }
            catch
            {
                _execution.Release(1);

                throw;
            }
        }

        internal GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey> Report(
            GraphValidationAreas requested,
            GraphValidationAreas validated
        ) => new(
            _graph,
            requested,
            validated,
            s_observation,
            _sample,
            _counts
                .Select(pair => new GraphValidationIssueCount(pair.Key, GraphCount.Exact(pair.Value)))
                .ToArray(),
            _total);
    }
}
