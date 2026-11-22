namespace Doka.Graph.Consumer.Tests;

/// <summary>Preserves actual SCIM native mappings through nullable relational result coordinates.</summary>
public sealed class ScimResultCarrierRegressionTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public ScimResultCarrierRegressionTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses converted directory GUIDs, byte/string resource keys and a literal group endpoint.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task ToListAsync_SelectedGuidStringMapping_SurvivesResultCarriersWithoutASyntheticTargetKind(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var directory = ScimMembershipConsumerTests.DirectoryId;
        var graph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Structural();

        var selected = context.Model.FindEntityType(typeof(ScimDirectory))!.FindProperty("Id")!
            .GetRelationalTypeMapping();

        var result = context
            .Model
            .GetEntityTypes()
            .Single(entity =>
                entity.Name.EndsWith(":Result", StringComparison.Ordinal));

        var copied = result.FindProperty("G0")!.GetRelationalTypeMapping();

        // Act
        var users = await graph
            .Nodes
            .Where(node => node.Graph.Key == directory
                && node.Key.Kind == ScimResourceKinds.User)
            .ToListAsync(cancellationToken);

        var targets = await graph
            .Edges
            .Where(edge => edge.Target.Kind == ScimResourceKinds.Group)
            .Select(edge => edge.Target)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(selected.GetType(), copied.GetType());
        Assert.Equal(selected.StoreType, copied.StoreType);
        Assert.Equal(selected.DbType, copied.DbType);
        Assert.Equal(selected.Size, copied.Size);
        Assert.Equal(selected.IsUnicode, copied.IsUnicode);
        Assert.Equal(selected.Converter!.GetType(), copied.Converter!.GetType());
        Assert.Equal(
            ScimMembershipConsumerTests.UserKey,
            Assert.Single(users)
                .Key);

        Assert.Equal(
            directory,
            Assert.Single(users)
                .Graph.Key);

        Assert.Equal(8, targets.Count);
        Assert.All(targets, endpoint => Assert.Equal(ScimResourceKinds.Group, endpoint.Kind));
        Assert.Null(context.Model.FindEntityType(typeof(ScimMembership))!.FindProperty("TargetKind"));
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
