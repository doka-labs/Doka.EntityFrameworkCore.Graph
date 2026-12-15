namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderScimConsumerTests
{
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ComposeGraph_IndirectGroupSearch_PreservesOpaqueIdsAndInventory(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, includeIndependentSubjects: true);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var pairs = host
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural()
            .ConnectionsTo(node => node.Key.Kind == ScimResourceKinds.Group && node.Key.Id == "C")
            .IncludingCyclicSelfPairs()
            .Where(pair => pair.Source.Key.Kind == ScimResourceKinds.User)
            .Select(pair => new
            {
                Member = pair.Source.Key.Id,
                pair.IsDirect,
            });

        var users = host
            .Resources
            .AsNoTracking()
            .Where(user => user.DirectoryId == DirectoryId && user.Kind == ScimResourceKinds.User);

        // Act
        var page = await users
            .ComposeGraph(
                pairs,
                (rows, paths) => rows
                    .Where(user => paths.Any(path => path.Member == user.Id && !path.IsDirect))
                    .OrderBy(user => user.DisplayName)
                    .ThenBy(user => user.Id)
                    .Skip(0)
                    .Take(10))
            .ToListAsync(cancellationToken);

        var count = await users
            .ComposeGraph(
                pairs,
                (rows, paths) => from user in rows
                    join path in paths on user.Id equals path.Member
                    where !path.IsDirect
                    select user.Id)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            Subject.Id,
            Assert.Single(page)
                .Id);

        Assert.Equal(1, count);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
