using Doka.EntityFrameworkCore.Graph.Sqlite;
using Microsoft.Data.Sqlite;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Proves native Int64 completion/count contracts without creating billions of fixture rows.</summary>
public sealed class GraphRelationalWorkspaceCommandTests
{
    private const string CountSql = "SELECT COUNT(*) FROM \"CountRows\"";

    /// <summary>Chooses the extra native proof only when the declared change can exceed Int32 cardinality.</summary>
    [Theory]
    [InlineData(0L, false)]
    [InlineData(2147483647L, false)]
    [InlineData(2147483648L, true)]
    [InlineData(long.MaxValue, true)]
    public void WideCountSelectionPreservesTheExactInt32Boundary(
        long maximum,
        bool expected
    )
    {
        // Arrange
        var bound = maximum;

        // Act
        var wide = GraphRelationalWorkspaceCommand.RequiresWideCount(bound);

        // Assert
        Assert.Equal(expected, wide);
    }

    /// <summary>
    /// Retains exact long differences, including a complete drain beyond Int32 and near Int64 maximum.
    /// </summary>
    [Theory]
    [InlineData(2147483648L, 0L, false, 2147483648L)]
    [InlineData(2147483647L, 2147483649L, true, 2L)]
    [InlineData(long.MaxValue - 1, long.MaxValue, true, 1L)]
    [InlineData(long.MaxValue, 0L, false, long.MaxValue)]
    public void NativeCardinalityDifferencesNeverClampToInt32(
        long before,
        long after,
        bool append,
        long expected
    )
    {
        // Arrange
        var cardinality = new GraphRelationalWorkspaceCardinality("unused", long.MaxValue, before, append);

        // Act
        var changed = cardinality.Changed(before, after);

        // Assert
        Assert.Equal(expected, changed);
    }

    /// <summary>Rejects reversed changes, incomplete drains and impossible tracked/native populations.</summary>
    [Theory]
    [InlineData(3L, 1L, false, 3L, 3L)]
    [InlineData(3L, 2L, true, 3L, 3L)]
    [InlineData(3L, 6L, true, 3L, 2L)]
    [InlineData(2L, 0L, false, 3L, 3L)]
    [InlineData(-1L, 0L, false, -1L, 3L)]
    [InlineData(3L, -1L, true, 3L, 3L)]
    public void InconsistentCardinalityCannotBePublishedAsSuccess(
        long before,
        long after,
        bool append,
        long tracked,
        long maximum
    )
    {
        // Arrange
        var cardinality = new GraphRelationalWorkspaceCardinality("unused", maximum, tracked, append);

        // Act
        var failure = Record.Exception(() => cardinality.Changed(before, after));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>
    /// Uses real native DML completion and independent builtin COUNT before and after small real changes.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NativeCompletionAndCountsProveAppendAndDrain(
        bool append
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(token);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, (long)int.MaxValue + 1, 3, append);
        long? published = null;
        var text = append
            ? "INSERT INTO \"CountRows\" (\"Id\") VALUES (4),(5)"
            : "DELETE FROM \"CountRows\"";

        // Act
        await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
            fixture.Session,
            fixture.Execution,
            text,
            [],
            cardinality,
            count => published = count,
            token);

        var actual = await fixture.CountAsync(token);

        // Assert
        Assert.Equal(
            append
                ? 2L
                : 3L,
            published);

        Assert.Equal(
            append
                ? 5L
                : 0L,
            actual);

        fixture.Session.Validate(fixture.Execution, token);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Tracked-count drift is discovered before native deletion and cannot clear another population.</summary>
    [Fact]
    public async Task NativeCountDriftPreventsMutationDispatch()
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(token);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 4, false);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"CountRows\"",
                [],
                cardinality,
                _ => published = true,
                token));

        var actual = await fixture.CountAsync(token);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(published);
        Assert.Equal(3L, actual);
        fixture.Session.Validate(fixture.Execution, token);
    }

    /// <summary>A successful native command alone cannot fabricate proof that the declared drain occurred.</summary>
    [Fact]
    public async Task CompletedCommandWithoutTheRequiredEffectIsRejected()
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(token);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "UPDATE \"CountRows\" SET \"Id\"=\"Id\"",
                [],
                cardinality,
                _ => published = true,
                token));

        var actual = await fixture.CountAsync(token);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(published);
        Assert.Equal(3L, actual);
    }

    /// <summary>
    /// Preserves an actual native execution failure rather than replacing it with a post-count result.
    /// </summary>
    [Fact]
    public async Task NativeStatementFailurePreventsCompletionPublication()
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(token);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"MissingNativeCountTable\"",
                [],
                cardinality,
                _ => published = true,
                token));

        var actual = await fixture.CountAsync(token);

        // Assert
        Assert.Equal(
            1,
            Assert.IsType<SqliteException>(failure)
                .SqliteErrorCode);

        Assert.False(published);
        Assert.Equal(3L, actual);
        fixture.Session.Validate(fixture.Execution, token);
    }

    /// <summary>Cancellation before dispatch leaves the actual native population unchanged.</summary>
    [Fact]
    public async Task CanceledForwardCountDoesNotDispatchMutation()
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(token);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        canceled.Cancel();
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"CountRows\"",
                [],
                cardinality,
                null,
                canceled.Token));

        var actual = await fixture.CountAsync(token);

        // Assert
        Assert.Equal(
            canceled.Token,
            Assert.IsAssignableFrom<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Equal(3L, actual);
        fixture.Session.Validate(fixture.Execution, token);
    }

    /// <summary>Publishes actual native completion before cancellation following the native dispatch escapes.</summary>
    [Fact]
    public async Task CancellationDuringActualNativeDeleteRetainsTheCompletedCount()
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var fixture = await NativeFixture.OpenAsync(forward.Token);
        var native = (SqliteConnection)fixture.Context.Database.GetDbConnection();
        native.CreateFunction(
            "cancel_native_forward",
            () =>
            {
                forward.Cancel();

                return 0;
            });

        await fixture.Context.Database.ExecuteSqlRawAsync(
            "CREATE TEMP TRIGGER cancel_after_delete AFTER DELETE ON \"CountRows\" "
            + "BEGIN SELECT cancel_native_forward(); END",
            token);

        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        long? published = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"CountRows\"",
                [],
                cardinality,
                count => published = count,
                forward.Token));

        var actual = await fixture.CountAsync(token);

        // Assert
        Assert.Equal(
            forward.Token,
            Assert.IsAssignableFrom<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Equal(3L, published);
        Assert.Equal(0L, actual);
        fixture.Session.ValidateCleanup(token);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Cleanup uses its independent native lifetime after the forward operation was canceled.</summary>
    [Fact]
    public async Task CountedCleanupRetainsTheNativeOwnerAfterForwardCancellation()
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var fixture = await NativeFixture.OpenAsync(forward.Token);
        forward.Cancel();
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        long? published = null;

        // Act
        await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
            fixture.Session,
            fixture.Execution,
            "DELETE FROM \"CountRows\"",
            [],
            cardinality,
            count => published = count,
            token,
            cleanup: true);

        var actual = await fixture.CountAsync(token);

        // Assert
        Assert.Equal(3L, published);
        Assert.Equal(0L, actual);
        fixture.Session.ValidateCleanup(token);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    private sealed class NativeFixture : IAsyncDisposable
    {
        public NativeFixture(
            CountContext context,
            IDbContextTransaction transaction,
            GraphRelationalReadSession session,
            GraphExecutionScope execution
        )
        {
            Context = context;
            Transaction = transaction;
            Session = session;
            Execution = execution;
        }

        internal CountContext Context { get; }

        internal IDbContextTransaction Transaction { get; }

        internal GraphRelationalReadSession Session { get; }

        internal GraphExecutionScope Execution { get; }

        public async ValueTask DisposeAsync()
        {
            var failure = await GraphReadCleanup.CaptureAsync(Session, null);
            failure = await GraphReadCleanup.CaptureAsync(Transaction, failure);
            GraphReadCleanup.Throw(await GraphReadCleanup.CaptureAsync(Context, failure));
        }

        internal static async Task<NativeFixture> OpenAsync(
            CancellationToken token
        )
        {
            var options = new DbContextOptionsBuilder<CountContext>()
                .UseSqlite("Data Source=:memory:", provider => provider.UseGraphs())
                .Options;

            var context = new CountContext(options);
            IDbContextTransaction? transaction = null;
            GraphRelationalReadSession? session = null;

            try
            {
                await context.Database.OpenConnectionAsync(token);
                await context.Database.EnsureCreatedAsync(token);
                await context.Database.ExecuteSqlRawAsync(
                    "INSERT INTO \"CountRows\" (\"Id\") VALUES (1),(2),(3)",
                    token);

                transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
                var execution = new GraphExecutionScope(new GraphQueryOptions(), token);
                var platform = SqliteGraphReadPlatform.Instance;
                session = await platform.OpenSessionAsync(
                    GraphBinding.Create(context, typeof(CountGraph)),
                    execution,
                    token);

                await session.RequireReadViewAsync([context.Model.FindEntityType(typeof(CountRow))!], token);

                return new NativeFixture(context, transaction, session, execution);
            }
            catch (Exception primary)
            {
                var failure = await GraphReadCleanup.CaptureAsync(session, primary);
                failure = await GraphReadCleanup.CaptureAsync(transaction, failure);
                GraphReadCleanup.Throw(await GraphReadCleanup.CaptureAsync(context, failure));

                throw;
            }
        }

        internal async Task<long> CountAsync(
            CancellationToken token
        )
        {
            await using var command = Context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = Transaction.GetDbTransaction();
            command.CommandText = CountSql;

            return Convert.ToInt64(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
        }
    }

    private sealed class CountContext : DbContext
    {
        public CountContext(
            DbContextOptions<CountContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<CountRow>()
                .ToTable("CountRows")
                .HasKey(row => row.Id);

            model
                .Entity<CountRow>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<CountGraph>(graph =>
            {
                graph
                    .HasIdentity("native.count.contract")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<CountRow>(node => node.HasNodeKey(row => row.Id));
            });
        }
    }

    private sealed class CountGraph : GraphAccess<long, long, long>;

    private sealed class CountRow
    {
        public long Id { get; set; }
    }
}
