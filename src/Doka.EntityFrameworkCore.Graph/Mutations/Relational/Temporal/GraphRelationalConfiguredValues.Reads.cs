namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalConfiguredValues
{
    private async Task ReadAvailabilityAsync(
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

    private async Task ReadWindowsAsync(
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

    private async Task ReadRecurrencesAsync(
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

    private async Task ValidateProfilesAsync(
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
}
