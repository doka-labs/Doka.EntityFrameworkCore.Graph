namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks the bounded fresh maximum and strict suffix before changing physical-page generation.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task BeginNativeScalarObservation_FreshNativeMaximumAndStrictSuffix_PreserveForeignParentProgress(
        string target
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
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlEdges` (`Tenant`, `Id`, `From`, `To`) VALUES ('ALPHA',20,1,2)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlEdge.Tenant))!;
        _ = source.Metadata.FindProperty(nameof(SourceControlEdge.Id));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?> { [tenant] = "ALPHA" },
            cancellationToken);

        var helper = host.GetService<ISqlGenerationHelper>();
        var table = new MySqlGraphMutationTable(source.Metadata, helper);
        List<MySqlGraphParameter> parameters = [];
        var prefix = range
            .RequirePrefix(frame, source.Metadata)
            .Match(frame, table, parameters, "p");

        var mariaDb = MySqlTestSessionFacts.IsMariaDb(host);
        var statement = ScopedMaximumStatement(prefix, mariaDb);

        // Act
        using (frame.BeginNativeScalarObservation(cancellationToken))
        {
            var read = await MySqlGraphCommand.ReadProtectionAsync(
                frame.Lease,
                execution,
                statement,
                parameters,
                cancellationToken);

            Exception? failure = null;

            try
            {
                var native = read.NativeReader
                    ?? throw new InvalidOperationException("The scoped maximum probe has no original native reader.");

                Assert.True(await native.ReadAsync(cancellationToken));
                Assert.Equal(20L, native.GetInt64(0));
                Assert.False(await native.ReadAsync(cancellationToken));
                Assert.True(await native.NextResultAsync(cancellationToken));
                Assert.True(await native.ReadAsync(cancellationToken));
                Assert.Equal("ALPHA", native.GetString(0));
                Assert.Equal(20L, native.GetInt64(1));
                Assert.False(await native.ReadAsync(cancellationToken));
                Assert.False(await native.NextResultAsync(cancellationToken));
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup.DisposeAsync(boundary, read.Reader, failure);
            GraphReadCleanup.Throw(failure);
            frame.Validate(cancellationToken);
        }

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        var foreignWindow = await competitor.Database.ExecuteSqlRawAsync(
            """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """,
            cancellationToken);

        var foreignParent = await competitor.Database.ExecuteSqlRawAsync(
            "UPDATE `SourceControlEdges` SET `From` = 2 WHERE `Tenant` = 'BETA' AND `Id` = 10",
            cancellationToken);

        var sameScope = await Record.ExceptionAsync(() => competitor.Database.ExecuteSqlRawAsync(
            "UPDATE `SourceControlEdges` SET `From` = 2 WHERE `Tenant` = 'ALPHA' AND `Id` = 10",
            cancellationToken));

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            new IOException("The bounded scoped-page probe completed."),
            CancellationToken.None);

        // Assert
        Assert.Equal(1, foreignWindow);
        Assert.Equal(1, foreignParent);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(sameScope)
                .Number);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    private static string ScopedMaximumStatement(
        string prefix,
        bool mariaDb
    )
    {
        var maximumQuery = $$"""
            SELECT `p`.`Id`
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}})
            ORDER BY `p`.`Tenant` DESC, `p`.`Id` DESC LIMIT 1 FOR UPDATE
            """;

        var maximum = mariaDb
            ? "v_max"
            : $$"""({{maximumQuery}})""";

        var suffix = $$"""
            SELECT q.`Tenant`, q.`Id`
            FROM ((SELECT `p`.`Tenant`, `p`.`Id`
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}}) AND (`p`.`Tenant` > @guard0 OR (`p`.`Tenant` = @guard0 AND `p`.`Id` > 10)) AND
            (`p`.`Tenant` < @guard0 OR (`p`.`Tenant` = @guard0 AND `p`.`Id` < {{maximum}}))
            ORDER BY `p`.`Tenant`, `p`.`Id` LIMIT 64 FOR UPDATE)
            UNION ALL (SELECT `p`.`Tenant`, `p`.`Id`
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}}) AND `p`.`Id` = {{maximum}} AND `p`.`Id` > 10 FOR UPDATE)) AS q
            ORDER BY q.`Tenant`, q.`Id` LIMIT 64
            """;

        // WHY: MySQL has no anonymous BEGIN NOT ATOMIC block. Both actual SELECT results retain
        // native locking/current reads; scalar subqueries keep the maximum native without user variables.
        return mariaDb
            ? $$"""
            BEGIN NOT ATOMIC DECLARE v_max BIGINT;
            SELECT `p`.`Id` INTO v_max
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}})
            ORDER BY `p`.`Tenant` DESC, `p`.`Id` DESC LIMIT 1 FOR UPDATE;
            SELECT v_max; {{suffix}}; END
            """
            : $$"""{{maximumQuery}}; {{suffix}}""";
    }
}
