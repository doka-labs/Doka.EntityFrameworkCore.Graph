namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Fact]
    public void GraphHostProofPreparerProtocol_APreparedSequence_HasOneConsumerAndCannotRewind()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        using var attempt = fixture.Prepare(
            [call.Node],
            outputs: null,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        // WHY: Bind the operation once; the second attempt must reject reuse of this single-consumer source.
        // The invocation selects the generic enumerator; the inherited method group has no unambiguous natural type.
        // ReSharper disable once ConvertClosureToMethodGroup
        // ReSharper disable once ConvertToLocalFunction
        var open = () => batches.GetEnumerator();
        using var iterator = open();

        // Act
        var repeated = Record.Exception(open);
        var rewind = Record.Exception(iterator.Reset);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(repeated)
                .Reason);

        Assert.IsType<NotSupportedException>(rewind);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphHostProofPreparerProtocol_AnOrdinaryCarrier_RejectsADisposedOriginalRental()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        fixture.Context.Dispose();

        // Act
        var error = Record.Exception(batches.GetEnumerator);

        // Assert
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(error)
                .Code);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
