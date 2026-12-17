namespace Doka.Graph.Consumer.Tests;

/// <summary>
/// A coordinated Host save maintains the private proofs of the owners it inserts and deletes, as Graph writes do.
/// </summary>
public sealed partial class ScimMembershipConsumerTests
{
    /// <summary>Deleting a tracked membership must retire its private proof instead of failing on its foreign key.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_DeletedMembership_RetiresItsPrivateProof(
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

        var before = await CountAsync(context, "MembershipProofs", cancellationToken);
        var membership = await context.Memberships.SingleAsync(
            row => row.DirectoryId == DirectoryId && row.SubjectId == "A" && row.GroupId == "C",
            cancellationToken);

        context.Memberships.Remove(membership);

        // Act
        await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var after = await CountAsync(context, "MembershipProofs", cancellationToken);

        // Assert
        Assert.Equal(before - 1, after);
    }

    /// <summary>A tracked membership must have its private proof, so Graph can write the edge afterwards.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AddedMembership_InitializesItsPrivateProof(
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

        context.Memberships.Add(
            new ScimMembership
            {
                DirectoryId = DirectoryId,
                SubjectKind = ScimResourceKinds.Group,
                SubjectId = "B",
                GroupId = "D",
            });

        await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        context.ChangeTracker.Clear();

        // Act
        var removal = await context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural()
            .Mutations()
            .Edge(Group("B"), Group("D"))
            .RemoveAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removal.Outcome);
    }

    /// <summary>A tracked resource must gain its private proof when it is inserted and lose it when it is deleted.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AddedThenDeletedResource_KeepsItsPrivateProofInStep(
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

        var before = await CountAsync(context, "ResourceProofs", cancellationToken);
        var resource = new ScimResource
        {
            DirectoryId = DirectoryId,
            Kind = ScimResourceKinds.Group,
            Id = "E",
            DisplayName = "Display E",
        };

        context.Resources.Add(resource);
        await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var version = await context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural()
            .Mutations()
            .Node(Group("E"))
            .ReadVersionAsync(cancellationToken);

        var inserted = await CountAsync(context, "ResourceProofs", cancellationToken);
        context.Resources.Remove(resource);

        // Act
        await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var deleted = await CountAsync(context, "ResourceProofs", cancellationToken);

        // Assert
        Assert.Equal(Group("E"), version.NodeKey);
        Assert.Equal(before + 1, inserted);
        Assert.Equal(before, deleted);
    }

    private static Task<int> CountAsync(
        ScimGraphContext context,
        string table,
        CancellationToken cancellationToken
    )
    {
        var sql = table switch
        {
            "MembershipProofs" => "SELECT COUNT(*) AS Value FROM MembershipProofs",
            _ => "SELECT COUNT(*) AS Value FROM ResourceProofs",
        };

        return context
            .Database
            .SqlQueryRaw<int>(sql)
            .SingleAsync(cancellationToken);
    }
}
