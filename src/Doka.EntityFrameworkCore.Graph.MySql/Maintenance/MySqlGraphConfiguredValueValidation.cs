namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Composes protected selected values with the existing Core semantic authorities.</summary>
/// <remarks>
/// Issue units are one scalar role or single interval per owner, one original window or recurrence
/// row, and one complete duration profile per owner and named role. A malformed profile still reads
/// every selected section. Finding retention never bounds inspection or exact detected issue counts.
/// </remarks>
internal static class MySqlGraphConfiguredValueValidation
{
    /// <summary>Completes every configured value group without writing or creating a proof baseline.</summary>
    internal static async ValueTask InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphAdjacencyValidation.Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        using var pass = new Pass(
            scope,
            (page, ordinal, kind, message) => collector.Add(
                GraphValidationCode.ConfiguredValues,
                message,
                collector.Target(page, ordinal, kind)));

        Exception? failure = null;

        try
        {
            await pass
                .InspectAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(pass.Release(failure));
    }

    /// <summary>Validates only one actual persisted owner and all its independent feature contributions.</summary>
    internal static async ValueTask ValidateOriginalAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow original,
        CancellationToken cancellationToken
    )
    {
        if (!MySqlGraphFeatureSource.HasValues(original.Source)
            && protection.Descriptor.Sources.All(source =>
                !StringComparer.Ordinal.Equals(source.OwnerPath, original.Source.Path)))
        {
            return;
        }

        using var borrowed = protection.BorrowVersionScope();
        using var current = protection.OpenFeatureOwner(borrowed, original);
        using var page = await current
            .ReadAsync(2, cancellationToken)
            .ConfigureAwait(false);

        if (page is null)
        {
            return;
        }

        if (page.Count != 1)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "One actual feature owner resolved to several physical rows.");
        }

        using var pass = new Pass(borrowed, null);
        var features = new MySqlGraphFeatureSource(borrowed);
        Exception? failure = null;

        try
        {
            var roles = page
                .Source
                .Roles
                .Where(Pass.IsScalar)
                .ToArray();

            using var values = await features
                .ProjectAsync(page, roles, cancellationToken)
                .ConfigureAwait(false);

            await pass
                .InspectOwnerAsync(page, 0, roles, values[0], cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = features.Release(failure);
        GraphReadCleanup.Throw(pass.Release(failure));
    }

    /// <summary>Tests exact affected-owner availability through Core's canonical finite/recurring union.</summary>
    internal static async ValueTask<bool> AvailabilityRelationAsync(
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphWindowSet input,
        bool covers,
        CancellationToken cancellationToken
    )
    {
        using var pass = new Pass(owner.Owner, null);
        Exception? failure = null;
        var result = false;

        try
        {
            result = await pass
                .EvaluateAvailabilityRelationAsync(owner, input, covers, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(pass.Release(failure));

        return result;
    }

    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns only this pass's feature roots and lazily captured calendar zones.</summary>
    private sealed class Pass : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly MySqlGraphFeatureSource _features;
        private readonly GraphTimePolicy _policy;
        private readonly Action<MySqlGraphWriteProtection.CurrentPage, int, EdgeKind?, string>? _report;
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private EdgeKind? _ownerKind;
        private bool _released;
        private Dictionary<string, CalendarZoneCapture>? _zones;

        internal Pass(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            Action<MySqlGraphWriteProtection.CurrentPage, int, EdgeKind?, string>? report
        )
        {
            _scope = scope;
            _report = report;
            _features = new MySqlGraphFeatureSource(scope);
            _execution = scope.Protection.Frame.Execution;
            _policy = scope.Protection.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks;
        }

        /// <summary>Completes ownership when no explicit primary-failure release already ran.</summary>
        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        internal async ValueTask InspectAsync(
            CancellationToken cancellationToken
        )
        {
            var sources = _scope.Protection.Descriptor.Sources;

            // WHY: InspectAsync walks sources in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
            {
                var source = sources[sourceIndex];

                if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)
                    || !HasValues(source))
                {
                    continue;
                }

                var roles = source
                    .Roles
                    .Where(IsScalar)
                    .ToArray();

                using var current = _features.Open(source);

                while (true)
                {
                    using var page = await current
                        .ReadAsync(PageSize(), cancellationToken)
                        .ConfigureAwait(false);

                    if (page is null)
                    {
                        break;
                    }

                    using var values = await _features
                        .ProjectAsync(page, roles, cancellationToken)
                        .ConfigureAwait(false);

                    for (var ordinal = 0; ordinal < page.Count; ordinal++)
                    {
                        await InspectOwnerAsync(page, ordinal, roles, values[ordinal], cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        internal async ValueTask InspectOwnerAsync(
            MySqlGraphWriteProtection.CurrentPage page,
            int ordinal,
            GraphRoleDescriptor[] roles,
            object?[] values,
            CancellationToken cancellationToken
        )
        {
            _execution.Checkpoint(cancellationToken);
            _ownerKind = page.Source.Kind is GraphSourceKind.Edge
                ? (EdgeKind?)values[roles.Length]
                : null;

            InspectScalars(page, ordinal, roles, values);
            using var availability = new Availability(_execution);
            ReadSingleAvailability(page, ordinal, roles, values, availability);
            await ReadAvailabilityAsync(page, ordinal, availability, cancellationToken)
                .ConfigureAwait(false);

            await InspectProfilesAsync(page, ordinal, availability, cancellationToken)
                .ConfigureAwait(false);
        }

        internal async ValueTask<bool> EvaluateAvailabilityRelationAsync(
            MySqlGraphWriteProtection.CurrentPage owner,
            GraphWindowSet input,
            bool covers,
            CancellationToken cancellationToken
        )
        {
            var roles = owner
                .Source
                .Roles
                .Where(IsScalar)
                .ToArray();

            using var values = await _features
                .ProjectAsync(owner, roles, cancellationToken)
                .ConfigureAwait(false);

            using var availability = new Availability(_execution);
            ReadSingleAvailability(owner, 0, roles, values[0], availability);
            await ReadAvailabilityAsync(owner, 0, availability, cancellationToken)
                .ConfigureAwait(false);

            return await GraphTemporalCoverage
                .RelatesAsync(
                    GraphWindowSet.Create(availability.Windows.Span),
                    availability.Recurrences,
                    input,
                    covers,
                    _execution,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private bool HasValues(
            GraphSourceDescriptor source
        ) => MySqlGraphFeatureSource.HasValues(source)
            || _scope.Protection.Descriptor.Sources.Any(candidate =>
                StringComparer.Ordinal.Equals(candidate.OwnerPath, source.Path));

        internal static bool IsScalar(
            GraphRoleDescriptor role
        ) => GraphConfiguredScalarValues.IsScalar(role);

        private void InspectScalars(
            MySqlGraphWriteProtection.CurrentPage page,
            int ordinal,
            GraphRoleDescriptor[] roles,
            object?[] values
        )
        {
            for (var index = 0; index < roles.Length; index++)
            {
                var role = roles[index];

                if (role.Kind is GraphRoleKind.ValidityStart
                    or GraphRoleKind.ValidityEnd
                    or GraphRoleKind.ValidityPresence)
                {
                    continue;
                }

                _execution.AcquireTransition();

                try
                {
                    GraphConfiguredScalarValues.Validate(role, values[index]);
                }
                catch (GraphCostContractException)
                {
                    Add(page, ordinal, "A selected effective cost violates its declared value contract.");
                }
                catch (GraphDurationException)
                {
                    Add(page, ordinal, "A selected duration violates its declared scalar contract.");
                }
                catch (ArgumentOutOfRangeException error) when (error.ParamName == "value"
                    && role.Kind is GraphRoleKind.MinimumTransfer
                        or GraphRoleKind.MaximumWait
                        or GraphRoleKind.JourneyAvailabilityRule)
                {
                    Add(page, ordinal, "A selected journey value violates its declared scalar contract.");
                }
            }
        }

        private void ReadSingleAvailability(
            MySqlGraphWriteProtection.CurrentPage page,
            int ordinal,
            IReadOnlyList<GraphRoleDescriptor> roles,
            object?[] values,
            Availability availability
        )
        {
            var start = Find(roles, GraphRoleKind.ValidityStart);

            if (start < 0)
            {
                availability.Multiple = page.Source.Roles.Any(role => role.Kind is GraphRoleKind.ValidityPresence
                    && (role.Flags & GraphRoleFlags.Multiple) != 0);

                if (!availability.Multiple)
                {
                    availability.Windows.Add(new GraphTimeWindow(null, null));
                }

                return;
            }

            var presence = Find(roles, GraphRoleKind.ValidityPresence);

            if (presence >= 0
                && values[presence] is false)
            {
                return;
            }

            var end = Find(roles, GraphRoleKind.ValidityEnd);
            _execution.AcquireTransition();

            try
            {
                availability.Windows.Add(
                    _policy.NormalizeWindow(
                        GraphRelationalFeatureDecoding.DecodeWindow(values[start], values[end])));
            }
            catch (GraphTimeException error) when (IsStoredTimeFailure(error))
            {
                availability.Valid = false;
                Add(page, ordinal, "A selected present interval violates the stored window contract.");
            }
        }

        private async ValueTask ReadAvailabilityAsync(
            MySqlGraphWriteProtection.CurrentPage owner,
            int ordinal,
            Availability availability,
            CancellationToken cancellationToken
        )
        {
            var sources = _scope.Protection.Descriptor.Sources;

            // WHY: ReadAvailabilityAsync walks sources in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];

                if (!StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path))
                {
                    continue;
                }

                switch (source.Kind)
                {
                    case GraphSourceKind.Window:
                        await ReadWindowsAsync(
                                source,
                                owner,
                                ordinal,
                                availability.Windows,
                                () => availability.Valid = false,
                                owner,
                                ordinal,
                                cancellationToken)
                            .ConfigureAwait(false);

                        break;
                    case GraphSourceKind.Recurrence:
                        await ReadRecurrencesAsync(source, owner, ordinal, availability, cancellationToken)
                            .ConfigureAwait(false);

                        break;
                    case GraphSourceKind.Instance:
                    case GraphSourceKind.Node:
                    case GraphSourceKind.HostNode:
                    case GraphSourceKind.Edge:
                    case GraphSourceKind.DurationSection:
                        // WHY: Only window and recurrence siblings contribute to their owner's availability.
                        break;
                    default:
                        throw new GraphMutationRejectedException(
                            GraphMutationRejectionReason.StateInvariantViolation,
                            "The availability source has an unknown graph source kind.");
                }
            }
        }

        private async ValueTask ReadWindowsAsync(
            GraphSourceDescriptor source,
            MySqlGraphWriteProtection.CurrentPage parent,
            int parentOrdinal,
            GraphRetainedValueBuffer<GraphTimeWindow> windows,
            Action invalid,
            MySqlGraphWriteProtection.CurrentPage target,
            int targetOrdinal,
            CancellationToken cancellationToken
        )
        {
            var roles = source
                .Roles
                .Where(role => role.Kind is GraphRoleKind.ValidityStart
                    or GraphRoleKind.ValidityEnd)
                .ToArray();

            var start = Find(roles, GraphRoleKind.ValidityStart);
            var end = Find(roles, GraphRoleKind.ValidityEnd);
            using var current = await _features
                .OpenOwnedAsync(source, parent, parentOrdinal, cancellationToken)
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
                    .ProjectAsync(page, roles, cancellationToken)
                    .ConfigureAwait(false);

                for (var index = 0; index < page.Count; index++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();

                    try
                    {
                        windows.Add(
                            _policy.NormalizeWindow(
                                GraphRelationalFeatureDecoding.DecodeWindow(values[index][start], values[index][end])));
                    }
                    catch (GraphTimeException error) when (IsStoredTimeFailure(error))
                    {
                        invalid();
                        Add(target, targetOrdinal, "A selected original window violates the stored window contract.");
                    }
                }
            }
        }

        private async ValueTask ReadRecurrencesAsync(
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

        private async ValueTask InspectProfilesAsync(
            MySqlGraphWriteProtection.CurrentPage owner,
            int ordinal,
            Availability availability,
            CancellationToken cancellationToken
        )
        {
            var roles = owner.Source.Roles;

            // WHY: InspectProfilesAsync walks roles in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
            {
                var role = roles[roleIndex];

                if (role.Kind is not GraphRoleKind.DurationRead
                    || (role.Flags & GraphRoleFlags.Multiple) == 0)
                {
                    continue;
                }

                using var sections = new GraphRetainedValueBuffer<GraphDurationSection>(_execution, 5);
                var valid = true;
                var sources = _scope.Protection.Descriptor.Sources;

                // WHY: InspectProfilesAsync walks sources in stored order, completing each native operation before
                // advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
                {
                    var source = sources[sourceIndex];

                    if (source.Kind is not GraphSourceKind.DurationSection
                        || !StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path))
                    {
                        continue;
                    }

                    var profileRole = GraphSourceScope.OwnerRole(source);

                    if (profileRole.Name is null)
                    {
                        throw new GraphMappingException(
                            GraphMappingFailureReason.InvalidManifest,
                            "A selected duration source has no bound named profile relation.");
                    }

                    if (!StringComparer.Ordinal.Equals(profileRole.Name, role.Name))
                    {
                        continue;
                    }

                    valid &= await ReadSectionsAsync(source, owner, ordinal, sections, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (!valid)
                {
                    Add(owner, ordinal, "A selected duration profile contains an invalid original section.");

                    continue;
                }

                _execution.AcquireTransition();

                GraphDurationProfile profile;

                try
                {
                    // WHY: The group's raw/prepared upper bound was reserved before each append. It
                    // spans all selected child sources and pages and is released before the next role.
                    profile = GraphDurationProfile.Create(
                        sections.Span,
                        _policy,
                        (role.Flags & GraphRoleFlags.RequireFifo) != 0);

                    if (availability.Valid)
                    {
                        profile.RequireCoverage(GraphWindowSet.Create(availability.Windows.Span));
                    }
                }
                catch (GraphDurationException)
                {
                    Add(owner, ordinal, "A selected complete duration profile violates its declared contract.");

                    continue;
                }
                catch (GraphTimeException error) when (IsStoredTimeFailure(error))
                {
                    Add(owner, ordinal, "A selected duration profile violates its stored time contract.");

                    continue;
                }

                if (availability.Valid
                    && !await HasRecurringCoverageAsync(profile, availability, cancellationToken)
                        .ConfigureAwait(false))
                {
                    Add(owner, ordinal, "A selected duration profile leaves available departures undefined.");
                }

                _execution.Checkpoint(cancellationToken);
            }
        }

        private async ValueTask<bool> ReadSectionsAsync(
            GraphSourceDescriptor source,
            MySqlGraphWriteProtection.CurrentPage owner,
            int ordinal,
            GraphRetainedValueBuffer<GraphDurationSection> sections,
            CancellationToken cancellationToken
        )
        {
            var roles = source
                .Roles
                .Where(role => role.Kind is GraphRoleKind.DurationStart
                    or GraphRoleKind.DurationEnd
                    or GraphRoleKind.DurationKind
                    or GraphRoleKind.DurationBase
                    or GraphRoleKind.DurationOrigin
                    or GraphRoleKind.DurationChange
                    or GraphRoleKind.DurationElapsed)
                .ToArray();

            using var current = await _features
                .OpenOwnedAsync(source, owner, ordinal, cancellationToken)
                .ConfigureAwait(false);

            var valid = true;

            while (true)
            {
                using var page = await current
                    .ReadAsync(PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return valid;
                }

                using var values = await _features
                    .ProjectAsync(page, roles, cancellationToken)
                    .ConfigureAwait(false);

                for (var index = 0; index < page.Count; index++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();

                    try
                    {
                        sections.Add(GraphRelationalFeatureDecoding.DecodeSection(roles, values[index]));
                    }
                    catch (GraphDurationException)
                    {
                        valid = false;
                    }
                }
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

        private void Add(
            MySqlGraphWriteProtection.CurrentPage page,
            int ordinal,
            string message
        )
        {
            if (_report is null)
            {
                throw new GraphMutationRejectedException(GraphMutationRejectionReason.StateInvariantViolation, message);
            }

            _report(page, ordinal, _ownerKind, message);
        }

        private int PageSize() => _execution.RemainingRetainedRecords is { } remaining
            ? (int)Math.Max(1, Math.Min(MySqlGraphAdjacencyValidation.BatchSize, (remaining - 3) / 2))
            : MySqlGraphAdjacencyValidation.BatchSize;

        private static int Find(
            IReadOnlyList<GraphRoleDescriptor> roles,
            GraphRoleKind kind
        )
        {
            for (var index = 0; index < roles.Count; index++)
            {
                if (roles[index].Kind == kind)
                {
                    return index;
                }
            }

            return -1;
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

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_released)
            {
                return primary;
            }

            // WHY: Using completion must not repeat retained-state release or replace the primary failure.
            _released = true;
            var failure = primary;

            if (_zones is { } zones)
            {
                _zones = null;

                // WHY: Release zones.Values entries in traversal order and merge each cleanup failure before
                // advancing.
                // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
                foreach (var zone in zones.Values)
                {
                    failure = zone.Release(failure);
                }

                _execution.Release(zones.Count);
                zones.Clear();
            }

            return _features.Release(failure);
        }
    }

    /// <summary>Retains the selected owner's raw and canonical availability until its profiles finish.</summary>
    private sealed class Availability : IDisposable
    {
        private readonly List<GraphRetainedValueBuffer<GraphTimeWindow>> _exceptions = [];
        private readonly GraphExecutionScope _execution;

        internal Availability(
            GraphExecutionScope execution
        )
        {
            _execution = execution;
            Windows = new GraphRetainedValueBuffer<GraphTimeWindow>(execution, 4);

            try
            {
                Recurrences = new GraphRetainedValueBuffer<GraphRelationalFeatureDecoding.PreparedRecurrence>(
                    execution,
                    2);
            }
            catch
            {
                Windows.Dispose();

                throw;
            }
        }

        internal GraphRetainedValueBuffer<GraphTimeWindow> Windows { get; }
        internal GraphRetainedValueBuffer<GraphRelationalFeatureDecoding.PreparedRecurrence> Recurrences { get; }
        internal bool Valid { get; set; } = true;
        internal bool Multiple { get; set; }

        public void Dispose()
        {
            Windows.Dispose();
            Recurrences.Dispose();

            // WHY: Dispose each retained exception owner in its stored cleanup order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _exceptions.Count; index++)
            {
                _exceptions[index]
                    .Dispose();
            }

            _exceptions.Clear();
        }

        internal GraphRetainedValueBuffer<GraphTimeWindow> NewExceptions()
        {
            var windows = new GraphRetainedValueBuffer<GraphTimeWindow>(_execution, 4);
            _exceptions.Add(windows);

            return windows;
        }
    }
}
