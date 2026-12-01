namespace Doka.Graph;

internal sealed partial class GraphDurationContributionCursor
{
    /// <summary>Advances the sweep until a contribution batch is full or the demand is completely covered.</summary>
    private void Sweep(
        int maximumContributions,
        ref GraphDurationContributionBatch? output,
        CancellationToken cancellationToken
    )
    {
        while (!_completed)
        {
            _execution.Checkpoint(cancellationToken);
            DropObsolete();
            var lower = NextRawLowerBound(cancellationToken);

            if (lower is { } nextRaw
                && nextRaw <= _sweep)
            {
                ConsumeRaw(cancellationToken);

                continue;
            }

            var selected = FindActive();

            if (selected < 0)
            {
                var next = NextStart(lower);

                if (next is null
                    || next >= _demand.EndExclusive)
                {
                    _sweep = _demand.EndExclusive;
                    _completed = true;

                    break;
                }

                _sweep = next.Value;

                continue;
            }

            var boundary = SweepBoundary(lower);

            ValidatePrefix(selected, boundary, cancellationToken);
            var row = _rows[selected];
            output ??= new GraphDurationContributionBatch(_execution, maximumContributions);
            output.Append(row.Domain.StartInclusive, row.Domain.EndExclusive, row.Function, row.OriginShift);
            _sweep = boundary;
            _completed = _sweep == _demand.EndExclusive;
            DropObsolete();

            if (output.Count == maximumContributions)
            {
                break;
            }
        }
    }

    /// <summary>Selects the earliest raw or retained start after the current sweep.</summary>
    private BigInteger? NextStart(
        BigInteger? lower
    )
    {
        var next = lower;

        // WHY: Scan stable retained-row slots in place while selecting the next sweep boundary.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _rows.Count; index++)
        {
            var start = _rows[index].Domain.StartInclusive;

            if (start is { } future
                && future > _sweep
                && (next is null || future < next))
            {
                next = future;
            }
        }

        return next;
    }

    /// <summary>Bounds the active row's slice by the next raw start and every retained endpoint.</summary>
    private BigInteger SweepBoundary(
        BigInteger? lower
    )
    {
        var boundary = new BigInteger(_demand.EndExclusive);

        if (lower is { } futureStart
            && futureStart < boundary)
        {
            boundary = futureStart;
        }

        // WHY: Read each retained-row slot directly to bound this sweep by either endpoint.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _rows.Count; index++)
        {
            var domain = _rows[index].Domain;

            if (domain.StartInclusive is { } start
                && start > _sweep
                && start < boundary)
            {
                boundary = start;
            }

            if (domain.EndExclusive is { } end
                && end > _sweep
                && end < boundary)
            {
                boundary = end;
            }
        }

        return boundary;
    }

    private int FindActive()
    {
        // WHY: Return the retained-row position used by the subsequent interval agreement check.
        for (var index = 0; index < _rows.Count; index++)
        {
            if (_rows[index]
                .Domain
                .Contains(_sweep))
            {
                return index;
            }
        }

        return -1;
    }

    private void ValidatePrefix(
        int selected,
        BigInteger boundary,
        CancellationToken cancellationToken
    )
    {
        var first = _rows[selected];

        // WHY: Keep agreement checks indexed, with cancellation observed before each retained row is read.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _rows.Count; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var row = _rows[index];

            if (!row.Domain.Contains(_sweep))
            {
                continue;
            }

            GraphDurationArithmetic.EvaluateTicks(
                row.Function,
                row.Function.ChangeTicks < 0
                    ? boundary - 1
                    : _sweep,
                row.OriginShift);

            _execution.Observations?.RecordWork(GraphObservationMetric.DurationRowsValidated);
            var equal = boundary - _sweep == 1
                ? GraphDurationArithmetic.EqualAt(in first, in row, _sweep)
                : GraphDurationArithmetic.Equivalent(in first, in row);

            _execution.Observations?.RecordWork(GraphObservationMetric.DurationAgreementChecks);

            if (!equal)
            {
                throw new GraphDurationException(GraphDurationFailureReason.ConflictingSections);
            }
        }
    }

    private void DropObsolete()
    {
        // WHY: Descending removal cannot skip an unchecked row when retained slots shift.
        for (var index = _rows.Count - 1; index >= 0; index--)
        {
            if (_rows[index].Domain.EndExclusive is { } end
                && end <= _sweep)
            {
                _rows.RemoveAt(index);
                _execution.Release(1, GraphRetainedRole.DurationWorkingRow);
                _execution.Observations?.RecordWork(GraphObservationMetric.DurationPrefixDrops);
            }
        }
    }

    private bool HasSurvivingDemand(
        BigInteger? start,
        GraphRecurrenceBounds bounds,
        CancellationToken cancellationToken
    )
    {
        var position = BigInteger.Max(start ?? _demand.StartInclusive, _demand.StartInclusive);
        var end = BigInteger.Min(bounds.AvailabilityEndUtc?.Ticks ?? _demand.EndExclusive, _demand.EndExclusive);

        // WHY: Read only the indexed cut prefix needed to move the demand position to its end.
        for (var index = 0; _cuts is not null && index < _cuts.Count && position < end; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var cut = _cuts.GetCut(index);

            if (cut.EndExclusive is { } cutEnd
                && cutEnd <= position)
            {
                continue;
            }

            if (cut.StartInclusive is { } cutStart
                && cutStart > position)
            {
                return true;
            }

            if (cut.EndExclusive is null)
            {
                return false;
            }

            position = BigInteger.Max(position, cut.EndExclusive.Value);
        }

        return position < end;
    }
}
