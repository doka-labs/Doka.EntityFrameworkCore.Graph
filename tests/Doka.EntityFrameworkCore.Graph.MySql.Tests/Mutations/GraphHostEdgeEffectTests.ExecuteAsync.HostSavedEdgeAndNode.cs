namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostEdgeEffectTests
{
    /// <summary>Restores actual Host nodes and originals when the requested direct-result callback fails.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_HostSavedEdgeAndNode_RollBackAfterDirectResultCallbackFailure(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var expected = new InvalidOperationException("Injected Host direct-result callback failure.");
        var observed = 0L;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(4L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                host.Add(
                                    new NativeNode
                                    {
                                        GraphId = 7,
                                        Id = 4,
                                        Enabled = true,
                                    });

                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                host.Add(
                                    new NativeEdge
                                    {
                                        GraphId = 7,
                                        FromId = 4,
                                        ToId = 1,
                                        Enabled = true,
                                    });

                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                await host.SaveGraphHostChangesAsync(

                                    // WHY: The awaited Host save runs this save callback before the context is
                                    // disposed.
                                    // ReSharper disable once AccessToDisposedClosure
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) =>
                {
                    observed = await DirectEdges(effects)
                        .LongCountAsync(signalCancellationToken);

                    throw expected;
                },
                cancellationToken));

        var node = await host
            .Set<NativeNode>()
            .AnyAsync(row => row.Id == 4, cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, observed);
        Assert.False(node);
        Assert.Equal(0, edges);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(expected)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Compares actual native data when the Host converter collapses before and after model values.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_LossyHostDataConverter_DoesNotHideAnActualMappedNativeChange(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, adjacency);
                model
                    .Entity<NativeEdge>()
                    .Property(row => row.Payload)
                    .HasConversion(
                        new ValueConverter<string?, string?>(
                            value => value == null
                                ? null
                                : value.ToLowerInvariant(),
                            value => value == null
                                ? null
                                : value.ToLowerInvariant()))
                    .UseCollation("utf8mb4_bin");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Payload` = 'UPPER'", cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
        await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                host
                                    .Entry(row)
                                    .Property(edge => edge.Payload)
                                    .IsModified = true;

                                await host.SaveGraphHostChangesAsync(
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        Assert.Equal(
            GraphDirectEdgeChangeKind.DataChanged,
            Assert.Single(output)
                .Kind);

        Assert.Equal("upper", actual);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves raw integral Boolean data before a Host save normalizes its physical value.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_RawBooleanData_ChangeIsNotHiddenByHostModelNormalization(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency, mapEnabled: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Enabled` = 2", cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? changes = null;
        using var observation = database.Probe.Observe();

        // Act
        try
        {
            await graph
                .Mutations()
                .WithDirectChanges()
                .ExecuteAsync(
                    async (writer, signalCancellationToken) =>
                    {
                        await writer
                            .Node(1L)
                            .AddUsingHostAsync(
                                async saveCancellationToken =>
                                {
                                    var row = await host
                                        .Set<NativeEdge>()
                                        .SingleAsync(saveCancellationToken);

                                    host
                                        .Entry(row)
                                        .Property(edge => edge.Enabled)
                                        .IsModified = true;

                                    await host.SaveGraphHostChangesAsync(
                                        host.SaveChangesAsync,
                                        saveCancellationToken);
                                },
                                signalCancellationToken);
                    },
                    async (effects, signalCancellationToken) => changes = await DirectEdges(effects)
                        .ToListAsync(signalCancellationToken),
                    cancellationToken);
        }
        catch (GraphQueryException failure) when (failure.Message.Contains(
            "qualified native wire carrier",
            StringComparison.Ordinal))
        {
            foreach (var command in database.Probe.Commands.Where(command => command.Sql.Contains(
                "D0",
                StringComparison.Ordinal)))
            {
                _testOutput.WriteLine(command.Sql);
            }

            throw;
        }

        var actual = await host
            .Database
            .SqlQueryRaw<long>(
                "SELECT CAST(`Enabled` AS SIGNED) AS `Value` FROM `NativeEdges`")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(changes);
        Assert.Equal(
            GraphDirectEdgeChangeKind.DataChanged,
            Assert.Single(changes)
                .Kind);

        Assert.Equal(1, actual);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
