namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalTemporalWritePlan
{
    private GraphRoleDescriptor DurationWriteRole(
        string name
    ) => _owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.DurationWrite
            && role.Name == name)
        ?? throw Unsupported("The selected duration authority has no scalar write destination.");

    /// <summary>Selects the piecewise read role, its section sources and the one graph-owned destination.</summary>
    private (GraphRoleDescriptor Read, GraphSourceDescriptor[] Sources, GraphSourceDescriptor[] Writable)
        PiecewiseTargets(
            string name,
            GraphDurationProfile profile
        )
    {
        var read = _owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.DurationRead
                && role.Name == name
                && (role.Flags & GraphRoleFlags.Multiple) != 0)
            ?? throw Unsupported("The selected duration authority is not a mapped piecewise profile.");

        if ((read.Flags & GraphRoleFlags.RequireFifo) != 0)
        {
            profile.RequireFifo();
        }

        var sources = Children(_owner.Source)
            .Where(source => source.Kind is GraphSourceKind.DurationSection
                && GraphSourceScope.OwnerRole(source)
                    .Name
                == name)
            .ToArray();

        var writable = sources
            .Where(source => source.GraphOwned)
            .ToArray();

        if (writable.Length != 1)
        {
            throw Unsupported("Profile replacement requires one graph-owned section destination.");
        }

        return (read, sources, writable);
    }

    private GraphWindowSet HostCoverage(
        GraphDurationProfile host
    )
    {
        using var hostWindows = new GraphRetainedValueBuffer<GraphTimeWindow>(_store.Execution, 4);

        for (var index = 0; index < host.Count; index++)
        {
            hostWindows.Add(host.GetWindow(index));
        }

        return GraphWindowSet.Create(hostWindows.Span, Policy);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async Task DurationAsync(
        string name,
        GraphDurationProfile? profile,
        TimeSpan? constant,
        CancellationToken cancellationToken
    )
    {
        if (constant is { } value)
        {
            _ = GraphDurationArithmetic.ConstantTicks(value);
            var role = DurationWriteRole(name);

            var values = new Dictionary<IProperty, object?>();
            Put(values, role, value);

            if (!await _store
                .MatchAsync(_owner, values, cancellationToken)
                .ConfigureAwait(false))
            {
                Add(_owner.Source, _owner, values);
            }

            return;
        }

        var (read, sources, writable) = PiecewiseTargets(name, profile!);

        using var sections = new GraphRetainedValueBuffer<GraphDurationSection>(_store.Execution, 5);
        using var independent = new GraphRetainedValueBuffer<GraphDurationSection>(_store.Execution, 5);
        List<GraphRelationalMutationRow> captured = [];

        try
        {
            foreach (var source in sources)
            {
                var roles = source
                    .Roles
                    .Where(GraphRelationalConfiguredValues.IsSectionRole)
                    .ToArray();

                await foreach (var row in GraphTemporalRows
                    .ReadOwnedAsync(_store, source, _owner, cancellationToken)

                    // WHY: ReadOwnedAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    Capture(captured, row);
                    using var values = await GraphTemporalRoleValues
                        .ReadAsync(_store, row, roles, cancellationToken)
                        .ConfigureAwait(false);

                    var section = GraphRelationalFeatureDecoding.DecodeSection(roles, values.Values);
                    sections.Add(section);

                    if (!source.GraphOwned)
                    {
                        independent.Add(section);
                    }
                }
            }

            var existing = GraphDurationProfile.Create(
                sections.Span,
                Policy,
                (read.Flags & GraphRoleFlags.RequireFifo) != 0);

            if (GraphTemporalWriteValues.EquivalentDuration(existing, profile!))
            {
                return;
            }

            var host = GraphDurationProfile.Create(independent.Span, Policy);
            GraphTemporalWriteValues.RequireIndependent(profile!, host, _store.Execution);
            var hostCoverage = HostCoverage(host);
            RemoveOwned(captured);

            for (var index = 0; index < profile!.Count; index++)
            {
                var retained = checked((hostCoverage.Count + 1L) * 4);
                _store.Execution.Retain(retained);

                try
                {
                    var domains = GraphWindowSet
                        .Create([profile.GetWindow(index)], Policy)
                        .Except(hostCoverage);

                    for (var domain = 0; domain < domains.Count; domain++)
                    {
                        var values = await GraphTemporalRows
                            .ChildValuesAsync(_store, writable[0], _owner, cancellationToken)
                            .ConfigureAwait(false);

                        GraphTemporalWriteValues.AddSection(
                            values,
                            writable[0],
                            profile,
                            index,
                            Policy,
                            domains[domain]);

                        Add(writable[0], null, values);
                    }
                }
                finally
                {
                    _store.Execution.Release(retained);
                }
            }
        }
        finally
        {
            Release(captured);
        }
    }
}
