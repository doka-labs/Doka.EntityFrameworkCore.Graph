namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphConfiguredValueValidation
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class Pass
    {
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

        private async Task ReadAvailabilityAsync(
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

        private async Task ReadWindowsAsync(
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
    }
}
