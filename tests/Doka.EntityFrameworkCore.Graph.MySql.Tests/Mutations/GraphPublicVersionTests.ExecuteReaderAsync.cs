namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>Requires original native 64-bit integer headers and exact boundary values.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteReaderAsync_IntegralWire_PreservesNative64BitHeadersAndCompleteSignedUnsignedLimits(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT {{
                MySqlGraphDirectQuery.IntegralWireSql("@small", unsigned: false)
            }} AS Small,{{
                MySqlGraphDirectQuery.IntegralWireSql("@minimum", unsigned: false)
            }} AS Minimum,{{
                MySqlGraphDirectQuery.IntegralWireSql("@maximum", unsigned: false)
            }} AS Maximum,{{
                MySqlGraphDirectQuery.IntegralWireSql("@unsigned", unsigned: true)
            }} AS UnsignedMaximum
            """;

        command.Parameters.Add(new MySqlParameter("small", MySqlDbType.Int32) { Value = 2 });
        command.Parameters.Add(new MySqlParameter("minimum", MySqlDbType.Int64) { Value = long.MinValue });
        command.Parameters.Add(new MySqlParameter("maximum", MySqlDbType.Int64) { Value = long.MaxValue });
        command.Parameters.Add(new MySqlParameter("unsigned", MySqlDbType.UInt64) { Value = ulong.MaxValue });
        Type[] types;
        object[] values;
        Type readerType;
        bool first;
        bool more;

        // Act
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            readerType = reader.GetType();
            first = await reader.ReadAsync(cancellationToken);
            types = Enumerable
                .Range(0, reader.FieldCount)
                .Select(reader.GetFieldType)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            values = first
                ? Enumerable
                    .Range(0, reader.FieldCount)
                    .Select(reader.GetValue)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()
                : [];

            more = first && await reader.ReadAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(typeof(MySqlDataReader), readerType);
        Assert.True(first);
        Assert.Equal([typeof(long), typeof(long), typeof(long), typeof(ulong)], types);
        Assert.Equal([2L, long.MinValue, long.MaxValue, ulong.MaxValue], values);
        Assert.False(more);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
