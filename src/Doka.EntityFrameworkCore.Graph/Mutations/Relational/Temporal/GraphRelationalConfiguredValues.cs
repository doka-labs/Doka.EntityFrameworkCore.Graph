namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Reads protected selected feature values and delegates their meaning to shared Core authorities.</summary>
internal sealed partial class GraphRelationalConfiguredValues : IDisposable
{
    private readonly List<GraphRetainedValueBuffer<GraphTimeWindow>> _exceptions = [];
    private readonly GraphRelationalMutationRow _owner;
    private readonly GraphTimePolicy _policy;
    private readonly GraphRetainedValueBuffer<GraphRelationalFeatureDecoding.PreparedRecurrence> _recurrences;
    private readonly GraphRelationalMutationStore _store;
    private readonly GraphRetainedValueBuffer<GraphTimeWindow> _windows;
    private bool _disposed;
    private Dictionary<string, CalendarZoneCapture>? _zones;

    private GraphRelationalConfiguredValues(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner
    )
    {
        _store = store;
        _owner = owner;
        _policy = store.Binding.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks;
        _windows = new GraphRetainedValueBuffer<GraphTimeWindow>(store.Execution, 4);

        try
        {
            _recurrences = new GraphRetainedValueBuffer<GraphRelationalFeatureDecoding.PreparedRecurrence>(
                store.Execution,
                2);
        }
        catch
        {
            _windows.Dispose();

            throw;
        }
    }

    private GraphWindowSet Windows => GraphWindowSet.Create(_windows.Span, _policy);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;
        _windows.Dispose();
        _recurrences.Dispose();

        // WHY: Release exception captures by index while threading the first cleanup failure through every release.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _exceptions.Count; index++)
        {
            failure = GraphReadCleanup.Capture(_exceptions[index], failure);
        }

        _exceptions.Clear();

        if (_zones is { } zones)
        {
            _zones = null;

            // WHY: Release each retained zone while threading the cleanup failure before clearing the owner dictionary.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var zone in zones.Values)
            {
                failure = zone.Release(failure);
            }

            _store.Execution.Release(zones.Count);
            zones.Clear();
        }

        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Identifies selected effective value groups without treating write-only metadata as data.</summary>
    internal static bool HasValues(
        GraphSourceDescriptor source
    ) => source.Roles.Any(role => role.Kind is
        GraphRoleKind.CostRead
        or GraphRoleKind.DurationConstant
        or GraphRoleKind.DurationRead
        or GraphRoleKind.MinimumTransfer
        or GraphRoleKind.MaximumWait
        or GraphRoleKind.JourneyAvailabilityRule
        or GraphRoleKind.ValidityStart
        or GraphRoleKind.ValidityEnd
        or GraphRoleKind.ValidityPresence
        or GraphRoleKind.RecurrenceRead
        or GraphRoleKind.DurationStart
        or GraphRoleKind.DurationEnd
        or GraphRoleKind.DurationKind
        or GraphRoleKind.DurationBase
        or GraphRoleKind.DurationOrigin
        or GraphRoleKind.DurationChange
        or GraphRoleKind.DurationElapsed);

    internal static async ValueTask<GraphRelationalConfiguredValues> ReadAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        CancellationToken cancellationToken
    )
    {
        var result = new GraphRelationalConfiguredValues(store, owner);

        try
        {
            await result
                .ReadAvailabilityAsync(cancellationToken)
                .ConfigureAwait(false);

            return result;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(result, primary));

            throw;
        }
    }

    private static bool IsStoredTimeFailure(
        GraphTimeException error
    ) => error.Reason is GraphTimeFailureReason.EmptyWindow
        or GraphTimeFailureReason.ReversedWindow
        or GraphTimeFailureReason.CollapsedWindow
        or GraphTimeFailureReason.PrecisionLoss;

    private static bool IsRuleDataFailure(
        GraphRecurrenceException error
    ) => error.Reason is
        GraphRecurrenceFailureReason.InvalidPeriod
        or GraphRecurrenceFailureReason.InvalidOccurrenceCount
        or GraphRecurrenceFailureReason.UnsupportedRule
        or GraphRecurrenceFailureReason.InvalidCalendarPattern
        or GraphRecurrenceFailureReason.InvalidClockPolicy
        or GraphRecurrenceFailureReason.InvalidCalendarWindow;
}
