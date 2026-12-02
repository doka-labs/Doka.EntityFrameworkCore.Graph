namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Theory]
    [InlineData("raw")]
    [InlineData("foreign")]
    public void Execute_OrdinaryExecution_RequiresTheSameActualScopeCarrier(
        string kind
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        using var foreign = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(foreign);
        var batches = kind is "raw"
            ? Array.Empty<ModificationCommandBatch>()
            : foreign
                .Context
                .GetService<ICommandBatchPreparer>()
                .BatchCommands(call.Entries, call.Adapter);

        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = Record.Exception(() => executor.Execute(batches, connection));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Execute_AnOrdinaryCarrier_CannotBeForwardedTwiceEvenIfTheOriginalDidNotEnumerate()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();
        var first = 0;

        // WHY: Invoke the same forwarding operation twice to prove that the carrier rejects its second handoff;
        // the second handoff of the same batch sequence is the behavior under test.
        // ReSharper disable once PossibleMultipleEnumeration
        int Execute() => executor.Execute(batches, connection);

        // Act
        var error = Record.Exception(() =>
        {
            first = Execute();
            _ = Execute();
        });

        // Assert
        Assert.Equal(17, first);
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Null(fixture.State.CurrentAttempt);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
