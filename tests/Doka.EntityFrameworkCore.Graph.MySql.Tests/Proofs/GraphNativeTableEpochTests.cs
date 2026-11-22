namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Rejects retained native table facts after a real transaction epoch has ended.</summary>
public sealed class GraphNativeTableEpochTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeTableEpochTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves the actual cache failure and conservative cleanup after native rollback.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RunAsync_CachedTableFacts_CannotSurviveOfficialNativeTransactionRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (701)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var table = new MySqlGraphMutationTable(
            context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual mapped instance table is absent."),
            context.GetService<ISqlGenerationHelper>());

        var original = host.GetDbTransaction();
        var unit = new NativeEpochUnit(binding, execution, table, database.Probe);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphMutationBoundaryRunner.RunAsync(unit, cancellationToken));

        await using var independent = database.CreateContext();
        await independent.Database.OpenConnectionAsync(cancellationToken);
        var remaining = await NativeIdsAsync(independent, cancellationToken);

        // Assert
        var primary = Assert.IsType<GraphQueryException>(failure);
        var boundary = Assert.IsType<MySqlGraphMutationBoundary>(unit.Boundary);
        var details = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(primary));
        Assert.Equal(GraphQueryFailureReason.SessionChanged, primary.Reason);
        Assert.Same(unit.CacheFailure, primary);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Equal(GraphRollbackDisposition.Unknown, details.Disposition);
        Assert.Equal(1, unit.CatalogsBeforeRollback);
        Assert.Equal(unit.CatalogsBeforeRollback, unit.CatalogsAfterCacheAttempt);
        Assert.Equal(0L, unit.ActualNativeActivityAfterRollback);
        Assert.Equal(new long[] { 701 }, remaining);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Same(original, host.GetDbTransaction());
        Assert.Null(original.Connection);
        Assert.True(boundary.EntryTransactionActive);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.MarkerRolledBack);
        Assert.False(boundary.MarkerReleased);
        Assert.False(boundary.CompletionValidated);
        Assert.False(boundary.FinalIdentityVerified);
        Assert.Null(boundary.FinalTransactionActive);
        Assert.True(boundary.CloseCompleted);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0, unit.ReconciliationAttempts);
        Assert.NotEmpty(boundary.CleanupFailures);
        Assert.Equal(boundary.CleanupFailures.Count, details.CleanupFailures.Count);

        for (var index = 0; index < boundary.CleanupFailures.Count; index++)
        {
            Assert.Same(boundary.CleanupFailures[index], details.CleanupFailures[index]);
            Assert.NotSame(primary, details.CleanupFailures[index]);
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(details.CleanupFailures[index])
                    .Reason);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<long[]> NativeIdsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT `Id` FROM `NativeGraphs` ORDER BY `Id`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new List<long>();

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetInt64(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    /// <summary>Uses the real shared runner without inventing any protected-state reconciliation.</summary>
    private sealed class NativeEpochUnit : IMySqlGraphMutationUnit<int>
    {
        private readonly NativeCommandProbe _probe;
        private readonly MySqlGraphMutationTable _table;

        public NativeEpochUnit(
            GraphBinding binding,
            GraphExecutionScope execution,
            MySqlGraphMutationTable table,
            NativeCommandProbe probe
        )
        {
            Binding = binding;
            Execution = execution;
            _table = table;
            _probe = probe;
        }

        internal MySqlGraphMutationBoundary? Boundary { get; private set; }
        internal Exception? CacheFailure { get; private set; }
        internal int CatalogsBeforeRollback { get; private set; }
        internal int CatalogsAfterCacheAttempt { get; private set; }
        internal long? ActualNativeActivityAfterRollback { get; private set; }
        internal int ReconciliationAttempts { get; private set; }

        /// <inheritdoc />
        public GraphBinding Binding { get; }

        /// <inheritdoc />
        public GraphExecutionScope Execution { get; }

        /// <inheritdoc />
        public async ValueTask<int> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            Boundary = scope.Boundary;
            await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                _table,
                [_table.Property(nameof(NativeGraphInstance.Id))],
                new Dictionary<IProperty, object?>(),
                null,
                MySqlGraphWriterLock.Share,
                cancellationToken);

            var data = read.RequireNativeReader();

            while (await data.ReadAsync(cancellationToken))
            {
                _ = data.GetInt64(0);
            }

            // WHY: Release read before the following parent proof/frame finalization (await
            // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
            var cache = scope.GetNativeTableFactsCache();
            await cache.RequireInnoDbAsync(_table, cancellationToken);
            await cache.RequireInnoDbAsync(_table, cancellationToken);
            CatalogsBeforeRollback = CountTableCatalogs();
            var native = scope.Lease.NativeTransaction
                ?? throw new InvalidOperationException("The actual native transaction is absent.");

            // WHY: Official native rollback ends the real epoch while leaving EF's wrapper stale.
            // Reuse the retained cache directly so an entrypoint-only guard cannot satisfy this test.
            await native.RollbackAsync(cancellationToken);

            // WHY: Observe the original open physical session without reattaching its officially
            // ended transaction. The stale EF wrapper is precisely what this counterexample tests.
            var actualActivity = await MySqlTestSessionFacts.ReadTransactionActiveAsync(
                Binding.Context,
                cancellationToken,
                (command, _) => command.Transaction = null);

            ActualNativeActivityAfterRollback = actualActivity
                ? 1L
                : 0L;

            try
            {
                await cache.RequireInnoDbAsync(_table, cancellationToken);
            }
            catch (Exception failure)
            {
                CacheFailure = failure;

                throw;
            }
            finally
            {
                CatalogsAfterCacheAttempt = CountTableCatalogs();
            }

            return 1;
        }

        /// <inheritdoc />
        public ValueTask QuiesceAsync(
            Exception? primary
        ) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            ReconciliationAttempts++;

            throw new InvalidOperationException("An ended native epoch cannot supply a reconciliation witness.");
        }

        /// <inheritdoc />
        public void Complete(
            MySqlGraphMutationScope scope
        ) => throw new InvalidOperationException("The retained table cache must reject the ended native epoch.");

        /// <inheritdoc />
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        // WHY: The projection ends at ENGINE; the native raw SQL starts its FROM clause on the next line.
        private int CountTableCatalogs() => _probe.Commands.Count(command => command.Sql.StartsWith(
            MySqlTestSessionFacts.IsMariaDb(Binding.Context)
                ? "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, TEMPORARY, ENGINE"
                : "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, NULL AS TEMPORARY, ENGINE",
            StringComparison.Ordinal));
    }
}
