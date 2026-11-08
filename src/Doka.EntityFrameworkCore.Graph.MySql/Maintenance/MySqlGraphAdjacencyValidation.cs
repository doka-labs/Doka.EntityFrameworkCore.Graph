namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Checks both directions of actual derived data under one complete native maintenance acquisition.</summary>
internal static class MySqlGraphAdjacencyValidation
{
    internal const int BatchSize = 64;

    /// <summary>Inspects current participating sources and every selected stored role without Graph DML.</summary>
    internal static async ValueTask<Inspection<TGraphKey, TNodeKey, TEdgeKey>> InspectAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        return await InspectCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                scope,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Validates the actual rebuilding acquisition's repaired generations before coverage publication.
    /// </summary>
    internal static ValueTask<Inspection<TGraphKey, TNodeKey, TEdgeKey>> ValidateRebuildAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope scope,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        scope.RequireRebuildGeneration(
            scope.Protection.GenerationState.TargetGeneration
            ?? throw Invalid("The rebuild lost its owned target."));

        return InspectCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            scope,
            new GraphValidationOptions { Areas = MySqlGraphAdjacencyRebuild.RebuildAreas },
            true,
            cancellationToken);
    }

    private static async ValueTask<Inspection<TGraphKey, TNodeKey, TEdgeKey>> InspectCoreAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphValidationOptions options,
        bool rebuilding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        options.Validate();
        var collector = new Collector<TGraphKey, TNodeKey, TEdgeKey>(
            binding.Graph,
            options,
            scope.Protection.Frame.Execution);

        try
        {
            var validated = (GraphValidationAreas)0;
            var setPopulation = MySqlGraphSetPopulation.TryCreate(scope);

            if ((options.Areas & GraphValidationAreas.Structure) != 0)
            {
                if (setPopulation is null
                    || !await MySqlGraphSetPopulation
                        .StructureAsync(
                            scope,
                            setPopulation,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    await InspectAuthoritativeStructureAsync(scope, collector, cancellationToken)
                        .ConfigureAwait(false);
                }

                validated |= GraphValidationAreas.Structure;
            }

            if ((options.Areas & GraphValidationAreas.ConfiguredValues) != 0)
            {
                if (scope.Protection.Descriptor.Sources.Any(MySqlGraphFeatureSource.HasValues))
                {
                    await MySqlGraphConfiguredValueValidation
                        .InspectAsync(scope, collector, cancellationToken)
                        .ConfigureAwait(false);
                }

                validated |= GraphValidationAreas.ConfiguredValues;
            }

            if ((options.Areas & GraphValidationAreas.VersionProofs) != 0)
            {
                await MySqlGraphConfiguredProofValidation
                    .InspectAsync(scope, collector, cancellationToken)
                    .ConfigureAwait(false);

                await scope
                    .ValidateCapturedProofsAsync(cancellationToken)
                    .ConfigureAwait(false);

                validated |= GraphValidationAreas.VersionProofs;
            }

            var descriptor = scope.Protection.Descriptor;

            if (descriptor.Adjacency is null
                || (options.Areas & GraphValidationAreas.ConfiguredDerivedStructures) == 0)
            {
                return collector.Complete(scope, validated);
            }

            if (!rebuilding)
            {
                InspectCoverage(scope, collector);
            }

            await QualifyRolesAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            // WHY: InspectCoreAsync walks scope.Protection.GenerationState.Generations in stored order, completing
            // each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var generationIndex = 0;
                generationIndex < scope.Protection.GenerationState.Generations.Count;
                generationIndex++)
            {
                var generation = scope.Protection.GenerationState.Generations[generationIndex];

                if (setPopulation is not null
                    && await MySqlGraphSetPopulation
                        .GenerationAsync(
                            scope,
                            setPopulation,
                            generation,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    continue;
                }

                await InspectSourcesAsync(scope, generation, collector, cancellationToken)
                    .ConfigureAwait(false);

                await InspectStoredAsync(scope, generation, collector, cancellationToken)
                    .ConfigureAwait(false);
            }

            return collector.Complete(scope, validated | GraphValidationAreas.ConfiguredDerivedStructures);
        }
        catch
        {
            collector.Dispose();

            throw;
        }
    }

    private static async ValueTask InspectAuthoritativeStructureAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = scope.Protection;
        var sources = protection.Descriptor.Sources;
        using var membership = new Membership(scope);

        // WHY: InspectAuthoritativeStructureAsync walks sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Edge or GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            using var current = scope.OpenSource(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(
                        PageSize(
                            protection.Frame.Execution,
                            MySqlGraphSourceQuery.Locator(source)
                                .Count),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                if (source.Kind is not GraphSourceKind.Edge)
                {
                    await InspectNodeIdentityPageAsync(scope, page, membership, collector, cancellationToken)
                        .ConfigureAwait(false);

                    continue;
                }

                await InspectEndpointParticipationAsync(scope, page, membership, collector, cancellationToken)
                    .ConfigureAwait(false);

                await InspectOriginalIdentityPageAsync(scope, page, membership, collector, cancellationToken)
                    .ConfigureAwait(false);

                using var processing = protection.Frame.BeginNativeScalarObservation(cancellationToken);
                var inputs = page.NativeInputs(page[0]);
                var parameters = new List<MySqlGraphParameter>();
                var queries = new string[page.Count];

                for (var index = 0; index < page.Count; index++)
                {
                    inputs.RequireSameSourcePage(page.NativeInputs(page[index]));
                    var stored = protection.BindStoredOriginalSql(page, page[index], parameters, processing);
                    var structure = protection.BindStoredStructure(source, page.Root, page[index], stored, parameters);
                    queries[index] = $$"""
                        (SELECT {{
                            index.ToString(CultureInfo.InvariantCulture)
                        }}, {{structure.Self}}, {{structure.Directed}}, {{structure.Undirected}}
                         FROM {{string.Join(" CROSS JOIN ", stored.Tables)}} WHERE
                         {{string.Join(" AND ", stored.Predicates)}} LOCK IN SHARE MODE)
                        """;
                }

                await InspectStructurePageAsync(
                        scope,
                        page,
                        string.Join(" UNION ALL ", queries),
                        parameters,
                        inputs,
                        processing,
                        collector,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask<IQueryable> CurrentPageQueryAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        CancellationToken cancellationToken
    )
    {
        await page
            .EnsureNativeRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        return page.NativeRelation.Query;
    }

    private static async ValueTask InspectNodeIdentityPageAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage page,
        Membership membership,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var current = await CurrentPageQueryAsync(page, cancellationToken)
            .ConfigureAwait(false);

        using var processing = scope.Protection.Frame.BeginNativeScalarObservation(cancellationToken);
        var row = Expression.Parameter(current.ElementType, "nodePrincipal");
        var query = MySqlGraphSourceQuery.Select<bool>(
            current,
            Expression.Lambda(membership.DifferentNode(page.Source, row), row));

        using var answers = await MySqlGraphRows<bool>
            .ReadPointsAsync(
                query,
                scope.Protection.Frame.Execution,
                page.Count,
                page.NativeRelation,
                processing,
                cancellationToken)
            .ConfigureAwait(false);

        if (answers is null
            || answers.Count != page.Count)
        {
            throw Invalid("The protected node page lost its complete native identity correspondence.");
        }

        // WHY: The native predicate compares complete physical principals. Participation aliases
        // are not counted twice, and isolates are checked without a CLR set of discovered keys.
        for (var index = 0; index < answers.Count; index++)
        {
            scope.Protection.Frame.Execution.AcquireTransition();

            if (answers[index])
            {
                collector.Add(
                    GraphValidationCode.ReferenceIntegrity,
                    "Different current physical principals claim one complete canonical node identity.",
                    collector.Target(page, index, null));
            }
        }
    }

    private static async ValueTask InspectOriginalIdentityPageAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage page,
        Membership membership,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var current = await CurrentPageQueryAsync(page, cancellationToken)
            .ConfigureAwait(false);

        using var processing = scope.Protection.Frame.BeginNativeScalarObservation(cancellationToken);
        var row = Expression.Parameter(current.ElementType, "originalClaim");
        var query = MySqlGraphSourceQuery.Select<bool>(
            current,
            Expression.Lambda(membership.DifferentOriginal(page.Source, row), row));

        using var answers = await MySqlGraphRows<bool>
            .ReadPointsAsync(
                query,
                scope.Protection.Frame.Execution,
                page.Count,
                page.NativeRelation,
                processing,
                cancellationToken)
            .ConfigureAwait(false);

        if (answers is null
            || answers.Count != page.Count)
        {
            throw Invalid("The protected original page lost its complete native identity correspondence.");
        }

        for (var index = 0; index < answers.Count; index++)
        {
            scope.Protection.Frame.Execution.AcquireTransition();

            if (answers[index])
            {
                collector.Add(
                    GraphValidationCode.EdgeIdentity,
                    "Different current physical originals claim one complete logical edge identity.",
                    collector.Target(page, index, null));
            }
        }
    }

    private static async ValueTask InspectEndpointParticipationAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage page,
        Membership membership,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var current = await CurrentPageQueryAsync(page, cancellationToken)
            .ConfigureAwait(false);

        using var processing = scope.Protection.Frame.BeginNativeScalarObservation(cancellationToken);
        var row = Expression.Parameter(current.ElementType, "original");
        var from = membership.Endpoint(page.Source.SourceKey!, row);
        var to = membership.Endpoint(page.Source.TargetKey!, row);
        var flags = MySqlGraphSourceQuery.Select<bool[]>(
            current,
            Expression.Lambda(
                Expression.NewArrayInit(
                    typeof(bool),
                    from.Exists,
                    to.Exists,
                    Expression.Equal(from.Claims, Expression.Constant(1)),
                    Expression.Equal(to.Claims, Expression.Constant(1))),
                row));

        using var answers = await MySqlGraphRows<bool[]>
            .ReadPointsAsync(
                flags,
                scope.Protection.Frame.Execution,
                page.Count,
                page.NativeRelation,
                processing,
                cancellationToken)
            .ConfigureAwait(false);

        if (answers is null
            || answers.Count != page.Count)
        {
            throw Invalid("The complete protected original page lost its native endpoint membership correspondence.");
        }

        for (var index = 0; index < answers.Count; index++)
        {
            if (!answers[index][0]
                || !answers[index][1]
                || !answers[index][2]
                || !answers[index][3])
            {
                collector.Add(
                    GraphValidationCode.ReferenceIntegrity,
                    "An authoritative original lacks one unique current participating principal at each endpoint.");
            }
        }
    }

    private static async ValueTask InspectStructurePageAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage page,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        MySqlGraphMutationScope.NativeObservation processing,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = scope.Protection;
        var execution = protection.Frame.Execution;
        var expectedRows = page.Count;
        var seen = Array.Empty<bool>();
        var reserved = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            processing.RequireScalarCurrent(protection.Frame, cancellationToken);
            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);
            execution.Retain((long)expectedRows + 1);
            reserved = true;
            seen = new bool[expectedRows];
            var actual = await MySqlGraphCommand
                .ReadProtectionAsync(
                    protection.Frame.Lease,
                    execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = actual.Reader;
            var native = actual.NativeReader
                ?? throw Invalid("The structural scalar read has no genuine native result owner.");

            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);

            if (native.FieldCount != 4)
            {
                throw Invalid("The structural scalar read changed its complete native result layout.");
            }

            while (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                execution.AcquireTransition();
                inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);
                var ordinal = native.GetInt32(0);

                if ((uint)ordinal >= (uint)seen.Length
                    || seen[ordinal])
                {
                    collector.Add(
                        GraphValidationCode.ReferenceIntegrity,
                        "An authoritative original resolves to multiple complete native physical endpoint tuples.");

                    continue;
                }

                seen[ordinal] = true;
                ReadArcs(native, protection.Descriptor.Rules, collector, page, ordinal);
            }

            if (await native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The structural scalar producer returned another native result set.");
            }

            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);

            foreach (var present in seen)
            {
                if (!present)
                {
                    collector.Add(
                        GraphValidationCode.ReferenceIntegrity,
                        "An authoritative original has an absent physical endpoint or principal tuple.");
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                processing.RequireScalarCurrent(protection.Frame, cancellationToken);
                inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(
                protection.Frame.Boundary,
                execution,
                (long)expectedRows + 1,
                failure);
        }

        GraphReadCleanup.Throw(failure);
        protection.Validate();
    }

    private static GraphArcSet? ReadArcs<TGraphKey, TNodeKey, TEdgeKey>(
        DbDataReader reader,
        GraphRules rules,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        MySqlGraphWriteProtection.CurrentPage page,
        int ordinal
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var directed = reader.GetBoolean(2);
        var undirected = reader.GetBoolean(3);

        if (directed == undirected)
        {
            collector.Add(
                GraphValidationCode.EdgeIdentity,
                "A participating original has no unique configured native structural kind.");

            return null;
        }

        try
        {
            return GraphArcSet.Create(
                rules,
                directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected,
                reader.GetBoolean(1));
        }
        catch (GraphException)
        {
            collector.Add(
                GraphValidationCode.EdgeIdentity,
                "A participating original violates the configured direction or self-edge rules.",
                collector.Target(
                    page,
                    ordinal,
                    directed
                        ? EdgeKind.Directed
                        : EdgeKind.Undirected));

            return null;
        }
    }

    private static void InspectCoverage<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (scope.Protection.Descriptor.Adjacency is null)
        {
            return;
        }

        var header = scope.Header;

        if (!header.Exists
            || header.ActiveGeneration is null
            || header.ActiveProof != 1
            || header.ActiveShape is not { } activeShape
            || !activeShape.Span.SequenceEqual(scope.ShapeDigest.Span))
        {
            collector.Add(
                GraphValidationCode.DerivedState,
                "The configured adjacency has no complete current active coverage tuple.");
        }

        if (header.Exists)
        {
            var nextProperty = scope
                .Protection
                .Table(GraphAdjacencyTableRole.Scope)
                .Property("NextGeneration");

            if (!header.BeforeValues.TryGetValue(nextProperty, out var counter)
                || counter is not ulong next
                || next is 0 or ulong.MaxValue
                || scope.ObservedGenerations.Any(row => row.Generation >= next))
            {
                collector.Add(
                    GraphValidationCode.HostPrerequisite,
                    "The retained generation counter is exhausted or cannot allocate a new unreused identity.");
            }
        }

        if (header.TargetGeneration is not null)
        {
            collector.Add(
                GraphValidationCode.HostPrerequisite,
                "An unfinished target requires its coordinated recovery before ordinary rebuild publication.");
        }

        var foundActive = false;

        // WHY: Report scope.ObservedGenerations validation issues in traversal order through the existing bounded
        // collector.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < scope.ObservedGenerations.Count; index++)
        {
            var observed = scope.ObservedGenerations[index];
            foundActive |= observed.Generation == header.ActiveGeneration;

            if (observed.Generation == 0
                || !observed.ShapeMatches)
            {
                collector.Add(
                    GraphValidationCode.HostPrerequisite,
                    "Invalid retained metadata or an incompatible decoder requires coordinated recovery or migration.");
            }
            else if (observed.Coverage != 1)
            {
                collector.Add(
                    GraphValidationCode.DerivedState,
                    "A retained compatible generation has incomplete validated coverage.");
            }
        }

        if (header.ActiveGeneration is not null
            && !foundActive)
        {
            collector.Add(
                GraphValidationCode.DerivedState,
                "The active generation is absent from the retained generation relation.");
        }
    }

    private static async ValueTask QualifyRolesAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var roles = protection.Descriptor.Adjacency!.Tables;

        // WHY: QualifyRolesAsync walks roles in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < roles.Count; index++)
        {
            if (roles[index].Role is GraphAdjacencyTableRole.Scope or GraphAdjacencyTableRole.Generation)
            {
                continue;
            }

            var table = protection.Table(roles[index].Role);
            var key = table.Metadata.FindPrimaryKey()
                ?? throw Invalid("An actual derived role lost its complete physical primary key.");

            await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    protection.Frame,
                    table,
                    key.Properties,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async ValueTask InspectSourcesAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = scope.Protection;
        var sources = protection.Descriptor.Sources;
        var compactNodes = protection.Descriptor.Adjacency!.Tables.Any(role =>
            role.Role is GraphAdjacencyTableRole.CompactNode);

        // WHY: InspectSourcesAsync walks sources in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)
                || (source.Kind is not GraphSourceKind.Edge && !compactNodes))
            {
                continue;
            }

            using var current = scope.OpenSource(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(PageSize(protection.Frame.Execution), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                using var processing = protection.Frame.BeginNativeScalarObservation(cancellationToken);
                var inputs = page.NativeInputs(page[0]);
                var queries = new string[page.Count];
                var parameters = new List<MySqlGraphParameter>();

                for (var rowIndex = 0; rowIndex < page.Count; rowIndex++)
                {
                    inputs.RequireSameSourcePage(page.NativeInputs(page[rowIndex]));

                    if (source.Kind is GraphSourceKind.Edge)
                    {
                        queries[rowIndex] = $$"""
                            ({{
                                MySqlGraphAdjacencyStore.BindOriginalInspectionSql(
                                    scope,
                                    generation,
                                    page,
                                    page[rowIndex],
                                    rowIndex,
                                    parameters,
                                    processing)
                            }})
                            """;
                    }
                    else
                    {
                        var address = MySqlGraphCompactReferences.BindCurrentNodeAddress(
                            scope,
                            generation,
                            page,
                            page[rowIndex]);

                        var match = address.Match(parameters, "nodeMap");
                        var table = address.Table;
                        queries[rowIndex] = $$"""
                            (SELECT {{
                                rowIndex.ToString(CultureInfo.InvariantCulture)
                            }}, COUNT(*), COALESCE(SUM(CASE WHEN {{
                                table.Column(table.Property("Node"), "nodeMap")
                            }} > 0 THEN 1 ELSE 0 END), 0)
                             FROM {{table.Address}} AS `nodeMap` WHERE {{match}} LOCK IN SHARE MODE)
                            """;
                    }
                }

                await InspectSourcePageAsync(
                        scope,
                        page,
                        string.Join(" UNION ALL ", queries),
                        parameters,
                        inputs,
                        processing,
                        collector,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask InspectSourcePageAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage page,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        MySqlGraphMutationScope.NativeObservation processing,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = scope.Protection;
        var execution = protection.Frame.Execution;
        var source = page.Source;
        var expectedRows = page.Count;
        var seen = Array.Empty<bool>();
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var reserved = false;

        try
        {
            processing.RequireScalarCurrent(protection.Frame, cancellationToken);
            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);
            execution.Retain((long)expectedRows + 1);
            reserved = true;
            seen = new bool[expectedRows];
            var actual = await MySqlGraphCommand
                .ReadProtectionAsync(
                    protection.Frame.Lease,
                    execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = actual.Reader;
            var native = actual.NativeReader
                ?? throw Invalid("The structural scalar read has no genuine native result owner.");

            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);

            if (native.FieldCount
                != (source.Kind is GraphSourceKind.Edge
                    ? 12
                    : 3))
            {
                throw Invalid("The structural scalar read changed its complete native result layout.");
            }

            while (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                execution.AcquireTransition();
                inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);
                var ordinal = native.GetInt32(0);

                if ((uint)ordinal >= (uint)seen.Length
                    || seen[ordinal])
                {
                    collector.Add(
                        GraphValidationCode.ReferenceIntegrity,
                        "An original resolves to multiple complete native principal tuples.");

                    continue;
                }

                seen[ordinal] = true;

                if (source.Kind is not GraphSourceKind.Edge)
                {
                    if (native.GetInt64(1) != 1
                        || native.GetInt64(2) != 1)
                    {
                        collector.Add(
                            GraphValidationCode.DerivedState,
                            "A participating node lacks its one positive complete native compact mapping.",
                            collector.Target(page, ordinal, null));
                    }

                    continue;
                }

                if (ReadArcs(native, protection.Descriptor.Rules, collector, page, ordinal)
                    is not { } arcs)
                {
                    continue;
                }

                var evidence = new GraphAdjacencyAggregateEvidence(
                    native.GetInt64(4),
                    native.GetInt64(5),
                    native.GetInt64(6),
                    native.GetInt64(7),
                    native.GetInt64(8),
                    native.GetInt64(9),
                    native.GetInt64(10),
                    native.GetInt64(11));

                var defects = GraphAdjacencyMaintenance.InspectContribution(
                    evidence,
                    protection.Descriptor.IsMultigraph,
                    arcs.Count);

                if ((defects & GraphAdjacencyContributionDefect.Orientations) != 0)
                {
                    collector.Add(
                        GraphValidationCode.DerivedState,
                        "A participating original differs from its complete native orientation relation.",
                        collector.Target(
                            page,
                            ordinal,
                            native.GetBoolean(2)
                                ? EdgeKind.Directed
                                : EdgeKind.Undirected));
                }

                if ((defects & GraphAdjacencyContributionDefect.OwnerOrMap) != 0)
                {
                    collector.Add(
                        GraphValidationCode.DerivedState,
                        "A participating original lacks its exact native owner or positive original mapping.",
                        collector.Target(
                            page,
                            ordinal,
                            native.GetBoolean(2)
                                ? EdgeKind.Directed
                                : EdgeKind.Undirected));
                }
            }

            if (await native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The structural scalar producer returned another native result set.");
            }

            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);

            foreach (var present in seen)
            {
                if (!present)
                {
                    collector.Add(
                        GraphValidationCode.ReferenceIntegrity,
                        "A participating original has an absent physical endpoint or principal tuple.");
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                processing.RequireScalarCurrent(protection.Frame, cancellationToken);
                inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(
                protection.Frame.Boundary,
                execution,
                (long)expectedRows + 1,
                failure);
        }

        GraphReadCleanup.Throw(failure);
        protection.Validate();
    }

    private static async ValueTask InspectStoredAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var roles = scope.Protection.Descriptor.Adjacency!.Tables;
        using var membership = new Membership(scope, generation);

        // WHY: Report roles validation issues in traversal order through the existing bounded collector.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
        {
            var role = roles[roleIndex].Role;

            if (role is GraphAdjacencyTableRole.Scope or GraphAdjacencyTableRole.Generation)
            {
                continue;
            }

            using var cursor = new RoleCursor(scope, generation, role);

            while (true)
            {
                using var page = await cursor
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (page is null
                    || page.Count == 0)
                {
                    break;
                }

                var candidates = new MySqlGraphCandidate[page.Count];
                var locator = cursor.Table.Metadata.FindPrimaryKey()!.Properties;

                for (var rowIndex = 0; rowIndex < page.Count; rowIndex++)
                {
                    var values = new object?[locator.Count];

                    for (var component = 0; component < values.Length; component++)
                    {
                        values[component] = page[rowIndex][Array.IndexOf(cursor.Table.Properties, locator[component])];
                    }

                    candidates[rowIndex] = new MySqlGraphCandidate(values);
                }

                var root = MySqlGraphSourceQuery.Addresses(cursor.CurrentQuery(), locator, candidates);
                var parameter = Expression.Parameter(root.ElementType, "stored");
                var present = membership.Present(
                    role,
                    cursor.Table,
                    property => MySqlGraphProjection.Property(parameter, property));

                Expression positive = Expression.Constant(true);

                if (role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal)
                {
                    var identity = cursor.Table.Property(
                        role is GraphAdjacencyTableRole.CompactNode
                            ? "Node"
                            : "Original");

                    var value = MySqlGraphProjection.Property(parameter, identity);
                    positive = Expression.GreaterThan(value, Expression.Constant(0UL, value.Type));
                }

                // WHY: The stored role remains a native query row. Literal family coordinates
                // compare against real mapped columns, never a CLR-folded constant-to-parameter test.
                var flags = MySqlGraphSourceQuery.Select<bool[]>(
                    root,
                    Expression.Lambda(
                        Expression.NewArrayInit(typeof(bool), present, positive),
                        parameter));

                using var answers = await MySqlGraphRows<bool[]>
                    .ReadAsync(
                        flags,
                        scope.Protection.Frame.Execution,
                        page.Count,
                        scope.Protection.Frame.Lease,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (answers is null
                    || answers.Count != page.Count)
                {
                    throw Invalid("A protected stored page lost its complete native inspection correspondence.");
                }

                for (var answer = 0; answer < answers.Count; answer++)
                {
                    if (!answers[answer][0])
                    {
                        collector.Add(
                            GraphValidationCode.DerivedState,
                            "A stored derived row has no matching current participating authoritative source.");
                    }

                    if (!answers[answer][1])
                    {
                        collector.Add(
                            GraphValidationCode.DerivedState,
                            "A stored compact mapping has a nonpositive usable identity.");
                    }
                }
            }
        }
    }

    private static int PageSize(
        GraphExecutionScope execution
    ) => execution.RemainingRetainedRecords is { } remaining
        ? (int)Math.Max(1, Math.Min(BatchSize, (remaining - 3) / 2))
        : BatchSize;

    private static int PageSize(
        GraphExecutionScope execution,
        int locatorWidth
    ) => execution.RemainingRetainedRecords is { } remaining
        ? (int)Math.Max(1, Math.Min(BatchSize, (remaining - 4) / (locatorWidth + 2)))
        : BatchSize;

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Owns the actual successful inspection and its checked candidate until disposal.</summary>
    internal sealed class Inspection<TGraphKey, TNodeKey, TEdgeKey> : IDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly Collector<TGraphKey, TNodeKey, TEdgeKey> _collector;
        private readonly long _effectVersion;
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private bool _consumed;
        private bool _disposed;

        internal Inspection(
            Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey> report
        )
        {
            _collector = collector;
            _scope = scope;
            _effectVersion = scope.EffectVersion;
            Report = report;
        }

        internal GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey> Report { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _collector.Dispose();
        }

        internal void RequireCandidate(
            MySqlGraphWriteProtection.MaintenanceScope scope
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_consumed
                || !ReferenceEquals(scope, _scope)
                || _effectVersion != scope.EffectVersion
                || !Report.IsValid
                || (Report.ValidatedAreas & GraphValidationAreas.ConfiguredDerivedStructures) == 0)
            {
                throw Invalid("Activation requires this acquisition's complete successful candidate inspection.");
            }

            scope.Protection.Validate();
        }

        internal void ClaimCandidate(
            MySqlGraphWriteProtection.MaintenanceScope scope
        )
        {
            RequireCandidate(scope);
            _consumed = true;
        }
    }

    internal sealed class Collector<TGraphKey, TNodeKey, TEdgeKey> : IDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly long[] _counts = new long[6];
        private readonly GraphExecutionScope _execution;
        private readonly List<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> _findings = [];
        private readonly GraphReference<TGraphKey> _graph;
        private readonly GraphValidationOptions _options;
        private bool _disposed;
        private long _total;

        internal Collector(
            GraphReference<TGraphKey> graph,
            GraphValidationOptions options,
            GraphExecutionScope execution
        )
        {
            _graph = graph;
            _options = options;
            _execution = execution;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var count = _findings.Count;
            _findings.Clear();
            _execution.Release(count);
        }

        internal void Add(
            GraphValidationCode code,
            string message,
            GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>? target = null
        )
        {
            _total = checked(_total + 1);
            _counts[(int)code] = checked(_counts[(int)code] + 1);

            if (_findings.Count >= _options.MaximumFindings)
            {
                return;
            }

            _execution.Retain(1);
            _findings.Add(
                new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                    code,
                    target ?? new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(_graph),
                    message));
        }

        /// <summary>
        /// Composes only retained, complete finer addresses through the shared mapped snapshot authority.
        /// </summary>
        internal GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>? Target(
            MySqlGraphWriteProtection.CurrentPage page,
            int ordinal,
            EdgeKind? kind
        )
        {
            if (_findings.Count >= _options.MaximumFindings)
            {
                return null;
            }

            var source = page.Source;
            var row = page[ordinal];

            if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            {
                var components = page.Root.Components(source.Key!, row);

                if (components.Any(value => value is null))
                {
                    return null;
                }

                var key = (TNodeKey)MySqlGraphProjection.Compose(source.Key!, components);

                return new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Node(
                    new NodeReference<TGraphKey, TNodeKey>(_graph, key));
            }

            if (kind is not { } actualKind
                || source.SourceKey is not { BindingKind: GraphEndpointBindingKind.Direct } fromDescriptor
                || source.TargetKey is not { BindingKind: GraphEndpointBindingKind.Direct } toDescriptor)
            {
                return null;
            }

            var fromParts = page.Root.Components(fromDescriptor, row);
            var toParts = page.Root.Components(toDescriptor, row);
            var namedParts = source.Key is { } named
                ? page.Root.Components(named, row)
                : null;

            if (fromParts.Any(value => value is null)
                || toParts.Any(value => value is null)
                || namedParts?.Any(value => value is null) is true)
            {
                return null;
            }

            var from = (TNodeKey)MySqlGraphProjection.Compose(fromDescriptor, fromParts);
            var to = (TNodeKey)MySqlGraphProjection.Compose(toDescriptor, toParts);
            var identity = source.Key is { } keyDescriptor
                ? (TEdgeKey)MySqlGraphProjection.Compose(
                    keyDescriptor,
                    namedParts
                    ?? throw Invalid("A named finding lost its complete actual key coordinates."))
                : (TEdgeKey)(object)new SimpleEdgeKey<TNodeKey>(from, to, actualKind);

            return new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Edge(
                new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(_graph, identity, from, to, actualKind));
        }

        internal Inspection<TGraphKey, TNodeKey, TEdgeKey> Complete(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphValidationAreas validated
        )
        {
            var counts = new List<GraphValidationIssueCount>();

            for (var index = 0; index < _counts.Length; index++)
            {
                if (_counts[index] != 0)
                {
                    counts.Add(
                        new GraphValidationIssueCount(
                            (GraphValidationCode)index,
                            GraphCount.Exact(_counts[index])));
                }
            }

            var observation = new GraphMaintenanceObservation(
                GraphMaintenanceReadBasis.QualifiedWriteScope,
                "Complete current native scope and source barriers held in the Host transaction.");

            var report = new GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>(
                _graph,
                _options.Areas,
                validated,
                observation,
                _findings,
                counts,
                _total);

            return new Inspection<TGraphKey, TNodeKey, TEdgeKey>(this, scope, report);
        }
    }

    /// <summary>Reads complete private-role scalar pages through their actual mapped primary order.</summary>
    internal sealed class RoleCursor : IDisposable
    {
        private readonly ulong _generation;
        private readonly IReadOnlyList<IProperty> _locator;
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private object?[]? _after;
        private bool _disposed;
        private bool _ended;
        private bool _positionReserved;

        internal RoleCursor(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation,
            GraphAdjacencyTableRole role
        )
        {
            scope.Protection.GenerationState.RequireGeneration(generation);
            _scope = scope;
            _generation = generation;
            Table = scope.Protection.Table(role);
            _locator = Table.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw Invalid("A derived role has no complete native page locator.");
        }

        internal MySqlGraphMutationTable Table { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_after ?? []);
            _after = null;

            if (_positionReserved)
            {
                _positionReserved = false;
                _scope.Protection.Frame.Execution.Release(1);
            }
        }

        internal IQueryable CurrentQuery() => Query(includePosition: false);

        internal async ValueTask<MySqlGraphRows<object?[]>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var protection = _scope.Protection;

            if (_ended)
            {
                return null;
            }

            if (!_positionReserved)
            {
                protection.Frame.Execution.Retain(1);
                _positionReserved = true;
            }

            var root = MySqlGraphSourceQuery.Ordered(Query(includePosition: true), _locator);
            var row = Expression.Parameter(root.ElementType, "role");
            var query = MySqlGraphSourceQuery.Select<object?[]>(
                root,
                Expression.Lambda(
                    MySqlGraphProjection.Locator(row, Table.Properties),
                    row));

            var page = await MySqlGraphRows<object?[]>
                .ReadAsync(
                    query,
                    protection.Frame.Execution,
                    PageSize(protection.Frame.Execution),
                    protection.Frame.Lease,
                    cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count == 0)
            {
                page?.Dispose();
                _ended = true;

                return null;
            }

            _after ??= new object?[_locator.Count];
            var last = page[page.Count - 1];

            for (var index = 0; index < _after.Length; index++)
            {
                _after[index] = _locator[index]
                    .GetKeyValueComparer()
                    .Snapshot(last[Array.IndexOf(Table.Properties, _locator[index])]);
            }

            return page;
        }

        private IQueryable Query(
            bool includePosition
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var protection = _scope.Protection;
            var parameters = new List<MySqlGraphParameter>();
            var scope = protection.ScopeValues(Table);
            scope.Add(Table.Property("Generation"), _generation);
            var sql = $$"""
                SELECT {{
                    string.Join(", ", Table.Properties.Select(property => Table.Column(property)))
                }} FROM {{Table.Address}} WHERE {{Table.Match(scope, parameters)}}
                """;

            if (includePosition && _after is not null)
            {
                var alternatives = new string[_locator.Count];

                for (var index = 0; index < alternatives.Length; index++)
                {
                    var parts = new List<string>(index + 1);

                    for (var prefix = 0; prefix <= index; prefix++)
                    {
                        var name = "seek" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                        parameters.Add(
                            new MySqlGraphParameter(
                                name,
                                _locator[prefix]
                                    .GetRelationalTypeMapping(),
                                _after[prefix],
                                false));

                        parts.Add(
                            $$"""
                            {{Table.Column(_locator[prefix])}}{{
                                (prefix == index
                                    ? " > @"
                                    : " = @")
                            }}{{name}}
                            """);
                    }

                    alternatives[index] = $$"""({{string.Join(" AND ", parts)}})""";
                }

                sql += $$""" AND ({{string.Join(" OR ", alternatives)}})""";
            }

            sql += " LOCK IN SHARE MODE";
            var native = MySqlGraphSourceQuery.SqlRoot(
                protection.Frame.Lease.Context,
                Table.Metadata,
                sql,
                MySqlGraphSourceQuery.NativeParameters(protection.Frame.Lease, parameters));

            // WHY: Private-role inspection must see every stored row. These are Graph-owned
            // property-bag roles, not a Host population whose source predicates may be widened.
            return ((IQueryable<Dictionary<string, object>>)native).IgnoreQueryFilters();
        }
    }

    /// <summary>Composes reverse membership over the same current EF source roots and native role rows.</summary>
    private sealed class Membership : IDisposable
    {
        private readonly ulong? _generation;
        private readonly Dictionary<GraphAdjacencyTableRole, RoleCursor> _roles = [];
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private readonly Dictionary<GraphSourceDescriptor, MySqlGraphWriteProtection.CurrentSource> _sources = [];

        internal Membership(
            MySqlGraphWriteProtection.MaintenanceScope scope
        )
        {
            _scope = scope;
        }

        internal Membership(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation
        ) : this(scope)
        {
            _generation = generation;
        }

        public void Dispose()
        {
            Exception? failure = null;
            var boundary = _scope.Protection.Frame.Boundary;

            // WHY: Release _sources.Values entries in traversal order and merge each cleanup failure before
            // advancing.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var source in _sources.Values)
            {
                var cleanup = GraphReadCleanup.Capture(source, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
                }
            }

            // WHY: Release _roles.Values entries in traversal order and merge each cleanup failure before advancing.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var cursor in _roles.Values)
            {
                var cleanup = GraphReadCleanup.Capture(cursor, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
                }
            }

            _sources.Clear();
            _roles.Clear();
            GraphReadCleanup.Throw(failure);
        }

        internal (Expression Exists, Expression Claims) Endpoint(
            GraphKeyDescriptor endpoint,
            Expression row
        ) => MySqlGraphEndpointMembership.Bind(_scope.Protection.Descriptor.Sources, endpoint, row, Source);

        internal Expression DifferentNode(
            GraphSourceDescriptor source,
            Expression row
        ) => MySqlGraphEndpointMembership.DifferentClaim(_scope.Protection.Descriptor.Sources, source, row, Source);

        internal Expression DifferentOriginal(
            GraphSourceDescriptor source,
            Expression row
        ) => MySqlGraphOriginalIdentity.DifferentClaim(_scope.Protection.Descriptor, source, row, Source);

        internal Expression Present(
            GraphAdjacencyTableRole role,
            MySqlGraphMutationTable table,
            Func<IProperty, Expression> value
        )
        {
            var adjacency = _scope.Protection.Descriptor.Adjacency!;

            if (role is GraphAdjacencyTableRole.CompactNode)
            {
                Expression result = Expression.Constant(false);

                // WHY: Present folds adjacency.Endpoints operands into the native expression tree in their current
                // order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < adjacency.Endpoints.Count; index++)
                {
                    var endpoint = adjacency.Endpoints[index];

                    if (endpoint.Side is not GraphAdjacencyEndpointSide.Node)
                    {
                        continue;
                    }

                    var source = _scope.Protection.Descriptor.Sources.Single(candidate =>
                        candidate.Path == endpoint.NodeSourcePath);

                    var root = Source(source);
                    var node = Expression.Parameter(root.ElementType, "node");
                    var predicate = Witness(source, node, endpoint.PrincipalTuple, endpoint.WitnessTuple, value);

                    for (var component = 0; component < source.Key!.Components.Count; component++)
                    {
                        predicate = Expression.AndAlso(
                            predicate,
                            MySqlGraphProjection.Equal(
                                MySqlGraphProjection.Component(source.Key, component, node),
                                value(table.Property("N" + component.ToString(CultureInfo.InvariantCulture)))));
                    }

                    result = Expression.OrElse(
                        result,
                        MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, node)));
                }

                return result;
            }

            if (role is GraphAdjacencyTableRole.MultiArc)
            {
                var owner = Role(GraphAdjacencyTableRole.MultiOwner);
                var ownerRow = Expression.Parameter(owner.Query.ElementType, "owner");
                var predicate = MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(ownerRow, owner.Cursor.Table.Property("Kind")),
                    value(table.Property("Kind")));

                var edge = _scope.Protection.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge);

                for (var component = 0; component < edge.Key!.Components.Count; component++)
                {
                    var name = "L" + component.ToString(CultureInfo.InvariantCulture);
                    predicate = Expression.AndAlso(
                        predicate,
                        MySqlGraphProjection.Equal(
                            MySqlGraphProjection.Property(ownerRow, owner.Cursor.Table.Property(name)),
                            value(table.Property(name))));
                }

                predicate = Expression.AndAlso(
                    predicate,
                    Present(
                        GraphAdjacencyTableRole.MultiOwner,
                        owner.Cursor.Table,
                        property => MySqlGraphProjection.Property(ownerRow, property)));

                return MySqlGraphSourceQuery.Any(owner.Query, Expression.Lambda(predicate, ownerRow));
            }

            if (role is not GraphAdjacencyTableRole.CompactOriginal
                && adjacency.Tables.Any(candidate => candidate.Role is GraphAdjacencyTableRole.CompactOriginal))
            {
                var map = Role(GraphAdjacencyTableRole.CompactOriginal);
                var mapRow = Expression.Parameter(map.Query.ElementType, "originalMap");
                var predicate = MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(mapRow, map.Cursor.Table.Property("Original")),
                    value(table.Property("Original")));

                predicate = Expression.AndAlso(
                    predicate,
                    Present(
                        GraphAdjacencyTableRole.CompactOriginal,
                        map.Cursor.Table,
                        property => MySqlGraphProjection.Property(mapRow, property)));

                return MySqlGraphSourceQuery.Any(map.Query, Expression.Lambda(predicate, mapRow));
            }

            Expression exists = Expression.Constant(false);

            // WHY: Present folds adjacency.Originals operands into the native expression tree in their current order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < adjacency.Originals.Count; index++)
            {
                var original = adjacency.Originals[index];

                // WHY: Present folds original.SourcePaths operands into the native expression tree in their current
                // order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var path = 0; path < original.SourcePaths.Count; path++)
                {
                    var source = _scope.Protection.Descriptor.Sources.Single(candidate =>
                        candidate.Path == original.SourcePaths[path]);

                    var root = Source(source);
                    var row = Expression.Parameter(root.ElementType, "original");
                    var predicate = Witness(source, row, original.ScopedPrincipalTuple, original.WitnessTuple, value);

                    if (table.Metadata.FindProperty("Source") is { } selector)
                    {
                        predicate = Expression.AndAlso(
                            predicate,
                            MySqlGraphProjection.Equal(
                                value(selector),
                                Expression.Constant(original.Slot, selector.ClrType)));
                    }

                    if (_scope.Protection.Descriptor.IsMultigraph)
                    {
                        for (var component = 0; component < source.Key!.Components.Count; component++)
                        {
                            predicate = Expression.AndAlso(
                                predicate,
                                MySqlGraphProjection.Equal(
                                    MySqlGraphProjection.Component(source.Key, component, row),
                                    value(table.Property("L" + component.ToString(CultureInfo.InvariantCulture)))));
                        }
                    }

                    exists = Expression.OrElse(
                        exists,
                        MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, row)));
                }
            }

            return exists;
        }

        private IQueryable Source(
            GraphSourceDescriptor source
        )
        {
            if (!_sources.TryGetValue(source, out var current))
            {
                current = _scope.OpenSource(source);
                _sources.Add(source, current);
            }

            return current.CurrentQuery();
        }

        private (RoleCursor Cursor, IQueryable Query) Role(
            GraphAdjacencyTableRole role
        )
        {
            if (!_roles.TryGetValue(role, out var cursor))
            {
                cursor = new RoleCursor(
                    _scope,
                    _generation
                    ?? throw Invalid("Stored membership requires its actual protected generation."),
                    role);

                _roles.Add(role, cursor);
            }

            return (cursor, cursor.CurrentQuery());
        }

        private static Expression Witness(
            GraphSourceDescriptor source,
            ParameterExpression row,
            IReadOnlyList<GraphPropertyDescriptor> principal,
            IReadOnlyList<GraphPropertyDescriptor> witness,
            Func<IProperty, Expression> value
        )
        {
            Expression result = Expression.Constant(true);

            for (var index = 0; index < principal.Count; index++)
            {
                // Actual compiler aliases retain their complete physical tuple. Never infer a
                // property from a CLR key name or treat an omitted sparse witness as a match.
                var property = principal[index].Metadata;

                if (!source
                    .Metadata
                    .GetProperties()
                    .Contains(property))
                {
                    var store = StoreObjectIdentifier.Table(
                        source.Metadata.GetTableName()!,
                        source.Metadata.GetSchema());

                    var column = property.GetColumnName(store);
                    property = source
                        .Metadata
                        .GetProperties()
                        .Single(candidate => candidate.GetColumnName(store) == column);
                }

                result = Expression.AndAlso(
                    result,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(row, property),
                        value(witness[index].Metadata)));
            }

            return result;
        }
    }
}
