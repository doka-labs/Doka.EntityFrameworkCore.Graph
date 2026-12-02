namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphTemporalWritePlan
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task DurationAsync(
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.CurrentPage owner,
        string name,
        GraphDurationProfile? profile,
        TimeSpan? constant,
        CancellationToken cancellationToken
    )
    {
        if (constant is { } value)
        {
            _ = GraphDurationArithmetic.ConstantTicks(value);
            var role = DurationWriteRole(owner, name);

            var values = new Dictionary<IProperty, object?>();
            Put(values, role, value);
            using var claims = Claims(values);
            var stored = await _protection
                .CaptureFeaturePageRowAsync(owner, 0, cancellationToken)
                .ConfigureAwait(false);

            if (!await claims
                .MatchesAsync(_protection, stored, cancellationToken)
                .ConfigureAwait(false))
            {
                Add(owner.Source, Row(owner, 0), values);
            }

            return;
        }

        var (read, sources, writable) = PiecewiseTargets(owner, name, profile!);

        List<GraphDurationSection> sections = [];
        using var independent = new GraphRetainedValueBuffer<GraphDurationSection>(_protection.Frame.Execution, 5);
        List<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Values)> captured = [];

        try
        {
            foreach (var source in sources)
            {
                var rows = await ReadRowsAsync(features, source, owner, cancellationToken)
                    .ConfigureAwait(false);

                var roles = source.Roles;

                // WHY: DurationAsync appends rows entries directly in their existing traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < rows.Count; index++)
                {
                    var row = rows[index];
                    var section = GraphRelationalFeatureDecoding.DecodeSection(roles, RoleValues(roles, row));
                    sections.Add(section);

                    if (!source.GraphOwned)
                    {
                        independent.Add(section);
                    }

                    captured.Add((source, row));
                }
            }

            var policy = _protection.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks;
            var existing = GraphDurationProfile.Create(

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                sections.ToArray(),
                policy,
                (read.Flags & GraphRoleFlags.RequireFifo) != 0);

            if (GraphTemporalWriteValues.EquivalentDuration(existing, profile!))
            {
                return;
            }

            var host = GraphDurationProfile.Create(independent.Span, policy);
            GraphTemporalWriteValues.RequireIndependent(profile!, host, _protection.Frame.Execution);
            var hostCoverage = HostCoverage(host, policy);
            RemoveOwnedSections(captured);

            for (var index = 0; index < profile!.Count; index++)
            {
                var retained = checked((hostCoverage.Count + 1L) * 4);
                _protection.Frame.Execution.Retain(retained);

                try
                {
                    var domains = GraphWindowSet
                        .Create([profile.GetWindow(index)], policy)
                        .Except(hostCoverage);

                    for (var domain = 0; domain < domains.Count; domain++)
                    {
                        var values = await ChildValuesAsync(writable[0], owner, cancellationToken)
                            .ConfigureAwait(false);

                        GraphTemporalWriteValues.AddSection(
                            values,
                            writable[0],
                            profile,
                            index,
                            policy,
                            domains[domain]);

                        Add(writable[0], null, values);
                    }
                }
                finally
                {
                    _protection.Frame.Execution.Release(retained);
                }
            }
        }
        finally
        {
            for (var index = 0; index < captured.Count; index++)
            {
                ReleaseRow(captured[index].Values);
            }
        }
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] RoleValues(
        IReadOnlyList<GraphRoleDescriptor> roles,
        Dictionary<IProperty, object?> row
    )
    {
        var raw = new object?[roles.Count];

        for (var index = 0; index < raw.Length; index++)
        {
            var role = roles[index];
            raw[index] = role.Properties.Count == 1
                ? row[role.Properties[0].Metadata]
                : null;
        }

        return raw;
    }

    private static GraphRoleDescriptor DurationWriteRole(
        MySqlGraphWriteProtection.CurrentPage owner,
        string name
    ) => owner.Source.Roles.SingleOrDefault(candidate => candidate.Kind is GraphRoleKind.DurationWrite
            && StringComparer.Ordinal.Equals(candidate.Name, name))
        ?? throw Unsupported("The duration authority has no mapped scalar write destination.");

    /// <summary>Selects the piecewise read role, its section sources and the one graph-owned destination.</summary>
    private (GraphRoleDescriptor Read, GraphSourceDescriptor[] Sources, GraphSourceDescriptor[] Writable)
        PiecewiseTargets(
            MySqlGraphWriteProtection.CurrentPage owner,
            string name,
            GraphDurationProfile profile
        )
    {
        var read = owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.DurationRead
                && StringComparer.Ordinal.Equals(role.Name, name)
                && (role.Flags & GraphRoleFlags.Multiple) != 0)
            ?? throw Unsupported("This duration authority is not a mapped piecewise profile.");

        if ((read.Flags & GraphRoleFlags.RequireFifo) != 0)
        {
            profile.RequireFifo();
        }

        var sources = _protection
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.DurationSection
                && StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path)
                && StringComparer.Ordinal.Equals(
                    GraphSourceScope.OwnerRole(source)
                        .Name,
                    name))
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
        GraphDurationProfile host,
        GraphTimePolicy policy
    )
    {
        using var hostWindows = new GraphRetainedValueBuffer<GraphTimeWindow>(_protection.Frame.Execution, 4);

        for (var index = 0; index < host.Count; index++)
        {
            hostWindows.Add(host.GetWindow(index));
        }

        return GraphWindowSet.Create(hostWindows.Span, policy);
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private void RemoveOwnedSections(
        List<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Values)> captured
    )
    {
        for (var index = 0; index < captured.Count; index++)
        {
            if (captured[index].Source.GraphOwned)
            {
                Add(captured[index].Source, captured[index].Values, null);
            }
        }
    }
}
