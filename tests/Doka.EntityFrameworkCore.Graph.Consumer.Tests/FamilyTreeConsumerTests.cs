namespace Doka.Graph.Consumer.Tests;

/// <summary>Exercises the complete family-tree example from a public-only consumer assembly.</summary>
public sealed partial class FamilyTreeConsumerTests
{
    private static readonly string[] s_expectedFamilyTreeConsumer1 =
        ["First parent", "Grandparent", "Second parent"];

    private readonly ConsumerDatabaseFixture _fixture;

    public FamilyTreeConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the same pinned native targets as the other public consumers.</summary>
    public static TheoryData<string> Targets => ScimMembershipConsumerTests.Targets;

    /// <summary>A shared child retains two parents and a diamond has one distinct grandparent.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_SharedChildAndDiamondAncestry_UseNativePublicCompositionWithoutTracking(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var service = new FamilyTreeService(host);

        // Act
        var parents = await service
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        var ancestors = await service
            .AncestorsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        var descendants = await service
            .DescendantsOf(
                FamilyTreeConsumerScenario.FamilyId,
                FamilyTreeConsumerScenario.Grandparent)
            .ToListAsync(cancellationToken);

        var people = await service
            .AncestorPeople(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .OrderBy(person => person.DisplayName)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[] { FamilyTreeConsumerScenario.FirstParent, FamilyTreeConsumerScenario.SecondParent }.Order(),
            parents
                .Select(person => person.Key)
                .Order());

        Assert.Equal(
            new[]
            {
                FamilyTreeConsumerScenario.Grandparent,
                FamilyTreeConsumerScenario.FirstParent,
                FamilyTreeConsumerScenario.SecondParent,
            }.Order(),
            ancestors
                .Select(person => person.Key)
                .Order());

        Assert.Equal(
            new[]
            {
                FamilyTreeConsumerScenario.FirstParent,
                FamilyTreeConsumerScenario.SecondParent,
                FamilyTreeConsumerScenario.Child,
            }.Order(),
            descendants
                .Select(person => person.Key)
                .Order());

        Assert.Equal(
            s_expectedFamilyTreeConsumer1,
            people.Select(person => person.DisplayName));

        Assert.All(people, person => Assert.Equal(FamilyTreeConsumerScenario.FamilyId, person.FamilyId));
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Participation is independent of having any incoming or outgoing parent relation.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ContainsNodeAsync_IsolatedPerson_RemainsANodeWithEmptyAncestryAndDescendants(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = Scope(host);
        var service = new FamilyTreeService(host);

        // Act
        var exists = await graph.ContainsNodeAsync(FamilyTreeConsumerScenario.Isolated, cancellationToken);
        var ancestors = await service
            .AncestorsOf(
                FamilyTreeConsumerScenario.FamilyId,
                FamilyTreeConsumerScenario.Isolated)
            .ToListAsync(cancellationToken);

        var descendants = await service
            .DescendantsOf(
                FamilyTreeConsumerScenario.FamilyId,
                FamilyTreeConsumerScenario.Isolated)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(exists);
        Assert.Empty(ancestors);
        Assert.Empty(descendants);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>A missing required person is distinguishable from an existing person without ancestors.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_MissingRequiredPerson_ReportsAReferenceFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var service = new FamilyTreeService(host);

        // Act
        var failure = await Record.ExceptionAsync(() => service
            .AncestorsOf(
                FamilyTreeConsumerScenario.FamilyId,
                FamilyTreeConsumerScenario.Missing)
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Equal local person IDs do not authorize reinterpreting a bound reference from another family.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AddParentageAsync_ForeignFamilyReference_IsRejectedWithoutChangingAValidLocalRelation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var foreign = await host
            .Graph<FamilyTreeGraph>()
            .InGraph(FamilyTreeConsumerScenario.OtherFamilyId)
            .Nodes
            .Where(person => person.Key == FamilyTreeConsumerScenario.FirstParent)
            .ToListAsync(cancellationToken);

        var child = await Scope(host)
            .Nodes
            .Where(person => person.Key == FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        var service = new FamilyTreeService(host);

        // Act
        var failure = await Record.ExceptionAsync(() => service.AddParentageAsync(
            FamilyTreeConsumerScenario.FamilyId,
            foreign.Single(),
            child.Single(),
            cancellationToken));

        var parents = await service
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.IsType<ArgumentException>(failure);
        Assert.Equal(2, parents.Count);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Removing one selected parent preserves the other and explicit Host rollback restores both.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RemoveParentageAsync_SelectedRelationRemoval_PreservesTheOtherParentAndHostRollbackRestoresIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var service = new FamilyTreeService(host);

        // Act
        var receipt = await service.RemoveParentageAsync(
            FamilyTreeConsumerScenario.FamilyId,
            FamilyTreeConsumerScenario.FirstParent,
            FamilyTreeConsumerScenario.Child,
            cancellationToken);

        var during = await service
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        await using var fresh = Context(database);
        await using var read =
            await fresh.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var after = await new FamilyTreeService(fresh)
            .ParentsOf(
                FamilyTreeConsumerScenario.FamilyId,
                FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal(FamilyTreeConsumerScenario.FirstParent, receipt.Key.First);
        Assert.Equal(FamilyTreeConsumerScenario.Child, receipt.Key.Second);
        Assert.Equal(
            FamilyTreeConsumerScenario.SecondParent,
            Assert.Single(during)
                .Key);

        Assert.Equal(
            new[] { FamilyTreeConsumerScenario.FirstParent, FamilyTreeConsumerScenario.SecondParent }.Order(),
            after
                .Select(person => person.Key)
                .Order());

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(fresh.ChangeTracker.Entries());
    }

    private async Task<ConsumerDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = Context(database);
        await FamilyTreeConsumerScenario.SeedAsync(host, IsolationLevel.RepeatableRead, cancellationToken);

        return database;
    }

    private static FamilyTreeContext Context(
        ConsumerDatabase database
    ) => database.CreateContext<FamilyTreeContext>(options => new FamilyTreeContext(options));

    private static GraphScope<Guid, Guid, SimpleEdgeKey<Guid>> Scope(
        FamilyTreeContext host
    ) => host
        .Graph<FamilyTreeGraph>()
        .InGraph(FamilyTreeConsumerScenario.FamilyId)
        .Structural();
}
