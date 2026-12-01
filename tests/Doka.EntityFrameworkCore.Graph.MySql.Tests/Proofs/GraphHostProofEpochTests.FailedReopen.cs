namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    /// <summary>
    /// A reopen that fails or is canceled leaves the previous epoch retired, and the next successful open starts a
    /// fresh live epoch. A Host connection interceptor next to Graph's observer cancels the third case: EF Core 10.0
    /// then delivers no cancel callback to any interceptor, and the epoch stays retired through the opening callback.
    /// </summary>
    [Theory]
    [MemberData(nameof(FailedReopenCases))]
    public async Task OpenConnection_FailedOrCanceledReopen_KeepsThePreviousEpochRetired(
        string target,
        string reopen
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var cancel = new CancelingOpen();

        // WHY: EF Core 10.0's composite connection interceptor forwards no ConnectionCanceled, so the asynchronous
        // case keeps Graph's observer as the only connection interceptor to receive that callback.
        // https://github.com/dotnet/efcore/issues/39254
        await using var context = reopen == "sync-canceled"
            ? CreateContext(database, cancel)
            : CreateContext(database);

        var connection = context.Database.GetDbConnection();
        DbTransaction? previousTransaction;
        MySqlGraphHostProofAuthority? previous;

        await using (var first = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            previousTransaction = first.GetDbTransaction();
            previous = MySqlGraphSessionLease.PeekAuthority(connection);
            await first.RollbackAsync(cancellationToken);
        }

        await context.Database.CloseConnectionAsync();
        var original = context.Database.GetConnectionString()!;

        // Act
        Exception? failure;

        switch (reopen)
        {
            case "sync-failed":
                context.Database.SetConnectionString(
                    new MySqlConnectionStringBuilder(original)
                    {
                        Port = 1,
                        ConnectionTimeout = 2,
                    }.ConnectionString);

                // WHY: The synchronous open reaches the synchronous connection failure callback.
                // ReSharper disable once MethodHasAsyncOverload
                // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                // ReSharper disable once AccessToDisposedClosure
                failure = Record.Exception(() => context.Database.OpenConnection());
                context.Database.SetConnectionString(original);
                break;
            case "async-canceled":
                failure = await Record.ExceptionAsync(() =>
                    context.Database.OpenConnectionAsync(new CancellationToken(true)));

                break;
            default:
                cancel.Armed = true;

                // WHY: The synchronous open reaches the synchronous connection cancellation callback.
                // ReSharper disable once MethodHasAsyncOverload
                // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                // ReSharper disable once AccessToDisposedClosure
                failure = Record.Exception(() => context.Database.OpenConnection());
                break;
        }

        var afterFailure = MySqlGraphSessionLease.PeekAuthority(connection);
        await using var next = await context.Database.BeginTransactionAsync(cancellationToken);
        var current = MySqlGraphSessionLease.PeekAuthority(connection);
        await next.RollbackAsync(cancellationToken);

        // Assert
        Assert.NotNull(failure);
        Assert.Equal(reopen != "sync-failed", failure is OperationCanceledException);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(previous)
                .IsRetired);

        Assert.True(afterFailure is null or { IsRetired: true });
        var fresh = Assert.IsType<MySqlGraphHostProofAuthority>(current);
        Assert.NotSame(previous, fresh);
        Assert.NotSame(previousTransaction, fresh.Transaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    public static TheoryData<string, string> FailedReopenCases()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "sync-failed");
            cases.Add(target, "async-canceled");
            cases.Add(target, "sync-canceled");
        }

        return cases;
    }

    /// <summary>A Host connection interceptor that cancels one synchronous open before it reaches the driver.</summary>
    private sealed class CancelingOpen : DbConnectionInterceptor
    {
        internal bool Armed { get; set; }

        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed)
            {
                Armed = false;

                throw new OperationCanceledException("The Host canceled this open.");
            }

            return result;
        }
    }
}
