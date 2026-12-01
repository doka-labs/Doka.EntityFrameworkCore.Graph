namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    /// <summary>Retains the actual column's case comparison instead of imposing binary constant equality.</summary>
    [Theory]
    [MemberData(nameof(GraphLiteralDomains))]
    public async Task CreateCommand_GraphLiteral_ChecksRetainActualNativeCollationForDistinctText(
        string target,
        string charset,
        string collation,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                ConfigurePrinterProbe(model);
                model
                    .HasCharSet(charset)
                    .UseCollation(collation);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET SESSION sql_mode={0}", [sqlMode], cancellationToken);
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(PrinterValue))!;

        var property = entity.FindProperty(nameof(PrinterValue.Value))!;
        var policy = new MySqlGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        var actual = (char)0x0001 + "café";
        var candidate = (char)0x0001 + "CAFÉ";
        var check = policy.ComponentLiteralCheckSql(
            (IConventionEntityType)entity,
            (IConventionProperty)property,
            new GraphConstantValue(typeof(string), actual));

        var storage = $$"""`Value` varchar(64) CHARACTER SET {{charset}} COLLATE {{collation}} NOT NULL""";
        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `LiteralReference` ({{storage}})
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `LiteralChecked` ({{storage}},CONSTRAINT `LiteralCheckedCheck` CHECK ({{check}}))
            """,
            cancellationToken);

        await InsertPrinterValueAsync(context, "LiteralReference", actual, cancellationToken);
        await InsertPrinterValueAsync(context, "LiteralChecked", actual, cancellationToken);

        // Act
        long nativeMatches;
        bool nativePrepared;

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = "SELECT COUNT(*) FROM `LiteralReference` WHERE `Value`=@value";
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        "@value",
                        candidate,
                        false));

            await command.PrepareAsync(cancellationToken);
            nativePrepared = command is MySqlCommand { IsPrepared: true };
            nativeMatches = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);
        }

        var admitted = await Record.ExceptionAsync(() => InsertPrinterValueAsync(
            context,
            "LiteralChecked",
            candidate,
            cancellationToken));

        var count = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `LiteralChecked`",
            cancellationToken);

        // Assert
        Assert.True(nativePrepared);
        Assert.Equal(
            collation.EndsWith("_bin", StringComparison.Ordinal)
                ? 0L
                : 1L,
            nativeMatches);

        if (nativeMatches == 1)
        {
            Assert.Null(admitted);
        }
        else
        {
            Assert.Equal(
                MySqlTestSessionFacts.IsMariaDb(context)
                    ? 4025
                    : 3819,
                Assert.IsType<MySqlException>(admitted)
                    .Number);
        }

        Assert.Equal(1L + nativeMatches, count);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
