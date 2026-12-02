namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_OrdinaryExecution_PreservesTheExactOriginalResultTaskConnectionAndFailure(
        bool failed
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        var expected = new InvalidOperationException("The ordinary native executor failed.");
        var task = failed
            ? Task.FromException<int>(expected)
            : Task.FromResult(31);

        fixture.Executor.ResultTask = task;
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var actual = executor.ExecuteAsync(batches, connection, cancellationToken);
        int? result = null;
        var error = await Record.ExceptionAsync(async () =>
        {
            result = await actual;
        });

        // Assert
        Assert.Same(task, actual);
        Assert.Same(batches, fixture.Executor.Batches);
        Assert.Same(connection, fixture.Executor.Connection);
        Assert.Equal(cancellationToken, fixture.Executor.Token);
        Assert.Equal(1, fixture.Executor.Calls);

        if (failed)
        {
            Assert.Same(expected, error);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(31, result);
        }

        Assert.Null(fixture.State.CurrentAttempt);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
