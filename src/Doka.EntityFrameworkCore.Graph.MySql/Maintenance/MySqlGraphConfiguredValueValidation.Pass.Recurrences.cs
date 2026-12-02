namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphConfiguredValueValidation
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class Pass
    {
        private async Task ReadRecurrencesAsync(
            GraphSourceDescriptor source,
            MySqlGraphWriteProtection.CurrentPage owner,
            int ordinal,
            Availability availability,
            CancellationToken cancellationToken
        )
        {
            var role = source.Roles.Single(candidate => candidate.Kind is GraphRoleKind.RecurrenceRead);
            using var current = await _features
                .OpenOwnedAsync(source, owner, ordinal, cancellationToken)
                .ConfigureAwait(false);

            while (true)
            {
                using var page = await current
                    .ReadAsync(PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return;
                }

                using var values = await _features
                    .ProjectAsync(
                        page,
                        [role, GraphRelationalFeatureDecoding.RecurrenceClearTest(source)],
                        cancellationToken)
                    .ConfigureAwait(false);

                for (var index = 0; index < page.Count; index++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();
                    if (values[index][1] is true)
                    {
                        continue;
                    }

                    var exceptions = availability.NewExceptions();
                    var valid = true;
                    var sources = _scope.Protection.Descriptor.Sources;

                    // WHY: ReadRecurrencesAsync walks sources in stored order, completing each native operation
                    // before advancing.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var childIndex = 0; childIndex < sources.Count; childIndex++)
                    {
                        var child = sources[childIndex];

                        if (child.Kind is GraphSourceKind.Window
                            && StringComparer.Ordinal.Equals(child.OwnerPath, source.Path))
                        {
                            await ReadWindowsAsync(
                                    child,
                                    page,
                                    index,
                                    exceptions,
                                    () => valid = false,
                                    owner,
                                    ordinal,
                                    cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }

                    var rule = values[index][0] as GraphRecurrence;

                    if (rule is GraphRecurrence.Calendar { TimeZoneId.Length: > 0 } calendar)
                    {
                        // WHY: Native zone lookup and capture failures remain outside data-error translation.
                        _ = Zone(calendar.TimeZoneId);
                    }

                    try
                    {
                        var cuts = GraphWindowSet.Create(exceptions.Span);
                        var prepared = Prepare(rule, cuts);

                        if (valid)
                        {
                            availability.Recurrences.Add(prepared);
                        }
                    }
                    catch (GraphRecurrenceException error) when (IsRuleDataFailure(error))
                    {
                        valid = false;
                        Add(owner, ordinal, "A selected structured recurrence violates its declared rule contract.");
                    }
                    catch (GraphTimeException error) when (IsStoredTimeFailure(error))
                    {
                        valid = false;
                        Add(owner, ordinal, "A selected recurrence violates its stored time contract.");
                    }

                    availability.Valid &= valid;
                }
            }
        }

        private GraphRelationalFeatureDecoding.PreparedRecurrence Prepare(
            GraphRecurrence? rule,
            GraphWindowSet exceptions
        )
        {
            return GraphRelationalFeatureDecoding.PrepareRecurrence(
                rule,
                exceptions,
                _policy,
                rule is GraphRecurrence.Calendar { TimeZoneId.Length: > 0 } calendar
                    ? Zone(calendar.TimeZoneId)
                    : null);
        }

        private CalendarZoneSnapshot Zone(
            string id
        )
        {
            // WHY: Exact declared IDs are cache keys. The shared capture/preparation authority decides
            // whether another spelling denotes the same framework zone; this layer adds no identity rule.
            if (_zones is not null
                && _zones.TryGetValue(id, out var cached))
            {
                return cached.Snapshot;
            }

            _execution.Retain(1);
            CalendarZoneCapture? captured = null;

            try
            {
                captured = CalendarZonePreparation.Capture(id, _execution);
                _zones ??= new Dictionary<string, CalendarZoneCapture>(StringComparer.Ordinal);
                _zones.Add(id, captured);

                return captured.Snapshot;
            }
            catch (Exception primary)
            {
                var failure = captured?.Release(primary) ?? primary;
                _execution.Release(1);
                GraphReadCleanup.Throw(failure);

                throw;
            }
        }

        private ValueTask<bool> HasRecurringCoverageAsync(
            GraphDurationProfile profile,
            Availability availability,
            CancellationToken cancellationToken
        ) => GraphTemporalCoverage.HasRecurringCoverageAsync(
            profile,
            availability.Recurrences,
            _execution,
            cancellationToken);
    }
}
