namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyRebuild
{
    private static async Task PublishAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var target = protection.GenerationState.TargetGeneration
            ?? throw Invalid("The checked rebuild lost its actual owned target.");

        var generations = protection.Table(GraphAdjacencyTableRole.Generation);

        // WHY: PublishAsync walks protection.GenerationState.Generations in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            var identity = protection.ScopeValues(generations);
            identity.Add(generations.Property("Generation"), protection.GenerationState.Generations[index]);
            identity.Add(generations.Property("ShapeFormat"), scope.ShapeFormat);
            identity.Add(generations.Property("ShapeDigest"), scope.ShapeDigest.ToArray());
            identity.Add(generations.Property("ShapeDocument"), scope.ShapeDocument.ToArray());
            var observed =
                scope.ObservedGenerations.Single(row =>
                    row.Generation == protection.GenerationState.Generations[index]);

            identity.Add(generations.Property("CoverageValidated"), observed.Coverage);
            List<MySqlGraphParameter> parameters = [];

            if (observed.Coverage == 1)
            {
                await RequireExactTupleAsync(protection, generations, identity, parameters, cancellationToken)
                    .ConfigureAwait(false);

                continue;
            }

            var assignments = generations.Assign(
                new Dictionary<IProperty, object?>
                {
                    [generations.Property("CoverageValidated")] = (byte)1,
                },
                parameters);

            var predicate = generations.Match(identity, parameters);
            protection.BeforeEffect();
            var affected = await MySqlGraphCommand
                .ExecuteAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    $$"""UPDATE {{generations.Address}} SET {{assignments}} WHERE {{predicate}}""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: Only an actual coverage transition is updated. Retained coverage1 is read
            // back separately, so affected-row reporting options cannot turn it into false absence.
            if (affected != 1)
            {
                throw Invalid("The checked retained generation lost its exact full-shape publication address.");
            }

            // WHY: A reported affected count is not the final coverage witness. Check the actual
            // complete new tuple before it can participate in active publication.
            identity[generations.Property("CoverageValidated")] = (byte)1;
            await RequireExactTupleAsync(protection, generations, identity, [], cancellationToken)
                .ConfigureAwait(false);
        }

        var header = protection.Table(GraphAdjacencyTableRole.Scope);
        List<MySqlGraphParameter> headerParameters = [];
        var (expected, publishedValues, set, where) = HeaderPublication(scope, header, target, headerParameters);
        await scope
            .RecheckInstanceAsync(cancellationToken)
            .ConfigureAwait(false);

        protection.BeforeEffect();
        var published = await MySqlGraphCommand
            .ExecuteAsync(
                protection.Frame.Lease,
                protection.Frame.Execution,
                $$"""UPDATE {{header.Address}} SET {{set}} WHERE {{where}}""",
                headerParameters,
                cancellationToken)
            .ConfigureAwait(false);

        if (published != 1)
        {
            throw Invalid("The checked rebuild no longer owns the exact target and old active publication tuple.");
        }

        foreach (var (property, value) in publishedValues)
        {
            expected[property] = value;
        }

        await RequireExactTupleAsync(protection, header, expected, [], cancellationToken)
            .ConfigureAwait(false);

        scope.MarkPublished();
    }

    /// <summary>Binds the guarded header update from the old snapshot to the active target publication.</summary>
    private static (Dictionary<IProperty, object?> Expected, Dictionary<IProperty, object?> Published, string Set,
        string Where) HeaderPublication(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            MySqlGraphMutationTable header,
            ulong target,
            List<MySqlGraphParameter> headerParameters
        )
    {
        var expected = Snapshot(scope.Header.BeforeValues);
        expected[header.Property("TargetGeneration")] = target;
        expected[header.Property("TargetShape")] = scope.ShapeDigest.ToArray();
        var protection = scope.Protection;
        var online = protection.Descriptor.Adjacency!.Declaration.OnlineRebuild;
        var capturing = online && protection.GenerationState.IsPartialOnlineGeneration(target);
        var publishedValues = GraphAdjacencyMaintenance.ActivePublication(
            new MySqlGraphAdjacencyColumns(header),
            target,
            scope.ShapeDigest.ToArray(),
            capturing);

        if (online && !capturing)
        {
            for (var index = GraphAdjacencyMaintenance.ScopeFenceCount(false);
                index < GraphAdjacencyMaintenance.ScopeFenceCount(true);
                index++)
            {
                var property = header.Property(GraphAdjacencyMaintenance.ScopeFence(index));
                expected[property] = null;
                publishedValues.Add(property, null);
            }
        }

        var set = header.Assign(publishedValues, headerParameters);

        // Allocation advanced this exact counter once after the old header snapshot.
        var nextProperty = header.Property("NextGeneration");
        expected[nextProperty] = checked(target + 1);
        var where = header.Match(expected, headerParameters);

        return (expected, publishedValues, set, where);
    }

    private static async Task RequireExactTupleAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> identity,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var sql = $$"""
                SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Match(identity, parameters)}}
                 LOCK IN SHARE MODE
                """;

            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.DbDataReader.GetInt64(0) != 1)
            {
                throw Invalid("The checked metadata publication lost its exact complete native tuple.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();
    }

    private static Dictionary<IProperty, object?> Snapshot(
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var result = new Dictionary<IProperty, object?>(values.Count);

        foreach (var (property, value) in values)
        {
            result.Add(
                property,
                property
                    .GetKeyValueComparer()
                    .Snapshot(value));
        }

        return result;
    }

    private static async Task RequireDeclaredColumnsAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        CancellationToken cancellationToken
    )
    {
        var declared = DeclaredColumns.Collect(binding, requiredSources);
        var columns = await MySqlGraphNativeColumnFacts
            .ReadAsync(scope, declared.Addresses, cancellationToken)
            .ConfigureAwait(false);

        declared.RequireMatches(columns);
    }
}
