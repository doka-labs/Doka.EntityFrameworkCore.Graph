namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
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

    // WHY: Reader adoption, post-read guards and reservations share one async frame; row decoding stays synchronous.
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
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var reserved = false;

        try
        {
            processing.RequireScalarCurrent(protection.Frame, cancellationToken);
            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);
            execution.Retain((long)expectedRows + 1);
            reserved = true;
            var seen = new bool[expectedRows];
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
                InspectSourceRow(native, source, protection, collector, page, seen);
            }

            if (await native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The structural scalar producer returned another native result set.");
            }

            inputs.Dependency.RequireCurrent(protection.Frame, protection.Descriptor);

            InspectMissingSourceRows(seen, collector);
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
}
