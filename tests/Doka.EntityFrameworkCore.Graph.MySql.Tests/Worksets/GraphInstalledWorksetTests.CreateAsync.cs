namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphInstalledWorksetTests
{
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
}
