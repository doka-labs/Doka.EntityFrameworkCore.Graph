using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeRawBinaryCarrierTests
{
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
        AssertCarrierRows(kind, rows, count, nulls, actual);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains("INNER JOIN information_schema.COLUMNS AS c", StringComparison.Ordinal));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    private static void AssertCarrierRows(
        string kind,
        string rows,
        int count,
        int nulls,
        byte[]? actual
    )
    {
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
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

            providerGuid = native.GetFieldType(0) == typeof(Guid) && schema.ProviderType == MySqlDbType.Guid;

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
}
