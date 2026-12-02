namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalConfiguredValues
{
    /// <summary>Uses the same protected-value validation for direct mutations and coordinated Host saves.</summary>
    internal static async Task ValidateOwnerAsync(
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
}
