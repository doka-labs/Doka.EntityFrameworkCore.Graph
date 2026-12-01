using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeRawBinaryCarrierTests
{
    /// <summary>Qualifies raw schema and GetBytes before any graph-owned adaptation or model read.</summary>
    [Theory]
    [MemberData(nameof(BinaryCases))]
    public async Task ExecuteReaderAsync_PrimitiveOriginalReaderSchemaAndGetBytes_PreserveNativeBinary(
        string target,
        MySqlGuidFormat format,
        string kind,
        string rows
    )
    {
        // Arrange
        _output.WriteLine(JsonSerializer.Serialize(s_loadedConnector.Value));
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, kind),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, rows, cancellationToken);
        await using var context = database.CreateContext();
        await using var connection = CreateConnection(context, format);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT `Bytes` AS `Raw0` FROM `RawBinaryRows` WHERE `Kind` = 'B' ORDER BY `Id`";
        byte[]? actual = null;
        var count = 0;
        var isNull = false;

        // Act
        await using (var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken)))
        {
            Assert.Equal(1, native.FieldCount);
            Assert.Equal("Raw0", native.GetName(0));
            var fieldType = kind is "binary"
                ? typeof(Guid)
                : typeof(byte[]);

            Assert.Equal(fieldType, native.GetFieldType(0));
            var column = Assert.IsType<MySqlDbColumn>(
                Assert.Single(await native.GetColumnSchemaAsync(cancellationToken)));

            Assert.Equal(0, column.ColumnOrdinal);
            Assert.Equal("Raw0", column.ColumnName);
            Assert.Equal(fieldType, column.DataType);
            Assert.Equal(
                kind is "binary"
                    ? MySqlDbType.Guid
                    : MySqlDbType.VarBinary,
                column.ProviderType);

            Assert.Equal(16, column.ColumnSize);

            while (await native.ReadAsync(cancellationToken))
            {
                count++;
                isNull = native.IsDBNull(0);
                if (!isNull)
                {
                    var length = native.GetBytes(0, 0, null, 0, 0);
                    Assert.InRange(length, 0, 16);
                    actual = new byte[checked((int)length)];
                    Assert.Equal(length, native.GetBytes(0, 0, actual, 0, actual.Length));
                }
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        // Assert
        Assert.Equal(
            rows is "empty"
                ? 0
                : 1,
            count);

        Assert.Equal(rows is "null", isNull);
        Assert.Equal(Expected(kind, rows), actual);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
