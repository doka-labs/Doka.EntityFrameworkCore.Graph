using MySqlGuidFormat = Doka.EntityFrameworkCore.MySql.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Records catalog spelling and preserves prepared native values with their row oracle.</summary>
    [Theory]
    [MemberData(nameof(CatalogModeCases))]
    public async Task InsertRangeAsync_FiniteCatalogRendering_ObservesDdlAndCurrentModesWithoutGuessingADecoder(
        string target,
        bool ddlNoEscapes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, pooling: false, reset: true);
        await using var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<string>(
                model,
                "enum('x\\\\y','O''Brien','\U0001F600')",
                "enum('z')",
                "enum('x\\\\y','O''Brien','\U0001F600')"),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            NoBackslashEscapes = ddlNoEscapes,
            IgnorePrepare = false,
        };

        context.Database.SetConnectionString(transport.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var mode = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        mode.CommandText = "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')";
        await mode.ExecuteNonQueryAsync(cancellationToken);
        mode.CommandText = ddlNoEscapes
            ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
            : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

        await mode.ExecuteNonQueryAsync(cancellationToken);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        const string? left = "\U0001F600";
        var binding = GraphBinding.Create(context, typeof(RangeGraph<string>));
        var metadata = context.Model.FindEntityType(typeof(RangeA<string>))
            ?? throw new InvalidOperationException("The actual finite source is absent.");

        var store = StoreObjectIdentifier.Table(
            metadata.GetTableName() ?? throw new InvalidOperationException("The actual finite source table is absent."),
            metadata.GetSchema());

        var property = metadata.FindProperty(nameof(RangeA<>.Id))
            ?? throw new InvalidOperationException("The actual finite source identity is absent.");

        var addresses = new[]
        {
            new MySqlGraphNativeColumnFacts.Address(
                store.Schema,
                store.Name,
                property.GetColumnName(store)
                ?? throw new InvalidOperationException("The physical column is absent.")),
        };

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();

        // Act
        await InsertRangeAsync(context, 0, left, operationCancellationToken: cancellationToken);
        await InsertRangeAsync(context, 1, "z", operationCancellationToken: cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var before = await MySqlGraphNativeColumnFacts.ReadAsync(scope.Lease, execution, addresses, cancellationToken);
        mode.Transaction = host.GetDbTransaction();
        mode.CommandText = ddlNoEscapes
            ? "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')"
            : "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')";

        await mode.ExecuteNonQueryAsync(cancellationToken);
        var after = await MySqlGraphNativeColumnFacts.ReadAsync(scope.Lease, execution, addresses, cancellationToken);
        mode.CommandText = "SELECT @@SESSION.sql_mode";
        var currentMode = await mode.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native session did not return its current SQL mode.");

        var observed = await ObserveFiniteProofAsync(context, cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        _output.WriteLine(
            "DDL NoBackslashEscapes={0}; current={1}; COLUMN_TYPE before=[{2}]; after=[{3}]",
            ddlNoEscapes,
            currentMode,
            before[0].ColumnType,
            after[0].ColumnType);

        _output.WriteLine(
            "COLUMN_TYPE UTF8 before={0}; after={1}",
            Convert.ToHexString(Encoding.UTF8.GetBytes(before[0].ColumnType)),
            Convert.ToHexString(Encoding.UTF8.GetBytes(after[0].ColumnType)));

        // Assert
        Assert.Equal(
            !ddlNoEscapes,
            currentMode
                .Split(',')
                .Contains("NO_BACKSLASH_ESCAPES", StringComparer.OrdinalIgnoreCase));

        Assert.Equal(left, observed.FirstSource);
        Assert.Equal("z", observed.SecondSource);
        Assert.Equal(new[] { left, "z" }, observed.Values);
        Assert.Equal(observed.SourceEquality, observed.StoredEquality);
        Assert.Equal("enum", before[0].DataType);
        Assert.Equal("enum", after[0].DataType);
        Assert.Equal("utf8mb4", before[0].CharacterSet);
        Assert.Equal("utf8mb4", after[0].CharacterSet);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(FiniteDomainCases))]
    public async Task InsertRangeAsync_ActualProductionVarchar_PreservesFiniteSourceValuesAndNativeEquality(
        string target,
        string profile,
        string first,
        string second,
        string canonical,
        string left,
        string right
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, first, second, canonical),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        // Act
        await InsertRangeAsync(context, 0, left, operationCancellationToken: cancellationToken);
        await InsertRangeAsync(context, 1, right, operationCancellationToken: cancellationToken);
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var firstSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var secondSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs` ORDER BY `GraphAddress0`";
        await using var valuesReader = await query.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await valuesReader.ReadAsync(cancellationToken))
        {
            values.Add(valuesReader.GetString(0));
        }

        // WHY: Close valuesReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await valuesReader.DisposeAsync();
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1)
        """;

        await using var comparison = await query.ExecuteReaderAsync(cancellationToken);
        await comparison.ReadAsync(cancellationToken);
        var sourceEquality = comparison.GetBoolean(0);
        var storedEquality = comparison.GetBoolean(1);

        // WHY: Close comparison before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await comparison.DisposeAsync();
        query.CommandText = """
        SELECT DATA_TYPE FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'RangeProofs' AND COLUMN_NAME = 'GraphAddress1'
        """;

        var physicalType = await query.ExecuteScalarAsync(cancellationToken);

        // Assert
        Assert.Equal(2, values.Count);
        Assert.Equal(firstSource, values[0]);
        Assert.Equal(secondSource, values[1]);
        Assert.Equal(sourceEquality, storedEquality);
        Assert.Equal("varchar", physicalType);
        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        Assert.Equal(
            profile.StartsWith("set", StringComparison.Ordinal)
                ? "varchar(3)"
                : "varchar(1)",
            proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    /// <summary>Preserves fixed binary host and proof bytes in direct and retry-buffered EF reads.</summary>
    [Theory]
    [MemberData(nameof(BinaryReadModes))]
    public async Task InsertRangeAsync_DefaultBinary16Transport_PreservesHostAndProofByteArrays(
        string target,
        bool buffered,
        bool tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider =>
            {
                provider.UseGraphs();

                if (buffered)
                {
                    provider.EnableRetryOnFailure();
                }
            });

        options.UseQueryTrackingBehavior(
            tracking
                ? QueryTrackingBehavior.TrackAll
                : QueryTrackingBehavior.NoTracking);

        await using var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<byte[]>(model, "binary(16)", "binary(16)", "binary(16)"),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var value = Convert.FromHexString("00112233445566778899AABBCCDDEEFF");

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        // Act
        await InsertRangeAsync(context, 0, value, operationCancellationToken: cancellationToken);
        var host = await context
            .Set<RangeA<byte[]>>()
            .SingleAsync(cancellationToken);

        var actualProof = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .SingleAsync(cancellationToken);

        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs`";
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var stored = new byte[16];
        var copied = reader.GetBytes(0, 0, stored, 0, stored.Length);

        // Assert
        Assert.Equal(
            buffered,
            context.Database.CreateExecutionStrategy()
                .RetriesOnFailure);

        Assert.Equal(value, host.Id);
        Assert.Equal(value, Assert.IsType<byte[]>(actualProof["GraphAddress1"]));
        Assert.Equal(Guid.Empty, Assert.IsType<Guid>(actualProof["PrivateVersion"]));
        Assert.Equal(
            tracking
                ? 2
                : 0,
            context
                .ChangeTracker
                .Entries()
                .Count());

        Assert.Equal(16, copied);
        Assert.Equal(value, stored);
        Assert.Equal("binary(16)", proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertRangeAsync_Char36ModelOption_PreservesByteKeysUnderTheRequiredBinary16DriverTransport(
        string target
    )
    {
        // Arrange
        await using var database = await _fixture.CreateEmptyDatabaseAsync(
            target,
            TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider => provider
                .DefaultGuidFormat(MySqlGuidFormat.Char36)
                .UseGraphs());

        await using var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<byte[]>(model, "binary(16)", "binary(16)", "binary(16)"),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString);

        _output.WriteLine("Model GUID storage=Char36; actual driver GuidFormat={0}", transport.GuidFormat);
        byte[] value = [7, 7, 7, 7, 7, 7, 7, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        // Act
        await InsertRangeAsync(context, 0, value, operationCancellationToken: TestContext.Current.CancellationToken);
        var host = await context
            .Set<RangeA<byte[]>>()
            .AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken);

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var stored = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .AsNoTracking()
            .Select(row => EF.Property<byte[]>(row, "GraphAddress1"))
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(value, host.Id);
        Assert.Equal(value, stored);
        Assert.Equal(16, stored.Length);
    }
}
