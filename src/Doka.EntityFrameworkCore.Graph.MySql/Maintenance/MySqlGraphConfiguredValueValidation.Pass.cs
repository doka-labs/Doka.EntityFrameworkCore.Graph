namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphConfiguredValueValidation
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns only this pass's feature roots and lazily captured calendar zones.</summary>
    private sealed partial class Pass : IDisposable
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

        internal async Task InspectAsync(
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

        internal async Task InspectOwnerAsync(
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
}
