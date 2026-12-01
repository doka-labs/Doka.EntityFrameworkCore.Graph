namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderScalabilityTests
{
    /// <summary>
    /// Explains exact first/continued adjacency source batches before their native roots are released.
    /// </summary>
    [Theory(SkipTestWithoutData = true, Explicit = true)]
    [Trait("Lane", "Load")]
    [MemberData(nameof(ExplainTargets))]
    public async Task LongCountAsync_Adjacency100K_ReportsNativeFirstAndContinuedBatchPlans(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var services = new ScaleServices();
        var capture = false;
        var explain = new GraphSourceExplainObserver(
            "EXPLAIN (FORMAT JSON) ",
            JsonValueKind.Array,
            command =>
            {
                // WHY: The observer reads the live capture gate; it is armed only after awaited setup has completed.
                // ReSharper disable once AccessToModifiedClosure
                if (!capture
                    || !command
                        .CommandText
                        .TrimStart()
                        .StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
                    || !command.CommandText.Contains("\"ScaleEdges\"", StringComparison.Ordinal)
                    || !command.CommandText.Contains("\"ScaleNodes\"", StringComparison.Ordinal)
                    || !command.CommandText.Contains("\"Sequence\"", StringComparison.Ordinal))
                {
                    return null;
                }

                for (var index = 0; index < command.Parameters.Count; index++)
                {
                    if (command.Parameters[index].Value is long and > 128)
                    {
                        return "neighbor-continued";
                    }
                }

                return "neighbor-first";
            },
            static parameter => (parameter as NpgsqlParameter)?.NpgsqlDbType.ToString(),
            static _ => null);

        await using var host = database.CreateContext<ScaleContext>(options =>

            // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using scope.
            // ReSharper disable once AccessToDisposedClosure
            services.CreateContext(options, adjacency: true, explain));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await GraphScalabilityWorkload.SeedAsync(host, 100_000, postgres: true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var columns = await CatalogRowsAsync(
            host,
            """
            SELECT table_name,column_name,data_type,udt_name
            FROM information_schema.columns
            WHERE table_schema=current_schema() AND table_name IN
            ('ScaleEdges','ScaleAdjMultiArc','ScaleAdjMultiOwner')
            ORDER BY table_name,ordinal_position
            """,
            cancellationToken);

        var indexes = await CatalogRowsAsync(
            host,
            """
            SELECT tablename,indexname,indexdef
            FROM pg_indexes
            WHERE schemaname=current_schema() AND tablename IN
            ('ScaleEdges','ScaleAdjMultiArc','ScaleAdjMultiOwner')
            ORDER BY tablename,indexname
            """,
            cancellationToken);

        var mapped = host
            .Model
            .GetEntityTypes()
            .Where(entity => entity.GetTableName()
                is "ScaleEdges" or "ScaleAdjMultiArc" or "ScaleAdjMultiOwner")
            .SelectMany(entity => entity
                .GetProperties()
                .Select(property => new
                {
                    Table = entity.GetTableName(),
                    Property = property.Name,
                    ClrType = property.ClrType.FullName,
                    StoreType = property.GetColumnType(),
                }))
            .ToArray();

        capture = true;

        // Act
        long count;

        try
        {
            count = await graph
                .IncomingNeighborsOf(5L)
                .LongCountAsync(cancellationToken);
        }
        catch
        {
            EmitPlans();

            throw;
        }

        var plans = explain.Diagnostics;
        EmitPlans();

        // Assert
        Assert.Equal(99_998L, count);
        Assert.Equal(
            s_expectedProviderScalability1,
            plans
                .Select(plan => plan.Shape)
                .OrderBy(shape => shape, StringComparer.Ordinal));

        Assert.All(
            plans,
            plan =>
            {
                Assert.NotNull(plan.Json);
                Assert.Null(plan.NativeError);
                Assert.Null(plan.DiagnosticError);
                Assert.Matches("SELECT count\\(\\*\\)\\s+FROM \\\"ScaleAdjMultiArc\\\"", plan.Sql);
                Assert.Matches("SELECT count\\(\\*\\)\\s+FROM \\\"ScaleAdjMultiOwner\\\"", plan.Sql);
            });

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());

        void EmitPlans()
        {
            try
            {
                _output.WriteLine(
                    "GRAPH_SCALABILITY_PLAN "
                    + JsonSerializer.Serialize(
                        new
                        {
                            Target = target,
                            Layout = "adjacency",
                            Edges = 100_000,
                            Plans = explain.Diagnostics,
                            Columns = columns,
                            Indexes = indexes,
                            Model = mapped,
                            MeasurementBoundary = "dedicated diagnostic rerun; "
                                + "EXPLAIN commands are absent from measured workloads",
                        }));
            }
            catch (Exception)
            {
                // WHY: Diagnostic output must not replace the original native execution failure.
            }
        }
    }
}
