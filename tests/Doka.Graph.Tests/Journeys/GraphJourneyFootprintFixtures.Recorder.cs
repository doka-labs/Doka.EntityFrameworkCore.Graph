namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    /// <summary>Records at most32768 call tuples per execution; overflow invalidates only reporting.</summary>
    /// <remarks>Single-consumer; capture after completion or while the explicit gate holds the query.</remarks>
    internal sealed class Recorder
    {
        internal const int MaximumCalls = 32768;
        internal const int FixedCounterLongCells = (int)SourceKind.Count * 9;
        private readonly List<Call> _calls = [];
        private readonly long[] _counts = new long[FixedCounterLongCells];
        private long _captureEntries;
        private long _completions;
        private long _dropped;
        private long _nextCursor;
        private bool _valid = true;

        internal int Begin(
            Address source,
            CallStage stage,
            GraphTickRange? demand,
            GraphTraversalDirection? direction,
            int requestedMaximum,
            ref long cursor
        )
        {
            var offset = (int)source.Kind * 9;

            if (stage is CallStage.Open)
            {
                Add(ref _nextCursor, 1);
                cursor = _nextCursor;
                Add(ref _counts[offset], 1);
            }
            else
            {
                Add(
                    ref _counts[offset
                        + (stage is CallStage.Read
                            ? 1
                            : 4)],
                    1);
            }

            if (_calls.Count == MaximumCalls)
            {
                _valid = false;
                Add(ref _dropped, 1);

                return -1;
            }

            var index = _calls.Count;
            _calls.Add(
                new Call(
                    source,
                    cursor,
                    stage,
                    demand,
                    direction,
                    requestedMaximum,
                    0,
                    0,
                    CallStatus.Pending));

            return index;
        }

        internal void Delegating(
            int index,
            int maximum
        )
        {
            if (index >= 0)
            {
                _calls[index] = _calls[index] with { DelegatedMaximum = maximum };
            }
        }

        internal void Finish(
            int index,
            Address source,
            CallStage stage,
            CallStatus status,
            int rows = 0
        )
        {
            Add(ref _completions, 1);
            var offset = (int)source.Kind * 9;

            if (stage is CallStage.Open
                && status is CallStatus.Success)
            {
                Add(ref _counts[offset + 5], 1);
            }
            else if (stage is CallStage.Read)
            {
                Add(ref _counts[offset + 3], rows);

                if (status is CallStatus.Eof)
                {
                    Add(ref _counts[offset + 2], 1);
                }
            }
            else if (stage is CallStage.Cleanup)
            {
                if (_counts[offset + 5] == 0)
                {
                    _valid = false;
                }
                else
                {
                    _counts[offset + 5]--;
                }
            }

            if (status is CallStatus.Failure)
            {
                Add(
                    ref _counts[offset
                        + stage switch
                        {
                            CallStage.Open => 6,
                            CallStage.Read => 7,
                            _ => 8,
                        }],
                    1);
            }

            if (index >= 0)
            {
                _calls[index] = _calls[index] with
                {
                    Status = status,
                    ReturnedRows = rows,
                };
            }
        }

        internal RecorderReport Capture()
        {
            var sources = new SourceCounts[(int)SourceKind.Count];

            for (var index = 0; index < sources.Length; index++)
            {
                var offset = index * 9;
                sources[index] = new SourceCounts(
                    (SourceKind)index,
                    _counts[offset],
                    _counts[offset + 1],
                    _counts[offset + 2],
                    _counts[offset + 3],
                    _counts[offset + 4],
                    _counts[offset + 5],
                    _counts[offset + 6],
                    _counts[offset + 7],
                    _counts[offset + 8]);
            }

            Add(ref _captureEntries, _calls.Count + sources.Length);

            return new RecorderReport(
                _valid,
                _dropped,

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                _calls.ToArray(),
                sources,
                _calls.Capacity,
                _completions,
                _captureEntries,
                Summarize());
        }

        private DemandSummary Summarize()
        {
            var groups = new Dictionary<Address, List<GraphTickRange>>();
            var temporal = 0;

            // WHY: Scan the indexed recorder calls in order while updating the source-specific demand ledger.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _calls.Count; index++)
            {
                var call = _calls[index];

                if (call.Stage is not CallStage.Open
                    || call.Demand is not { } demand)
                {
                    continue;
                }

                if (!groups.TryGetValue(call.Source, out var ranges))
                {
                    ranges = [];
                    groups.Add(call.Source, ranges);
                }

                ranges.Add(demand);
                temporal++;
            }

            long repeated = 0;
            long overlaps = 0;
            var peakCapacity = 0;

            foreach (var ranges in groups.Values)
            {
                ranges.Sort(static (left, right) => left.StartInclusive != right.StartInclusive
                    ? left.StartInclusive.CompareTo(right.StartInclusive)
                    : left.EndExclusive.CompareTo(right.EndExclusive));

                var seen = new HashSet<GraphTickRange>();
                var ends = new PriorityQueue<long, long>();

                // WHY: Process the sorted indexed demands while maintaining duplicate and active-end state.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < ranges.Count; index++)
                {
                    var range = ranges[index];

                    if (!seen.Add(range))
                    {
                        repeated++;
                    }

                    if (range.StartInclusive == range.EndExclusive)
                    {
                        continue;
                    }

                    while (ends.TryPeek(out var end, out _)
                        && end <= range.StartInclusive)
                    {
                        ends.Dequeue();
                    }

                    overlaps += ends.Count;
                    ends.Enqueue(range.EndExclusive, range.EndExclusive);
                    peakCapacity = Math.Max(peakCapacity, ends.Capacity);
                }
            }

            return new DemandSummary(repeated, overlaps, _calls.Count, temporal, groups.Count, peakCapacity);
        }

        private void Add(
            ref long count,
            long increase
        )
        {
            if (increase < 0
                || increase > long.MaxValue - count)
            {
                _valid = false;
            }
            else
            {
                count += increase;
            }
        }
    }
}
