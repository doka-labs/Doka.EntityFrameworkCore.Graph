namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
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
        var reserved = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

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
}
