namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies shared finite Host-save preparation independently of either database writer.</summary>
public sealed class GraphNodeIndexHostSaveTests
{
    /// <summary>Changed nodes in one domain share one publication per index and release their ledger.</summary>
    [Fact]
    public async Task PrepareAsync_Preparation_DeduplicatesDomainsAndReleasesItsOwnRetention()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process,
            GraphNodeIndexVisibility.Synchronous));

        var binding = GraphBinding.Create(context, typeof(BasicGraph));
        var graph = Guid.NewGuid();
        var first = new BasicNode
        {
            StorageId = 1,
            Id = 1,
            GraphId = graph,
        };

        var second = new BasicNode
        {
            StorageId = 2,
            Id = 2,
            GraphId = graph,
        };

        context.AttachRange(first, second);
        first.Rank = 3;
        second.Rank = 4;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            TestContext.Current.CancellationToken);

        using var plan = GraphHostMutationPlan.Create(context, execution);
        plan.CaptureEntries();
        var before = execution.RetainedRecords;
        using var participant = GraphNodeIndexHostSave.Create(
            plan,
            _ => binding,
            static (_, _, _) => throw new InvalidOperationException("Direct domains must not request parent IO."))!;

        // Act
        await participant.PrepareAsync(TestContext.Current.CancellationToken);
        var retained = execution.RetainedRecords;

        // WHY: Release before ledger assertions; outer using still protects failed preparation.
        // ReSharper disable once DisposeOnUsingVariable
        participant.Dispose();

        // Assert
        Assert.Equal(before + 8, retained);
        Assert.Equal(before, execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Cancelled preparation cannot resolve a domain or retain a partial ledger after disposal.</summary>
    [Fact]
    public async Task PrepareAsync_CancelledPreparation_ReleasesItsPartialCapture()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process,
            GraphNodeIndexVisibility.Synchronous));

        _ = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var node = new BasicNode
        {
            StorageId = 1,
            Id = 1,
            GraphId = Guid.NewGuid(),
        };

        context.Attach(node);
        node.Rank = 3;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            TestContext.Current.CancellationToken);

        using var plan = GraphHostMutationPlan.Create(context, execution);
        plan.CaptureEntries();
        var before = execution.RetainedRecords;
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var participant = GraphNodeIndexHostSave.Create(
            plan,
            static _ => throw new InvalidOperationException("Cancelled preparation must not bind."),
            static (_, _, _) => throw new InvalidOperationException("Cancelled preparation must not route."))!;

        // Act
        var failure = await Record.ExceptionAsync(() => participant
            .PrepareAsync(cancellation.Token)
            .AsTask());

        // WHY: Release before ledger assertions; outer using still protects failed preparation.
        // ReSharper disable once DisposeOnUsingVariable
        participant.Dispose();

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(before, execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A fixed-only plan never obtains a live maintenance participant or resolves a binding.</summary>
    [Fact]
    public void Create_FixedOnlyPlan_RetainsTheOriginalFastPath()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process));

        _ = OfflineModelFixture.Descriptor<BasicGraph>(context);
        using var plan = GraphHostMutationPlan.Create(
            context,
            new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken));

        plan.CaptureEntries();

        // Act
        var participant = GraphNodeIndexHostSave.Create(
            plan,
            static _ => throw new InvalidOperationException("A fixed index must not bind live maintenance."),
            static (_, _, _) => throw new InvalidOperationException("A fixed index must not resolve live domains."));

        // Assert
        Assert.Null(participant);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
