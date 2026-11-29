namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeIndexNativeLifecycleTests
{
    /// <summary>Qualifies both EF execution forms with both actual connector preparation settings.</summary>
    public static TheoryData<string, bool, bool, bool> PreparationCases
    {
        get
        {
            var result = new TheoryData<string, bool, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Keep one shared native server per engine while covering all four transport modes.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, false, false, false);
                result.Add(targets[index].Alias, false, true, false);
                result.Add(targets[index].Alias, true, false, false);
                result.Add(targets[index].Alias, true, true, false);
                result.Add(targets[index].Alias, false, false, true);
                result.Add(targets[index].Alias, false, true, true);
                result.Add(targets[index].Alias, true, false, true);
                result.Add(targets[index].Alias, true, true, true);
            }

            return result;
        }
    }

    /// <summary>The actual index lease prepares both EF reader paths and rejects disabled native preparation.</summary>
    [Theory]
    [MemberData(nameof(PreparationCases))]
    public async Task RunAsync_IndexGuidRead_HonorsSyncExecutionAndRejectsIgnoredPreparation(
        string target,
        bool asynchronous,
        bool ignorePrepare,
        bool suppress
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        using var observer = new GuidPreparationObserver { Suppress = suppress };
        await using var context = database.CreateContext(interceptor: observer);
        var settings = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            IgnorePrepare = ignorePrepare,
        };

        context.Database.SetConnectionString(settings.ConnectionString);
        context.Add(new NativeGraphInstance { Id = 7 });
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var host = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var identity = new GraphReferenceBinding<long>(
            host.ReferenceDomain,
            7,
            host.ReferenceProvider.GetGraphReferenceComparison<long>(host.Descriptor));

        var binding = new GraphMutationBinding<long>(host, identity, null, explicitStructural: true, restricted: false);
        var index = Assert.Single(binding.Descriptor.NodeIndexes);
        int? result = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            result = await GraphNodeIndexLifecycle.RunAsync(
                binding,
                index,
                async (session, _, currentCancellationToken) =>
                {
                    var query = session.Context.Database.SqlQueryRaw<int>(
                        "SELECT 1 AS Value WHERE {0} IS NOT NULL",
                        s_controlGeneration);

                    return asynchronous
                        ? await query.SingleAsync(currentCancellationToken)
                        : query.Single();
                },
                cancellationToken);
        });

        // Assert
        if (ignorePrepare && !suppress)
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Null(result);
            Assert.Empty(observer.Prepared);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1, result);
            Assert.Equal(!suppress, Assert.Single(observer.Prepared));
        }

        Assert.NotEmpty(observer.CallbackPrepared);
        Assert.All(observer.CallbackPrepared, Assert.False);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>An ordinary Host GUID query keeps its original transport outside every index-read scope.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SingleAsync_OrdinaryHostGuidCommands_RemainUnprepared(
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

        var observer = new GuidPreparationObserver();
        await using var context = database.CreateContext(interceptor: observer);

        // Act
        var result = await context
            .Database
            .SqlQueryRaw<int>(
                "SELECT 1 AS Value WHERE {0} IS NOT NULL",
                s_controlGeneration)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, result);
        Assert.False(Assert.Single(observer.Prepared));
    }

    private sealed class GuidPreparationObserver : DbCommandInterceptor, IDisposable
    {
        private DataTable? _table;

        internal bool Suppress { get; init; }
        internal List<bool> Prepared { get; } = [];
        internal List<bool> CallbackPrepared { get; } = [];

        public void Dispose() => _table?.Dispose();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        )
        {
            if (!HasGuid(command))
            {
                return result;
            }

            CallbackPrepared.Add(command is MySqlCommand { IsPrepared: true });

            if (!Suppress)
            {
                return result;
            }

            _table = new DataTable();
            _table.Columns.Add("Value", typeof(int));
            _table.Rows.Add(1);

            return InterceptionResult<DbDataReader>.SuppressWithResult(_table.CreateDataReader());
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            // WHY: Force the genuinely pending Host callback path before the index preparation can execute.
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            return ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            Observe(command);

            return ValueTask.FromResult(result);
        }

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result
        )
        {
            Observe(command);

            return result;
        }

        private void Observe(
            DbCommand command
        )
        {
            if (HasGuid(command))
            {
                Prepared.Add(command is MySqlCommand { IsPrepared: true });
            }
        }

        private static bool HasGuid(
            DbCommand command
        )
        {
            // WHY: Observe the actual command after execution without storing parameter values or SQL text.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < command.Parameters.Count; index++)
            {
                if (command.Parameters[index].Value is Guid
                    || command.Parameters[index].DbType is DbType.Guid)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
