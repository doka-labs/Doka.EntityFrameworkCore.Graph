namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    private static readonly string[] s_printerValues =
    [
        "\t",
        "\\x09",
        "a'" + (char)0x0001 + "\\z",
        "plain'quote",
        "caf\u00e9",
        (char)0x0001 + "café",
        (char)0x0001 + new string('é', 300),
    ];

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
            model => ConfigureWidePrinterProbe(model, charset, collation),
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

        var values = s_printerValues;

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

    private static void ConfigureCollatedPrinterProbe(
        ModelBuilder model,
        string charset,
        string collation
    )
    {
        ConfigurePrinterProbe(model);
        model
            .HasCharSet(charset)
            .UseCollation(collation);
    }

    private static void ConfigureWidePrinterProbe(
        ModelBuilder model,
        string charset,
        string collation
    )
    {
        ConfigureCollatedPrinterProbe(model, charset, collation);
        model
            .Entity<PrinterValue>()
            .Property(row => row.Value)
            .HasMaxLength(512);
    }
}
