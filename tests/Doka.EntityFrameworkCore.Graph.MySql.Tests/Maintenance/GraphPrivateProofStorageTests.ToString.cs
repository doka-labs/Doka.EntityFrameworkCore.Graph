namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    /// <summary>The actual Graph CHECK producer preserves values after real native installation.</summary>
    [Theory]
    [MemberData(nameof(GraphLiteralDomains))]
    public async Task ToString_GraphLiteral_ChecksPreserveActualNativeTextDomainsAndModes(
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

                model
                    .Entity<PrinterValue>()
                    .Property(row => row.Value)
                    .HasMaxLength(512);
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

        var values = new[]
        {
            "\t",
            "\\x09",
            "a'" + (char)0x0001 + "\\z",
            "plain'quote",
            "caf\u00e9",
            (char)0x0001 + "café",
            (char)0x0001 + new string('é', 300),
        };

        // Act
        for (var index = 0; index < values.Length; index++)
        {
            var table = $$"""GraphPrinter{{index.ToString(CultureInfo.InvariantCulture)}}""";
            var actual = values[index];
            var check = policy.ComponentLiteralCheckSql(
                (IConventionEntityType)entity,
                (IConventionProperty)property,
                new GraphConstantValue(typeof(string), actual));

            var mapping = property.GetRelationalTypeMapping();
            var address = context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                CREATE TABLE {{address}} (`Value` {{mapping.StoreType}} CHARACTER SET {{charset}} COLLATE
                {{collation}} NOT NULL, CONSTRAINT `{{table}}Check` CHECK ({{check}})) ENGINE=InnoDB
                """,
                cancellationToken);

            var accepted = await Record.ExceptionAsync(() => InsertPrinterValueAsync(
                context,
                table,
                actual,
                cancellationToken));

            var rejected = await Record.ExceptionAsync(() => InsertPrinterValueAsync(
                context,
                table,
                actual + "!",
                cancellationToken));

            var stored = await ScalarTextAsync(
                context,
                $$"""SELECT HEX(CONVERT(`Value` USING utf8mb4)) FROM {{address}}""",
                cancellationToken);

            var count = await MaintenanceFixture.ScalarAsync(
                context,
                $$"""SELECT COUNT(*) FROM {{address}}""",
                cancellationToken);

            // Assert
            var evidence = JsonSerializer.Serialize(
                new
                {
                    charset,
                    collation,
                    sqlMode,
                    index,
                    check,
                    accepted = accepted?.ToString(),
                    rejected = rejected?.ToString(),
                    stored,
                    count,
                });

            Assert.True(
                accepted is null
                && rejected is MySqlException
                && count == 1L
                && stored == Convert.ToHexString(Encoding.UTF8.GetBytes(actual)),
                evidence);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
