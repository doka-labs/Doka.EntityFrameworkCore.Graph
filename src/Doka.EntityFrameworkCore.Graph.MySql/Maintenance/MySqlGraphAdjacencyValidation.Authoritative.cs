namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphAdjacencyValidation
{
    private static async Task InspectAuthoritativeStructureAsync<TGraphKey, TNodeKey, TEdgeKey>(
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
                List<MySqlGraphParameter> parameters = [];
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

    private static async Task InspectNodeIdentityPageAsync<TGraphKey, TNodeKey, TEdgeKey>(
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

    private static async Task InspectOriginalIdentityPageAsync<TGraphKey, TNodeKey, TEdgeKey>(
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

    private static async Task InspectEndpointParticipationAsync<TGraphKey, TNodeKey, TEdgeKey>(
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
}
