namespace Doka.Graph;

/// <summary>Applies explicit gap and fold choices to the actual UTC clock-map inverse.</summary>
internal sealed class CalendarClockResolver : IDisposable
{
    private readonly GraphExecutionScope _execution;
    private readonly CalendarClockMap _map;
    private bool _disposed;

    /// <summary>Creates an operation-local resolver without copying immutable zone metadata.</summary>
    internal CalendarClockResolver(
        CalendarZoneSnapshot snapshot,
        GraphExecutionScope execution
    )
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(execution);
        _execution = execution;
        _map = new CalendarClockMap(snapshot, execution);
    }

    /// <summary>Ends this operation-local resolver; per-gap partition owners are already released.</summary>
    public void Dispose() => _disposed = true;

    /// <summary>Resolves an unspecified local boundary and transfers its accounted candidate owner.</summary>
    internal CalendarClockCandidates Resolve(
        DateTime local,
        GraphClockResolution resolution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(resolution);
        _execution.Checkpoint(cancellationToken);

        if (local.Kind is not DateTimeKind.Unspecified)
        {
            throw new ArgumentException("A local clock boundary must have Unspecified kind.", nameof(local));
        }

        resolution.Validate();
        var candidates = _map.Invert(local.Ticks, cancellationToken);

        try
        {
            if (candidates.Count is 0)
            {
                // WHY: Proving a real gap precedes every policy, including omission. Missing UTC
                // axis coverage must not silently turn a range failure into an omitted occurrence.
                var gap = _map.FindGap(local.Ticks, cancellationToken);

                if (resolution.Gap is GraphClockGap.SkipOccurrence)
                {
                    return candidates;
                }

                if (resolution.Gap is GraphClockGap.Error)
                {
                    throw new GraphRecurrenceException(
                        GraphRecurrenceFailureReason.NonexistentLocalTime,
                        "The local clock boundary lies in a real UTC clock-map gap.",
                        nameof(local));
                }

                var replacement = resolution.Gap is GraphClockGap.FirstValidAfter
                    ? gap.End
                    : local.Ticks + gap.End - gap.Start;

                if (replacement < 0
                    || replacement >= GraphTickRange.MaximumExclusive)
                {
                    throw ReplacementFailure();
                }

                candidates = _map.Invert((long)replacement, cancellationToken);

                if (candidates.Count is 0)
                {
                    // WHY: ShiftForward is one literal shift, never recursive policy application.
                    throw ReplacementFailure();
                }
            }

            if (candidates.Count is 2)
            {
                switch (resolution.Fold)
                {
                    case GraphClockFold.Earlier:
                        candidates.Select(later: false);
                        break;
                    case GraphClockFold.Later:
                        candidates.Select(later: true);
                        break;
                    case GraphClockFold.Both:
                        // WHY: Preserve both UTC candidates in their existing order.
                        break;
                    case GraphClockFold.Error:
                        throw new GraphRecurrenceException(
                            GraphRecurrenceFailureReason.AmbiguousLocalTime,
                            "The local clock boundary has two real UTC inverses.",
                            nameof(local));
                    case GraphClockFold.Unspecified:
                    default:
                        // WHY: Resolution validated the policy before computing candidates.
                        throw new UnreachableException("The clock-fold policy was validated before resolution.");
                }
            }

            return candidates;
        }
        catch (Exception failure)
        {
            GraphReadCleanup.Throw(candidates.Release(failure));

            throw;
        }
    }

    private static GraphRecurrenceException ReplacementFailure() => new(
        GraphRecurrenceFailureReason.ClockRange,
        "The one literal gap replacement has no representable UTC inverse.",
        "local");
}
