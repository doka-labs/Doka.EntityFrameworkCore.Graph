namespace Doka.Graph.Providers.Tests;

/// <summary>Executes the provider-neutral family example through public APIs on the selected native engines.</summary>
public sealed class ProviderFamilyTreeConsumerTests
{
    private static readonly string[] s_expectedProviderFamilyTreeConsumer1 =
        ["First parent", "Grandparent", "Second parent"];

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderFamilyTreeConsumerTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Shared parents and native Person projection retain the complete family scope and witnesses.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_FamilyAncestryProjectionAndStructuralPath_UseTheNativeAdapter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var service = new FamilyTreeService(host);
        var graph = Scope(host);

        // Act
        var parents = await service
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        var ancestors = await service
            .AncestorPeople(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .OrderBy(person => person.DisplayName)
            .ToListAsync(cancellationToken);

        var descendants = await service
            .DescendantsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Grandparent)
            .ToListAsync(cancellationToken);

        var path = await graph
            .PathsBetween(FamilyTreeConsumerScenario.Grandparent, FamilyTreeConsumerScenario.Child)
            .ShortestAsync(cancellationToken);

        var reverse = await graph.CanReachAsync(
            FamilyTreeConsumerScenario.Child,
            FamilyTreeConsumerScenario.Grandparent,
            cancellationToken);

        // Assert
        Assert.Equal(
            new[] { FamilyTreeConsumerScenario.FirstParent, FamilyTreeConsumerScenario.SecondParent }.Order(),
            parents
                .Select(person => person.Key)
                .Order());

        Assert.Equal(s_expectedProviderFamilyTreeConsumer1, ancestors.Select(person => person.DisplayName));

        Assert.All(ancestors, person => Assert.Equal(FamilyTreeConsumerScenario.FamilyId, person.FamilyId));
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

        Assert.Equal(GraphPathOutcome.Found, path.Outcome);
        Assert.Equal(2, path.Path?.Count);
        Assert.False(reverse);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>An existing isolate is returned as participation while its relationship sets remain empty.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ContainsNodeAsync_IsolatedPerson_IsPreservedWithoutParentage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var service = new FamilyTreeService(host);

        // Act
        var exists = await Scope(host)
            .ContainsNodeAsync(FamilyTreeConsumerScenario.Isolated, cancellationToken);

        var parents = await service
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Isolated)
            .ToListAsync(cancellationToken);

        var children = await service
            .ChildrenOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Isolated)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(exists);
        Assert.Empty(parents);
        Assert.Empty(children);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Required missing people remain native reference failures rather than empty ancestry output.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_MissingPersonAnchor_PreservesTheRequiredReferenceError(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var service = new FamilyTreeService(host);

        // Act
        var failure = await Record.ExceptionAsync(() => service
            .AncestorsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Missing)
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Identical local GUIDs retain distinct bound references in different families.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddParentageAsync_ForeignFamilyReference_CannotBeReinterpretedAsALocalParent(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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

        // Assert
        Assert.IsType<ArgumentException>(failure);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Endpoint identity supports idempotent direct creation without an additional edge ID.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddParentageAsync_ParentageCreation_UsesNativeGuiDsAndTheCompleteStructuralKey(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new FamilyTreeService(host);

        var participants = await Scope(host)
            .Nodes
            .Where(person => person.Key == FamilyTreeConsumerScenario.Isolated
                || person.Key == FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        var parent = participants.Single(person => person.Key == FamilyTreeConsumerScenario.Isolated);
        var child = participants.Single(person => person.Key == FamilyTreeConsumerScenario.Child);

        // Act
        var added = await service.AddParentageAsync(
            FamilyTreeConsumerScenario.FamilyId,
            parent,
            child,
            cancellationToken);

        var repeated = await service.AddParentageAsync(
            FamilyTreeConsumerScenario.FamilyId,
            FamilyTreeConsumerScenario.Isolated,
            FamilyTreeConsumerScenario.Child,
            cancellationToken);

        var parents = await service
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, repeated.Outcome);
        Assert.Equal(added.Edge.Key, repeated.Edge.Key);
        Assert.Equal(3, parents.Count);
        Assert.Contains(parents, candidateParent => candidateParent.Key == FamilyTreeConsumerScenario.Isolated);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Direct removal preserves the second parent and Host rollback restores both relations.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveParentageAsync_SelectedParentageRemovalAndHostRollback_PreserveTheRemainingFamily(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var read = await fresh.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var after = await new FamilyTreeService(fresh)
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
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

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveEdgeAsync_ControlledParentage_PreservesTheAlternativePathAndReportsAbsenceOnRepeat(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = Scope(host)
            .Mutations();

        var capture = writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .WithDirectChanges();

        var parent = FamilyTreeConsumerScenario.FirstParent;
        var child = FamilyTreeConsumerScenario.Child;
        List<(Guid Source, Guid Target)> lost = [];
        List<GraphGroupReceipt> groups = [];
        List<long> direct = [];

        // Act
        // WHY: The repeat is the contract: after a published removal, the same controlled removal
        // must report absence and publish no second effect. Splitting it would only replay the first
        // removal as Arrange.
        var removed = await capture.RemoveEdgeAsync(
            parent,
            child,
            (effects, readCancellationToken) => RecordRemovalAsync(
                effects,
                groups,
                direct,
                lost,
                readCancellationToken),
            cancellationToken);

        var repeated = await capture.RemoveEdgeAsync(
            parent,
            child,
            (effects, readCancellationToken) => RecordRemovalAsync(
                effects,
                groups,
                direct,
                lost,
                readCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(new SimpleEdgeKey<Guid>(parent, child, EdgeKind.Directed), removed.Key);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, repeated.Outcome);
        Assert.Equal(removed.Key, repeated.Key);
        Assert.Equal([(parent, child)], lost);
        Assert.Equal([new GraphGroupReceipt(1, true), new GraphGroupReceipt(1, false)], groups);
        Assert.Equal([1L, 0L], direct);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddEdgeAsync_ExistingParentage_ReportsNoChangeAndOmitsUnrequestedEffects(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var capture = Scope(host)
            .Mutations()
            .WithDirectChanges();

        var parent = FamilyTreeConsumerScenario.FirstParent;
        var child = FamilyTreeConsumerScenario.Child;
        long? direct = null;
        bool? hasDelta = null;

        // Act
        var receipt = await capture.AddEdgeAsync(
            parent,
            child,
            async (effects, readCancellationToken) =>
            {
                direct = await effects.DirectEdges!.LongCountAsync(readCancellationToken);
                hasDelta = effects.Reachability is not null;
            },
            cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal(new SimpleEdgeKey<Guid>(parent, child, EdgeKind.Directed), receipt.Edge.Key);
        Assert.Equal(0L, direct);
        Assert.False(hasDelta);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task RecordRemovalAsync(
        GraphMutationEffects<Guid, Guid, SimpleEdgeKey<Guid>> effects,
        List<GraphGroupReceipt> groups,
        List<long> direct,
        List<(Guid Source, Guid Target)> lost,
        CancellationToken cancellationToken
    )
    {
        groups.Add(effects.Receipt);
        direct.Add(await effects.DirectEdges!.LongCountAsync(cancellationToken));
        var changes = await effects.Reachability!.Removed.ToListAsync(cancellationToken);
        lost.AddRange(changes.Select(change => (change.Source.Key, change.Target.Key)));
    }

    private async Task<ProviderDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = Context(database);
        await FamilyTreeConsumerScenario.SeedAsync(host, ProviderTarget.MutationIsolation, cancellationToken);

        return database;
    }

    private static FamilyTreeContext Context(
        ProviderDatabase database
    ) => database.CreateContext<FamilyTreeContext>(options => new FamilyTreeContext(options));

    private static GraphScope<Guid, Guid, SimpleEdgeKey<Guid>> Scope(
        FamilyTreeContext host
    ) => host
        .Graph<FamilyTreeGraph>()
        .InGraph(FamilyTreeConsumerScenario.FamilyId)
        .Structural();
}
