namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SaveChangesAsync_FirstOrdinary_SaveWithEmptyProofIndexKeepsNativeGeneratedValuesAndNoEpoch(
        string target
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

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (101)", cancellationToken);
        }

        await using var context = CreateContext(database, false);
        var node = new NativeNode
        {
            GraphId = 101,
            Id = 11,
            Enabled = true,
            Payload = "ordinary",
        };

        context.Add(node);

        // Act
        var written = await context.SaveChangesAsync(cancellationToken);
        var count = await context
            .Set<NativeNode>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, written);
        Assert.True(node.StorageId > 0);
        Assert.Equal(1, count);
        Assert.True(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .IsEmpty);

        Assert.Same(
            context
                .GetService<IRelationalCommandDiagnosticsLogger>()
                .Interceptors
                ?.Aggregate<IDbCommandInterceptor>(),
            context
                .GetService<IInterceptors>()
                .Aggregate<IDbCommandInterceptor>());

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection()));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
