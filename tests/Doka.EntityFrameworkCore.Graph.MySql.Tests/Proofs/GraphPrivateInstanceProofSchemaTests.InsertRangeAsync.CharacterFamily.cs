namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    [Theory]
    [MemberData(nameof(CharacterCases))]
    public async Task InsertRangeAsync_CharacterFamily_PreservesActualNativeEqualityAcrossPaddingModes(
        string target,
        bool fullPadding,
        bool noPadCollation
    )
    {
        // Arrange
        var native = MariaDbTarget
            .Selected()
            .Single(profile => profile.Alias == target);

        var noPad = native.IsMariaDb
            ? "utf8mb4_unicode_nopad_ci"
            : "utf8mb4_0900_ai_ci";

        var collation = noPadCollation
            ? noPad
            : "utf8mb4_unicode_ci";

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, "char(8)", "char(16)", "char(16)", collation),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = fullPadding
            ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',PAD_CHAR_TO_FULL_LENGTH')"
            : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'PAD_CHAR_TO_FULL_LENGTH', '')";

        await query.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        // Act
        await InsertRangeAsync(
            context,
            0,
            "shared ",
            operationCancellationToken: TestContext.Current.CancellationToken);

        await InsertRangeAsync(context, 1, "shared", operationCancellationToken: TestContext.Current.CancellationToken);
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b
        WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1), (SELECT CHAR_LENGTH(`Id`)
        FROM `RangeA`), (SELECT CHAR_LENGTH(`Id`) FROM `RangeB`)
        """;

        await using var reader = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await reader.ReadAsync(TestContext.Current.CancellationToken);
        var sourceEquality = reader.GetBoolean(0);
        var proofEquality = reader.GetBoolean(1);
        var firstLength = reader.GetInt32(2);
        var secondLength = reader.GetInt32(3);

        // Assert
        Assert.Equal(sourceEquality, proofEquality);
        Assert.Equal(
            fullPadding
                ? 8
                : 6,
            firstLength);

        Assert.Equal(
            fullPadding
                ? 16
                : 6,
            secondLength);
    }
}
