namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks actual native publication evidence independently of intercepted affected-row reports.</summary>
public sealed class GraphAdjacencyPublicationEvidenceTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencyPublicationEvidenceTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    public static TheoryData<string, int> ReportedEffects
    {
        get
        {
            var cases = new TheoryData<string, int>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, 0);
                cases.Add(target.Alias, -1);
                cases.Add(target.Alias, 2);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(ReportedEffects))]
    public async Task CompletedNativeInsertUsesActualContributionDespiteAnomalousReport(
        string target,
        int reported
    )
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(_servers, target, "native", true, token);
        var probe = new PublicationReports { Reported = reported };
        await using var context = database.CreateContext(interceptor: probe);
        await context.Database.OpenConnectionAsync(token);
        await using var transaction =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        var graph = context
            .Graph<MaintenanceFixture.NamedGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(token);
        var original = await context
            .Set<MaintenanceFixture.Original>()
            .SingleAsync(row => row.StorageId == Guid.Parse("AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA"), token);

        original.From = "lonely";
        probe.Enabled = true;

        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, token);

        probe.Enabled = false;
        var report = await graph
            .Maintenance()
            .ValidateAsync(token);

        Assert.Equal(1, saved);
        Assert.True(probe.Completed > 0);
        Assert.True(probe.OwnerProofReads > 0);
        Assert.True(report.IsValid);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ZeroReportedInsertPreservesLaterActualProofReaderFailure(
        string target
    )
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(_servers, target, "native", true, token);
        var primary = new InvalidOperationException("The native publication proof reader failed.");
        var probe = new PublicationReports { ReaderFailure = primary };
        await using var context = database.CreateContext(interceptor: probe);
        await context.Database.OpenConnectionAsync(token);
        await using var transaction =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        var graph = context
            .Graph<MaintenanceFixture.NamedGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(token);
        var original = await context
            .Set<MaintenanceFixture.Original>()
            .SingleAsync(row => row.StorageId == Guid.Parse("AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA"), token);

        original.From = "lonely";
        probe.Enabled = true;

        var failure =
            await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(context.SaveChangesAsync, token));

        probe.Enabled = false;
        Assert.Same(primary, failure);
        Assert.True(probe.Completed > 0);
        Assert.True(probe.OwnerProofReads > 0);
        Assert.NotNull(GraphFailures.Inspect(failure!));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompletedCandidateInsertWithZeroReportRequiresActualCurrentPageProof(
        string target
    )
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(_servers, target, "native", true, token);
        var probe = new PublicationReports { Enabled = true };
        await using var context = database.CreateContext(interceptor: probe);
        await context.Database.OpenConnectionAsync(token);
        await using var transaction =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        var graph = context
            .Graph<MaintenanceFixture.NamedGraph>()
            .InGraph(7L)
            .Structural();

        var receipt = await graph.RebuildAsync(token);

        probe.Enabled = false;
        var report = await graph
            .Maintenance()
            .ValidateAsync(token);

        Assert.True(probe.Completed > 0);
        Assert.NotEmpty(receipt.Targets);
        Assert.True(report.IsValid);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SuppressedCandidateInsertCannotClaimCoverageFromZeroReportedEffect(
        string target
    )
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(_servers, target, "native", true, token);
        var probe = new PublicationReports
        {
            Enabled = true,
            SuppressArcs = true,
        };

        await using var context = database.CreateContext(interceptor: probe);
        await context.Database.OpenConnectionAsync(token);
        await using var transaction =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        var failure = await Record.ExceptionAsync(() => context
            .Graph<MaintenanceFixture.NamedGraph>()
            .InGraph(7L)
            .RebuildAsync(token));

        probe.Enabled = false;
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(probe.Completed > 0);
        Assert.Equal(
            0L,
            await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `Maint_Generation` WHERE `CoverageValidated` = 1",
                token));

        Assert.NotNull(GraphFailures.Inspect(failure!));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private sealed class PublicationReports : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        internal int Reported { get; init; }
        internal bool SuppressArcs { get; init; }
        internal Exception? ReaderFailure { get; init; }
        internal int Completed { get; private set; }
        internal int OwnerProofReads { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken
        )
        {
            if (Enabled
                && SuppressArcs
                && IsArcInsert(command.CommandText))
            {
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken
        )
        {
            if (Enabled
                && (IsArcInsert(command.CommandText)
                    || command.CommandText.StartsWith("INSERT INTO `Maint_MultiOwner`", StringComparison.Ordinal)))
            {
                Completed++;
                return ValueTask.FromResult(Reported);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken
        )
        {
            if (Enabled
                && Completed > 0
                && command.CommandText.StartsWith(
                    "SELECT 1 FROM `Maint_MultiOwner`",
                    StringComparison.Ordinal))
            {
                OwnerProofReads++;

                if (ReaderFailure is { } failure)
                {
                    throw failure;
                }
            }

            return ValueTask.FromResult(result);
        }

        private static bool IsArcInsert(
            string sql
        ) =>
            sql.StartsWith("INSERT INTO `Maint_MultiArc`", StringComparison.Ordinal);
    }
}
