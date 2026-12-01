namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Fact]
    public void MoveNext_FirstFalse_MoveNextStillRejectsExpansionOfTheSameActualList()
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

        fixture.Context.Add(
            new BasicNode
            {
                Id = 22,
                GraphId = Guid.Empty,
            });

        var additional = call.Adapter.Entries.Single(entry => entry.EntityType.ClrType == typeof(BasicNode)
            && !ReferenceEquals(entry, call.Node));

        fixture.Preparer.Prepare = (entries, _) => Expanded(entries, additional);
        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();
        var batches = wrapper.BatchCommands(call.Entries, call.Adapter);
        using var iterator = batches.GetEnumerator();

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => iterator.MoveNext());

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(2, call.Entries.Count);
        Assert.Same(call.Entries, fixture.Preparer.Entries);
        Assert.Same(error, attempt.PrimaryFailure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveNext_OrdinaryFirstFalseExpansion_UsesTheActualSelectedWriteClassifier(
        bool selected
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        IUpdateEntry addition;

        if (selected)
        {
            addition = fixture.AddNode()
                .Node;
        }
        else
        {
            fixture.Context.Add(new OrdinaryRow { Id = 22 });
            addition = call.Adapter.Entries.Single(entry => entry.EntityType.ClrType == typeof(OrdinaryRow)
                && !ReferenceEquals(entry, call.Entry));
        }

        fixture.Preparer.Prepare = (entries, _) => Expanded(entries, addition);
        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        using var iterator = batches.GetEnumerator();
        var moved = false;

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => moved = iterator.MoveNext());

        // Assert
        if (selected)
        {
            Assert.Equal(
                GraphQueryFailureReason.MissingExecutor,
                Assert.IsType<GraphQueryException>(error)
                    .Reason);
        }
        else
        {
            Assert.Null(error);
            Assert.False(moved);
        }

        Assert.Equal(2, call.Entries.Count);
        Assert.Same(addition, call.Entries[1]);
        Assert.Null(fixture.State.CurrentAttempt);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void MoveNext_OrdinaryLaterBatch_CannotIntroduceSelectedEntriesAbsentFromTheInitialList()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        var selected = fixture.AddNode()
            .Node;

        var ordinary = new EntryBatch([new EntryCommand([call.Entry])]);
        var hidden = new EntryCommand([selected]);
        fixture.Preparer.Result = new[] { ordinary, new EntryBatch([hidden]) };
        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        using var iterator = batches.GetEnumerator();
        var first = false;
        ModificationCommandBatch? current = null;

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            first = iterator.MoveNext();

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            current = iterator.Current;

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = iterator.MoveNext();
        });

        // Assert
        Assert.True(first);
        Assert.Same(ordinary, current);
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, hidden.ColumnReads);
        Assert.Single(call.Entries);
        Assert.Null(fixture.State.CurrentAttempt);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
