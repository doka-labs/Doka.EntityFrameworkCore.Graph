using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks original native binary bytes separately from typed or model getter behavior.</summary>
/// <remarks>Standalone readers establish raw behavior, never same-session Graph page or input authority.</remarks>
public sealed class GraphNativeRawBinaryCarrierTests
{
    private static readonly Lazy<object> s_loadedConnector = new(ReadConnector);
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeRawBinaryCarrierTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses all approved binary GUID formats, both exact native kinds and each row premise.</summary>
    public static TheoryData<string, MySqlGuidFormat, string, string> BinaryCases
    {
        get
        {
            var cases = new TheoryData<string, MySqlGuidFormat, string, string>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var format in new[]
                    {
                        MySqlGuidFormat.Binary16,
                        MySqlGuidFormat.TimeSwapBinary16,
                        MySqlGuidFormat.LittleEndianBinary16,
                    })
                {
                    foreach (var kind in new[] { "binary", "varbinary" })
                    {
                        foreach (var rows in new[] { "value", "zero", "empty", "null" })
                        {
                            cases.Add(target.Alias, format, kind, rows);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises source, frame, disposal and native-kind boundaries for each binary driver format.</summary>
    public static TheoryData<string, MySqlGuidFormat, string> WitnessCases
    {
        get
        {
            var cases = new TheoryData<string, MySqlGuidFormat, string>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var format in new[]
                    {
                        MySqlGuidFormat.Binary16,
                        MySqlGuidFormat.TimeSwapBinary16,
                        MySqlGuidFormat.LittleEndianBinary16,
                    })
                {
                    foreach (var mode in new[] { "source", "frame", "disposed", "kind" })
                    {
                        cases.Add(target.Alias, format, mode);
                    }
                }
            }

            return cases;
        }
    }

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

    /// <summary>Uses standalone raw getters with live domain facts without granting Graph row authority.</summary>
    [Theory]
    [MemberData(nameof(BinaryCases))]
    public async Task AcquireAsync_ProtectedRawCarrier_PreservesOriginalBinaryAndRequiresFreshNullableFacts(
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
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(BinaryGraph));
        var definition = binding.Descriptor;
        var source = definition.Sources.Single(item => item.Metadata.ClrType == typeof(BinaryRow));
        var property = source.Metadata.FindProperty(nameof(BinaryRow.Bytes))!;
        var origin = Origin(source, property);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        byte[]? actual = null;
        var count = 0;
        var nulls = 0;
        bool physicalNullable;
        using var observation = database.Probe.Observe();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var columns = await ColumnsAsync(frame, binding, source, range, property, cancellationToken))
        {
            physicalNullable = columns.RequireSource(frame, definition, source, property)
                .Nullable;

            await using var connection = CreateConnection(context, format);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT `Bytes` AS `Raw0` FROM `RawBinaryRows` WHERE `Kind` = 'B' ORDER BY `Id`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            MySqlGraphNativeBinaryCarrier.RequireLayout(frame, definition, source, origin, columns, native);
            while (await native.ReadAsync(cancellationToken))
            {
                count++;
                if (native.IsDBNull(0))
                {
                    nulls++;
                }
                else
                {
                    actual = MySqlGraphNativeBinaryCarrier.Read(frame, definition, source, origin, columns, native);
                }
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.True(physicalNullable);
        Assert.False(property.IsNullable);
        Assert.True(MySqlGraphNativeBinaryCarrier.IsCandidate(property));
        Assert.Equal(
            rows is "empty"
                ? 0
                : 1,
            count);

        Assert.Equal(
            rows is "null"
                ? 1
                : 0,
            nulls);

        Assert.Equal(Expected(kind, rows), actual);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "INNER JOIN information_schema.COLUMNS AS c",
                StringComparison.Ordinal));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Rejects a catalog witness with another source, frame, released owner or native field kind.</summary>
    [Theory]
    [MemberData(nameof(WitnessCases))]
    public async Task AcquireAsync_RawBinaryCarrier_RejectsForeignOrDisposedSourceWitness(
        string target,
        MySqlGuidFormat format,
        string mode
    )
    {
        // Arrange
        _output.WriteLine(JsonSerializer.Serialize(s_loadedConnector.Value));
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varbinary"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, "value", cancellationToken);
        await using var context = database.CreateContext();

        if (mode is "kind")
        {
            // WHY: Use a real fixed-binary column, not a CAST whose protocol metadata can remain variable-binary.
            // Prepare its schema before the Host transaction so DDL cannot implicitly commit that transaction.
            await context.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE `FixedBinaryControl` (`Bytes` binary(16) NOT NULL) ENGINE=InnoDB;
                INSERT INTO `FixedBinaryControl` (`Bytes`)
                SELECT `Bytes` FROM `RawBinaryRows` WHERE `Kind` = 'B'
                """,
                cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(BinaryGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(BinaryRow));
        var observed = binding.Descriptor.Sources.Single(item => item.Metadata.ClrType
            == (mode is "source"
                ? typeof(ForeignRow)
                : typeof(BinaryRow)));

        var property = source.Metadata.FindProperty(nameof(BinaryRow.Bytes))!;
        var selected = observed.Metadata.FindProperty(nameof(BinaryRow.Bytes))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            GraphBinding.Create(otherContext, typeof(BinaryGraph)),
            otherExecution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            observed.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var columns = await ColumnsAsync(frame, binding, observed, range, selected, cancellationToken))
        {
            await using var connection = CreateConnection(context, format);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            // WHY: A fixed-binary projection must not borrow a genuine VARBINARY source witness merely
            // because both carriers can expose the same sixteen bytes.
            command.CommandText = mode is "kind"
                ? "SELECT `Bytes` AS `Raw0` FROM `FixedBinaryControl`"
                : "SELECT `Bytes` AS `Raw0` FROM `RawBinaryRows` WHERE `Kind` = 'B'";

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.Equal(
                mode is "kind"
                    ? typeof(Guid)
                    : typeof(byte[]),
                native.GetFieldType(0));

            if (mode is "disposed")
            {
                // WHY: The explicit release of columns creates the expired/released-owner state tested by the
                // following operation (failure = Record.Exception(() =>
                // MySqlGraphNativeBinaryCarrier.RequireLayout(); automatic scope cleanup occurs too late.
                // ReSharper disable once DisposeOnUsingVariable
                columns.Dispose();
            }

            failure = Record.Exception(() => MySqlGraphNativeBinaryCarrier.RequireLayout(
                mode is "frame"

                    // WHY: The synchronous layout probe intentionally submits the expired or foreign ownership
                    // witness.
                    // ReSharper disable once AccessToDisposedClosure
                    ? otherFrame

                    // WHY: The synchronous layout probe intentionally submits the expired or foreign ownership
                    // witness.
                    // ReSharper disable once AccessToDisposedClosure
                    : frame,
                binding.Descriptor,
                source,
                Origin(source, property),

                // WHY: The synchronous layout probe intentionally submits the expired or foreign ownership witness.
                // ReSharper disable once AccessToDisposedClosure
                columns,

                // WHY: The synchronous layout probe intentionally submits the expired or foreign ownership witness.
                // ReSharper disable once AccessToDisposedClosure
                native));
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The false witness passed."),
            cancellationToken);

        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        if (mode is "disposed")
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }
        else if (mode is "frame")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Equal(
                mode is "kind"
                    ? GraphQueryFailureReason.QualificationUndetermined
                    : GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Same(otherHost, otherContext.Database.CurrentTransaction);
    }

    /// <summary>A genuine textual Guid header cannot replace protected sixteen-byte binary storage.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_NativeChar36Guid_IsNotABinaryCarrier(
        string target
    )
    {
        // Arrange
        _output.WriteLine(JsonSerializer.Serialize(s_loadedConnector.Value));
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varbinary"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            """INSERT INTO `TextBinaryControl` (`Id`, `Text`) VALUES (1, '00112233-4455-6677-8899-aabbccddeeff')""",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(TextGraph));
        var source = binding.Descriptor.Sources.Single();
        var property = source.Metadata.FindProperty(nameof(TextRow.Text))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        Exception? failure;
        bool providerGuid;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var columns = await ColumnsAsync(frame, binding, source, range, property, cancellationToken))
        {
            await using var connection = CreateConnection(context, MySqlGuidFormat.Char36);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT `Text` AS `Raw0` FROM `TextBinaryControl`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            var schema = Assert.IsType<MySqlDbColumn>(
                Assert.Single(await native.GetColumnSchemaAsync(cancellationToken)));

            providerGuid = native.GetFieldType(0) == typeof(Guid)
                && schema.ProviderType == MySqlDbType.Guid;

            Assert.Equal(36, schema.ColumnSize);
            failure = Record.Exception(() => MySqlGraphNativeBinaryCarrier.RequireLayout(

                // WHY: Record.Exception checks this carrier before the native reader, column witness and frame are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame,
                binding.Descriptor,
                source,
                Origin(source, property),

                // WHY: Record.Exception checks this carrier before the native reader, column witness and frame are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                columns,

                // WHY: Record.Exception checks this carrier before the native reader, column witness and frame are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                native));
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The CHAR Guid was accepted."),
            cancellationToken);

        // Assert
        Assert.True(providerGuid);
        Assert.False(MySqlGraphNativeBinaryCarrier.IsCandidate(property));
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        MySqlGraphPhysicalSource.Range range,
        IProperty property,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                binding,
                source,
                range.RequireLocator(frame, source.Metadata),
                [property],
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static MySqlGraphDirectQuery.Origin Origin(
        GraphSourceDescriptor source,
        IProperty property
    )
    {
        var table = StoreObjectIdentifier.Table(source.Metadata.GetTableName()!, source.Metadata.GetSchema());

        return new MySqlGraphDirectQuery.Origin(
            property,
            table,
            property.GetColumnName(table)!,
            "Raw0",
            0,
            MySqlGraphDirectQuery.Carrier.Native,
            typeof(byte[]),
            MySqlGraphNativeScalarMapping.Create(
                property,
                typeof(byte[])),
            property.IsColumnNullable(table));
    }

    private static object ReadConnector()
    {
        var assembly = typeof(MySqlConnection).Assembly;
        var location = Path.GetFullPath(assembly.Location);
        using var input = File.OpenRead(location);

        return new
        {
            location,
            sha256 = Convert.ToHexStringLower(SHA256.HashData(input)),
            mvid = assembly.ManifestModule.ModuleVersionId,
            name = assembly.GetName()
                .Name,
            version = assembly
                .GetName()
                .Version
                ?.ToString(),
            process = Environment.ProcessId,
        };
    }

    private static MySqlConnection CreateConnection(
        NativeContext context,
        MySqlGuidFormat format
    )
    {
        var connectionString = context.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The native binary fixture has no configured connection.");

        var connection = new MySqlConnectionStringBuilder(connectionString)
        {
            GuidFormat = format,
        };

        return new MySqlConnection(connection.ConnectionString);
    }

    private static byte[]? Expected(
        string kind,
        string rows
    ) => rows switch
    {
        "value" => Convert.FromHexString("00112233445566778899AABBCCDDEEFF"),
        "zero" => kind is "binary"
            ? new byte[16]
            : [],
        _ => null,
    };

    private static async Task SeedAsync(
        NativeDatabase database,
        string rows,
        CancellationToken cancellationToken
    )
    {
        if (rows is "empty")
        {
            return;
        }

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "INSERT INTO `RawBinaryRows` (`Id`, `Kind`, `Bytes`) VALUES (1, 'B', @bytes)";
        var value = command.CreateParameter();
        value.ParameterName = "@bytes";
        value.DbType = DbType.Binary;
        value.Value = rows switch
        {
            "null" => DBNull.Value,
            _ => rows switch
            {
                "zero" => [],
                _ => Convert.FromHexString("00112233445566778899AABBCCDDEEFF"),
            },
        };

        command.Parameters.Add(value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model,
        string kind
    )
    {
        var root = model.Entity<BinaryBase>();
        root
            .ToTable("RawBinaryRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        root
            .Property(row => row.Id)
            .ValueGeneratedNever();

        root
            .HasDiscriminator<string>("Kind")
            .HasValue<BinaryRow>("B")
            .HasValue<OtherRow>("O");

        root
            .Property<string>("Kind")
            .HasMaxLength(1);

        model
            .Entity<BinaryRow>()
            .Property(row => row.Bytes)
            .HasMaxLength(16)
            .HasColumnType($$"""{{kind}}(16)""")
            .IsRequired();

        model
            .Entity<ForeignRow>()
            .ToTable("ForeignBinaryRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ForeignRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ForeignRow>()
            .Property(row => row.Bytes)
            .HasMaxLength(16)
            .HasColumnType($$"""{{kind}}(16)""")
            .IsRequired();

        model
            .Entity<TextRow>()
            .ToTable("TextBinaryControl")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<TextRow>()
            .Property(row => row.Text)
            .HasColumnType("char(36)")
            .HasMaxLength(36)
            .IsRequired();

        model.HasGraph<BinaryGraph>(graph =>
        {
            graph
                .HasIdentity("raw.binary.carrier")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<BinaryRow>(source => source.HasNodeKey(row => row.Bytes));
            graph.HostNodes<ForeignRow>(source => source.HasNodeKey(row => row.Bytes));
        });

        model.HasGraph<TextGraph>(graph =>
        {
            graph
                .HasIdentity("raw.binary.text-control")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<TextRow>(source => source.HasNodeKey(row => row.Text));
        });
    }

    /// <summary>Declares actual binary origins without a Host typed-getter claim.</summary>
    public sealed class BinaryGraph : GraphAccess<long, byte[]> { }

    /// <summary>Declares the genuine textual UUID negative control.</summary>
    public sealed class TextGraph : GraphAccess<long, string> { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private abstract class BinaryBase : INativeHostEntity
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BinaryRow : BinaryBase
    {
        public byte[] Bytes { get; set; } = [];
    }

    private sealed class OtherRow : BinaryBase { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ForeignRow : INativeHostEntity
    {
        public long Id { get; set; }
        public byte[] Bytes { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TextRow : INativeHostEntity
    {
        public long Id { get; set; }
        public string Text { get; set; } = string.Empty;
    }
}
