namespace Doka.Graph.Consumer.Tests;

public sealed partial class ScimMembershipConsumerTests
{
    /// <summary>Ending an instance deactivates its Host lifetime without deleting retained Host resources.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task EndUsingHostAsync_HostInstance_EndRetainsBusinessHistory(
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

        var writer = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural()
            .Mutations();

        var version = await writer.Instance.ReadVersionAsync(cancellationToken);
        var imported = writer.ImportInstanceVersion(version.Export());

        // Act
        await writer
            .Instance
            .IfVersion(imported)
            .EndUsingHostAsync(
                async callbackCancellationToken =>
                {
                    var directory = await context.Directories.SingleAsync(
                        row => row.Id == DirectoryId,
                        callbackCancellationToken);

                    directory.IsActive = false;
                    await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, callbackCancellationToken);
                },
                cancellationToken);

        var active = await context
            .Directories
            .Select(row => row.IsActive)
            .SingleAsync(cancellationToken);

        var resources = await context.Resources.CountAsync(cancellationToken);
        var memberships = await context.Memberships.CountAsync(cancellationToken);

        // Assert
        Assert.False(active);
        Assert.Equal(7, resources);
        Assert.Equal(0, memberships);
        Assert.Equal(DirectoryId, imported.Graph.Key);
    }
}
