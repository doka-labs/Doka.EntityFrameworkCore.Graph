namespace Doka.Graph.Tests;

/// <summary>Supplies fixed raw contributions without normalizing phase or replacing the duration owner.</summary>
internal sealed class JourneyLiteralDurations : IGraphDurationContributionSource
{
    private readonly GraphDurationContribution[] _contributions;

    internal JourneyLiteralDurations(
        ReadOnlySpan<GraphDurationContribution> contributions
    )
    {
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _contributions = contributions.ToArray();
    }

    internal int OpenCalls { get; private set; }

    internal int LiveCursors { get; private set; }

    public ValueTask<IGraphDurationContributionCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        OpenCalls++;
        LiveCursors++;

        return ValueTask.FromResult<IGraphDurationContributionCursor>(new Cursor(this, demand, execution));
    }

    private sealed class Cursor : IGraphDurationContributionCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly JourneyLiteralDurations _owner;
        private bool _disposed;
        private bool _omittedFuture;
        private int _position;

        internal Cursor(
            JourneyLiteralDurations owner,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public ValueTask<GraphDurationContributionBatch?> ReadAsync(
            int maximumContributions,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumContributions);
            _execution.Checkpoint(cancellationToken);
            GraphDurationContributionBatch? batch = null;

            try
            {
                while (_position < _owner._contributions.Length)
                {
                    _execution.Checkpoint(cancellationToken);
                    var contribution = _owner._contributions[_position++];

                    if (!contribution.Domain.Overlaps(_demand))
                    {
                        _omittedFuture |= contribution.Domain.EndExclusive is not { } end
                            || end > _demand.EndExclusive;

                        continue;
                    }

                    batch ??= new GraphDurationContributionBatch(_execution, maximumContributions);
                    batch.Append(
                        contribution.Domain.StartInclusive,
                        contribution.Domain.EndExclusive,
                        contribution.Function,
                        contribution.OriginShift);

                    if (batch.Count == maximumContributions)
                    {
                        break;
                    }
                }

                if (_position == _owner._contributions.Length)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, !_omittedFuture);
                }

                return ValueTask.FromResult(batch);
            }
            catch
            {
                batch?.Dispose();

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.LiveCursors--;
            }

            return ValueTask.CompletedTask;
        }
    }
}
