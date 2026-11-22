namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Reports matched complete native workloads, without hardware-dependent acceptance thresholds.</summary>
public sealed class DynamicReachabilityWorkloadTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public DynamicReachabilityWorkloadTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets named topologies and distinct read/write mixes on each existing selected engine.</summary>
    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var shape in new[] { "chain", "diamonds", "layers", "scc" })
                {
                    foreach (var mix in new[] { "read-heavy", "balanced", "write-heavy" })
                    {
                        cases.Add(targets[index].Alias, shape, mix);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Includes native input validation, tree build/maintenance, writes and rollback in each report.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task CreateContext_MatchedColdWarmAndWriteWorkloads_ReportTotalObservedCosts(
        string target,
        string shape,
        string mix
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7 });

            for (var node = 1; node <= 24; node++)
            {
                setup.Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = node,
                        Enabled = true,
                    });
            }

            for (var node = 1; node < 16; node++)
            {
                setup.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = node,
                        ToId = node + 1,
                    });

                if (shape is "diamonds" or "layers"
                    && node + 2 <= 16)
                {
                    setup.Add(
                        new NativeEdge
                        {
                            GraphId = 7,
                            FromId = node,
                            ToId = node + 2,
                        });
                }

                if (shape is "layers"
                    && node + 4 <= 16)
                {
                    setup.Add(
                        new NativeEdge
                        {
                            GraphId = 7,
                            FromId = node,
                            ToId = node + 4,
                        });
                }

                if (shape is "scc")
                {
                    setup.Add(
                        new NativeEdge
                        {
                            GraphId = 7,
                            FromId = node + 1,
                            ToId = node,
                        });
                }
            }

            await setup.SaveChangesAsync(cancellationToken);
        }

        var readCount = mix switch { "read-heavy" => 4, "balanced" => 2, _ => 1 };
        var writeCount = mix switch { "write-heavy" => 3, "balanced" => 2, _ => 1 };
        var facts = new List<bool>();
        var reports = new List<object>();

        // Act
        for (var strategy = -1; strategy < 5; strategy++)
        {
            await using var host = database.CreateContext();
            using var observation = database.Probe.Observe();
            await using var transaction = await host.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var wireBefore = await SessionBytesAsync(host, cancellationToken);
            var graph = host
                .Graph<NativeDirectedGraph>()
                .InGraph(7L);

            var study = strategy < 0
                ? null
                : new NativeDynamicReachabilityStudy(
                    host,
                    (StudyReachabilityStrategy)strategy);

            var observations = 0;

            async Task<bool> Pair(
                long from,
                long to,
                CancellationToken operationCancellationToken
            )
            {
                observations++;
                var result = study is null
                    ? await graph.CanReachAsync(from, to, operationCancellationToken)
                    : await study.ReachableAsync(from, to, operationCancellationToken);

                return result;
            }

            facts.Add(await Pair(1, 16, operationCancellationToken: cancellationToken));

            for (var round = 0; round < 2; round++)
            {
                for (var read = 0; read < readCount; read++)
                {
                    facts.Add(
                        await Pair(
                            read % 2 == 0
                                ? 1
                                : 8,
                            16,
                            operationCancellationToken: cancellationToken));

                    facts.Add(!await Pair(1, 24, operationCancellationToken: cancellationToken));
                }

                for (var write = 0; write < writeCount; write++)
                {
                    await graph
                        .Mutations()
                        .AddEdgeAsync(16, 24, cancellationToken);

                    facts.Add(await Pair(1, 24, operationCancellationToken: cancellationToken));
                    await graph
                        .Mutations()
                        .Edge(16, 24)
                        .RemoveAsync(cancellationToken);

                    facts.Add(!await Pair(1, 24, operationCancellationToken: cancellationToken));
                }
            }

            var wireAfter = await SessionBytesAsync(host, cancellationToken);
            var storage = await StorageBytesAsync(host, cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            var commands = database.Probe.Commands;
            reports.Add(
                new
                {
                    Engine = target,
                    Shape = shape,
                    Mix = mix,
                    Strategy = strategy < 0
                        ? "native-public-reference"
                        : ((StudyReachabilityStrategy)strategy).ToString(),
                    StudyReachabilityIndex.Seed,
                    Nodes = 24,
                    PairCalls = observations,
                    GraphWriteCalls = writeCount * 4,
                    NativeCommands = commands.Count,
                    SqlCharacters = commands.Sum(command => (long)command.Sql.Length),
                    NativeParameterCount = commands.Sum(command => (long)command.Parameters.Count),
                    SessionBytesReceived = wireAfter.Received - wireBefore.Received,
                    SessionBytesSent = wireAfter.Sent - wireBefore.Sent,
                    WireProbeLimit = "same session; includes status probe response; excludes rollback message",
                    EstimatedDatabaseDataBytes = storage.Data,
                    EstimatedDatabaseIndexBytes = storage.Index,
                    StorageLimit = "native information_schema allocation estimate for all fixture tables",
                    DiagnosticAdoStatementsOutsideEfProbe = 3,
                    ForUpdateCommands = commands.Count(command => command.Sql.Contains(
                        "FOR UPDATE",
                        StringComparison.OrdinalIgnoreCase)),
                    WorkspaceCreateCommands = commands.Count(command => command.Sql.Contains(
                        "CREATE TEMPORARY",
                        StringComparison.OrdinalIgnoreCase)),
                    ValidationRows = study?.ValidationRows ?? 0,
                    Validations = study?.Validations ?? 0,
                    LogicalNativeIdentityBytes = (study?.Validations ?? 0) * 1L
                        + (study?.ValidationNodeRows ?? 0) * 8L
                        + (study?.ValidationEdgeRows ?? 0) * 24L,
                    SiEdgeUpdates = study?.MutationUpdates ?? 0,
                    NativeInputGraphCopies = study is null
                        ? 0
                        : 1,
                    IncidenceLists = study is null
                        ? 0
                        : 2,
                    Trees = study?.Index.TreeCount ?? 0,
                    ParentEntries = study?.Index.RetainedParentEntries ?? 0,
                    ReachableEntries = study?.Index.RetainedReachableEntries ?? 0,
                    RepresentativeEntries = study?.Index.RepresentativeCount ?? 0,
                    PersistentStudyTables = 0,
                    StudyTemporaryTables = 0,
                    SupportDecisions = study?.Index.SupportDecisions ?? 0,
                    ResidualSearches = study?.Index.ResidualSearches ?? 0,
                    SiRebuilds = study?.Index.Rebuilds ?? 0,
                    SiRepairs = study?.Index.Repairs ?? 0,
                });
        }

        await using var check = database.CreateContext();
        var remaining = await check
            .Set<NativeEdge>()
            .CountAsync(
                edge => edge.GraphId == 7
                    && edge.FromId == 16
                    && edge.ToId == 24,
                cancellationToken);

        // Assert
        Assert.All(facts, Assert.True);
        Assert.Equal(0, remaining);
        Assert.Equal(0, database.Probe.OpenReaders);

        // WHY: Reports are stable indexed diagnostic records, emitted only after functional assertions.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < reports.Count; index++)
        {
            _output.WriteLine(JsonSerializer.Serialize(reports[index]));
        }
    }

    private static async Task<(long Received, long Sent)> SessionBytesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = "SHOW SESSION STATUS WHERE Variable_name IN ('Bytes_received', 'Bytes_sent')";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        long received = 0;
        long sent = 0;

        while (await reader.ReadAsync(cancellationToken))
        {
            var value = Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture);

            if (reader.GetString(0) is "Bytes_received")
            {
                received = value;
            }
            else
            {
                sent = value;
            }
        }

        return (received, sent);
    }

    private static async Task<(long Data, long Index)> StorageBytesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SELECT COALESCE(SUM(DATA_LENGTH),0),COALESCE(SUM(INDEX_LENGTH),0) FROM information_schema.TABLES
        WHERE TABLE_SCHEMA=DATABASE()
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        return (Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
            Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture));
    }
}
