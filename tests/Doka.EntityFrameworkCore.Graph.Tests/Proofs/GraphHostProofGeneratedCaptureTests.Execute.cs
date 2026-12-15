namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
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

        var selected =
            fixture.State.Index.Find(call.Node.EntityType)!.GeneratedOutputs.Single(item
                => ReferenceEquals(item.Metadata, property));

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_ActualPrincipalDependentOutputCorrelation_AcceptsOnlyMatchingResolvedValues(
        bool matching
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureGeneratedPrincipal);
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
            .SelectMany(entry => fixture.State.Index.Find(entry.EntityType)!.GeneratedOutputs.Select(selected
                => ReferenceEquals(entry, edge) && selected.Metadata.Name is nameof(BasicEdge.FromId)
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
        AssertPrincipalCorrelation(matching, error, outputs, edge, attempt);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void ConfigureGeneratedPrincipal(
        ModelBuilder model
    )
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
    }

    private static void AssertPrincipalCorrelation(
        bool matching,
        Exception? error,
        GraphHostProofOutputSlot[] outputs,
        IUpdateEntry edge,
        GraphHostProofSaveAttempt attempt
    )
    {
        if (matching)
        {
            Assert.Null(error);
            var position = Array.FindIndex(
                outputs,
                slot => ReferenceEquals(slot.Entry, edge) && slot.Selection.Metadata.Name is nameof(BasicEdge.FromId));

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
            configure: model => model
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
}
