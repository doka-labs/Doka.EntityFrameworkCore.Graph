namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task StreamAsync_NativeReadFailure_RemainsFirstWhenReaderAndCommandDisposalAlsoFail(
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

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var primary = new IOException("native result-basis read");
        var readerCleanup = new InvalidOperationException("native result-basis reader cleanup");
        var commandCleanup = new InvalidOperationException("native result-basis command cleanup");
        var native = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        native.Transaction = transaction.GetDbTransaction();
        native.CommandText = "SELECT 1";
        var command = new NativeFaultCommand(native, primary, readerCleanup, commandCleanup);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (var value in GraphResultBasisCommand
                .StreamAsync(
                    () => command,
                    static _ => { },
                    static reader => reader.GetInt32(0),
                    static () => { },
                    cancellationToken)

                // WHY: StreamAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken))
            {
                _ = value;
            }
        });

        var usable = await host
            .Database
            .SqlQueryRaw<int>("SELECT 1 AS Value")
            .SingleAsync(cancellationToken);

        // Assert
        // WHY: AggregateException.Flatten uses breadth-first order and moves the outer command
        // cleanup before the nested original pair. Assert the actual chronological ownership tree.
        var failures = Assert.IsType<AggregateException>(failure)
            .InnerExceptions;

        Assert.Equal(2, failures.Count);
        var originalAndReader = Assert.IsType<AggregateException>(failures[0])
            .InnerExceptions;

        Assert.Collection(
            originalAndReader,
            error => Assert.Same(primary, error),
            error => Assert.Same(readerCleanup, error));

        Assert.Same(commandCleanup, failures[1]);
        Assert.True(command.InnerDisposed);
        Assert.True(command.Reader!.InnerDisposed);
        Assert.Equal(1, usable);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
