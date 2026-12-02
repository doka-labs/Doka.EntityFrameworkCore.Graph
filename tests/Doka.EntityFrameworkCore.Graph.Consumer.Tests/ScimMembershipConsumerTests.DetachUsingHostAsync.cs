namespace Doka.Graph.Consumer.Tests;

public sealed partial class ScimMembershipConsumerTests
{
    /// <summary>Explicit Host node removal uses a public token and atomically detaches incident memberships.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DetachUsingHostAsync_HostResource_DetachPreservesUnrelatedHostRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural();

        var writer = graph.Mutations();
        var version = await writer
            .Node(UserKey)
            .ReadVersionAsync(cancellationToken);

        var imported = writer.ImportNodeVersion(version.Export());

        // Act
        await writer
            .Node(UserKey)
            .IfVersion(imported)
            .DetachUsingHostAsync(
                async callbackCancellationToken =>
                {
                    var resource = await context.Resources.SingleAsync(
                        row => row.DirectoryId == DirectoryId
                            && row.Kind == UserKey.Kind
                            && row.Id == UserKey.Id,
                        callbackCancellationToken);

                    context.Resources.Remove(resource);
                    await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, callbackCancellationToken);
                },
                cancellationToken);

        var present = await graph.ContainsNodeAsync(UserKey, cancellationToken);
        var incident = await graph
            .Edges
            .Where(edge => edge.Source.Kind == UserKey.Kind
                && edge.Source.Id == UserKey.Id)
            .LongCountAsync(cancellationToken);

        var hostRows = await context.Resources.CountAsync(cancellationToken);

        // Assert
        Assert.False(present);
        Assert.Equal(0L, incident);
        Assert.Equal(6, hostRows);
        Assert.Equal(DirectoryId, imported.Graph.Key);
        Assert.Equal(UserKey, imported.NodeKey);
    }
}
