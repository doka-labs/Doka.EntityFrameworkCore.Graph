namespace Doka.Graph;

/// <summary>Adapts an immutable ordinary absolute profile to the actual raw contribution protocol.</summary>
internal sealed class GraphDurationProfileSource : IGraphDurationContributionSource
{
    private readonly GraphDurationProfile _profile;

    internal GraphDurationProfileSource(
        GraphDurationProfile profile
    )
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profile = profile;
    }

    public ValueTask<IGraphDurationContributionCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphDurationContributionCursor>(new Cursor(_profile, demand, execution));
    }

    private sealed class Cursor : IGraphDurationContributionCursor, IDisposable
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly GraphDurationProfile _profile;
        private bool _disposed;
        private int _position;

        internal Cursor(
            GraphDurationProfile profile,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _profile = profile;
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        public void Dispose() => _disposed = true;

        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public ValueTask<GraphDurationContributionBatch?> ReadAsync(
            int maximumContributions,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumContributions);
            GraphDurationContributionBatch? output = null;
            var before = Coverage;

            try
            {
                _execution.Checkpoint(cancellationToken);

                if (Coverage.IsComplete)
                {
                    return ValueTask.FromResult<GraphDurationContributionBatch?>(null);
                }

                while (_position < _profile.Count)
                {
                    _execution.Checkpoint(cancellationToken);
                    ref readonly var section = ref _profile.PreparedSections[_position++];
                    _execution.Observations?.RecordWork(GraphObservationMetric.PreparedSectionsScanned);

                    if (section.Range.EndExclusive <= _demand.StartInclusive)
                    {
                        continue;
                    }

                    if (section.Range.StartInclusive >= _demand.EndExclusive
                        || _demand.IsEmpty)
                    {
                        Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true);

                        return ValueTask.FromResult(output);
                    }

                    var window = section.Window;
                    output ??= new GraphDurationContributionBatch(_execution, maximumContributions);
                    output.Append(window.Start?.Ticks, window.End?.Ticks, section.Function, BigInteger.Zero);

                    var proven = Math.Min(section.Range.EndExclusive, _demand.EndExclusive);
                    Coverage = new GraphJourneyTemporalCoverage(
                        _demand,
                        proven,
                        proven == _demand.EndExclusive,
                        _position == _profile.Count);

                    if (output.Count == maximumContributions
                        || Coverage.IsComplete)
                    {
                        return ValueTask.FromResult<GraphDurationContributionBatch?>(output);
                    }
                }

                Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, true);

                return ValueTask.FromResult(output);
            }
            catch (Exception primary)
            {
                Coverage = before;
                _disposed = true;
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(output, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }
    }
}
