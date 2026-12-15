namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertRangeAsync_ConvertedFamilyAddresses_UseTheSameActualModelProviderConversion(
        string target
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                ConfigureRange<long>(model, "varchar(16)", "varchar(64)", "varchar(64)");
                model
                    .Entity<RangeA<long>>()
                    .Property(row => row.Id)
                    .HasConversion<string>();

                model
                    .Entity<RangeB<long>>()
                    .Property(row => row.Id)
                    .HasConversion<string>();

                model
                    .Entity<RangeNode<long>>()
                    .Property(row => row.GraphId)
                    .HasConversion<string>();
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);

        // Act
        await InsertRangeAsync(context, 0, 12345L, operationCancellationToken: TestContext.Current.CancellationToken);
        await InsertRangeAsync(
            context,
            1,
            long.MaxValue,
            operationCancellationToken: TestContext.Current.CancellationToken);

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var actual = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .AsNoTracking()
            .OrderBy(row => EF.Property<byte>(row, "GraphAddress0"))
            .Select(row => EF.Property<long>(row, "GraphAddress1"))
            .ToArrayAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new[] { 12345L, long.MaxValue }, actual);
        Assert.Equal("varchar(64)", proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    [Theory]
    [MemberData(nameof(GuidCases))]
    public async Task InsertRangeAsync_GuidFamilyStorageAndNativeTextCollations_PreserveTheActualTypedValues(
        string target,
        string storeType
    )
    {
        // Arrange
        var native = MariaDbTarget
            .Selected()
            .Single(profile => profile.Alias == target);

        if (storeType == "uuid"
            && !native.IsMariaDb)
        {
            GraphNativeUuidFixture.AssertUnsupported(
                native,
                model => ConfigureRange<Guid>(model, storeType, storeType, storeType));

            return;
        }

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<Guid>(model, storeType, storeType, storeType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var value = Guid.Parse("80cb941b-9ba4-4c8c-b0f2-1eecb6d3d8a7");

        // Act
        await InsertRangeAsync(context, 0, value, operationCancellationToken: TestContext.Current.CancellationToken);
        var host = await context
            .Set<RangeA<Guid>>()
            .AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken);

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var stored = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .AsNoTracking()
            .Select(row => EF.Property<Guid>(row, "GraphAddress1"))
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(value, host.Id);
        Assert.Equal(value, stored);
        Assert.Equal(storeType, proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    [Theory]
    [MemberData(nameof(RepresentationCases))]
    public async Task InsertRangeAsync_NativeFamilyColumns_RoundTripTheFullRequiredWidthOrPrecision(
        string target,
        string representation
    )
    {
        // Arrange
        var (first, second, joined) = NativeFamilyColumnTypes(representation);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNativeFamilyRange(representation, first, second, joined),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        var values = NativeFamilyValues(representation);
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);

        // Act
        await InsertRangeAsync(
            context,
            0,
            values[0],
            operationCancellationToken: TestContext.Current.CancellationToken);

        await InsertRangeAsync(
            context,
            1,
            values[1],
            operationCancellationToken: TestContext.Current.CancellationToken);

        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs` ORDER BY `GraphAddress0`";
        await using var reader = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        List<object> actual = [];
        var modelType = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeA")
            .FindProperty("Id")!.ClrType;

        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            actual.Add(ReadNativeValue(reader, modelType));
        }

        // WHY: Close reader before reusing the same native command/connection for query.CommandText = "SELECT `Id`
        // FROM `RangeA`";; delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await reader.DisposeAsync();

        // WHY: UNION coerces fixed widths and BIT result metadata before the test can observe
        // either actual source domain. Separate physical reads provide an unmodified oracle.
        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var firstSource = await ReadSourceAsync(query, modelType, TestContext.Current.CancellationToken);
        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var secondSource = await ReadSourceAsync(query, modelType, TestContext.Current.CancellationToken);
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1)
        """;

        await using var equalityReader = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await equalityReader.ReadAsync(TestContext.Current.CancellationToken);
        var sourceEquality = equalityReader.GetBoolean(0);
        var proofEquality = equalityReader.GetBoolean(1);

        // WHY: Close equalityReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await equalityReader.DisposeAsync();
        query.CommandText = """
        SELECT DATA_TYPE FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'RangeProofs' AND COLUMN_NAME = 'GraphAddress1'
        """;

        var physicalType = await query.ExecuteScalarAsync(TestContext.Current.CancellationToken);
        var ddl = string.Join("\n", database.SchemaCommands.Select(command => command.Sql));

        // Assert
        Assert.Equal(2, actual.Count);
        Assert.Equal(values[0], firstSource);
        Assert.Equal(values[1], secondSource);
        Assert.Equal(firstSource, actual[0]);
        Assert.Equal(secondSource, actual[1]);
        Assert.False(sourceEquality);
        Assert.Equal(sourceEquality, proofEquality);
        Assert.Contains($$"""`GraphAddress1` {{joined}}""", ddl, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ExpectedNativeFamilyDataType(representation), physicalType);
    }

    private static (string First, string Second, string Joined) NativeFamilyColumnTypes(
        string representation
    )
    {
        var first = representation switch
        {
            "varchar" => "varchar(16)",
            "char" => "char(8)",
            "binary" => "varbinary(16)",
            "fixedbinary" => "binary(8)",
            "decimal" => "decimal(10,2)",
            "unsigned" => "decimal(10,2) unsigned",
            "mixedsign" => "decimal(10,2) unsigned",
            "bit" => "bit(8)",
            _ => "datetime(3)",
        };

        var second = representation switch
        {
            "varchar" => "varchar(64)",
            "char" => "char(16)",
            "binary" => "varbinary(64)",
            "fixedbinary" => "binary(12)",
            "decimal" => "decimal(10,4)",
            "unsigned" => "decimal(10,4) unsigned",
            "mixedsign" => "decimal(10,4)",
            "bit" => "bit(16)",
            _ => "datetime(6)",
        };

        var joined = representation switch
        {
            "char" => "varchar(16)",
            "decimal" => "decimal(12,4)",
            "unsigned" => "decimal(12,4) unsigned",
            "mixedsign" => "decimal(12,4)",
            "fixedbinary" => "varbinary(12)",
            _ => second,
        };

        return (first, second, joined);
    }

    private static Action<ModelBuilder> ConfigureNativeFamilyRange(
        string representation,
        string first,
        string second,
        string joined
    )
    {
        return representation switch
        {
            "varchar" or "char" => model => ConfigureRange<string>(model, first, second, second),
            "binary" or "fixedbinary" => model => ConfigureRange<byte[]>(model, first, second, second),
            "decimal" or "unsigned" or "mixedsign" => model => ConfigureRange<decimal>(model, first, second, joined),
            "bit" => model => ConfigureRange<ulong>(model, first, second, joined),
            _ => model => ConfigureRange<DateTime>(model, first, second, joined),
        };
    }

    private static object[] NativeFamilyValues(
        string representation
    )
    {
        return representation switch
        {
            "varchar" => [new string('x', 16), new string('y', 64)],
            "char" => [new string('x', 8), new string('y', 16)],
            "binary" =>
            [
                Enumerable
                    .Repeat((byte)7, 16)
                    .ToArray(),
                Enumerable
                    .Repeat((byte)8, 64)
                    .ToArray(),
            ],
            "fixedbinary" =>
            [
                new byte[]
                {
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    0,
                },
                new byte[]
                {
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    0,
                    0,
                    0,
                    0,
                    0,
                },
            ],
            "decimal" or "unsigned" => [99999999.99m, 0.0001m],
            "mixedsign" => [99999999.99m, -0.0001m],
            "bit" => [255UL, 65535UL],
            _ =>
            [
                new DateTime(2026, 10, 30, 12, 0, 0).AddTicks(1230000),
                new DateTime(2026, 10, 30, 12, 0, 1).AddTicks(6543210),
            ],
        };
    }

    private static string ExpectedNativeFamilyDataType(
        string representation
    )
    {
        return representation switch
        {
            "varchar" or "char" => "varchar",
            "binary" or "fixedbinary" => "varbinary",
            "decimal" or "unsigned" or "mixedsign" => "decimal",
            "bit" => "bit",
            _ => "datetime",
        };
    }

    private static async Task<object> ReadSourceAsync(
        DbCommand query,
        Type modelType,
        CancellationToken cancellationToken
    )
    {
        await using var sourceReader = await query.ExecuteReaderAsync(cancellationToken);
        await sourceReader.ReadAsync(cancellationToken);

        return ReadNativeValue(sourceReader, modelType);
    }
}
