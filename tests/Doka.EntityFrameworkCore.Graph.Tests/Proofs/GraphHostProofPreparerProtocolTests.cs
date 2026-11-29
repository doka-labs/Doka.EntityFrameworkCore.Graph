namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphHostProofPreparerProtocolTests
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
    public async Task ResetStateAsync_Per_SaveNativeResetPreservesThePreparedRentalUntilPoolReset(
        bool asynchronous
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

        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        if (asynchronous)
        {
            await wrapper.ResetStateAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            // WHY: This theory explicitly verifies the synchronous reset branch separately from ResetStateAsync.
            // ReSharper disable once MethodHasAsyncOverload
            wrapper.ResetState();
        }

        var current = fixture.State.RequireAttempt();
        fixture.State.ResetState();

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.State.RequireAttempt());

        // Assert
        Assert.Same(attempt, current);
        Assert.Equal(1, fixture.Preparer.Resets);
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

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

    private static void ConfigureOrdinary(
        ModelBuilder model
    )
    {
        model
            .Entity<OrdinaryRow>()
            .ToTable("OrdinaryRows")
            .HasKey(row => row.Id);

        model
            .Entity<OrdinaryRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private static (IList<IUpdateEntry> Entries, IUpdateAdapter Adapter, IUpdateEntry Entry) AddOrdinary(
        HostProofTestFixture fixture
    )
    {
        fixture.Context.Add(new OrdinaryRow { Id = 11 });
        var adapter = fixture
            .Context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(OrdinaryRow));

        return (new List<IUpdateEntry> { entry }, adapter, entry);
    }

    private static IEnumerable<ModificationCommandBatch> Expanded(
        IList<IUpdateEntry> entries,
        IUpdateEntry addition
    )
    {
        entries.Add(addition);

        yield break;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OrdinaryRow
    {
        public long Id { get; set; }
    }

    private sealed class ObservedSequence : IEnumerable<ModificationCommandBatch>
    {
        private readonly ModificationCommandBatch _batch;

        public ObservedSequence(
            ModificationCommandBatch batch
        )
        {
            _batch = batch;
        }

        internal string? Boundary { get; init; }
        internal Exception? Failure { get; init; }
        internal Exception? DisposeFailure { get; init; }
        internal int CurrentReads { get; private set; }
        internal int Disposals { get; private set; }

        public IEnumerator<ModificationCommandBatch> GetEnumerator()
        {
            if (Boundary is "enumerator")
            {
                throw Failure ?? new InvalidOperationException();
            }

            return new Iterator(this, _batch);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Iterator
            : IEnumerator<ModificationCommandBatch>
        {
            // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
            // ReSharper disable once ReplaceWithFieldKeyword
            private readonly ModificationCommandBatch _batch;
            private readonly ObservedSequence _source;

            private bool _moved;

            public Iterator(
                ObservedSequence source,
                ModificationCommandBatch batch
            )
            {
                _source = source;
                _batch = batch;
            }

            public ModificationCommandBatch Current
            {
                get
                {
                    _source.CurrentReads++;

                    if (_source.Boundary is "current")
                    {
                        throw _source.Failure ?? new InvalidOperationException();
                    }

                    return _batch;
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (_source.Boundary is "move")
                {
                    throw _source.Failure ?? new InvalidOperationException();
                }

                var moved = !_moved;
                _moved = true;

                return moved;
            }

            public void Reset() => throw new NotSupportedException();

            public void Dispose()
            {
                _source.Disposals++;

                if (_source.Boundary is "dispose"
                    || _source.DisposeFailure is not null)
                {
                    throw _source.DisposeFailure ?? _source.Failure ?? new InvalidOperationException();
                }
            }
        }
    }

    private sealed class EntryBatch : ModificationCommandBatch
    {
        public EntryBatch(
            IReadOnlyList<IReadOnlyModificationCommand> commands
        )
        {
            ModificationCommands = commands;
        }

        public override IReadOnlyList<IReadOnlyModificationCommand> ModificationCommands { get; }

        public override bool RequiresTransaction => true;
        public override bool AreMoreBatchesExpected => false;

        public override bool TryAddCommand(
            IReadOnlyModificationCommand modificationCommand
        ) => throw new NotSupportedException();

        public override void Complete(
            bool moreBatchesExpected
        ) => throw new NotSupportedException();

        public override void Execute(
            IRelationalConnection connection
        ) => throw new NotSupportedException();

        public override Task ExecuteAsync(
            IRelationalConnection connection,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }

    private sealed class EntryCommand : IReadOnlyModificationCommand
    {
        public EntryCommand(
            IReadOnlyList<IUpdateEntry> entries
        )
        {
            Entries = entries;
        }

        internal int ColumnReads { get; private set; }
        public ITable? Table => null;
        public IStoreStoredProcedure? StoreStoredProcedure => null;
        public string TableName => "Nodes";
        public string? Schema => null;

        public IReadOnlyList<IColumnModification> ColumnModifications
        {
            get
            {
                ColumnReads++;

                throw new InvalidOperationException("Lazy SQL column state must remain untouched.");
            }
        }

        public IReadOnlyList<IUpdateEntry> Entries { get; }

        public EntityState EntityState => EntityState.Added;
        public IColumnBase? RowsAffectedColumn => null;

        public void PropagateResults(
            RelationalDataReader relationalReader
        ) => throw new NotSupportedException();

        public void PropagateOutputParameters(
            DbParameterCollection parameterCollection,
            int baseParameterIndex
        ) => throw new NotSupportedException();
    }
}
