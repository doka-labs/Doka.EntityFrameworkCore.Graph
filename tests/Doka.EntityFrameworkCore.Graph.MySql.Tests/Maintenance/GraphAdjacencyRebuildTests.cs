namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Executes actual public protected rebuilds and read-only inspections against installed native roles.
/// </summary>
public sealed partial class GraphAdjacencyRebuildTests
{
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencyRebuildTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Uses every requested layout and both original identity forms on each selected server.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Selects malformed structure, missing nodes and physically retained filtered endpoints.</summary>
    public static TheoryData<string, string, bool, string> AuthoritativeProblems
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        foreach (var problem in new[] { "kind", "absent-endpoint", "filtered-endpoint" })
                        {
                            cases.Add(target.Alias, layout, named, problem);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses both compact-node layouts and both logical original forms.</summary>
    public static TheoryData<string, string, bool> CompactNodeLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "nodes", "both" })
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    private static async Task<bool> RebuildAndValidateAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await graph.RebuildAsync(cancellationToken);
        var report = await graph.ValidateAsync(cancellationToken);

        return report.IsValid;
    }

    private static async Task<(bool Valid, GraphRebuildReadiness Readiness, GraphValidationCode[] Codes)>
        InspectMalformedAsync<TEdgeKey>(
            GraphScope<long, string, TEdgeKey> graph,
            CancellationToken cancellationToken
        )
        where TEdgeKey : notnull
    {
        var report = await graph.ValidateAsync(cancellationToken);
        var plan = await graph.PlanRebuildAsync(cancellationToken);

        return (report.IsValid, plan.Readiness, report
            .Findings
            .Select(finding => finding.Code)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());
    }

    private static async Task<(bool Valid, GraphRebuildReadiness Readiness)> PreviewAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var report = await graph.ValidateAsync(cancellationToken);
        var preview = await graph.PlanRebuildAsync(cancellationToken);

        return (report.IsValid, preview.Readiness);
    }

    private static async Task<Roundtrip> ExerciseAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        NativeContext context,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var before = await graph.ValidateAsync(cancellationToken);
        var preview = await graph.PlanRebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var first = await graph.ValidateAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var second = await graph.ValidateAsync(cancellationToken);
        List<ulong> generations = [];
        List<int> coverage = [];
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT `Generation`, `CoverageValidated` FROM `Maint_Generation` WHERE `S0` = 7
        ORDER BY `Generation`
        """;

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                generations.Add(reader.GetFieldValue<ulong>(0));
                coverage.Add(reader.GetByte(1));
            }
        }

        command.CommandText = "SELECT `ActiveGeneration`, `TargetGeneration` FROM `Maint_Scope` WHERE `S0` = 7";
        ulong active;
        ulong? target;

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The public rebuild did not produce its actual header.");
            }

            active = reader.GetFieldValue<ulong>(0);
            target = reader.IsDBNull(1)
                ? null
                : reader.GetFieldValue<ulong>(1);
        }

        var nodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes`",
            cancellationToken);

        var originals = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintOriginals`",
            cancellationToken);

        return new Roundtrip(
            before.IsValid,
            first.IsValid,
            second.IsValid,
            preview.Readiness,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            generations.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            coverage.ToArray(),
            active,
            target,
            nodes,
            originals);
    }

    /// <summary>Records real EF scalar result columns separately from the unchanged physical SQL root.</summary>
    private sealed class CurrentSourceColumns : DbCommandInterceptor
    {
        internal List<string[]> Returned { get; } = [];
        internal List<string> Sql { get; } = [];

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("FROM `MaintNodes` AS p", StringComparison.Ordinal)
                && command.CommandText.Contains(") AS `wire`", StringComparison.Ordinal))
            {
                var columns = new string[result.FieldCount];

                for (var index = 0; index < columns.Length; index++)
                {
                    columns[index] = result.GetName(index);
                }

                Returned.Add(columns);
                Sql.Add(command.CommandText);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed record Roundtrip(
        bool BeforeValid,
        bool FirstValid,
        bool SecondValid,
        GraphRebuildReadiness Readiness,
        ulong[] Generations,
        int[] Coverage,
        ulong Active,
        ulong? Target,
        long NodeRows,
        long OriginalRows
    );
}
