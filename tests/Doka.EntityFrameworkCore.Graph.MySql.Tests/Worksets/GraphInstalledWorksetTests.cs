namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphInstalledWorksetTests
{
    private static readonly string[] s_expectedString172181271 = ["1:7:2", "1:8:1", "2:7:1"];
    private static readonly string[] s_expectedString171181271 = ["1:7:1", "1:8:1", "2:7:1"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphInstalledWorksetTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> AbortModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_InstalledOperations_IsolateEveryScopeComponentAndDeleteOnlyTheirRowsBeforeCommit(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphNativeIdentityTests.SeedCompositeAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var scopes = new[]
        {
            new NativeScopeKey(1, 7), new NativeScopeKey(2, 7), new NativeScopeKey(1, 8), new NativeScopeKey(1, 7),
        };

        List<GraphWorkset<NativeNodeKey>> worksets = [];
        List<Guid> operationIds = [];
        List<long> added = [];
        List<NativeNodeKey[]> current = [];

        // Act
        foreach (var scope in scopes)
        {
            var workset = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
                session,
                GraphInstanceKey.Of(scope),
                cancellationToken);

            worksets.Add(workset);
            operationIds.Add(((MySqlGraphWorkset<NativeNodeKey>)workset).OperationId);
            await workset.SeedAsync(new NativeNodeKey(2, "a"), cancellationToken);
            added.Add(
                await workset.AddNextBatchAsync(
                    new NativeNodeKey[] { new(2, "a"), new(9, "b"), new(9, "b") },
                    cancellationToken));

            current.Add(await GraphTemporaryWorksetTests.DrainAsync(workset, 2, cancellationToken));
        }

        var rowsBefore = await TotalRowsAsync(context, cancellationToken);
        var groups = await OwnerScopesAsync(context, cancellationToken);
        await worksets[0]
            .DisposeAsync();

        var rowsAfterOne = await TotalRowsAsync(context, cancellationToken);
        var groupsAfterOne = await OwnerScopesAsync(context, cancellationToken);

        foreach (var workset in worksets.Skip(1))
        {
            await workset.DisposeAsync();
        }

        var rowsBeforeCommit = await TotalRowsAsync(context, cancellationToken);
        await session.DisposeAsync();
        await transaction.CommitAsync(cancellationToken);
        await using var observer = database.CreateContext();
        await observer.Database.OpenConnectionAsync(cancellationToken);
        var committedRows = await TotalRowsAsync(observer, cancellationToken);

        // Assert
        Assert.Equal(
            4,
            operationIds
                .Distinct()
                .Count());

        Assert.All(added, count => Assert.Equal(1, count));
        Assert.All(current, nodes => Assert.Equal(new[] { new NativeNodeKey(2, "a") }, nodes));
        Assert.Equal(20, rowsBefore);
        Assert.Equal(s_expectedString172181271, groups);
        Assert.Equal(15, rowsAfterOne);
        Assert.Equal(s_expectedString171181271, groupsAfterOne);
        Assert.Equal(0, rowsBeforeCommit);
        Assert.Equal(0, committedRows);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(AbortModes))]
    public async Task CloseAsync_HostRollbackAndPhysicalDisconnect_LeaveNoCommittedInstalledOperationOrphans(
        string target,
        bool disconnect
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken);

        await workset.SeedAsync(new NativeNodeKey(2, "a"), cancellationToken);
        var rowsBefore = await TotalRowsAsync(context, cancellationToken);
        await using var observer = database.CreateContext();
        await observer.Database.OpenConnectionAsync(cancellationToken);
        var externallyVisible = await TotalRowsAsync(observer, cancellationToken);

        // Act
        if (disconnect)
        {
            await context
                .Database
                .GetDbConnection()
                .CloseAsync();
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        var cleanupError = await Record.ExceptionAsync(async () => await workset.DisposeAsync());
        var sessionError = await Record.ExceptionAsync(async () => await session.DisposeAsync());
        await transaction.DisposeAsync();
        var rowsAfter = await TotalRowsAsync(observer, cancellationToken);
        var native = (MySqlGraphWorkset<NativeNodeKey>)workset;

        // Assert
        Assert.Equal(3, rowsBefore);
        Assert.Equal(0, externallyVisible);
        Assert.Equal(0, rowsAfter);
        Assert.IsType<AggregateException>(cleanupError);
        Assert.True(native.RequiresHostAbort);
        Assert.Equal(disconnect, native.RequiresSessionDiscard);
        if (disconnect)
        {
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(sessionError)
                    .Reason);
        }
        else
        {
            Assert.Null(sessionError);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(GraphSessionCleanupTests.CompletionFaults), MemberType = typeof(GraphSessionCleanupTests))]
    public async Task CreateAsync_NativeCompletedOwnerInsert_IsCleanedWhenTheHostCompletionCallbackThrows(
        string target,
        bool nativeTimeout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var interceptor = new OwnerCompletionFailure(nativeTimeout);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var originalThread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken));

        var failedCommands = database.Probe.Commands;
        var rowsAfterFailure = await TotalRowsAsync(context, cancellationToken);
        var next = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken);

        var nextNative = (MySqlGraphWorkset<NativeNodeKey>)next;
        var rowsDuringReuse = await TotalRowsAsync(context, cancellationToken);
        await next.DisposeAsync();
        var rowsAfterReuse = await TotalRowsAsync(context, cancellationToken);

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Same(interceptor.Failure, error);
        Assert.Equal(1, interceptor.NativeCount);
        Assert.Equal(1L, interceptor.RowsBeforeFailure);

        if (nativeTimeout)
        {
            var timeout = Assert.IsType<MySqlException>(interceptor.Failure);
            Assert.Equal(MySqlErrorCode.CommandTimeoutExpired, timeout.ErrorCode);
            Assert.Equal((int)MySqlErrorCode.CommandTimeoutExpired, timeout.Number);
            Assert.False(timeout.IsTransient);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(interceptor.Failure);
        }

        Assert.Single(
            failedCommands,
            command => command.Sql.StartsWith(
                "INSERT INTO `NativeWorkOwner` ",
                StringComparison.Ordinal));

        Assert.Single(
            failedCommands,
            command => command.Sql.StartsWith(
                "DELETE FROM `NativeWorkOwner` ",
                StringComparison.Ordinal));

        Assert.Equal(
            4,
            failedCommands.Count(command => command.Sql.StartsWith(
                "DELETE FROM ",
                StringComparison.Ordinal)));

        Assert.Equal(0, rowsAfterFailure);
        Assert.Equal(1, rowsDuringReuse);
        Assert.Equal(0, rowsAfterReuse);
        Assert.False(nextNative.RequiresHostAbort);
        Assert.False(nextNative.RequiresSessionDiscard);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(originalThread, ((MySqlConnection)context.Database.GetDbConnection()).ServerThread);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_InstalledOwnerClaim_IsRejectedWithoutACompatibleHostTransactionBeforeAnyDml(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, false, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken));

        var rows = await TotalRowsAsync(context, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, rows);
        Assert.Null(context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_ActualInstalledPrimaryKeyDrift_IsRejectedBeforeClaimingAnyOperationRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE `NativeWorkVisited` DROP PRIMARY KEY, ADD PRIMARY KEY (`OperationId`,`G0`,`G1`,
            `Sequence`)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken));

        var rows = await TotalRowsAsync(context, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, rows);
        Assert.DoesNotContain(
            database.Probe.Commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(INSERT|UPDATE|DELETE)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_ExternallyDeletedClaimedOwner_RequiresHostAbortWithoutCommittingTheHostSentinel(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphNativeIdentityTests.SeedCompositeAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeCompositeNode
            {
                Tenant = 1,
                Graph = 7,
                Kind = 55,
                Local = "host-sentinel",
            });

        await context.SaveChangesAsync(cancellationToken);
        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken);

        var native = (MySqlGraphWorkset<NativeNodeKey>)workset;
        await workset.SeedAsync(new NativeNodeKey(2, "a"), cancellationToken);
        var owner = binding.Descriptor.Workset.Model.FindEntityType(binding.Descriptor.Workset.OwnerEntityName)!;

        await using var delete = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        delete.Transaction = transaction.GetDbTransaction();
        delete.CommandText = "DELETE FROM `NativeWorkOwner` WHERE `OperationId`=@op AND `G0`=@tenant AND `G1`=@graph";
        delete.Parameters.Add(
            owner.FindProperty("OperationId")!
                .GetRelationalTypeMapping()
                .CreateParameter(delete, "@op", native.OperationId, false));

        delete.Parameters.Add(
            owner.FindProperty("G0")!
                .GetRelationalTypeMapping()
                .CreateParameter(delete, "@tenant", 1L, false));

        delete.Parameters.Add(
            owner.FindProperty("G1")!
                .GetRelationalTypeMapping()
                .CreateParameter(delete, "@graph", 7L, false));

        var deleted = await delete.ExecuteNonQueryAsync(cancellationToken);
        var rowsAfterDelete = await TotalRowsAsync(context, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await workset.DisposeAsync());
        var hostTransactionPreserved = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        await session.DisposeAsync();
        await using var observer = database.CreateContext();
        var sentinelCommitted = await observer
            .Set<NativeCompositeNode>()
            .AnyAsync(
                row => row.Tenant == 1
                    && row.Graph == 7
                    && row.Kind == 55
                    && row.Local == "host-sentinel",
                cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, deleted);
        Assert.Equal(0, rowsAfterDelete);
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(
            failures,
            failure => failure is GraphQueryException
            {
                Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
            });

        Assert.True(native.RequiresHostAbort);
        Assert.False(native.RequiresSessionDiscard);
        Assert.True(hostTransactionPreserved);
        Assert.False(sentinelCommitted);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<long> TotalRowsAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        long total = 0;

        foreach (var table in new[] { "NativeWorkOwner", "NativeWorkVisited", "NativeWorkCurrent", "NativeWorkNext" })
        {
            var count = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                $$"""SELECT COUNT(*) FROM `{{table}}`""",
                cancellationToken);

            total += Convert.ToInt64(count, CultureInfo.InvariantCulture);
        }

        return total;
    }

    private static async Task<string[]> OwnerScopesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT CONCAT(G0,':',G1,':',COUNT(*)) FROM NativeWorkOwner GROUP BY G0,G1 ORDER BY G0,G1
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private sealed class OwnerCompletionFailure : DbCommandInterceptor
    {
        internal OwnerCompletionFailure(
            bool nativeTimeout
        )
        {
            Failure = NativeCompletionFault.Create(nativeTimeout, "Observed post-owner-INSERT completion failure.");
        }

        internal bool Triggered { get; private set; }
        internal int? NativeCount { get; private set; }
        internal long? RowsBeforeFailure { get; private set; }
        internal Exception Failure { get; }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered
                && command.CommandText.StartsWith("INSERT INTO `NativeWorkOwner` ", StringComparison.Ordinal))
            {
                Triggered = true;
                NativeCount = result;
                await using var observed = command.Connection!.CreateCommand();
                observed.Transaction = command.Transaction;
                observed.CommandText = "SELECT COUNT(*) FROM `NativeWorkOwner`";
                RowsBeforeFailure = Convert.ToInt64(
                    await observed.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                throw Failure;
            }

            return result;
        }
    }
}
