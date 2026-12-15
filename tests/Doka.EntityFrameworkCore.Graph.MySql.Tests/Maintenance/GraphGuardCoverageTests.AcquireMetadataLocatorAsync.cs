namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Native metadata locks remain real for an empty or fully filtered source table.</summary>
    [Theory]
    [MemberData(nameof(CurrentPrimaryPopulations))]
    public async Task
        AcquireMetadataLocatorAsync_MetadataOnlySourceLocator_HoldsRealTransactionMetadataWithoutDataPermission(
            string target,
            bool filtered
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

        if (filtered)
        {
            await MaintenanceFixture.ExecuteAsync(
                host,
                """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('Alpha',1,0)""",
                cancellationToken);
        }

        var actual = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlNodes`",
            cancellationToken);

        var participating = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlNodes` WHERE `Enabled` = 1",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var edge = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var scope = edge.Metadata.FindProperty(nameof(SourceControlEdge.Tenant))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var engine = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            edge.Metadata,
            new Dictionary<IProperty, object?> { [scope] = "Alpha" },
            cancellationToken);

        var table = new MySqlGraphMutationTable(node.Metadata, host.GetService<ISqlGenerationHelper>());
        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(competitor, "SET SESSION lock_wait_timeout = 1", cancellationToken);

        // Act
        var locator = await MySqlGraphWriteProtection.AcquireMetadataLocatorAsync(frame, table, cancellationToken);
        locator.RequireCurrent(frame, table);
        var blocked = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlNodes` ADD COLUMN `BeforeRelease` int NULL",
            cancellationToken));

        await frame.CompensateAsync(new IOException("End the metadata-only control."), CancellationToken.None);

        // WHY: Record.Exception completes this stale-authority check before the frame is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var stale = Record.Exception(() => locator.RequireCurrent(frame, table));
        var retained = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlNodes` ADD COLUMN `AfterSavepoint` int NULL",
            cancellationToken));

        // WHY: Release Graph maintenance/frame ownership before the Host transaction is ended and a competing DDL
        // writer is retried.
        // ReSharper disable once DisposeOnUsingVariable
        engine.Dispose();

        // WHY: The frame is released before the Host transaction ends and the competing DDL writer is retried.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);
        var released = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlNodes` ADD COLUMN `AfterTransaction` int NULL",
            cancellationToken));

        // Assert
        Assert.Equal(
            filtered
                ? 1L
                : 0L,
            actual);

        Assert.Equal(0L, participating);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(retained)
                .Number);

        Assert.IsType<InvalidOperationException>(stale);
        Assert.Null(released);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
