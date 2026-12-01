namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task UseTransactionAsync_RawNativeAttachment_StaysUnknownAcrossCompatibleEfWrappers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = await connection.BeginTransactionAsync(cancellationToken);

        // Act
        await using var first = await context.Database.UseTransactionAsync(native, cancellationToken);
        var original = MySqlGraphSessionLease.PeekAuthority(connection);

        // WHY: Ending first precedes the next host-wrapper/context/visibility action (await using var replacement =
        // await context.Database.UseTransactionAsync(native, cancellationToken);); this native identity transition is
        // part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await first!.DisposeAsync();
        await using var replacement = await context.Database.UseTransactionAsync(native, cancellationToken);
        var repeated = MySqlGraphSessionLease.PeekAuthority(connection);
        await replacement!.RollbackAsync(cancellationToken);
        await context.Database.CloseConnectionAsync();

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(original);
        Assert.Same(actual, repeated);
        Assert.False(actual.ObservedEfBirth);
        Assert.True(actual.IsRetired);
        Assert.Same(native, actual.Transaction);
        Assert.NotSame(first, replacement);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
