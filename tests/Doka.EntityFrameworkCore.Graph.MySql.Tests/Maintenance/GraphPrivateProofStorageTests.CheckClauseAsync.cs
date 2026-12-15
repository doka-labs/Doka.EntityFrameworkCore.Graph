namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Constant-only native charset conversion preserves both intended installed CHECK values.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CheckClauseAsync_ConstantCharsetConversion_PreservesMappingLiteralCheckRoundtrips(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigurePrinterProbe,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(PrinterValue))!;

        var property = entity.FindProperty(nameof(PrinterValue.Value))!;
        var mapping = property.GetRelationalTypeMapping();
        var policy = new MySqlGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        const string tab = "\t";
        const string printable = "\\x09";
        var tabLiteral = mapping.GenerateSqlLiteral(tab);
        var printableLiteral = mapping.GenerateSqlLiteral(printable);
        var tabCheck = policy.ComponentLiteralCheckSql(
            (IConventionEntityType)entity,
            (IConventionProperty)property,
            new GraphConstantValue(typeof(string), tab));

        var printableCheck = policy.ComponentLiteralCheckSql(
            (IConventionEntityType)entity,
            (IConventionProperty)property,
            new GraphConstantValue(typeof(string), printable));

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `PrinterTab` (`Value` {{mapping.StoreType}} NOT NULL, CONSTRAINT `PrinterTabCheck`
            CHECK ({{tabCheck}})) ENGINE=InnoDB
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `PrinterPrintable` (`Value` {{mapping.StoreType}} NOT NULL, CONSTRAINT
            `PrinterPrintableCheck` CHECK ({{printableCheck}})) ENGINE=InnoDB
            """,
            cancellationToken);

        // Act
        var tabClause = await CheckClauseAsync(context, "PrinterTab", cancellationToken);
        var printableClause = await CheckClauseAsync(context, "PrinterPrintable", cancellationToken);
        var tabCreate = await ShowCreateAsync(context, "PrinterTab", cancellationToken);
        var printableCreate = await ShowCreateAsync(context, "PrinterPrintable", cancellationToken);
        var acceptedTab = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterTab` (`Value`) VALUES ({0})",
            [tab],
            cancellationToken));

        var acceptedPrintable = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterPrintable` (`Value`) VALUES ({0})",
            [printable],
            cancellationToken));

        var wrongTab = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterTab` (`Value`) VALUES ({0})",
            [printable],
            cancellationToken));

        var wrongPrintable = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterPrintable` (`Value`) VALUES ({0})",
            [tab],
            cancellationToken));

        var tabValue = await ScalarTextAsync(context, "SELECT HEX(`Value`) FROM `PrinterTab`", cancellationToken);
        var printableValue = await ScalarTextAsync(
            context,
            "SELECT HEX(`Value`) FROM `PrinterPrintable`",
            cancellationToken);

        var tabRows = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `PrinterTab`",
            cancellationToken);

        var printableRows = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `PrinterPrintable`",
            cancellationToken);

        // Assert
        Assert.NotEqual(tabLiteral, printableLiteral);
        Assert.StartsWith("_utf8mb4 X'", tabLiteral);
        Assert.StartsWith("_utf8mb4 X'", printableLiteral);
        var evidence = JsonSerializer.Serialize(
            new
            {
                tabLiteral,
                printableLiteral,
                tabCheck,
                printableCheck,
                tabClause,
                printableClause,
                tabCreate,
                printableCreate,
                tabAccepted = acceptedTab?.ToString(),
                printableAccepted = acceptedPrintable?.ToString(),
                tabRejected = wrongTab?.ToString(),
                printableRejected = wrongPrintable?.ToString(),
                tabValue,
                printableValue,
            });

        Assert.True(
            tabClause != printableClause
            && acceptedTab is null
            && acceptedPrintable is null
            && wrongTab is MySqlException
            && wrongPrintable is MySqlException,
            evidence);

        Assert.NotEqual(
            tabCreate
                .Replace("`PrinterTab`", "`PrinterPrintable`", StringComparison.Ordinal)
                .Replace("`PrinterTabCheck`", "`PrinterPrintableCheck`", StringComparison.Ordinal),
            printableCreate);

        Assert.IsType<MySqlException>(wrongTab);
        Assert.IsType<MySqlException>(wrongPrintable);
        Assert.Equal("09", tabValue);
        Assert.Equal("5C783039", printableValue);
        Assert.Equal(1L, tabRows);
        Assert.Equal(1L, printableRows);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
