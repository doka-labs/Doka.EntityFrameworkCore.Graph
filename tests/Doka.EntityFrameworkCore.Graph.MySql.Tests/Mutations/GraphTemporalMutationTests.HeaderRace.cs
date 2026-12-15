namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    /// <summary>
    /// When a Host callback inserts the same adjacency scope header in Graph's transaction between Graph's locking read
    /// and its insert, Graph accepts the duplicate-key failure, rereads the header and completes the rebuild with one
    /// header.
    /// </summary>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task RebuildAsync_HostInsertedScopeHeader_UsesTheExistingHeader(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, adjacency: true);
        await using var other = database.CreateContext();

        // WHY: Graph's locking read of the absent header holds InnoDB's gap lock under the required REPEATABLE READ,
        // so another transaction cannot insert it; only Graph's own transaction can, here through the Host callback.
        // https://dev.mysql.com/doc/refman/8.4/en/innodb-locks-set.html
        var race = new HostCommandRewrite(
            "INSERT INTO `TemporalMutationAdj_Scope`",
            command =>
            {
                using var host = command.Connection!.CreateCommand();
                host.Transaction = command.Transaction;
                host.CommandText = "INSERT INTO `TemporalMutationAdj_Scope` (`S0`, `NextGeneration`) VALUES (7, 1)";
                host.ExecuteNonQuery();
            });

        await using var context = database.CreateContext(interceptor: race);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        await context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural()
            .RebuildAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        var committedScopeHeaders = await other
            .Database
            .SqlQueryRaw<long>("SELECT COUNT(*) AS `Value` FROM `TemporalMutationAdj_Scope`")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, race.Rewritten);
        Assert.Equal(1L, committedScopeHeaders);
    }
}
