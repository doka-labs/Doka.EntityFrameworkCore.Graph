namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToPageAsync_NativeComposedScalarBasis_RetainsCountSeekAndDuplicateProjectionValues(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = Scope(host, candidate);
        var query = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Enabled,
                })
            .Where(row => row.Key != 3)
            .OrderBy(row => row.Key == 2
                ? (long?)null
                : row.Key)
            .Select(row => row.Enabled
                ? 1
                : 0);

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var second = await query.ToPageAsync(
            new GraphPageRequest.Seek(
                query.ImportPosition(first.After!.Export()),
                SeekDirection.Forward,
                2,
                true),
            cancellationToken);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(
                second.Before,
                SeekDirection.Backward,
                2),
            cancellationToken);

        var empty = await query.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 0, true), cancellationToken);

        // Assert
        Assert.Equal(s_expectedInt01, first.Items);
        Assert.Equal(s_expectedInt11, second.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(5L, first.TotalCount);
        Assert.Equal(5L, second.TotalCount);
        Assert.Empty(empty.Items);
        Assert.Equal(5L, empty.TotalCount);
        Assert.NotEqual(
            first
                .PositionAt(0)
                .Export(),
            first
                .PositionAt(1)
                .Export());

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToPageAsync_NativeTextualBasis_PreservesUnicodeCollationAndExactTrailingSpaces(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model
                    .Entity<NativeNode>()
                    .Property(row => row.Payload)
                    .HasColumnType("varchar(80)")
                    .UseCollation("utf8mb4_unicode_ci");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'value  ' WHERE `GraphId` = 7 AND `Id` = 1",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'VALUE' WHERE `GraphId` = 7 AND `Id` = 2",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = Scope(host, candidate);
        var query = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Payload,
                })
            .OrderBy(row => row.Payload)
            .Select(row => row.Payload);

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(4, 2, true), cancellationToken);

        // Assert
        Assert.Equal(s_expectedStringValueValue, page.Items);
        Assert.Equal(6L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToPageAsync_ComposedBasis_RetainsAnAlreadyEstablishedHostSnapshotAfterAnotherCommit(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        _ = await host
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7)
            .LongCountAsync(cancellationToken);

        await using var competing = database.CreateContext();
        await competing.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Enabled` = 1 WHERE `GraphId` = 7 AND `Id` = 2",
            cancellationToken);

        var scope = Scope(host, candidate);
        var query = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Enabled,
                })
            .Where(row => row.Key == 2)
            .Select(row => row.Enabled
                ? 1
                : 0);

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);
        var current = await competing
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.GraphId == 7 && row.Id == 2)
            .Select(row => row.Enabled)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(0, Assert.Single(page.Items));
        Assert.Equal(1L, page.TotalCount);
        Assert.True(current);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
