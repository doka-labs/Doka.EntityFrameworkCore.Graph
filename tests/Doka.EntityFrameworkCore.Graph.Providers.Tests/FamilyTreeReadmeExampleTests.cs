namespace Doka.Graph.Providers.Tests;

/// <summary>Runs the example of the Doka.EntityFrameworkCore.Graph package README on the selected engines.</summary>
public sealed class FamilyTreeReadmeExampleTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public FamilyTreeReadmeExampleTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>A parentage added through the example appears among the descendants it queries.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddParentageAsync_ReadmeExample_AddsADescendantInsideTheHostTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using (var seed = Context(database))
        {
            await FamilyTreeConsumerScenario.SeedAsync(seed, ProviderTarget.MutationIsolation, cancellationToken);
        }

        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var example = new FamilyTreeReadmeExample(host);

        // Act
        var added = await example.AddParentageAsync(
            FamilyTreeConsumerScenario.FamilyId,
            FamilyTreeConsumerScenario.Child,
            FamilyTreeConsumerScenario.Isolated,
            cancellationToken);

        var descendants = await example
            .DescendantsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(
            [FamilyTreeConsumerScenario.Isolated],
            descendants.Select(person => person.Key));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static FamilyTreeContext Context(
        ProviderDatabase database
    ) => database.CreateContext<FamilyTreeContext>(options => new FamilyTreeContext(options));
}
