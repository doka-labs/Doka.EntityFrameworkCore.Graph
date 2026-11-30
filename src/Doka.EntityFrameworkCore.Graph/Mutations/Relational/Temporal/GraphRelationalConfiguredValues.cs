namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads protected selected feature values and delegates their meaning to shared Core authorities.</summary>
internal sealed class GraphRelationalConfiguredValues : IDisposable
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

    /// <summary>Uses the same protected-value validation for direct mutations and coordinated Host saves.</summary>
    internal static async ValueTask ValidateOwnerAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        CancellationToken cancellationToken
    )
    {
        if (owner.Source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge))
        {
            // WHY: A child row can be temporarily incomplete while its atomic owner plan is applied.
            // Validate the complete configured value group once after every child effect finishes.
            return;
        }

        if (!HasValues(owner.Source)
            && store.Binding.Descriptor.Sources.All(source => source.OwnerPath != owner.Source.Path))
        {
            return;
        }

        var roles = owner
            .Source
            .Roles
            .Where(GraphConfiguredScalarValues.IsScalar)
            .ToArray();

        using var values = await GraphTemporalRoleValues
            .ReadAsync(store, owner, roles, cancellationToken)
            .ConfigureAwait(false);

        for (var index = 0; index < roles.Length; index++)
        {
            if (roles[index].Kind is GraphRoleKind.ValidityStart
                or GraphRoleKind.ValidityEnd
                or GraphRoleKind.ValidityPresence)
            {
                continue;
            }

            store.Execution.Checkpoint(cancellationToken);
            store.Execution.AcquireTransition();

            try
            {
                GraphConfiguredScalarValues.Validate(roles[index], values.Values[index]);
            }
            catch (GraphCostContractException)
            {
                throw GraphRelationalMutationRows.Invariant("A selected effective cost violates its value contract.");
            }
            catch (GraphDurationException)
            {
                throw GraphRelationalMutationRows.Invariant("A selected duration violates its scalar contract.");
            }
            catch (ArgumentOutOfRangeException error) when (error.ParamName == "value"
                && roles[index].Kind is GraphRoleKind.MinimumTransfer
                    or GraphRoleKind.MaximumWait
                    or GraphRoleKind.JourneyAvailabilityRule)
            {
                throw GraphRelationalMutationRows.Invariant("A selected journey value violates its scalar contract.");
            }
        }

        try
        {
            using var snapshot = await ReadAsync(store, owner, cancellationToken)
                .ConfigureAwait(false);

            await snapshot
                .ValidateProfilesAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GraphTimeException error) when (IsStoredTimeFailure(error))
        {
            throw GraphRelationalMutationRows.Invariant("A selected present window violates its stored time contract.");
        }
        catch (GraphRecurrenceException error) when (IsRuleDataFailure(error))
        {
            throw GraphRelationalMutationRows.Invariant("A selected recurrence violates its declared rule contract.");
        }
        catch (GraphDurationException)
        {
            throw GraphRelationalMutationRows.Invariant("A selected complete duration profile violates its contract.");
        }
    }

    internal ValueTask<bool> RelatesAsync(
        GraphWindowSet input,
        bool covers,
        CancellationToken cancellationToken
    ) => GraphTemporalCoverage.RelatesAsync(
        Windows,
        _recurrences,
        input,
        covers,
        _store.Execution,
        cancellationToken);

    private async ValueTask ReadAvailabilityAsync(
        CancellationToken cancellationToken
    )
    {
        var source = _owner.Source;
        var start = source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityStart);
        var end = source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityEnd);
        var presence = source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityPresence);

        if (start is null)
        {
            if (presence is null
                || (presence.Flags & GraphRoleFlags.Multiple) == 0)
            {
                _windows.Add(new GraphTimeWindow(null, null));
            }
        }
        else
        {
            var roles = presence is null
                ? new[] { start, end! }
                : [start, end!, presence];

            using var values = await GraphTemporalRoleValues
                .ReadAsync(_store, _owner, roles, cancellationToken)
                .ConfigureAwait(false);

            if (presence is null
                || values.Values[2] is not false)
            {
                _store.Execution.AcquireTransition();
                _windows.Add(
                    _policy.NormalizeWindow(
                        GraphRelationalFeatureDecoding.DecodeWindow(
                            values.Values[0],
                            values.Values[1])));
            }
        }

        foreach (var child in Children(source))
        {
            // WHY: Only these two child families contribute availability; keep their actions directly visible.
            // ReSharper disable once ConvertIfStatementToSwitchStatement
            if (child.Kind is GraphSourceKind.Window)
            {
                await ReadWindowsAsync(child, _owner, _windows, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (child.Kind is GraphSourceKind.Recurrence)
            {
                await ReadRecurrencesAsync(child, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async ValueTask ReadWindowsAsync(
        GraphSourceDescriptor source,
        GraphRelationalMutationRow owner,
        GraphRetainedValueBuffer<GraphTimeWindow> windows,
        CancellationToken cancellationToken
    )
    {
        var roles = source
            .Roles
            .Where(role => role.Kind is GraphRoleKind.ValidityStart or GraphRoleKind.ValidityEnd)
            .ToArray();

        await foreach (var row in GraphTemporalRows
            .ReadOwnedAsync(_store, source, owner, cancellationToken)

            // WHY: ReadOwnedAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (row)
            using (var values = await GraphTemporalRoleValues
                .ReadAsync(_store, row, roles, cancellationToken)
                .ConfigureAwait(false))
            {
                _store.Execution.Checkpoint(cancellationToken);
                _store.Execution.AcquireTransition();
                windows.Add(
                    _policy.NormalizeWindow(
                        GraphRelationalFeatureDecoding.DecodeWindow(
                            values.Values[GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityStart)],
                            values.Values[GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityEnd)])));
            }
        }
    }

    private async ValueTask ReadRecurrencesAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        var read = source.Roles.Single(role => role.Kind is GraphRoleKind.RecurrenceRead);

        await foreach (var row in GraphTemporalRows
            .ReadOwnedAsync(_store, source, _owner, cancellationToken)

            // WHY: ReadOwnedAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (row)
            using (var values = await GraphTemporalRoleValues
                .ReadAsync(
                    _store,
                    row,
                    [read, GraphRelationalFeatureDecoding.RecurrenceClearTest(source)],
                    cancellationToken)
                .ConfigureAwait(false))
            {
                _store.Execution.Checkpoint(cancellationToken);
                _store.Execution.AcquireTransition();

                if (values.Values[1] is true)
                {
                    continue;
                }

                var cuts = new GraphRetainedValueBuffer<GraphTimeWindow>(_store.Execution, 4);

                try
                {
                    _exceptions.Add(cuts);
                }
                catch
                {
                    cuts.Dispose();

                    throw;
                }

                foreach (var exception in Children(source)
                    .Where(child => child.Kind is GraphSourceKind.Window))
                {
                    await ReadWindowsAsync(exception, row, cuts, cancellationToken)
                        .ConfigureAwait(false);
                }

                var rule = values.Values[0] as GraphRecurrence;
                var zone = rule is GraphRecurrence.Calendar { TimeZoneId.Length: > 0 } calendar
                    ? Zone(calendar.TimeZoneId)
                    : null;

                _recurrences.Add(
                    GraphRelationalFeatureDecoding.PrepareRecurrence(
                        rule,
                        GraphWindowSet.Create(cuts.Span, _policy),
                        _policy,
                        zone));
            }
        }
    }

    private async ValueTask ValidateProfilesAsync(
        CancellationToken cancellationToken
    )
    {
        foreach (var role in _owner.Source.Roles.Where(role => role.Kind is GraphRoleKind.DurationRead
            && (role.Flags & GraphRoleFlags.Multiple) != 0))
        {
            using var sections = new GraphRetainedValueBuffer<GraphDurationSection>(_store.Execution, 5);

            foreach (var source in Children(_owner.Source)
                .Where(source =>
                    source.Kind is GraphSourceKind.DurationSection
                    && GraphSourceScope.OwnerRole(source)
                        .Name
                    == role.Name))
            {
                var roles = source
                    .Roles
                    .Where(IsSectionRole)
                    .ToArray();

                await foreach (var row in GraphTemporalRows
                    .ReadOwnedAsync(_store, source, _owner, cancellationToken)

                    // WHY: ReadOwnedAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using (row)
                    using (var values = await GraphTemporalRoleValues
                        .ReadAsync(_store, row, roles, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        _store.Execution.AcquireTransition();
                        sections.Add(GraphRelationalFeatureDecoding.DecodeSection(roles, values.Values));
                    }
                }
            }

            _store.Execution.AcquireTransition();
            var profile = GraphDurationProfile.Create(
                sections.Span,
                _policy,
                (role.Flags & GraphRoleFlags.RequireFifo) != 0);

            profile.RequireCoverage(Windows);

            if (!await GraphTemporalCoverage
                .HasRecurringCoverageAsync(
                    profile,
                    _recurrences,
                    _store.Execution,
                    cancellationToken)
                .ConfigureAwait(false))
            {
                throw GraphRelationalMutationRows.Invariant("A selected duration profile leaves departures undefined.");
            }
        }
    }

    internal static bool IsSectionRole(
        GraphRoleDescriptor role
    ) => role.Kind is GraphRoleKind.DurationStart
        or GraphRoleKind.DurationEnd
        or GraphRoleKind.DurationKind
        or GraphRoleKind.DurationBase
        or GraphRoleKind.DurationOrigin
        or GraphRoleKind.DurationChange
        or GraphRoleKind.DurationElapsed;

    internal static async ValueTask<GraphSourceKey> OwnerKeyAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        CancellationToken cancellationToken
    )
    {
        if (owner.Source.Kind is GraphSourceKind.Recurrence)
        {
            var key = owner.Source.Roles.Single(role => role.Kind is GraphRoleKind.RecurrenceRuleKey)
                .KeyBinding!;

            return await store
                .ReadKeyAsync(owner, key, cancellationToken)
                .ConfigureAwait(false);
        }

        if (owner.Source.Kind is GraphSourceKind.Edge
            && !store.Binding.Descriptor.IsMultigraph)
        {
            var from = await store
                .ReadKeyAsync(owner, owner.Source.SourceKey!, cancellationToken)
                .ConfigureAwait(false);

            var to = await store
                .ReadKeyAsync(owner, owner.Source.TargetKey!, cancellationToken)
                .ConfigureAwait(false);

            var kind = await GraphRelationalMutationRows
                .KindAsync(store, owner, cancellationToken)
                .ConfigureAwait(false);

            return GraphRelationalCanonicalIdentity.CreateSimpleKey(
                store.Binding.Descriptor.EdgeKeyType,
                from,
                to,
                kind);
        }

        return await store
            .ReadKeyAsync(owner, owner.Source.Key!, cancellationToken)
            .ConfigureAwait(false);
    }

    private IEnumerable<GraphSourceDescriptor> Children(
        GraphSourceDescriptor source
    ) => _store.Binding.Descriptor.Sources.Where(child => child.OwnerPath == source.Path);

    private CalendarZoneSnapshot Zone(
        string id
    )
    {
        if (_zones is not null
            && _zones.TryGetValue(id, out var existing))
        {
            return existing.Snapshot;
        }

        _store.Execution.Retain(1);
        CalendarZoneCapture? capture = null;

        try
        {
            capture = CalendarZonePreparation.Capture(id, _store.Execution);
            _zones ??= new Dictionary<string, CalendarZoneCapture>(StringComparer.Ordinal);
            _zones.Add(id, capture);

            return capture.Snapshot;
        }
        catch (Exception primary)
        {
            var failure = capture?.Release(primary) ?? primary;
            _store.Execution.Release(1);
            GraphReadCleanup.Throw(failure);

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
