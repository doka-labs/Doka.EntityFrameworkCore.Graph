using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    /// <summary>Requires exact binary GUID round trips for both native wire protocols with aligned escape
    /// settings.</summary>
    /// <param name="target">The selected native engine with its isolated probe database.</param>
    /// <param name="prepared">Whether the command uses the supported prepared binary protocol.</param>
    [Theory]
    [MemberData(nameof(GuidWireCases))]
    public async Task ExecuteNonQueryAsync_AlignedNoBackslashEscapesGuidParameters_PreserveBytes(
        string target,
        bool prepared
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var settings = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            NoBackslashEscapes = true,
            IgnorePrepare = false,
        };

        context.Database.SetConnectionString(settings.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')";
        await query.ExecuteNonQueryAsync(cancellationToken);
        query.CommandText = "CREATE TABLE `GuidWireProbe` (`Id` int NOT NULL PRIMARY KEY, `Token` binary(16) NOT NULL)";
        await query.ExecuteNonQueryAsync(cancellationToken);
        query.CommandText = "SELECT @@SESSION.sql_mode";
        var mode = await query.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native probe did not return its actual session mode.");

        var actualSettings = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString);

        // Act
        await using var insert = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        insert.CommandText = "INSERT INTO `GuidWireProbe` (`Id`, `Token`) VALUES (1, @value)";
        var value = insert.CreateParameter();
        value.ParameterName = "@value";
        value.Value = Guid.Empty;
        value.DbType = DbType.Guid;
        insert.Parameters.Add(value);

        if (prepared)
        {
            await PrepareFixtureCommandAsync(insert, operationCancellationToken: cancellationToken);
        }

        var actualPrepared = insert is MySqlCommand { IsPrepared: true };
        var failure = await Record.ExceptionAsync(async () => await insert.ExecuteNonQueryAsync(cancellationToken));
        query.CommandText = "SELECT COUNT(*) FROM `GuidWireProbe`";
        var rawRows = await query.ExecuteScalarAsync(cancellationToken);
        var rows = rawRows switch
        {
            long count => count,
            ulong count and <= long.MaxValue => (long)count,
            _ => throw new InvalidOperationException("The native probe did not return its actual row count."),
        };

        query.CommandText = "SELECT HEX(`Token`) FROM `GuidWireProbe` WHERE `Id` = 1";
        var bytes = await query.ExecuteScalarAsync(cancellationToken);
        var failureText = failure switch
        {
            MySqlException native => native.Number.ToString(CultureInfo.InvariantCulture) + ": " + native.Message,
            null => "none",
            _ => failure.GetType()
                    .Name
                + ": "
                + failure.Message,
        };

        _output.WriteLine(
            "Prepared={0}; DriverNoBackslashEscapes={1}; GuidFormat={2}; Rows={3}; Hex={4}; Failure={5}",
            actualPrepared,
            actualSettings.NoBackslashEscapes,
            actualSettings.GuidFormat,
            rows,
            bytes ?? "(null)",
            failureText);

        // Assert
        Assert.True(actualSettings.NoBackslashEscapes);
        Assert.Contains("NO_BACKSLASH_ESCAPES", mode.Split(','), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(MySqlGuidFormat.Binary16, actualSettings.GuidFormat);
        Assert.Equal(prepared, actualPrepared);

        Assert.Null(failure);
        Assert.Equal(1, rows);
        Assert.Equal(new string('0', 32), bytes);
    }
}
