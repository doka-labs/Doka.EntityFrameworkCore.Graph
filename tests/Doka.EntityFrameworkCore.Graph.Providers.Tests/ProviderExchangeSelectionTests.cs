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

    /// <summary>
    /// Gets named creation, generated creation and existing named replacement variants; SQL Server gets the generated
    /// creation only.
    /// </summary>
    public static TheoryData<string, int> Exchanges
    {
        get
        {
            var data = new TheoryData<string, int>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var variant = 0; variant < 3; variant++)
                {
                    // WHY: Variants 0 and 2 supply edge keys; the shared SQL Server edge key is IDENTITY, whose
                    // rejection ProviderSuppliedIdentityTests covers.
                    if (target.IsSqlServer
                        && variant != 1)
                    {
                        continue;
                    }

                    data.Add(target.Alias, variant);
                }
            }

            return data;
        }
    }

    /// <summary>Returns the actual replacement identity and preserves an independent parallel original.</summary>
    [Theory]
    [MemberData(nameof(Exchanges))]
    public async Task ReplaceWithNewAsync_TypedExchange_PreservesParallelOriginalsAndReportsActualReplacement(
        string target,
        int variant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var typed = writer.WithData(ProviderGraph.EdgeData);
        var previous =
            await typed.CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("old"), cancellationToken);

        var parallel = await typed.CreateEdgeAsync(
            new EdgeInput<long>(1, 2),
            new ProviderEdgeData("parallel"),
            cancellationToken);

        const long named = 301;
        var operation = writer
            .Edge(previous)
            .WithData(ProviderGraph.EdgeData);

        if (variant == 2)
        {
            await typed.AddNamedEdgeAsync(
                named,
                new EdgeInput<long>(2, 3),
                new ProviderEdgeData("new"),
                cancellationToken);
        }

        // Act
        var receipt = variant == 1
            ? await operation.ReplaceWithNewAsync(
                new EdgeInput<long>(2, 3),
                new ProviderEdgeData("new"),
                cancellationToken)
            : await operation.ReplaceWithNamedAsync(
                named,
                new EdgeInput<long>(2, 3),
                new ProviderEdgeData("new"),
                cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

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
                && row is { Source: 1, Target: 2, Label: "parallel" });

        Assert.Contains(
            stored,
            row => row.Id == receipt.Current.Key
                && row is { Source: 2, Target: 3, Label: "new" });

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
    [Theory(SkipTestWithoutData = true)]
    [MemberData(
        nameof(ProviderSuppliedIdentityTests.SuppliedKeyTargets),
        MemberType = typeof(ProviderSuppliedIdentityTests))]
    public async Task ReplaceWithNamedAsync_FailedTypedExchange_RestoresTheAddressedOriginalBeforeReturningConflict(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var typed = writer.WithData(ProviderGraph.EdgeData);
        var previous =
            await typed.CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("old"), cancellationToken);

        await typed.AddNamedEdgeAsync(
            301L,
            new EdgeInput<long>(2, 3),
            new ProviderEdgeData("existing"),
            cancellationToken);

        var before = await writer
            .Edge(previous)
            .ReadVersionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .Edge(previous)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceWithNamedAsync(
                301L,
                new EdgeInput<long>(2, 3),
                new ProviderEdgeData("conflicting"),
                cancellationToken));

        var after = await writer
            .Edge(previous)
            .ReadVersionAsync(cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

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
                && row is { Source: 1, Target: 2, Label: "old" });

        Assert.Contains(stored, row => row is { Id: 301, Source: 2, Target: 3, Label: "existing" });
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Combines native reference and Host-data predicates while deleting only selected logical originals.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveAsync_SelectedDeletion_CombinesNativeReferenceAndHostDataPredicates(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var typed = writer.WithData(ProviderGraph.EdgeData);
        var removed = await typed.CreateEdgeAsync(
            new EdgeInput<long>(1, 2),
            new ProviderEdgeData("remove"),
            cancellationToken);

        var retained = await typed.CreateEdgeAsync(
            new EdgeInput<long>(1, 2),
            new ProviderEdgeData("retain"),
            cancellationToken);

        var outsideReference = await typed.CreateEdgeAsync(
            new EdgeInput<long>(3, 4),
            new ProviderEdgeData("remove"),
            cancellationToken);

        var selection = writer
            .EdgesWhere(edge => edge.Source == 1)
            .WhereData<ProviderEdge>(edge => edge.Label == "remove");

        // Act
        var receipt = await selection.RemoveAsync(cancellationToken);
        var repeated = await selection.RemoveAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphRemoveBatchReceipt(1), receipt);
        Assert.Equal(new GraphRemoveBatchReceipt(0), repeated);
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, row => row.Id == retained.Key && row.Label == "retain");
        Assert.Contains(stored, row => row.Id == outsideReference.Key && row is { Source: 3, Label: "remove" });
        Assert.DoesNotContain(stored, row => row.Id == removed.Key);
        Assert.True(report.IsValid);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
