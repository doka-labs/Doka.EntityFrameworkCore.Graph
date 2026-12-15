namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Uses actual column comparisons while preserving a real first point or gap read.</summary>
    [Theory]
    [MemberData(nameof(RepeatedScopePoints))]
    public async Task ReadAsync_FirstSourcePoint_PreservesRepeatedScopeNativeMeaning(
        string target,
        string addressScope,
        long id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('Alpha',1,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;

        // WHY: One held text-key witness costs two records beside the three-record source page.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 5 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var root = MySqlGraphWriterSourceQuery.BindAddress(
            frame,
            source,
            GraphInstanceKey.Of("ALPHA"),
            [tenant, key],
            [addressScope, id],
            MySqlGraphWriterLock.Share);

        var count = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);
            count = rows?.Count ?? 0;
        });

        var marker = boundary.HasQualifiedRollbackMarker;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(failure ?? new IOException("The point control completed."), CancellationToken.None);

        // Assert
        if (addressScope is "BETA")
        {
            Assert.Equal(
                GraphQueryFailureReason.InvalidRequest,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Equal(0, count);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                id == 1L
                    ? 1
                    : 0,
                count);
        }

        Assert.True(marker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves independent caller addresses beneath the actual complete source-scope receipt.</summary>
    [Theory]
    [MemberData(nameof(RepeatedScopePoints))]
    public async Task ReadAsync_ProtectedSourcePoint_PreservesRepeatedScopeNativeMeaning(
        string target,
        string addressScope,
        long id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('Alpha',1,1),('BETA',1,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var oracle = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        BindScopeOracle(oracle, transaction.GetDbTransaction(), addressScope, id);
        var nativeCount = Convert.ToInt64(
            await oracle.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);

        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;

        // WHY: All three core text-key witnesses cost six records beside the three-record source page.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 9 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "ALPHA",
            cancellationToken);

        using var root = MySqlGraphWriterSourceQuery.BindAddress(
            maintenance.Protection,
            source,
            [tenant, key],
            [addressScope, id],
            MySqlGraphWriterLock.Share);

        var count = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);
            count = rows?.Count ?? 0;
        });

        var marker = boundary.HasQualifiedRollbackMarker;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // WHY: The maintenance view is released before the frame is compensated or completed and ownership is
        // inspected.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(
            failure ?? new IOException("The protected point control completed."),
            CancellationToken.None);

        // Assert
        // WHY: The completed owner scope protects ALPHA independently. Its current query keeps
        // the caller address ANDed under native collation, even when a BETA row has the same local ID.
        Assert.Equal(
            addressScope is "alpha" && id == 1L
                ? 1L
                : 0L,
            nativeCount);

        Assert.Null(failure);
        Assert.Equal(nativeCount, count);

        Assert.True(marker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Replays the protected native scope instead of calling a changed graph converter.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ReadAsync_CurrentSource_ReplaysTheActualProtectedScopeWithoutGraphKeyReencoding(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new SourceScopeCodec();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('BETA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "LOGICAL",
            cancellationToken);

        var capturedCalls = codec.Calls;
        codec.NativeScope = "BETA";
        using var current = maintenance.OpenSource(source);
        List<long> ids = [];

        // Act
        while (true)
        {
            using var page = await current.ReadAsync(1, cancellationToken);

            if (page is null)
            {
                break;
            }

            for (var index = 0; index < page.Count; index++)
            {
                ids.Add((long)page.Root.Value(page[index], source.Metadata.FindProperty("Id")!)!);
            }
        }

        var conversions = codec.Calls - capturedCalls;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The maintenance view is released before the frame is compensated or completed and ownership is
        // inspected.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("End the captured scope control."), CancellationToken.None);

        // Assert
        Assert.Equal(s_expectedLong1L, ids);
        Assert.Equal(0, conversions);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void BindScopeOracle(
        DbCommand oracle,
        DbTransaction transaction,
        string addressScope,
        long id
    )
    {
        oracle.Transaction = transaction;
        oracle.CommandText = """
        SELECT COUNT(*)
        FROM `SourceControlNodes`
        WHERE `Tenant` = 'ALPHA' AND `Tenant` = @address AND `Id` = @id AND `Enabled` = 1
        """;

        var nativeAddress = oracle.CreateParameter();
        nativeAddress.ParameterName = "address";
        nativeAddress.DbType = DbType.String;
        nativeAddress.Value = addressScope;
        oracle.Parameters.Add(nativeAddress);
        var nativeId = oracle.CreateParameter();
        nativeId.ParameterName = "id";
        nativeId.DbType = DbType.Int64;
        nativeId.Value = id;
        oracle.Parameters.Add(nativeId);
    }
}
