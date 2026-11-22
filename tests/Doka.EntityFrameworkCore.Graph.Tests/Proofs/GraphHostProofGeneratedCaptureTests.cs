namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphHostProofGeneratedCaptureTests
{
    /// <summary>Preserves the actual shallow Host comparer's equality under both expression execution modes.</summary>
    /// <param name="equal">Whether the independently allocated byte arrays have equal contents.</param>
    /// <param name="interpreted">Whether to interpret the configured expression instead of emitting code.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Compile_BinaryPayloadComparer_PreservesBytewiseEqualityAcrossExecutionModes(
        bool equal,
        bool interpreted
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureBinarySnapshots);
        var comparer = fixture
                .Context
                .Model
                .FindEntityType(typeof(BasicEdge))
                ?.FindProperty(nameof(BasicEdge.BinaryPayload))
                ?.GetValueComparer()
            ?? throw new InvalidOperationException("The configured binary payload comparer is missing.");

        var expression = (Expression<Func<byte[]?, byte[]?, bool>>)comparer.EqualsExpression;
        byte[] first = [1, 2];
        byte[] second = equal
            ? [1, 2]
            : [1, 3];

        // Act
        var actual = expression
            .Compile(preferInterpretation: interpreted)(first, second);

        // Assert
        Assert.Equal(equal, actual);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_EmptyIndex_PreservesExactExecutorArgumentsResultsAndAsyncTask(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(selected: false);
        var wrapper = fixture.Context.GetService<IBatchExecutor>();
        var original = fixture.Executor;
        var connection = fixture.Context.GetService<IRelationalConnection>();
        var batches = Array.Empty<ModificationCommandBatch>();
        var cancellationToken = TestContext.Current.CancellationToken;
        Task<int>? task = null;

        // Act
        var value = asynchronous
            ? await (task = wrapper.ExecuteAsync(batches, connection, cancellationToken))

            // WHY: This theory must exercise both synchronous and asynchronous wrappers independently.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            : wrapper.Execute(batches, connection);

        // Assert
        Assert.Equal(17, value);
        Assert.Equal(1, original.Calls);
        Assert.Same(batches, original.Batches);
        Assert.Same(connection, original.Connection);

        if (asynchronous)
        {
            Assert.Same(original.ResultTask, task);
            Assert.Equal(cancellationToken, original.Token);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_ActualGeneratedZero_IsCapturedFromNormalOrShadowEntryBeforeReset(
        bool shadow
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(shadow: shadow);
        var call = fixture.AddNode();
        var property = call.Node.EntityType.FindProperty(
            shadow
                ? "ShadowStorage"
                : "StorageId")!;

        var selected = fixture.State.Index.Find(call.Node.EntityType)!.GeneratedOutputs
            .Single(item => ReferenceEquals(item.Metadata, property));

        using var attempt = fixture.Prepare(
            [call.Node],
            [new GraphHostProofOutputSlot(call.Node, selected)],
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        fixture.Executor.BeforeReturn = () => call.Node.SetStoreGeneratedValue(property, 0L);
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var count = executor.Execute(Array.Empty<ModificationCommandBatch>(), connection);
        var captured = attempt.CapturedOutputs[0];
        var retained = attempt.Execution.RetainedRecords;

        // WHY: Dispose the generated-output attempt before checking its captured-output visibility and retained-state
        // release.
        // ReSharper disable once DisposeOnUsingVariable
        attempt.Dispose();

        // Assert
        Assert.Equal(17, count);
        Assert.Equal(0L, Assert.IsType<long>(captured));
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Preparer.Resets);
        Assert.Equal(2, retained);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("foreign-selection")]
    public void Prepare_AClosedPlan_RejectsMissingDuplicateOrFabricatedRequiredOutputSelection(
        string kind
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selected = StorageOutput(fixture, call.Node);
        var actual = new GraphHostProofOutputSlot(call.Node, selected);
        IReadOnlyList<GraphHostProofOutputSlot> outputs = kind switch
        {
            "missing" => [],
            "duplicate" => [actual, actual],
            _ =>
            [
                new GraphHostProofOutputSlot(
                    call.Node,
                    new GraphHostProofPropertySelection(selected.Metadata, selected.OutputRoles)),
            ],
        };

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.Prepare(
            [call.Node],
            outputs,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_AnUnresolvedRequiredOutput_NeverPublishesPartialCapture(
        bool asynchronous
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

        attempt.BindWriteSet(call.Entries, call.Adapter);
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() =>
                executor.ExecuteAsync([], connection, TestContext.Current.CancellationToken))
            : Record.Exception(() => executor.Execute([], connection));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var captureError = Record.Exception(() => attempt.CapturedOutputs);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Same(error, owner.Primary);
        Assert.IsType<InvalidOperationException>(captureError);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(1, owner.Begins);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Empty(owner.Cleanup);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_Exact_CaptureBudgetIsReservedBeforeMaterializationAndReleasedOnFailure(
        bool enough
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var property = StorageOutput(fixture, call.Node)
            .Metadata;

        var owner = new HostProofTestOwner();
        using var attempt = fixture.Prepare(
            [call.Node],
            limit: enough
                ? 2
                : 1,
            owner: owner,
            outputs: null,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        fixture.Executor.BeforeReturn = () => call.Node.SetStoreGeneratedValue(property, 42L);
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = await Record.ExceptionAsync(() =>
            executor.ExecuteAsync([], connection, TestContext.Current.CancellationToken));

        var retained = attempt.Execution.RetainedRecords;

        // WHY: Dispose the generated-output attempt before checking its captured-output visibility and retained-state
        // release.
        // ReSharper disable once DisposeOnUsingVariable
        attempt.Dispose();

        // Assert
        if (enough)
        {
            Assert.Null(error);
            Assert.Equal(2, retained);
        }
        else
        {
            Assert.IsType<GraphBudgetExceededException>(error);
            Assert.Same(error, owner.Primary);
            Assert.Equal(0, retained);
        }

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_CancellationAfterInnerExecution_KeepsTheExactTokenAndClosesTheChild(
        bool asynchronous
    )
    {
        // Arrange
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var owner = new HostProofTestOwner();
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: operation.Token);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        fixture.Executor.BeforeReturn = operation.Cancel;
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() => executor.ExecuteAsync([], connection, operation.Token))
            : Record.Exception(() => executor.Execute([], connection));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var captureError = Record.Exception(() => attempt.CapturedOutputs);

        // Assert
        Assert.Equal(
            operation.Token,
            Assert.IsType<OperationCanceledException>(error)
                .CancellationToken);

        Assert.Same(error, owner.Primary);
        Assert.IsType<InvalidOperationException>(captureError);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_NativeFailure_RemainsPrimaryWhenChildReleaseIndependentlyFails(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var primary = new InvalidOperationException("Native execution failed.");
        var cleanup = new InvalidOperationException("Child lending cleanup failed.");
        var owner = new HostProofTestOwner { EndFailure = cleanup };
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        fixture.Executor.BeforeReturn = () => throw primary;
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() =>
                executor.ExecuteAsync([], connection, TestContext.Current.CancellationToken))
            : Record.Exception(() => executor.Execute([], connection));

        // Assert
        Assert.Same(primary, error);
        Assert.Same(primary, owner.Primary);
        Assert.Same(cleanup, Assert.Single(owner.Cleanup));
        Assert.Equal(1, owner.Begins);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Execute_ANativeOwnerValidationFailure_PreventsInnerExecutionAndChildLending()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var expected = new InvalidOperationException("The actual native frame changed.");
        var owner = new HostProofTestOwner { ValidationFailure = expected };
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = Record.Exception(() => executor.Execute([], connection));

        // Assert
        Assert.Same(expected, error);
        Assert.Same(expected, owner.Primary);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, owner.Begins);
        Assert.Equal(0, owner.Ends);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Execute_AFailedSelectedSnapshot_ReleasesAllProvisionalOutputOwnership()
    {
        // Arrange
        var snapshots = new SnapshotControl();
        using var fixture = new HostProofTestFixture(configure: model => ConfigureSnapshots(model, snapshots));

        var call = fixture.AddNode();
        var property = StorageOutput(fixture, call.Node)
            .Metadata;

        var owner = new HostProofTestOwner();
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        var expected = new InvalidOperationException("Snapshot failed.");
        fixture.Executor.BeforeReturn = () =>
        {
            call.Node.SetStoreGeneratedValue(property, 42L);
            snapshots.Failure = expected;
        };

        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = Record.Exception(() => executor.Execute([], connection));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var captureError = Record.Exception(() => attempt.CapturedOutputs);

        // Assert
        Assert.Same(expected, error);
        Assert.Same(expected, owner.Primary);
        Assert.IsType<InvalidOperationException>(captureError);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task ExecuteAsync_Async_CaptureWaitsForActualInnerCompletionAndASuccessfulPassCannotReplay()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var property = StorageOutput(fixture, call.Node)
            .Metadata;

        using var attempt = fixture.Prepare(
            [call.Node],
            outputs: null,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Executor.ResultTask = completion.Task;
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();
        Task<int>? pending = null;

        // Act
        Exception? before;
        bool completedEarly;
        int result;

        try
        {
            pending = executor.ExecuteAsync([], connection, TestContext.Current.CancellationToken);
            completedEarly = pending.IsCompleted;

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            before = Record.Exception(() => attempt.CapturedOutputs);
            call.Node.SetStoreGeneratedValue(property, 42L);
            completion.SetResult(19);
            result = await pending;
        }
        finally
        {
            completion.TrySetCanceled(TestContext.Current.CancellationToken);

            if (pending is not null)
            {
                _ = await Record.ExceptionAsync(() => pending);
            }
        }

        var replay = Record.Exception(() => executor.Execute([], connection));

        // Assert
        Assert.False(completedEarly);
        Assert.IsType<InvalidOperationException>(before);
        Assert.Equal(19, result);
        Assert.Equal(42L, Assert.IsType<long>(attempt.CapturedOutputs[0]));
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(replay)
                .Reason);

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Specified_ExplicitNullOrZeroPreflightAvailability_IsDistinctFromAnUnknownOutput(
        bool zero
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selected = StorageOutput(fixture, call.Node);
        object? value = zero
            ? 0L
            : null;

        // Act
        var known = new GraphHostProofOutputSlot(call.Node, selected, GraphValue.Specified(value));
        var unknown = new GraphHostProofOutputSlot(call.Node, selected);

        // Assert
        Assert.True(known.InitialValue.IsSpecified);
        Assert.Equal(value, known.InitialValue.Value);
        Assert.False(unknown.InitialValue.IsSpecified);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_ActualPrincipalDependentOutputCorrelation_AcceptsOnlyMatchingResolvedValues(
        bool matching
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(
            configure: model =>
            {
                model
                    .Entity<BasicNode>()
                    .Property(row => row.Id)
                    .ValueGeneratedOnAdd();

                model
                    .Entity<BasicEdge>()
                    .HasOne<BasicNode>()
                    .WithMany()
                    .HasForeignKey(row => row.FromId)
                    .HasPrincipalKey(row => row.Id);
            });

        var call = fixture.AddNode();
        fixture
            .Context
            .ChangeTracker
            .Entries<BasicNode>()
            .Single()
            .Property(row => row.Id)
            .IsTemporary = true;

        fixture.Context.Add(
            new BasicEdge
            {
                GraphId = Guid.Empty,
                FromId = 11,
                ToId = 11,
            });

        var edge = call.Adapter.Entries.Single(entry => entry.EntityType.ClrType == typeof(BasicEdge));
        var dependent = fixture
            .Context
            .ChangeTracker
            .Entries<BasicEdge>()
            .Single();

        var principalProperty = call.Node.EntityType.FindProperty(nameof(BasicNode.Id))!;
        var entries = new[] { call.Node, edge };
        var outputs = entries
            .SelectMany(entry => fixture.State.Index.Find(entry.EntityType)!.GeneratedOutputs
                .Select(selected => ReferenceEquals(entry, edge) && selected.Metadata.Name is nameof(BasicEdge.FromId)
                    ? new GraphHostProofOutputSlot(
                        entry,
                        selected,
                        principal: call.Node,
                        principalProperty: principalProperty)
                    : new GraphHostProofOutputSlot(entry, selected)))
            .ToArray();

        using var attempt = fixture.Prepare(
            entries,
            outputs,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(new List<IUpdateEntry>(entries), call.Adapter);
        fixture.Executor.BeforeReturn = () =>
        {
            call.Node.SetStoreGeneratedValue(

                // WHY: The fake executor invokes this hook synchronously during execution, before its fixture is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                StorageOutput(fixture, call.Node)
                    .Metadata,
                101L);

            edge.SetStoreGeneratedValue(

                // WHY: The fake executor invokes this hook synchronously during execution, before its fixture is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                StorageOutput(fixture, edge)
                    .Metadata,
                102L);

            call.Node.SetStoreGeneratedValue(principalProperty, 42L);
            dependent.Property(row => row.FromId)
                .CurrentValue = matching
                ? 42L
                : 43L;
        };

        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = Record.Exception(() => executor.Execute([], connection));

        // Assert
        if (matching)
        {
            Assert.Null(error);
            var position = Array.FindIndex(
                outputs,
                slot => ReferenceEquals(slot.Entry, edge)
                    && slot.Selection.Metadata.Name is nameof(BasicEdge.FromId));

            Assert.True(position >= 0);
            Assert.Equal(42L, Assert.IsType<long>(attempt.CapturedOutputs[position]));
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.InvalidRequest,
                Assert.IsType<GraphQueryException>(error)
                    .Reason);

            Assert.Equal(0, attempt.Execution.RetainedRecords);
        }

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Constructor_OutputPropagation_CannotInventAPrincipalRelationship()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selected = StorageOutput(fixture, call.Node);

        // Act
        var error = Record.Exception(() => new GraphHostProofOutputSlot(
            call.Node,
            selected,
            principal: call.Node,
            principalProperty: selected.Metadata));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Check_FrozenAdmission_UsesPreflightValuesEvenIfTrackingAlreadyChangedBeforeConstruction()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selection = fixture.State.Index.Find(call.Node.EntityType)
            ?? throw new InvalidOperationException("The selected test entry is missing.");

        var writes = selection
            .Properties
            .Select(item => item.Metadata)
            .ToArray();

        var frozen = writes.ToDictionary(property => property, property => call.Node.GetCurrentValue(property));
        var identity = call.Node.EntityType.FindProperty(nameof(BasicNode.Id))
            ?? throw new InvalidOperationException("The actual identity property is missing.");

        fixture
            .Context
            .ChangeTracker
            .Entries<BasicNode>()
            .Single()
            .Entity
            .Id = 12;

        var outputs = new[] { new GraphHostProofOutputSlot(call.Node, StorageOutput(fixture, call.Node)) };
        var admission = new GraphHostProofEntryAdmission(call.Node, [EntityState.Added], writes, frozen);
        frozen[identity] = 12L;

        // Act
        var error = Record.Exception(() => admission.Check(selection, outputs));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(error);
        Assert.Equal(GraphQueryFailureReason.InvalidRequest, rejection.Reason);
        Assert.Contains("preflight value changed", rejection.Message, StringComparison.Ordinal);
        Assert.Equal(12L, call.Node.GetCurrentValue(identity));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("foreign")]
    [InlineData("unselected")]
    public void Constructor_FrozenAdmission_RequiresTheCompleteExactSelectedPropertyDictionary(
        string kind
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        using var foreign = new HostProofTestFixture(
            configure: model =>
                model
                    .Entity<BasicNode>()
                    .ToTable("ForeignAdmissionNodes"));

        var call = fixture.AddNode();
        var selection = fixture.State.Index.Find(call.Node.EntityType)
            ?? throw new InvalidOperationException("The selected test entry is missing.");

        var writes = selection
            .Properties
            .Select(item => item.Metadata)
            .ToArray();

        var frozen = writes.ToDictionary(property => property, property => call.Node.GetCurrentValue(property));

        if (kind is "missing")
        {
            frozen.Remove(writes[0]);
        }
        else
        {
            var property = kind is "foreign"
                ? foreign.Context.Model.FindEntityType(typeof(BasicNode))!.FindProperty(writes[0].Name)!
                : call.Node.EntityType.FindProperty(nameof(BasicNode.Revision))!;

            frozen.Add(property, 0L);
        }

        // Act
        var error = Record.Exception(() =>
            new GraphHostProofEntryAdmission(call.Node, [EntityState.Added], writes, frozen));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(0, foreign.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_OnlyActualSuccessfulExecutor_CapturePublishesAnEmptyOutputSet(
        bool execute
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(
            configure: model =>
                model
                    .Entity<BasicNode>()
                    .Property(row => row.StorageId)
                    .ValueGeneratedNever());

        var call = fixture.AddNode();
        using var attempt = fixture.Prepare(
            [call.Node],
            outputs: [],
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batches = fixture
            .Context
            .GetService<ICommandBatchPreparer>()
            .BatchCommands(call.Entries, call.Adapter);

        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var count = execute
            ? executor.Execute(batches, connection)
            : 17;

        var captured = attempt.HasCapturedOutputs;
        var outputs = captured
            ? attempt.CapturedOutputs
            : null;

        // WHY: Dispose the generated-output attempt before checking its captured-output visibility and retained-state
        // release.
        // ReSharper disable once DisposeOnUsingVariable
        attempt.Dispose();
        var afterDisposal = attempt.HasCapturedOutputs;

        // Assert
        Assert.Equal(17, count);
        Assert.Equal(execute, captured);
        Assert.Equal(
            execute
                ? 1
                : 0,
            fixture.Executor.Calls);

        if (execute)
        {
            Assert.Empty(Assert.IsType<IReadOnlyList<object?>>(outputs, exactMatch: false));
        }
        else
        {
            Assert.Null(outputs);
        }

        Assert.False(afterDisposal);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_ActualAdmission_DetachesShallowBinarySnapshotsWithoutReplacingHostEquality(
        bool frozen
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureBinarySnapshots);
        byte[] bytes = [1, 2];
        fixture.Context.Add(
            new BasicEdge
            {
                GraphId = Guid.Empty,
                FromId = 11,
                ToId = 22,
                BinaryPayload = bytes,
            });

        var adapter = fixture
            .Context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BasicEdge));
        var selection = fixture.State.Index.Find(entry.EntityType)
            ?? throw new InvalidOperationException("The actual selected edge is missing.");

        var property = entry.EntityType.FindProperty(nameof(BasicEdge.BinaryPayload))
            ?? throw new InvalidOperationException("The actual binary property is missing.");

        var comparer = property.GetValueComparer()
            ?? throw new InvalidOperationException("The deliberately shallow Host comparer is missing.");

        var writes = selection
            .Properties
            .Select(item => item.Metadata)
            .ToArray();

        var values = writes.ToDictionary(item => item, entry.GetCurrentValue);
        var admission = frozen
            ? new GraphHostProofEntryAdmission(entry, [EntityState.Added], writes, values)
            : new GraphHostProofEntryAdmission(entry, [EntityState.Added], writes);

        var outputs = selection
            .GeneratedOutputs
            .Where(item => entry.HasTemporaryValue(item.Metadata)
                || entry.IsStoreGenerated(item.Metadata)
                || entry.IsConceptualNull(item.Metadata))
            .Select(item => new GraphHostProofOutputSlot(entry, item))
            .ToArray();

        var shallow = ReferenceEquals(bytes, comparer.Snapshot(bytes));
        var sameContentsEqual = comparer.Equals(bytes, new byte[] { 1, 2 });

        // Act
        bytes[0] = 9;
        var error = Record.Exception(() => admission.Check(selection, outputs));

        // Assert
        Assert.True(shallow);
        Assert.True(sameContentsEqual);
        Assert.Contains(selection.Properties, item => ReferenceEquals(item.Metadata, property));
        Assert.Same(bytes, entry.GetCurrentValue(property));
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void ConfigureBinarySnapshots(
        ModelBuilder model
    )
    {
        // WHY: Pin Enumerable so C# 14 cannot insert Span conversions that the expression interpreter rejects.
        model
            .Entity<BasicEdge>()
            .Property(row => row.BinaryPayload)
            .Metadata
            .SetValueComparer(
                new ValueComparer<byte[]?>(
                    (left, right) => left == null
                        ? right == null
                        : right != null && Enumerable.SequenceEqual(left, right),
                    value => value == null
                        ? 0
                        : value.Length,
                    value => value));

        model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge =>
            edge.WhereSource(row => row.BinaryPayload != null)));
    }

    private static GraphHostProofPropertySelection StorageOutput(
        HostProofTestFixture fixture,
        IUpdateEntry entry
    ) => fixture.State.Index.Find(entry.EntityType)!.GeneratedOutputs
        .Single(item => item.Metadata.Name is "StorageId");

    private static void ConfigureSnapshots(
        ModelBuilder model,
        SnapshotControl snapshots
    )
    {
        // WHY: This separate factory keeps the retained comparer closure limited to its control.
        // A test's later entry/fixture captures must never become part of a model expression closure.
        model
            .Entity<BasicNode>()
            .Property(row => row.StorageId)
            .Metadata
            .SetValueComparer(
                new ValueComparer<long>(
                    (left, right) => left == right,
                    value => value.GetHashCode(),
                    value => snapshots.Take(value)));
    }

    private sealed class SnapshotControl
    {
        internal Exception? Failure { get; set; }

        internal long Take(
            long value
        )
        {
            if (Failure is { } failure)
            {
                throw failure;
            }

            return value;
        }
    }
}
