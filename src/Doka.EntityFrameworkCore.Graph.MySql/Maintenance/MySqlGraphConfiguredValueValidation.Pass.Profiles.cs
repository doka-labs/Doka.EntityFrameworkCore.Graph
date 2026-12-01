namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphConfiguredValueValidation
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class Pass
    {
        private async Task InspectProfilesAsync(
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

                    if (!IsProfileSection(source, owner.Source, role))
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

                if (CheckedProfile(owner, ordinal, availability, role, sections) is not { } profile)
                {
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

        private static bool IsProfileSection(
            GraphSourceDescriptor source,
            GraphSourceDescriptor owner,
            GraphRoleDescriptor role
        )
        {
            if (source.Kind is not GraphSourceKind.DurationSection
                || !StringComparer.Ordinal.Equals(source.OwnerPath, owner.Path))
            {
                return false;
            }

            var profileRole = GraphSourceScope.OwnerRole(source);

            if (profileRole.Name is null)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A selected duration source has no bound named profile relation.");
            }

            return StringComparer.Ordinal.Equals(profileRole.Name, role.Name);
        }

        /// <summary>Builds the profile and checks its coverage; null after reporting a contract violation.</summary>
        private GraphDurationProfile? CheckedProfile(
            MySqlGraphWriteProtection.CurrentPage owner,
            int ordinal,
            Availability availability,
            GraphRoleDescriptor role,
            GraphRetainedValueBuffer<GraphDurationSection> sections
        )
        {
            try
            {
                // WHY: The group's raw/prepared upper bound was reserved before each append. It
                // spans all selected child sources and pages and is released before the next role.
                var profile = GraphDurationProfile.Create(
                    sections.Span,
                    _policy,
                    (role.Flags & GraphRoleFlags.RequireFifo) != 0);

                if (availability.Valid)
                {
                    profile.RequireCoverage(GraphWindowSet.Create(availability.Windows.Span));
                }

                return profile;
            }
            catch (GraphDurationException)
            {
                Add(owner, ordinal, "A selected complete duration profile violates its declared contract.");

                return null;
            }
            catch (GraphTimeException error) when (IsStoredTimeFailure(error))
            {
                Add(owner, ordinal, "A selected duration profile violates its stored time contract.");

                return null;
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
    }
}
