namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Required live text facts cannot be uncharged to publish a nonempty source result.</summary>
    [Theory]
    [MemberData(nameof(TextFactBudgetCases))]
    public async Task BindAddress_TextSourceFacts_ExhaustTheExplicitIncrementalBudget(
        string target,
        string route,
        int maximum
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
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = maximum },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var published = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (route is "standalone")
            {
                using var root = MySqlGraphWriterSourceQuery.BindAddress(
                    frame,
                    source,
                    GraphInstanceKey.Of("ALPHA"),
                    [tenant, key],
                    ["ALPHA", 1L],
                    MySqlGraphWriterLock.Share);

                using var rows = await root.ReadAsync(execution, 1, cancellationToken);
                published += rows?.Count ?? 0;

                return;
            }

            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                "ALPHA",
                cancellationToken);

            if (route is "protected")
            {
                using var root = MySqlGraphWriterSourceQuery.BindAddress(
                    maintenance.Protection,
                    source,
                    [tenant, key],
                    ["ALPHA", 1L],
                    MySqlGraphWriterLock.Share);

                using var rows = await root.ReadAsync(execution, 1, cancellationToken);
                published += rows?.Count ?? 0;

                return;
            }

            using var current = maintenance.OpenSource(source);
            using var origin = await current.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine dependency origin is absent.");

            await origin.EnsureNativeRelationAsync(cancellationToken);
            var relation = origin.NativeRelation;
            var row = Expression.Parameter(source.Metadata.ClrType, "dependent");
            var parent = Expression.Parameter(source.Metadata.ClrType, "origin");
            var equal = GraphRelationalProjection.Equal(
                GraphRelationalProjection.Property(row, key),
                GraphRelationalProjection.Property(parent, key));

            var participation = Expression.Lambda(
                MySqlGraphSourceQuery.Any(
                    relation.Query,
                    Expression.Lambda(equal, parent)),
                row);

            using var dependent = maintenance.OpenFeatureSource(
                source,
                MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
                participation,
                MySqlGraphNativeReadDependency.FromPoints(relation));

            using var page = await dependent.ReadAsync(1, cancellationToken);
            published += page?.Count ?? 0;
        });

        await frame.CompensateAsync(
            failure
            ?? throw new InvalidOperationException("The explicit source budget was not exhausted."),
            CancellationToken.None);

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        Assert.Equal(0, published);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Uses the actual PRIMARY access path without dropping an extra mapped graph coordinate.</summary>
    [Theory]
    [MemberData(nameof(PhysicalPointScopes))]
    public async Task BindAddress_CompletePhysicalPoint_KeepsItsAdditionalGraphScope(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, physicalPointIdentity: true),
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
            """
            INSERT INTO `SourceControlNodes` (`Partition`, `Id`, `Tenant`, `Enabled`)
            VALUES (1,10,'ALPHA',1),(2,20,'BETA',1)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var locator = source.Metadata.FindPrimaryKey()!.Properties;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var address = mode is "foreign"
            ? new object?[] { 2L, 20L }
            : new object?[]
            {
                1L,
                mode is "missing"
                    ? 999L
                    : 10L,
            };

        using var observation = database.Probe.Observe();
        int count;

        // Act
        using (var root = MySqlGraphWriterSourceQuery.BindAddress(
            frame,
            source,
            GraphInstanceKey.Of("ALPHA"),
            locator,
            address,
            MySqlGraphWriterLock.Share))
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);
            count = rows?.Count ?? 0;

            if (rows is { Count: > 0 })
            {
                Assert.Equal(10L, root.Value(rows[0], source.Metadata.FindProperty(nameof(SourceControlNode.Id))!));
            }
        }

        await frame.CompensateAsync(
            new IOException("End the complete physical point control."),
            CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "Partition", nameof(SourceControlNode.Id) }, locator.Select(property => property.Name));
        Assert.Equal(
            mode is "current"
                ? 1
                : 0,
            count);

        Assert.Contains(
            database.Probe.Commands,
            command =>
                command.Sql.Contains(
                    $$"""
                    FROM `SourceControlNodes` {{(database.Target.IsMariaDb
                        ? "FORCE INDEX"
                        : "USE INDEX")}} (`PRIMARY`)
                    """,
                    StringComparison.Ordinal)
                && command.Sql.Contains("`Tenant`", StringComparison.Ordinal)
                && command.Sql.Contains("`Partition`", StringComparison.Ordinal)
                && command.Sql.Contains("`Id`", StringComparison.Ordinal));

        Assert.True(boundary.MarkerCreationAttempted);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }
}
