namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns an affected owner's closed feature write set; it never opens another mutation boundary.</summary>
internal sealed class MySqlGraphTemporalWritePlan : IDisposable
{
    private readonly List<Effect> _effects = [];
    private readonly MySqlGraphWriteProtection _protection;
    private long _retained;

    private MySqlGraphTemporalWritePlan(
        MySqlGraphWriteProtection protection
    )
    {
        _protection = protection;
    }

    internal bool Changed => _effects.Count != 0;

    public void Dispose()
    {
        _effects.Clear();
        _protection.Frame.Execution.Release(_retained);
        _retained = 0;
    }

    internal static async ValueTask<MySqlGraphTemporalWritePlan> CreateAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet? windows,
        string? durationName,
        GraphDurationProfile? profile,
        TimeSpan? constant,
        CancellationToken cancellationToken
    )
    {
        var plan = new MySqlGraphTemporalWritePlan(protection);

        try
        {
            using var borrowed = protection.BorrowVersionScope();
            using var features = new MySqlGraphFeatureSource(borrowed);
            using var current = protection.OpenFeatureOwner(borrowed, owner);
            using var page = await current
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count != 1)
            {
                throw Invalid("The addressed feature owner is no longer one actual persisted row.");
            }

            if (durationName is null)
            {
                await plan
                    .AvailabilityAsync(features, page, operation, windows!, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await plan
                    .DurationAsync(features, page, durationName, profile, constant, cancellationToken)
                    .ConfigureAwait(false);
            }

            return plan;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(plan, primary));

            throw;
        }
    }

    private async ValueTask AvailabilityAsync(
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        CancellationToken cancellationToken
    )
    {
        var policy = _protection.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks;
        input = GraphWindowSet.Create(input.Windows, policy);

        // WHY: Replace includes the declared recurrence clear action. Equal effective coverage
        // cannot prove that explicit contribution changes are already complete.
        if ((operation is GraphAvailabilityMutationOperation.Extend
                && await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(owner, input, true, cancellationToken)
                    .ConfigureAwait(false))
            || (operation is GraphAvailabilityMutationOperation.Withdraw
                && !await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(owner, input, false, cancellationToken)
                    .ConfigureAwait(false))
            || (operation is GraphAvailabilityMutationOperation.Replace
                && _protection.Descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Recurrence
                    && StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path)))
                && await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(owner, input, true, cancellationToken)
                    .ConfigureAwait(false)
                && !await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(
                        owner,
                        GraphWindowSet.Unbounded.Except(input),
                        false,
                        cancellationToken)
                    .ConfigureAwait(false)))
        {
            return;
        }

        var start = owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityStart);
        var presence = owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityPresence);

        if (start is not null)
        {
            var end = owner.Source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityEnd);
            var roles = presence is null
                ? new[] { start, end }
                : [start, end, presence];

            using var values = await features
                .ProjectAsync(owner, roles, cancellationToken)
                .ConfigureAwait(false);

            PlanInlineAvailability(
                owner,
                operation,
                input,
                policy,
                start,
                end,
                presence,
                values);
        }
        else if (presence is null
            || (presence.Flags & GraphRoleFlags.Multiple) == 0)
        {
            throw Unsupported("The owner has no mutable availability declaration.");
        }

        var sources = _protection
            .Descriptor
            .Sources
            .Where(source =>
                StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path))
            .ToArray();

        var windowSources = sources
            .Where(source => source.Kind is GraphSourceKind.Window)
            .ToArray();

        var mutable = windowSources
            .Where(source => source.GraphOwned)
            .ToArray();

        var beforeOwned = GraphWindowSet.Empty;
        var independent = GraphWindowSet.Empty;
        List<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Values)> rows = [];

        try
        {
            foreach (var source in windowSources)
            {
                var sourceRows = await ReadRowsAsync(features, source, owner, cancellationToken)
                    .ConfigureAwait(false);

                var startRole = source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityStart);
                var endRole = source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityEnd);
                var all = new GraphTimeWindow[sourceRows.Count];

                for (var rowIndex = 0; rowIndex < sourceRows.Count; rowIndex++)
                {
                    var row = sourceRows[rowIndex];
                    all[rowIndex] = GraphRelationalFeatureDecoding.DecodeWindow(
                        row[startRole.Properties.Single()
                            .Metadata],
                        row[endRole.Properties.Single()
                            .Metadata]);

                    rows.Add((source, row));
                }

                var set = GraphWindowSet.Create(all, policy);

                if (source.GraphOwned)
                {
                    beforeOwned = beforeOwned.Union(set);
                }
                else
                {
                    independent = independent.Union(set);
                }
            }

            RequireIndependentAvailability(independent, input, operation);

            if (start is null)
            {
                var after = GraphTemporalWriteValues.CombineAvailability(
                    beforeOwned,
                    operation is GraphAvailabilityMutationOperation.Extend
                        ? input.Except(independent)
                        : input,
                    operation);

                if (!GraphTemporalWriteValues.SameAvailability(beforeOwned, after))
                {
                    if (mutable.Length != 1)
                    {
                        throw Unsupported("One graph-owned window destination is required for the new coverage.");
                    }

                    for (var index = 0; index < rows.Count; index++)
                    {
                        if (rows[index].Source.GraphOwned)
                        {
                            Add(rows[index].Source, rows[index].Values, null);
                        }
                    }

                    for (var index = 0; index < after.Count; index++)
                    {
                        var values = await ChildValuesAsync(mutable[0], owner, cancellationToken)
                            .ConfigureAwait(false);

                        Put(
                            values,
                            mutable[0]
                                .Roles
                                .Single(role => role.Kind is GraphRoleKind.ValidityStart),
                            after[index].Start);

                        Put(
                            values,
                            mutable[0]
                                .Roles
                                .Single(role => role.Kind is GraphRoleKind.ValidityEnd),
                            after[index].End);

                        Add(mutable[0], null, values);
                    }
                }
            }
            else if (operation is GraphAvailabilityMutationOperation.Replace)
            {
                for (var index = 0; index < rows.Count; index++)
                {
                    if (rows[index].Source.GraphOwned)
                    {
                        Add(rows[index].Source, rows[index].Values, null);
                    }
                }
            }
            else if (windowSources.Length != 0
                && input.Count != 0)
            {
                throw Unsupported("Single-interval availability cannot independently rewrite additional windows.");
            }

            foreach (var source in sources)
            {
                if (source.Kind is GraphSourceKind.Recurrence
                    && operation is not GraphAvailabilityMutationOperation.Extend)
                {
                    await RecurrencesAsync(features, source, owner, operation, input, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            // WHY: Row buffers are charged when captured, and effects own separate retained snapshots.
            for (var index = 0; index < rows.Count; index++)
            {
                ReleaseRow(rows[index].Values);
            }
        }
    }

    /// <summary>Validates and plans one single-interval representation after its original projection read.</summary>
    private void PlanInlineAvailability(
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        GraphTimePolicy policy,
        GraphRoleDescriptor start,
        GraphRoleDescriptor end,
        GraphRoleDescriptor? presence,
        MySqlGraphRows<object?[]> values
    )
    {
        var before = presence is not null && values[0][2] is false
            ? GraphWindowSet.Empty
            : GraphWindowSet.Create(
                [
                    GraphRelationalFeatureDecoding.DecodeWindow(
                        values[0][0],
                        values[0][1]),
                ],
                policy);

        var after = GraphTemporalWriteValues.CombineAvailability(before, input, operation);

        if (after.Count > 1)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.UnrepresentableTemporalResult,
                "The single-interval mapping cannot represent disconnected availability.");
        }

        if (after.Count == 0
            && presence is null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.UnrepresentableTemporalResult,
                "An empty single interval requires an explicit mapped presence destination.");
        }

        if (!GraphTemporalWriteValues.SameAvailability(before, after))
        {
            var assignments = new Dictionary<IProperty, object?>();
            Put(
                assignments,
                start,
                after.Count == 0
                    ? null
                    : after[0].Start);

            Put(
                assignments,
                end,
                after.Count == 0
                    ? null
                    : after[0].End);

            if (presence is not null)
            {
                Put(assignments, presence, after.Count != 0);
            }

            Add(owner.Source, Row(owner, 0), assignments);
        }
    }

    /// <summary>Rejects changes that would rewrite an independently owned Host availability contribution.</summary>
    private static void RequireIndependentAvailability(
        GraphWindowSet independent,
        GraphWindowSet input,
        GraphAvailabilityMutationOperation operation
    )
    {
        if ((operation is GraphAvailabilityMutationOperation.Replace
                && independent.Except(input)
                    .Count
                != 0)
            || (operation is GraphAvailabilityMutationOperation.Withdraw
                && independent.Intersect(input)
                    .Count
                != 0))
        {
            throw Invalid("The requested availability change would rewrite an independent Host contribution.");
        }
    }

    private async ValueTask RecurrencesAsync(
        MySqlGraphFeatureSource features,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        CancellationToken cancellationToken
    )
    {
        using var current = await features
            .OpenOwnedAsync(source, owner, 0, cancellationToken, FeatureProperties(source))
            .ConfigureAwait(false);

        while (true)
        {
            using var page = await current
                .ReadAsync(64, cancellationToken)
                .ConfigureAwait(false);

            if (page is null)
            {
                return;
            }

            for (var index = 0; index < page.Count; index++)
            {
                var row = Row(page, index);

                if (operation is GraphAvailabilityMutationOperation.Replace)
                {
                    var clear = source
                        .Roles
                        .Where(role => role.Kind is GraphRoleKind.RecurrenceClear)
                        .ToArray();

                    if (clear.Any(role => (role.Flags & GraphRoleFlags.DeleteOnClear) != 0))
                    {
                        await DeleteExceptionsAsync(features, source, page, index, true, cancellationToken)
                            .ConfigureAwait(false);

                        Add(source, row, null);
                    }
                    else if (clear.Length != 0)
                    {
                        await DeleteExceptionsAsync(features, source, page, index, false, cancellationToken)
                            .ConfigureAwait(false);

                        var values = new Dictionary<IProperty, object?>();

                        foreach (var component in clear)
                        {
                            Put(values, component, component.Constant!.Value);
                        }

                        using var claims = Claims(values);
                        var stored = await _protection
                            .CaptureFeaturePageRowAsync(page, index, cancellationToken)
                            .ConfigureAwait(false);

                        if (!await claims
                            .MatchesAsync(_protection, stored, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            Add(source, row, values);
                        }
                    }
                    else
                    {
                        throw Invalid("The recurrence contribution declares no clear action.");
                    }
                }
                else if (input.Count != 0)
                {
                    var exceptions = _protection
                        .Descriptor
                        .Sources
                        .Where(child => child.Kind is GraphSourceKind.Window
                            && StringComparer.Ordinal.Equals(child.OwnerPath, source.Path)
                            && child.GraphOwned)
                        .ToArray();

                    if (exceptions.Length != 1)
                    {
                        throw Unsupported("Recurrence withdrawal requires one graph-owned exception destination.");
                    }

                    for (var cutIndex = 0; cutIndex < input.Count; cutIndex++)
                    {
                        var values = await ChildValuesAsync(exceptions[0], page, cancellationToken, index)
                            .ConfigureAwait(false);

                        Put(
                            values,
                            exceptions[0]
                                .Roles
                                .Single(role => role.Kind is GraphRoleKind.ValidityStart),
                            input[cutIndex].Start);

                        Put(
                            values,
                            exceptions[0]
                                .Roles
                                .Single(role => role.Kind is GraphRoleKind.ValidityEnd),
                            input[cutIndex].End);

                        Add(exceptions[0], null, values);
                    }
                }
            }
        }
    }

    private async ValueTask DeleteExceptionsAsync(
        MySqlGraphFeatureSource features,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.CurrentPage parent,
        int ordinal,
        bool deletingRule,
        CancellationToken cancellationToken
    )
    {
        var children = _protection
            .Descriptor
            .Sources
            .Where(child =>
                StringComparer.Ordinal.Equals(child.OwnerPath, source.Path))
            .ToArray();

        foreach (var child in children)
        {
            using var current = await features
                .OpenOwnedAsync(
                    child,
                    parent,
                    ordinal,
                    cancellationToken,
                    FeatureProperties(child))
                .ConfigureAwait(false);

            while (true)
            {
                using var page = await current
                    .ReadAsync(64, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    if (GraphTemporalWriteValues.ShouldDeleteExceptionOnClear(
                        child.GraphOwned,
                        deletingRule))
                    {
                        Add(child, Row(page, index), null);
                    }
                }
            }
        }
    }

    private async ValueTask DurationAsync(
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
            var role = owner.Source.Roles.SingleOrDefault(candidate => candidate.Kind is GraphRoleKind.DurationWrite
                    && StringComparer.Ordinal.Equals(candidate.Name, name))
                ?? throw Unsupported("The duration authority has no mapped scalar write destination.");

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

        var read = owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.DurationRead
                && StringComparer.Ordinal.Equals(role.Name, name)
                && (role.Flags & GraphRoleFlags.Multiple) != 0)
            ?? throw Unsupported("This duration authority is not a mapped piecewise profile.");

        if ((read.Flags & GraphRoleFlags.RequireFifo) != 0)
        {
            profile!.RequireFifo();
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
                    var raw = roles
                        .Select(role => role.Properties.Count == 1
                            ? row[role.Properties[0].Metadata]
                            : null)
                        .ToArray();

                    var section = GraphRelationalFeatureDecoding.DecodeSection(roles, raw);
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
            using var hostWindows = new GraphRetainedValueBuffer<GraphTimeWindow>(_protection.Frame.Execution, 4);

            for (var index = 0; index < host.Count; index++)
            {
                hostWindows.Add(host.GetWindow(index));
            }

            var hostCoverage = GraphWindowSet.Create(hostWindows.Span, policy);

            for (var index = 0; index < captured.Count; index++)
            {
                if (captured[index].Source.GraphOwned)
                {
                    Add(captured[index].Source, captured[index].Values, null);
                }
            }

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

    private async ValueTask<List<Dictionary<IProperty, object?>>> ReadRowsAsync(
        MySqlGraphFeatureSource features,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.CurrentPage owner,
        CancellationToken cancellationToken
    )
    {
        List<Dictionary<IProperty, object?>> result = [];
        using var current = await features
            .OpenOwnedAsync(source, owner, 0, cancellationToken, FeatureProperties(source))
            .ConfigureAwait(false);

        try
        {
            while (true)
            {
                using var page = await current
                    .ReadAsync(64, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return result;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    var values = Row(page, index);
                    _protection.Frame.Execution.Retain(checked(values.Count + 1));
                    result.Add(values);
                }
            }
        }
        catch
        {
            // WHY: Release already decoded temporal rows in their retained order when reading another row fails.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < result.Count; index++)
            {
                ReleaseRow(result[index]);
            }

            throw;
        }
    }

    private void ReleaseRow(
        Dictionary<IProperty, object?> values
    )
    {
        _protection.Frame.Execution.Release(checked(values.Count + 1));
        values.Clear();
    }

    private async ValueTask<Dictionary<IProperty, object?>> ChildValuesAsync(
        GraphSourceDescriptor child,
        MySqlGraphWriteProtection.CurrentPage parent,
        CancellationToken cancellationToken,
        int ordinal = 0
    )
    {
        var role = GraphSourceScope.OwnerRole(child);
        var key = role.KeyBinding ?? throw Invalid("The child has no complete declared owner key.");
        GraphSourceKey owner;

        if (parent.Source.Kind is GraphSourceKind.Recurrence)
        {
            var ruleKey = parent.Source.Roles.Single(candidate => candidate.Kind is GraphRoleKind.RecurrenceRuleKey)
                    .KeyBinding
                ?? throw Invalid("The recurrence has no complete rule identity.");

            owner = GraphSourceKey.FromTracked(
                ruleKey.CanonicalType,
                MySqlGraphProjection.Compose(ruleKey, parent.Root.Components(ruleKey, parent[ordinal])));
        }
        else if (parent.Source.Kind is GraphSourceKind.Edge
            && !_protection.Descriptor.IsMultigraph)
        {
            using var endpoints = await _protection
                .ReadOriginalEndpointsAsync(parent, parent[ordinal], cancellationToken)
                .ConfigureAwait(false);

            var from = MySqlGraphProjection.Compose(
                endpoints.From.Source.Key!,
                endpoints.From.Root.Components(endpoints.From.Source.Key!, endpoints.From.Values));

            var to = MySqlGraphProjection.Compose(
                endpoints.To.Source.Key!,
                endpoints.To.Root.Components(endpoints.To.Source.Key!, endpoints.To.Values));

            owner = GraphRelationalCanonicalIdentity.CreateSimpleKey(key.CanonicalType, from, to, endpoints.Kind);
        }
        else
        {
            var identity = parent.Source.Key ?? throw Invalid("The child parent has no canonical key.");
            owner = GraphSourceKey.FromTracked(
                identity.CanonicalType,
                MySqlGraphProjection.Compose(identity, parent.Root.Components(identity, parent[ordinal])));
        }

        var result = new Dictionary<IProperty, object?>();
        AddKey(key, owner, result);

        if (child.GraphKey is { } graph)
        {
            AddKey(graph, _protection.GraphKey, result);
        }

        if (child.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            result[discriminator] = child.Metadata.GetDiscriminatorValue();
        }

        return result;
    }

    private static void AddKey(
        GraphKeyDescriptor key,
        GraphKeyValue value,
        Dictionary<IProperty, object?> result
    )
    {
        var parts = value.Split(key);

        for (var index = 0; index < key.Components.Count; index++)
        {
            if (key.Components[index].Property is { } property)
            {
                result[property.Metadata] = MySqlGraphProjection.Snapshot(property.Metadata, parts[index]);
            }
        }
    }

    private static IProperty[] FeatureProperties(
        GraphSourceDescriptor source
    ) => MySqlGraphWriteProtection
        .MaintenanceScope
        .RequiredProperties(source)
        .Concat(MySqlGraphSourceQuery.Locator(source))
        .Concat(
            source
                .Roles
                .SelectMany(role => role.Properties)
                .Select(property => property.Metadata))
        .Distinct()

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static Dictionary<IProperty, object?> Row(
        MySqlGraphWriteProtection.CurrentPage page,
        int ordinal
    ) => FeatureProperties(page.Source)
        .ToDictionary(
            property => property,
            property => MySqlGraphProjection.Snapshot(
                property,
                page.Root.Value(page[ordinal], property)));

    private static void Put(
        Dictionary<IProperty, object?> values,
        GraphRoleDescriptor role,
        object? value
    ) => GraphTemporalWriteValues.Put(values, role, value);

    private GraphMutationValues.Claims Claims(
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var claims = new GraphMutationValues.Claims(_protection.Frame.Execution);

        try
        {
            foreach (var pair in values)
            {
                claims.Add(pair.Key, pair.Value);
            }

            return claims;
        }
        catch
        {
            claims.Dispose();

            throw;
        }
    }

    private void Add(
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?>? before,
        IReadOnlyDictionary<IProperty, object?>? after
    )
    {
        if (before is not null
            && after is not null
            && after.Keys.Any(property => property.IsPrimaryKey()
                || property.GetAfterSaveBehavior() is not PropertySaveBehavior.Save))
        {
            throw Unsupported("A temporal update cannot change an identity or a nonwritable destination.");
        }

        if (before is null
            && after is not null)
        {
            after = GraphMutationValues.CreationValues(source, after, null);
        }

        var count = checked(1L + (before?.Count ?? 0) + (after?.Count ?? 0));
        _protection.Frame.Execution.Retain(count);
        _retained = checked(_retained + count);
        _effects.Add(
            new Effect(
                source,
                before?.ToDictionary(
                    pair => pair.Key,
                    pair =>
                        MySqlGraphProjection.Snapshot(pair.Key, pair.Value)),
                after?.ToDictionary(
                    pair => pair.Key,
                    pair =>
                        MySqlGraphProjection.Snapshot(pair.Key, pair.Value))));
    }

    internal async ValueTask RequireAffectedAsync(
        Func<GraphSourceDescriptor, IReadOnlyDictionary<IProperty, object?>, CancellationToken, ValueTask> consume,
        CancellationToken operationCancellationToken
    )
    {
        operationCancellationToken.ThrowIfCancellationRequested();

        // WHY: RequireAffectedAsync walks _effects in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (effect.Before is { } before)
            {
                await consume(effect.Source, before, operationCancellationToken)
                    .ConfigureAwait(false);
            }

            if (effect.After is { } after)
            {
                var merged = effect.Before?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? [];

                foreach (var pair in after)
                {
                    merged[pair.Key] = pair.Value;
                }

                await consume(effect.Source, merged, operationCancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    internal async ValueTask ApplyAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: ApplyAsync walks _effects in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];
            var table = new MySqlGraphMutationTable(
                effect.Source.Metadata,
                _protection.Binding.Context.GetService<ISqlGenerationHelper>());

            var address = effect.Before is null
                ? null
                : MySqlGraphSourceQuery
                    .Locator(effect.Source)
                    .ToDictionary(property => property, property => effect.Before[property]);

            Dictionary<IProperty, object?>? inserted = null;
            int affected;

            if (effect.After is null)
            {
                affected = await table
                    .DeleteAsync(_protection, address!, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (address is null)
            {
                var actual = await table
                    .InsertReturningAsync(_protection, effect.After, cancellationToken)
                    .ConfigureAwait(false);

                inserted = actual.ToDictionary(pair => pair.Key, pair => pair.Value);
                affected = 1;
            }
            else
            {
                affected = await table
                    .UpdateAsync(_protection, address, effect.After, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (affected != 1)
            {
                throw Invalid("The temporal effect did not affect exactly its protected physical row.");
            }

            var expected = inserted ?? address!.ToDictionary(pair => pair.Key, pair => pair.Value);

            if (effect.After is not null)
            {
                foreach (var pair in effect.After)
                {
                    expected[pair.Key] = pair.Value;
                }
            }

            await RequirePersistedAsync(table, expected, effect.After is not null, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async ValueTask RequirePersistedAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> expected,
        bool exists,
        CancellationToken cancellationToken
    )
    {
        List<MySqlGraphParameter> parameters = [];
        var predicate = table.Match(expected, parameters);
        RelationalDataReader? read = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphCommand
                .ReadAsync(
                    _protection.Frame.Lease,
                    _protection.Frame.Execution,
                    $$"""SELECT 1 FROM {{table.Address}} WHERE {{predicate}} LOCK IN SHARE MODE""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (await read
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                != exists)
            {
                throw Invalid("The actual persisted temporal effect differs from its closed write plan.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(_protection.Frame.Boundary, read, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => MySqlGraphTemporalWriter.Invalid(message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed record Effect(
        GraphSourceDescriptor Source,
        Dictionary<IProperty, object?>? Before,
        Dictionary<IProperty, object?>? After
    );
}
