namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Protects an auxiliary scope without parents while preserving disjoint graph writes.</summary>
    [Theory]
    [MemberData(nameof(CurrentPrimaryPopulations))]
    public async Task TryRequireSourceScope_AuxiliaryMappedScope_OwnsRealMetadataAndPreservesForeignGraphProgress(
        string target,
        bool includeAlphaParent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent, cancellationToken);
        var actualParents = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA'",
            cancellationToken);

        var actualWindows = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlWindows` WHERE `Tenant` = 'ALPHA'",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Window);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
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
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(competitor, "SET SESSION lock_wait_timeout = 1", cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        // Act
        var scope = maintenance.Protection.TryRequireSourceScope(source);
        var foreignRows = await competitor.Database.ExecuteSqlRawAsync(
            """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """,
            cancellationToken);

        var metadata = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlWindows` ADD COLUMN `ScopeProbe` int NULL",
            cancellationToken));

        Exception? sameScope = null;

        if (includeAlphaParent)
        {
            sameScope = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
                competitor,
                """
                UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
                WHERE `Tenant` = 'ALPHA' AND `StorageId` = 11
                """,
                cancellationToken));
        }

        var marker = boundary.HasQualifiedRollbackMarker;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("The auxiliary lock control completed."), CancellationToken.None);

        // Assert
        Assert.Equal(
            includeAlphaParent
                ? 1L
                : 0L,
            actualParents);

        Assert.Equal(
            includeAlphaParent
                ? 1L
                : 0L,
            actualWindows);

        Assert.NotNull(scope);
        Assert.Equal(1, foreignRows);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(metadata)
                .Number);

        if (includeAlphaParent)
        {
            Assert.Equal(
                1205,
                Assert.IsType<MySqlException>(sameScope)
                    .Number);
        }

        Assert.True(marker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
