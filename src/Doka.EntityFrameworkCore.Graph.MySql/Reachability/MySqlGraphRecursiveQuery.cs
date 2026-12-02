namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Executes a flat native identity fixpoint and its predeclared complete status row.</summary>
internal static partial class MySqlGraphRecursiveQuery
{
    internal static async ValueTask<GraphReachabilityExploration> ExecuteAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphRecursiveShape shape,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        execution.Checkpoint(cancellationToken);
        var start = await source
            .InspectNodeAsync(request.Source, execution, cancellationToken)
            .ConfigureAwait(false);

        var target = await source
            .InspectNodeAsync(request.Target, execution, cancellationToken)
            .ConfigureAwait(false);

        if (!start.Exists
            || !target.Exists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
        }

        var session = source.GetInitializedSession(execution, cancellationToken);
        RequireServer(session.RuntimeFacts);
        var header = request.Binding.Descriptor.Workset.Model.FindEntityType(
                request.Binding.Descriptor.Workset.HeaderEntityName)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The model has no predeclared native recursive status root.");

        var sql = new Statement(session, shape, request.Binding.Descriptor.Kind);
        var text = sql.Build(request.Binding.GraphInstance, request.Source, request.Target, request.Direction, header);
        MySqlGraphRecursiveResult result;
        execution.Retain(2);

        try
        {
            result = await ReadStatusAsync(session, text, sql.Parameters, header, cancellationToken)
                .ConfigureAwait(false);

            // WHY: MariaDB may return partial recursive rows with warning 1931. No intervening
            // table statement may clear its diagnostics, and max_error_count may hide stored warning rows.
            await RequireNoWarningsAsync(session, cancellationToken)
                .ConfigureAwait(false);

            session.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, 2, primary));

            throw;
        }

        execution.Release(2);
        execution.Checkpoint(cancellationToken);

        return new GraphReachabilityExploration(result.RequireAnswer(), GraphStopReason.Completed);
    }

    private static async ValueTask<MySqlGraphRecursiveResult> ReadStatusAsync(
        MySqlGraphSession session,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        IEntityType header,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        MySqlGraphRecursiveResult? result = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            var values = reader.DbDataReader;

            if (!await values
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Incomplete();
            }

            result = new MySqlGraphRecursiveResult(
                MySqlGraphRecursiveResult.Read(values, 0, header, "GraphExists"),
                MySqlGraphRecursiveResult.Read(values, 1, header, "SourceExists"),
                MySqlGraphRecursiveResult.Read(values, 2, header, "TargetExists"),
                MySqlGraphRecursiveResult.Read(values, 3, header, "Reachable"),
                MySqlGraphRecursiveResult.Read(values, 4, header, "EndpointIntegrityValid"));

            if (await values
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Incomplete();
            }
        }
        catch (MySqlException primary) when (!session.RuntimeFacts.IsMariaDb && primary.Number == 3636)
        {
            // WHY: MySQL aborts the statement instead of returning MariaDB's warning-truncated
            // relation. Neither an exact nor an exploratory call may publish a partial answer.
            failure = new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native recursive statement exceeded its server recursion limit.",
                primary);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result ?? throw Incomplete();
    }

    private static async Task RequireNoWarningsAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(session, "SELECT @@warning_count", null, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.DbDataReader.GetInt64(0) != 0)
            {
                throw Incomplete();
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    private static void RequireServer(
        MySqlGraphRuntimeFacts facts
    )
    {
        // WHY: MDEV-31214 fixed silent recursion truncation in10.11.5 and11.0.3.
        // Later branches inherit that diagnostic contract; native warning checks still run per query.
        if (facts.Capabilities.HasCompleteRecursiveDiagnostics)
        {
            return;
        }

        throw new GraphQueryException(
            GraphQueryFailureReason.QualificationUndetermined,
            "This native server has no qualified recursive completeness and diagnostics profile.");
    }

    private static GraphQueryException Incomplete() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "The native recursive statement did not establish a complete diagnostic-free result.");
}
