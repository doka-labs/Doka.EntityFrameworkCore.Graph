namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Persists explicit null/default and omission through the real public native writer.</summary>
    [Theory]
    [MemberData(nameof(InputCases))]
    public async Task AddEdgeAsync_PublicTypedEnsure_PreservesOmissionNullAndDefaultValues(
        string target,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var values = new OptionalValues(mode);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(new EdgeInput<long>(1L, 2L), values, cancellationToken);
        var stored = await host
            .Set<NativeEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.StorageId,
                row.GraphId,
                row.FromId,
                row.ToId,
                row.TenantId,
                row.Enabled,
                row.Payload,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(1L, receipt.Edge.Source);
        Assert.Equal(2L, receipt.Edge.Target);
        Assert.Equal(EdgeKind.Directed, receipt.Edge.Kind);
        Assert.True(stored.StorageId > 0L);
        Assert.Equal(7L, stored.GraphId);
        Assert.Equal(1L, stored.FromId);
        Assert.Equal(2L, stored.ToId);
        Assert.Equal(
            mode == 2
                ? 0L
                : 42L,
            stored.TenantId);

        Assert.True(stored.Enabled);
        Assert.Equal(
            mode switch
            {
                0 => "fallback",
                1 => null,
                _ => "value",
            },
            stored.Payload);

        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(1, values.TenantReads);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));
    }

    /// <summary>Does not demand creation-only values when the requested original is already present.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicStructureOnlyEnsure_AcceptsExistingRequiredPayloadWithoutCreationInput(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRequired,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var pending = new NativeNode
        {
            GraphId = 7L,
            Id = 99L,
            Enabled = true,
        };

        host.Add(pending);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(1L, 2L, cancellationToken);
        var pendingCount = await host
            .Set<NativeNode>()
            .CountAsync(row => row.Id == 99L, cancellationToken);

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal("value", payload);
        Assert.Equal(0, pendingCount);
        Assert.Equal(
            EntityState.Added,
            host.Entry(pending)
                .State);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Rejects a genuinely missing required creation value before dispatching any original insert.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicNewRequiredPayloadWithoutNative_DefaultRequiresExplicitInput(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRequired,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(1L, 2L, cancellationToken));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    /// <summary>Uses utf8mb4_unicode_ci native equality for an explicitly claimed existing payload.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicExistingDataClaim_UsesNativeCaseInsensitiveEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var values = new OptionalValues(2, "VALUE");
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(new EdgeInput<long>(1L, 2L), values, cancellationToken);
        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal("value", payload);
        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(1, values.TenantReads);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    /// <summary>Reports a genuine supplied-data conflict without replacing the stored value.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicExistingData_ConflictPreservesTheActualOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(
            new EdgeInput<long>(1L, 2L),
            new OptionalValues(2, "different"),
            cancellationToken));

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.DataConflict,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal("value", payload);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    /// <summary>Uses native IS NULL for an explicit null claim without replacing or defaulting existing data.</summary>
    [Theory]
    [MemberData(nameof(NullClaimCases))]
    public async Task AddEdgeAsync_PublicExistingExplicitNullClaim_ObeysActualNativeNullSemantics(
        string target,
        bool matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);

        if (matches)
        {
            await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Payload` = NULL", cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>? receipt = null;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => receipt = await writer.AddEdgeAsync(
            new EdgeInput<long>(1L, 2L),
            new OptionalValues(1),
            cancellationToken));

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            matches
                ? null
                : "value",
            payload);

        if (matches)
        {
            Assert.Null(failure);
            Assert.Equal(
                GraphAddOutcome.AlreadyPresent,
                Assert.IsType<GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>>(receipt)
                    .Outcome);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.DataConflict,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Null(receipt);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
