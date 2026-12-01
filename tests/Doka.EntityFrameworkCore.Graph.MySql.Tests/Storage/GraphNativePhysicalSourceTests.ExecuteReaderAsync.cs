namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    /// <summary>Proves the actual native signed projection exposes values lost by Boolean driver getters.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteReaderAsync_NativeTinyintSignedProjection_HasAnExactIntegralDriverCarrier(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureTinyKeys,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalTinyRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 0, 'zero'), ('alpha', 2, 'two'), ('alpha', 3, 'three')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.GetDbTransaction();
        command.CommandText = """
        SELECT `Id`, CAST(`Id` AS SIGNED) FROM `PhysicalTinyRows` WHERE `Scope` = 'alpha' ORDER BY `Id`
        """;

        List<bool> model = [];
        List<long> provider = [];
        MySqlDataReader original;
        Type actualCarrier;

        // Act
        await using (var returned = await command.ExecuteReaderAsync(cancellationToken))
        {
            original = (MySqlDataReader)returned;
            actualCarrier = original.GetFieldType(1);

            while (await original.ReadAsync(cancellationToken))
            {
                model.Add(original.GetBoolean(0));
                provider.Add(original.GetInt64(1));
            }
        }

        // Assert
        Assert.Contains(actualCarrier, new[] { typeof(sbyte), typeof(short), typeof(int), typeof(long) });
        Assert.Equal(s_expectedBoolFalseTrueTrue, model);
        Assert.Equal(new long[] { 0, 2, 3 }, provider);
        Assert.True(original.IsClosed);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
