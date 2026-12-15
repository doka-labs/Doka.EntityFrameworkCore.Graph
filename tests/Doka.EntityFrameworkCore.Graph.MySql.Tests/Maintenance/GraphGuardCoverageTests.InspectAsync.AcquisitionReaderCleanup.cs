namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>
    /// Native acquisition owners preserve cleanup while genuine reads bypass synthetic catalog wrappers.
    /// </summary>
    [Theory]
    [MemberData(nameof(ReaderFailures))]
    public async Task InspectAsync_AcquisitionReaderCleanup_PreservesTheActualPrimaryAndReleasesOwnedState(
        string target,
        string stage,
        bool cleanupOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var localCancellationToken = new CancellationToken(canceled: true);
        var primary = new OperationCanceledException("Actual acquisition read failed.", localCancellationToken);
        var cleanup = new IOException("Actual acquisition reader cleanup failed.");
        var fault = new AcquisitionReaderFault(
            stage,
            cleanupOnly
                ? null
                : primary,
            cleanup,
            database.Target.IsMariaDb);

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await InitializeAsync(context, true, cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        fault.Armed = true;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var acquisition = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);
        });

        fault.Armed = false;
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        var native = await MaintenanceFixture.ScalarAsync(context, "SELECT 1", cancellationToken);
        var commands = database.Probe.Commands.ToArray();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The injected fault was lost."),
            CancellationToken.None);

        // Assert
        // WHY: Native catalog and range drains bypass Host ReadAsync wrappers. The returned
        // EF owner still disposes independently, so only that real cleanup fault is primary here.
        var nativeRead = stage is "header-unique" or "drain";
        Assert.Same(
            nativeRead || cleanupOnly
                ? cleanup
                : primary,
            failure);

        Assert.Equal(localCancellationToken, primary.CancellationToken);

        if (nativeRead)
        {
            Assert.Equal(0, fault.Reader?.ReadCalls);
        }

        if (nativeRead || cleanupOnly)
        {
            Assert.Empty(recorded);
        }
        else
        {
            Assert.Same(cleanup, Assert.Single(recorded));
        }

        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0L, retained);
        Assert.Equal(1L, native);
        Assert.False(boundary.EffectsMayHaveDispatched);
        AssertNoDataModification(commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A real extra native unique constraint rejects before the independent reader cleanup.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task InspectAsync_NativeHeaderConstraintRejection_SurvivesIndependentReaderDisposal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var cleanup = new IOException("Actual header-constraint reader cleanup failed.");
        var fault = new AcquisitionReaderFault("header-unique", null, cleanup, database.Target.IsMariaDb);
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var role = binding.Descriptor.Adjacency!.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Scope);
        var metadata = context.Model.FindEntityType(role.EntityName)
            ?? throw new InvalidOperationException("The native header fixture lost its actual mapped entity.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var primary = metadata.FindPrimaryKey()
            ?? throw new InvalidOperationException("The native header fixture lost its actual primary key.");

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            ALTER TABLE {{table.Address}} ADD UNIQUE INDEX `extra_native_header_constraint`
            ({{string.Join(", ", primary.Properties.Select(property => table.Column(property)))}})
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var acquisition = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);
        });

        fault.Armed = false;
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native rejection was lost."),
            CancellationToken.None);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.Same(cleanup, Assert.Single(recorded));
        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0, fault.Reader?.ReadCalls);
        Assert.Equal(0L, retained);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Requires a real complete locator certificate even when ordinary participation is empty.</summary>
    [Theory]
    [MemberData(nameof(CurrentPrimaryPopulations))]
    public async Task InspectAsync_CurrentSource_RequiresActualCompletePrimaryBeforeAnyPageOrEmptyResult(
        string target,
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(LiteralGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""CREATE INDEX `Maint_TestLocator` ON {{table.Address}} (`StorageId`)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            ALTER TABLE {{table.Address}} DROP PRIMARY KEY, ADD PRIMARY KEY (`GraphId`, `Id`, `StorageId`)
            """,
            cancellationToken);

        var enabled = visible
            ? "1"
            : "0";

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', {{enabled}}, 'ok'),
            (UNHEX('11111111111111111111111111111111'), 7, 'second', {{enabled}}, 'ok')
            """,
            cancellationToken);

        var actual = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7",
            cancellationToken);

        var participating = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7 AND `Enabled` = 1",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var pages = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);

            using var current = maintenance.OpenSource(source);
            using var page = await current.ReadAsync(1, cancellationToken);

            if (page is not null)
            {
                pages++;
            }
        });

        await frame.CompensateAsync(
            failure ?? new IOException("The changed current-source primary was falsely admitted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(2L, actual);
        Assert.Equal(
            visible
                ? 2L
                : 0L,
            participating);

        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejected.Reason);
        Assert.Equal(0, pages);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void AssertNoDataModification(
        IEnumerable<NativeCommandObservation> commands
    ) => Assert.DoesNotContain(
        commands,
        command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
            || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
            || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));
}
