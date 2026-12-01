namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BindWriteSet_AnAttempt_RejectsADifferentActualListOrAdapter(
        bool differentAdapter
    )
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

        attempt.BindWriteSet(call.Entries, call.Adapter);
        var entries = differentAdapter
            ? call.Entries
            : new List<IUpdateEntry>(call.Entries);

        var adapter = differentAdapter
            ? fixture
                .Context
                .GetService<IUpdateAdapterFactory>()
                .Create()
            : call.Adapter;

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => attempt.BindWriteSet(entries, adapter));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void BindWriteSet_ASelectedPreflightValue_CannotChangeOutsideADeclaredUnknownOutput()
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

        fixture
            .Context
            .ChangeTracker
            .Entries<BasicNode>()
            .Single()
            .Entity
            .Id = 12;

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => attempt.BindWriteSet(call.Entries, call.Adapter));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
