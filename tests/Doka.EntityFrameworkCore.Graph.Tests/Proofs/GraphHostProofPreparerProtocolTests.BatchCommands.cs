namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Fact]
    public void BatchCommands_EmptyIndex_ReturnsTheExactEnumerableAndAlternateArgumentsWithoutEnumerating()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(selected: false);
        var call = fixture.AddNode();
        var original = fixture.Preparer;
        var commands = Array.Empty<IReadOnlyModificationCommand>();
        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        var returned = wrapper.BatchCommands(call.Entries, call.Adapter);
        var alternate = wrapper.CreateCommandBatches(commands, true);

        // Assert
        Assert.Same(original.Result, returned);
        Assert.Same(original.Result, alternate);
        Assert.Same(call.Entries, original.Entries);
        Assert.Same(call.Adapter, original.Adapter);
        Assert.Same(commands, original.Commands);
        Assert.True(original.More);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void BatchCommands_AnOrdinaryList_CannotHideAnUnindexedForeignContextEntry()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        using var foreign = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(foreign);
        var preparer = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        var error = Record.Exception(() => preparer.BatchCommands(call.Entries, call.Adapter));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Null(fixture.Preparer.Entries);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(0, foreign.Guard.OpenAttempts);
    }
}
