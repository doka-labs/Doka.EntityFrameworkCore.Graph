namespace Doka.Graph.Providers.Tests;

/// <summary>Checks atomic exchange and frozen deletion selection through public native mutation APIs.</summary>
public sealed class ProviderExchangeSelectionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderExchangeSelectionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets named creation, generated creation and existing named replacement variants.</summary>
    public static TheoryData<string, int> Exchanges
    {
        get
        {
            var data = new TheoryData<string, int>();

            foreach (var target in ProviderTarget.Selected())
            {
                for (var variant = 0; variant < 3; variant++)
                {
                    data.Add(target.Alias, variant);
                }
            }

            return data;
        }
    }

    /// <summary>Returns the actual replacement identity and preserves an independent parallel original.</summary>
    [Theory]
    [MemberData(nameof(Exchanges))]
    public async Task TypedExchangePreservesParallelOriginalsAndReportsActualReplacement(
        string target,
        int variant
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = ProviderSeed.Writer(host);
        var typed = writer.WithData(ProviderGraph.EdgeData);
        var previous = await typed.CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("old"), token);
        var parallel = await typed.CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("parallel"), token);
        const long named = 301;
        var operation = writer
            .Edge(previous)
            .WithData(ProviderGraph.EdgeData);

        if (variant == 2)
        {
            await typed.AddNamedEdgeAsync(named, new EdgeInput<long>(2, 3), new ProviderEdgeData("new"), token);
        }

        // Act
        var receipt = variant == 1
            ? await operation.ReplaceWithNewAsync(new EdgeInput<long>(2, 3), new ProviderEdgeData("new"), token)
            : await operation.ReplaceWithNamedAsync(
                named,
                new EdgeInput<long>(2, 3),
                new ProviderEdgeData("new"),
                token);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(
            variant == 2
                ? GraphAddOutcome.AlreadyPresent
                : GraphAddOutcome.Added,
            receipt.ReplacementOutcome);

        Assert.Equal(previous.Key, receipt.Previous.Key);
        Assert.NotEqual(previous.Key, receipt.Current.Key);
        Assert.Equal(2L, receipt.Current.Source);
        Assert.Equal(3L, receipt.Current.Target);
        Assert.Equal(2, stored.Count);
        Assert.Contains(
            stored,
            row => row.Id == parallel.Key
                && row.Source == 1
                && row.Target == 2
                && row.Label == "parallel");

        Assert.Contains(
            stored,
            row => row.Id == receipt.Current.Key
                && row.Source == 2
                && row.Target == 3
                && row.Label == "new");

        Assert.DoesNotContain(stored, row => row.Id == previous.Key);
        Assert.True(report.IsValid);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);

        if (variant != 1)
        {
            Assert.Equal(named, receipt.Current.Key);
        }
    }

    /// <summary>A conflicting replacement claim preserves both existing originals and their prior version.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task FailedTypedExchangeRestoresTheAddressedOriginalBeforeReturningConflict(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = ProviderSeed.Writer(host);
        var typed = writer.WithData(ProviderGraph.EdgeData);
        var previous = await typed.CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("old"), token);
        await typed.AddNamedEdgeAsync(301L, new EdgeInput<long>(2, 3), new ProviderEdgeData("existing"), token);
        var before = await writer
            .Edge(previous)
            .ReadVersionAsync(token);

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .Edge(previous)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceWithNamedAsync(301L, new EdgeInput<long>(2, 3), new ProviderEdgeData("conflicting"), token));

        var after = await writer
            .Edge(previous)
            .ReadVersionAsync(token);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.DataConflict,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(before.Export(), after.Export());
        Assert.Equal(2, stored.Count);
        Assert.Contains(
            stored,
            row => row.Id == previous.Key
                && row.Source == 1
                && row.Target == 2
                && row.Label == "old");

        Assert.Contains(stored, row => row.Id == 301 && row.Source == 2 && row.Target == 3 && row.Label == "existing");
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Combines native reference and Host-data predicates while deleting only selected logical originals.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SelectedDeletionCombinesNativeReferenceAndHostDataPredicates(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = ProviderSeed.Writer(host);
        var typed = writer.WithData(ProviderGraph.EdgeData);
        var removed = await typed.CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("remove"), token);
        var retained = await typed.CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("retain"), token);
        var outsideReference = await typed.CreateEdgeAsync(
            new EdgeInput<long>(3, 4),
            new ProviderEdgeData("remove"),
            token);

        var selection = writer
            .EdgesWhere(edge => edge.Source == 1)
            .WhereData<ProviderEdge>(edge => edge.Label == "remove");

        // Act
        var receipt = await selection.RemoveAsync(token);
        var repeated = await selection.RemoveAsync(token);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

        // Assert
        Assert.Equal(new GraphRemoveBatchReceipt(1), receipt);
        Assert.Equal(new GraphRemoveBatchReceipt(0), repeated);
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, row => row.Id == retained.Key && row.Label == "retain");
        Assert.Contains(stored, row => row.Id == outsideReference.Key && row.Source == 3 && row.Label == "remove");
        Assert.DoesNotContain(stored, row => row.Id == removed.Key);
        Assert.True(report.IsValid);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
