namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires actual native workspace completion independently of Host aggregate results.</summary>
public sealed class GraphNativeWorkspaceCommandTests
{
    private static readonly int[] s_expectedInt0 = [0];
    private static readonly int[] s_expectedInt01 = [0, 1];
    private readonly GraphDatabaseFixture _servers;

    public GraphNativeWorkspaceCommandTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Runs each ownership and cleanup schedule on every selected real server.</summary>
    public static TheoryData<string, string> Schedules
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var schedule in new[]
                    {
                        "success",
                        "forge-result",
                        "suppress-create",
                        "throw-create",
                        "cancel-create",
                        "mutate-insert",
                        "suppress-drop",
                        "primary-cleanup",
                    })
                {
                    result.Add(target.Alias, schedule);
                }
            }

            return result;
        }
    }

    /// <summary>Runs the existing query-lease counterpart without inventing a mutation frame.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Checks initialized nonnull, NULL and rejected-input recipes on each real server.</summary>
    public static TheoryData<string, string> InputRecipes
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "native");
                result.Add(target.Alias, "null");
                result.Add(target.Alias, "mutate");
            }

            return result;
        }
    }

    /// <summary>Separates actual ADO failures from Host error replacement on a real query lease.</summary>
    public static TheoryData<string, string> FailureOrigins
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "native-known");
                result.Add(target.Alias, "native-unknown");
                result.Add(target.Alias, "host-executing");
            }

            return result;
        }
    }

    /// <summary>Keeps original affected counts and genuine ownership through Host faults and cancellation.</summary>
    [Theory]
    [MemberData(nameof(Schedules))]
    public async Task ExecuteWorkspaceAsync_WorkspaceEffects_RequireOriginalNativeCompletionAndIndependentCleanup(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var cleanupClock = TestExecutionPolicy.CreateCleanupWatchdog();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "WorkspaceReceipt_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new WorkspaceFault(name, schedule, operation);
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            operation.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(frame, cancellationToken);
        var mapping = context.Model.FindEntityType(typeof(NativeGraphInstance))!
            .FindProperty(nameof(NativeGraphInstance.Id))!.GetRelationalTypeMapping();

        var input = MySqlGraphCommand.NativeParameter("value", mapping, 17L, false);
        var completions = new List<int>();
        var owned = false;
        int? createCount = null;
        int? insertCount = null;
        int? dropCount = null;
        using var observation = database.Probe.Observe();
        fault.Armed = true;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            createCount = await MySqlGraphCommand.ExecuteWorkspaceAsync(
                frame,
                CreateSql(name),
                null,
                count =>
                {
                    completions.Add(count);
                    owned = true;
                },
                operation.Token);

            insertCount = await MySqlGraphCommand.ExecuteWorkspaceAsync(
                frame,
                $$"""INSERT INTO `{{name}}` (`Value`) VALUES (@value)""",
                [input],
                completions.Add,
                operation.Token);
        });

        var rows = await CountAsync(context, name, cancellationToken);
        long? sum = rows is null
            ? null
            : await SumAsync(context, name, cancellationToken);

        Exception? cleanup = null;
        long? rowsAfterRejectedDrop = null;
        Exception? rescue = null;

        if (owned)
        {
            cleanup = await Record.ExceptionAsync(async () =>
                dropCount = await MySqlGraphCommand.ExecuteCleanupAsync(
                    frame.Lease,
                    DropSql(name),
                    null,
                    cleanupClock.Token));

            if (cleanup is not null)
            {
                rowsAfterRejectedDrop = await CountAsync(context, name, cancellationToken);
                fault.Armed = false;
                rescue = await Record.ExceptionAsync(async () =>
                    await MySqlGraphCommand.ExecuteCleanupAsync(frame.Lease, DropSql(name), null, cleanupClock.Token));
            }
        }

        fault.Armed = false;
        var remaining = await CountAsync(context, name, cancellationToken);
        var failure = primary ?? cleanup;

        if (primary is not null
            && cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, primary, cleanup);
        }

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes frame before var live = await ScalarAsync(context, "SELECT 1",
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var live = await ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        Assert.Null(rescue);
        Assert.Null(remaining);
        Assert.Equal(1L, live);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());

        if (schedule is "suppress-create")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(primary)
                    .Reason);

            Assert.False(owned);
            Assert.Empty(completions);
            Assert.Null(rows);
            Assert.Null(cleanup);
            Assert.Equal(0, fault.NativeExecutions);
            Assert.Equal(0, fault.DropAttempts);
        }
        else
        {
            Assert.True(owned);
            Assert.Equal(
                schedule is "throw-create" or "cancel-create" or "primary-cleanup" or "mutate-insert"
                    ? s_expectedInt0
                    : s_expectedInt01,
                completions);

            Assert.Equal(
                schedule is "throw-create" or "cancel-create" or "primary-cleanup" or "mutate-insert"
                    ? 0L
                    : 1L,
                rows);

            Assert.Equal(
                schedule is "throw-create" or "cancel-create" or "primary-cleanup" or "mutate-insert"
                    ? 0L
                    : 17L,
                sum);

            switch (schedule)
            {
                case "throw-create":
                    Assert.Same(fault.Primary, primary);
                    Assert.Null(cleanup);
                    Assert.Equal(0, dropCount);

                    break;
                case "cancel-create":
                    Assert.Equal(
                        operation.Token,
                        Assert.IsType<OperationCanceledException>(primary, exactMatch: false)
                            .CancellationToken);

                    Assert.Null(cleanup);
                    Assert.Equal(0, dropCount);

                    break;
                case "mutate-insert":
                    Assert.Equal(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        Assert.IsType<GraphMutationRejectedException>(primary)
                            .Reason);

                    Assert.Equal(1, fault.Mutations);
                    Assert.Null(cleanup);
                    Assert.Equal(0, dropCount);

                    break;
                case "suppress-drop":
                    Assert.Null(primary);
                    Assert.Equal(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        Assert.IsType<GraphMutationRejectedException>(cleanup)
                            .Reason);

                    Assert.Equal(1L, rowsAfterRejectedDrop);

                    break;
                case "primary-cleanup":
                    Assert.Same(fault.Primary, primary);
                    Assert.Same(fault.Cleanup, cleanup);
                    Assert.Same(primary, failure);
                    Assert.Same(fault.Cleanup, Assert.Single(boundary.CleanupFailures));
                    Assert.Equal(0L, rowsAfterRejectedDrop);

                    break;
                default:
                    Assert.Null(primary);
                    Assert.Null(cleanup);
                    Assert.Equal(0, createCount);
                    Assert.Equal(1, insertCount);
                    Assert.Equal(0, dropCount);

                    break;
            }
        }
    }

    /// <summary>Shares the original-count receipt with existing read-session workspace creation and cleanup.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ExecuteWorkspaceAsync_QueryWorkspaceLease_UsesNativeCountsWithoutAMutationFrame(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "QueryWorkspaceReceipt_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new WorkspaceFault(name, "forge-result", operation);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var completions = new List<int>();
        fault.Armed = true;

        // Act
        var created = await MySqlGraphCommand.ExecuteWorkspaceAsync(
            session.ReadScope.Lease,
            execution,
            CreateSql(name),
            null,
            completions.Add,
            cancellationToken);

        var dropped = await MySqlGraphCommand.ExecuteCleanupAsync(
            session.ReadScope.Lease,
            DropSql(name),
            null,
            cancellationToken);

        var remaining = await CountAsync(context, name, cancellationToken);
        var mutationBoundary = session.ReadScope.Lease.MutationBoundary;

        // WHY: The Act phase deliberately closes session before Assert.Equal(0, created); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        Assert.Equal(0, created);
        Assert.Equal(0, dropped);
        Assert.Equal(s_expectedInt0, completions);
        Assert.Null(remaining);
        Assert.Null(mutationBoundary);
        Assert.Equal(2, fault.NativeExecutions);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Reuses once-bound native values and facets without invoking the original converter again.</summary>
    [Theory]
    [MemberData(nameof(InputRecipes))]
    public async Task ExecuteWorkspaceAsync_InitializedInputRecipes_PreserveNativeFacetsNullAndOnceOnlyEncoding(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "InitializedInput_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new RecipeFault(name, schedule is "mutate");
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(frame, cancellationToken);
        var counter = new InputCounter();
        var original = context.Model.FindEntityType(typeof(NativeGraphInstance))!
            .FindProperty(nameof(NativeGraphInstance.Id))!.GetRelationalTypeMapping();

        var mapping = (RelationalTypeMapping)original.WithComposedConverter(
            new ValueConverter<long, long>(value => counter.Encode(value), value => value));

        await using var nativeBinding = frame.Lease.NativeConnection.CreateCommand();
        var encoded = Assert.IsType<MySqlParameter>(
            MySqlGraphCommand.BindNativeParameter(
                nativeBinding,
                new MySqlGraphParameter("initialized", mapping, 17L, true)));

        var missing = Assert.IsType<MySqlParameter>(
            MySqlGraphCommand.BindNativeParameter(
                nativeBinding,
                new MySqlGraphParameter("initializedNull", mapping, null, true)));

        var initialized = schedule is "null"
            ? missing
            : encoded;

        initialized.Size = 29;
        initialized.Precision = 11;
        initialized.Scale = 3;
        initialized.IsNullable = true;
        var recipe = MySqlGraphNativeParameter
            .CaptureNative(initialized)
            .RetainInputValue();

        var parameter = new MySqlGraphParameter("value", mapping, recipe, true);
        Assert.Equal(1, counter.Calls);
        await MySqlGraphCommand.ExecuteWorkspaceAsync(
            frame,
            $$"""CREATE TEMPORARY TABLE `{{name}}` (`Value` BIGINT NULL) ENGINE=InnoDB""",
            null,
            null,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteWorkspaceAsync(
                frame,
                $$"""INSERT INTO `{{name}}` (`Value`) VALUES (@value)""",
                [parameter],
                null,
                cancellationToken));

        var rows = await CountAsync(context, name, cancellationToken);
        var matches = await ScalarAsync(
            context,
            $$"""
            SELECT COUNT(*) FROM `{{name}}` WHERE `Value` {{(schedule is "null" ? "IS NULL" : "= 117")}}
            """,
            cancellationToken);

        fault.Armed = false;
        await MySqlGraphCommand.ExecuteCleanupAsync(frame.Lease, DropSql(name), null, cancellationToken);

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, counter.Calls); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, counter.Calls);
        var observed = Assert.IsType<MySqlParameter>(fault.Observed);
        Assert.Equal(initialized.DbType, observed.DbType);
        Assert.Equal(initialized.MySqlDbType, observed.MySqlDbType);
        Assert.Equal(initialized.Size, observed.Size);
        Assert.Equal(initialized.Precision, observed.Precision);
        Assert.Equal(initialized.Scale, observed.Scale);
        Assert.Equal(initialized.IsNullable, observed.IsNullable);
        Assert.Equal(initialized.Direction, observed.Direction);
        Assert.Equal(initialized.Value, observed.Value);
        Assert.Equal("@value", observed.ParameterName);

        if (schedule is "mutate")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Equal(0L, rows);
            Assert.Equal(0L, matches);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1L, rows);
            Assert.Equal(1L, matches);

            if (schedule is "null")
            {
                Assert.IsType<DBNull>(observed.Value);
            }
        }

        Assert.True(boundary.GatesReleased);
        Assert.True(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Retains original ADO evidence without promoting a replacement exception into server proof.</summary>
    [Theory]
    [MemberData(nameof(FailureOrigins))]
    public async Task ExecuteWorkspaceAsync_WorkspaceFailureCallback_ExcludesHostReplacementAndExecutingErrors(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "WorkspaceFailure_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new FailureOriginFault(name, schedule);
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var replacement = await ExistingTableErrorAsync(context, cancellationToken);
        fault.Replacement = replacement;

        if (schedule is "native-known")
        {
            await MaintenanceFixture.ExecuteAsync(context, CreateSql(name), cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var sql = schedule is "native-unknown"
            ? $$"""CREATE TEMPORARY TABLE `{{name}}` (`Value` BIGINT,)"""
            : CreateSql(name);

        MySqlGraphNativeCommandFailure? evidence = null;
        var completed = new List<int>();
        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteWorkspaceAsync(
                session.ReadScope.Lease,
                execution,
                sql,
                null,
                completed.Add,
                original => evidence = original,
                cancellationToken));

        var sameEpoch = evidence?.BelongsTo(session.ReadScope.Lease);
        fault.Armed = false;

        if (schedule is "native-known")
        {
            await MySqlGraphCommand.ExecuteCleanupAsync(
                session.ReadScope.Lease,
                DropSql(name),
                null,
                cancellationToken);
        }

        var remaining = await CountAsync(context, name, cancellationToken);

        // WHY: The Act phase deliberately closes session before var live = await ScalarAsync(context, "SELECT 1",
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();
        var live = await ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        Assert.Same(replacement, failure);
        Assert.Equal(1050, replacement.Number);
        Assert.Empty(completed);
        Assert.Null(remaining);
        Assert.Equal(1L, live);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        if (schedule is "host-executing")
        {
            Assert.Null(evidence);
        }
        else
        {
            Assert.True(sameEpoch);
            var original = Assert.IsType<MySqlException>(
                Assert.IsType<MySqlGraphNativeCommandFailure>(evidence)
                    .Exception);

            Assert.Same(fault.Original, original);
            Assert.NotSame(replacement, original);
            Assert.Equal(
                schedule is "native-known"
                    ? 1050
                    : 1064,
                original.Number);
        }
    }

    private static async Task<MySqlException> ExistingTableErrorAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var name = "UnrelatedFailure_"
            + Guid
                .NewGuid()
                .ToString("N");

        await MaintenanceFixture.ExecuteAsync(context, CreateSql(name), cancellationToken);

        try
        {
            var failure = await Record.ExceptionAsync(async () =>
                await MaintenanceFixture.ExecuteAsync(context, CreateSql(name), cancellationToken));

            var native = Assert.IsType<MySqlException>(failure);
            Assert.Equal(1050, native.Number);

            return native;
        }
        finally
        {
            await MaintenanceFixture.ExecuteAsync(context, DropSql(name), cancellationToken);
        }
    }

    private static string CreateSql(
        string name
    ) => $$"""CREATE TEMPORARY TABLE `{{name}}` (`Value` BIGINT NOT NULL) ENGINE=InnoDB""";

    private static string DropSql(
        string name
    ) => $$"""DROP TEMPORARY TABLE `{{name}}`""";

    private static Task ProtectAsync(
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    ) => GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);

    private static async Task<long?> CountAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await ScalarAsync(context, $$"""SELECT COUNT(*) FROM `{{name}}`""", cancellationToken);
        }
        catch (MySqlException failure) when (failure.Number == 1146)
        {
            return null;
        }
    }

    private static Task<long> SumAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    ) => ScalarAsync(context, $$"""SELECT COALESCE(SUM(`Value`), 0) FROM `{{name}}`""", cancellationToken);

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private sealed class FailureOriginFault : DbCommandInterceptor
    {
        private readonly string _name;
        private readonly string _schedule;

        public FailureOriginFault(
            string name,
            string schedule
        )
        {
            _name = name;
            _schedule = schedule;
        }

        internal bool Armed { get; set; }
        internal MySqlException? Replacement { get; set; }
        internal Exception? Original { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command)
                && _schedule is "host-executing")
            {
                throw Replacement!;
            }

            return ValueTask.FromResult(result);
        }

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command))
            {
                Original = eventData.Exception;

                return Task.FromException(Replacement!);
            }

            return Task.CompletedTask;
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.Contains($$"""`{{_name}}`""", StringComparison.Ordinal);
    }

    private sealed class InputCounter
    {
        internal int Calls { get; private set; }

        internal long Encode(
            long value
        )
        {
            Calls++;

            return value + 100;
        }
    }

    private sealed class RecipeFault : DbCommandInterceptor
    {
        private readonly bool _mutate;
        private readonly string _name;

        public RecipeFault(
            string name,
            bool mutate
        )
        {
            _name = name;
            _mutate = mutate;
        }

        internal bool Armed { get; set; } = true;
        internal MySqlParameter? Observed { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && command.CommandText.StartsWith($$"""INSERT INTO `{{_name}}`""", StringComparison.Ordinal))
            {
                var parameter = Assert.IsType<MySqlParameter>(command.Parameters[0]);
                Observed = parameter.Clone();

                if (_mutate)
                {
                    parameter.Value = 999L;
                }
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class WorkspaceFault : DbCommandInterceptor
    {
        private readonly string _name;
        private readonly CancellationTokenSource _operation;
        private readonly string _schedule;

        public WorkspaceFault(
            string name,
            string schedule,
            CancellationTokenSource operation
        )
        {
            _name = name;
            _schedule = schedule;
            _operation = operation;
        }

        internal bool Armed { get; set; }
        internal int NativeExecutions { get; private set; }
        internal int DropAttempts { get; private set; }
        internal int Mutations { get; private set; }

        internal Exception Primary { get; } =
            new InvalidOperationException("Host callback after native CREATE failed.");

        internal Exception Cleanup { get; } = new IOException("Independent workspace DROP callback failed.");

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command))
            {
                return ValueTask.FromResult(result);
            }

            var create = command.CommandText.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal);
            var drop = command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal);

            if (drop)
            {
                DropAttempts++;

                if (_schedule is "primary-cleanup")
                {
                    throw Cleanup;
                }
            }

            if ((_schedule is "suppress-create" && create)
                || (_schedule is "suppress-drop" && drop))
            {
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(991));
            }

            if (_schedule is "mutate-insert"
                && command.CommandText.StartsWith("INSERT INTO ", StringComparison.Ordinal))
            {
                command.Parameters[0].Value = 99L;
                Mutations++;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command))
            {
                return ValueTask.FromResult(result);
            }

            var create = command.CommandText.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal);
            var suppressed = (_schedule is "suppress-create" && create)
                || (_schedule is "suppress-drop"
                    && command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal));

            if (!suppressed)
            {
                NativeExecutions++;
            }

            if (create && _schedule is "throw-create" or "primary-cleanup")
            {
                throw Primary;
            }

            if (create && _schedule is "cancel-create")
            {
                _operation.Cancel();
            }

            return ValueTask.FromResult(
                _schedule is "forge-result"
                    ? 991
                    : result);
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.Contains($$"""`{{_name}}`""", StringComparison.Ordinal);
    }
}
