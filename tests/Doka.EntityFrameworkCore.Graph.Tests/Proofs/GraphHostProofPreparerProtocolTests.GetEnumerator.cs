namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Fact]
    public void GetEnumerator_ActualAdmittedBatch_IsReturnedWithoutBuildingLazyColumnModifications()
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

        var command = new EntryCommand([call.Node]);
        var batch = new EntryBatch([command]);
        var source = new ObservedSequence(batch);
        fixture.Preparer.Result = source;
        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        using var iterator = wrapper
            .BatchCommands(call.Entries, call.Adapter)
            .GetEnumerator();

        var moved = iterator.MoveNext();
        var first = iterator.Current;
        var second = iterator.Current;
        var ended = iterator.MoveNext();

        // Assert
        Assert.True(moved);
        Assert.False(ended);
        Assert.Same(batch, first);
        Assert.Same(first, second);
        Assert.Equal(1, source.CurrentReads);
        Assert.Equal(0, command.ColumnReads);
        Assert.Same(call.Entries, fixture.Preparer.Entries);
        Assert.Same(call.Adapter, fixture.Preparer.Adapter);
        Assert.Null(attempt.PrimaryFailure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enumerator")]
    [InlineData("move")]
    [InlineData("current")]
    [InlineData("dispose")]
    public void GetEnumerator_EnumerationFailures_PreserveFirstPrimaryAndIndependentDisposalCleanup(
        string boundary
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var owner = new HostProofTestOwner();
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        var primary = new InvalidOperationException("Native enumeration failed.");
        var cleanup = new InvalidOperationException("Native enumerator cleanup failed.");
        var source = new ObservedSequence(new EntryBatch([new EntryCommand([call.Node])]))
        {
            Boundary = boundary,
            Failure = primary,
            DisposeFailure = boundary is "move" or "current"
                ? cleanup
                : null,
        };

        fixture.Preparer.Result = source;
        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        // Act
        var error = Record.Exception(() =>
        {
            using var iterator = batches.GetEnumerator();
            _ = iterator.MoveNext();
        });

        // Assert
        Assert.Same(primary, error);
        Assert.Same(primary, attempt.PrimaryFailure);
        Assert.Same(primary, owner.Primary);
        Assert.Equal(
            boundary is "enumerator"
                ? 0
                : 1,
            source.Disposals);

        if (boundary is "move" or "current")
        {
            Assert.Same(cleanup, Assert.Single(owner.Cleanup));
        }
        else
        {
            Assert.Empty(owner.Cleanup);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetEnumerator_APredeclaredSharingCandidate_MayExpandTheSameListEvenWithoutABatch()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        fixture.Context.Add(
            new BasicNode
            {
                Id = 22,
                GraphId = Guid.Empty,
            });

        var additional = call.Adapter.Entries.Single(entry => entry.EntityType.ClrType == typeof(BasicNode)
            && !ReferenceEquals(entry, call.Node));

        using var attempt = fixture.Prepare(
            [call.Node, additional],
            outputs: null,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        fixture.Preparer.Prepare = (entries, _) => Expanded(entries, additional);
        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        using var iterator = wrapper
            .BatchCommands(call.Entries, call.Adapter)
            .GetEnumerator();

        var moved = iterator.MoveNext();

        // Assert
        Assert.False(moved);
        Assert.Equal(2, call.Entries.Count);
        Assert.Same(additional, call.Entries[1]);
        Assert.Null(attempt.PrimaryFailure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetEnumerator_UnrelatedEntriesInASelectedModel_KeepActualBatchesAndLazyColumnsWithoutAnAttempt()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        var command = new EntryCommand([call.Entry]);
        var batch = new EntryBatch([command]);
        var source = new ObservedSequence(batch);
        fixture.Preparer.Result = source;
        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        using var iterator = wrapper
            .BatchCommands(call.Entries, call.Adapter)
            .GetEnumerator();

        var moved = iterator.MoveNext();
        var current = iterator.Current;
        var ended = iterator.MoveNext();

        // Assert
        Assert.True(moved);
        Assert.False(ended);
        Assert.Same(batch, current);
        Assert.Same(call.Entries, fixture.Preparer.Entries);
        Assert.Same(call.Adapter, fixture.Preparer.Adapter);
        Assert.Equal(0, command.ColumnReads);
        Assert.Null(fixture.State.CurrentAttempt);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetEnumerator_OrdinaryIteratorFailure_KeepsNativePrimaryAndIndependentDisposalError(
        bool cleanupFails
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        var primary = new InvalidOperationException("Ordinary native enumeration failed.");
        var cleanup = new InvalidOperationException("Ordinary native cleanup failed.");
        var source = new ObservedSequence(new EntryBatch([new EntryCommand([call.Entry])]))
        {
            Boundary = "move",
            Failure = primary,
            DisposeFailure = cleanupFails
                ? cleanup
                : null,
        };

        fixture.Preparer.Result = source;
        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        // Act
        var error = Record.Exception(() =>
        {
            using var iterator = batches.GetEnumerator();
            _ = iterator.MoveNext();
        });

        // Assert
        if (cleanupFails)
        {
            var combined = Assert.IsType<AggregateException>(error);
            Assert.Collection(
                combined.InnerExceptions,
                item => Assert.Same(primary, item),
                item => Assert.Same(cleanup, item));
        }
        else
        {
            Assert.Same(primary, error);
        }

        Assert.Equal(1, source.Disposals);
        Assert.Null(fixture.State.CurrentAttempt);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetEnumerator_AlternateOrdinaryPreparation_KeepsOriginalArgumentsAndChecksActualBatchEntries()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureOrdinary);
        var call = AddOrdinary(fixture);
        var command = new EntryCommand([call.Entry]);
        IReadOnlyModificationCommand[] commands = [command];
        var batch = new EntryBatch(commands);
        fixture.Preparer.Result = new[] { batch };
        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        using var iterator = wrapper
            .CreateCommandBatches(commands, true)
            .GetEnumerator();

        var moved = iterator.MoveNext();
        var actual = iterator.Current;

        // Assert
        Assert.True(moved);
        Assert.Same(batch, actual);
        Assert.Same(commands, fixture.Preparer.Commands);
        Assert.True(fixture.Preparer.More);
        Assert.Equal(0, command.ColumnReads);
        Assert.Null(fixture.State.CurrentAttempt);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetEnumerator_APreparedMixed_SaveAcceptsUnadmittedPayloadOnlyUpdatesOfAnIndexedEntity()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var payload = new BasicNode
        {
            StorageId = 202,
            GraphId = Guid.Empty,
            Id = 22,
            Revision = 1,
        };

        fixture.Context.Attach(payload);
        fixture
            .Context
            .Entry(payload)
            .Property(row => row.Revision)
            .CurrentValue = 2;

        fixture
            .Context
            .Entry(payload)
            .Property(row => row.Revision)
            .IsModified = true;

        var unrelated = call.Adapter.Entries.Single(entry => ReferenceEquals(
            entry.ToEntityEntry()
                .Entity,
            payload));

        using var attempt = fixture.Prepare(
            [call.Node],
            outputs: null,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        call.Entries.Add(unrelated);
        var batch = new EntryBatch([new EntryCommand([call.Node, unrelated])]);
        fixture.Preparer.Result = new[] { batch };

        // Act
        using var iterator = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter)
            .GetEnumerator();

        var moved = iterator.MoveNext();
        var actual = iterator.Current;

        // Assert
        Assert.True(moved);
        Assert.Same(batch, actual);
        Assert.Same(call.Entries, fixture.Preparer.Entries);
        Assert.Null(attempt.PrimaryFailure);
        Assert.NotNull(fixture.State.Index.Find(unrelated.EntityType));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
