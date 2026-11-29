namespace Doka.Graph.Consumer.Tests;

/// <summary>Exercises persisted public mutation contracts from an assembly without friend access.</summary>
public sealed class PublicMutationContractTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicMutationContractTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each configured native target and independently reported source contract.</summary>
    public static TheoryData<string, int> Sources
    {
        get
        {
            var result = new TheoryData<string, int>();

            var targets = MariaDbTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var kind = 0; kind < 3; kind++)
                {
                    result.Add(target.Alias, kind);
                }
            }

            return result;
        }
    }

    /// <summary>Gets the configured real native server targets.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            var targets = MariaDbTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Reports named idempotence with typed data across all actual input contracts.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_TypedNamedBulk_PreservesParallelIdentityAndReportsActualNoops(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host)
            .WithData(PublicContractContext.EdgeData);

        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row =>
                new GraphDataInput<NamedEdgeInput<long, Guid>, ContractData>(
                    new NamedEdgeInput<long, Guid>(row.Key, new EdgeInput<long>(row.Source, row.Target)),
                    GraphValue.Specified(new ContractData(row.Label, row.Weight))));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.AddNamedEdges(rows),
            1 => writer.AddNamedEdges(Stream(rows, cancellationToken)),
            _ => writer.AddNamedEdgesFrom(query),
        };

        // Act
        var added = await operation.ExecuteAsync(cancellationToken);
        var repeated = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Weight)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(2, 0), added);
        Assert.Equal(new GraphAddBatchReceipt(0, 2), repeated);
        Assert.Equal(
            rows
                .Select(row => row.Input.Key)
                .Order(),
            stored
                .Select(row => row.Key)
                .Order());

        Assert.Equal(["first", "second"], stored.Select(row => row.Label));
        Assert.All(
            stored,
            row =>
            {
                Assert.Equal(1L, row.Source);
                Assert.Equal(2L, row.Target);
            });

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Reports plain named bulk counts for every source without requiring creation data.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_NamedBulkWithoutData_KeepsDestinationDefaults(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row =>
                new NamedEdgeInput<long, Guid>(row.Key, new EdgeInput<long>(row.Source, row.Target)));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.AddNamedEdges(rows),
            1 => writer.AddNamedEdges(Stream(rows, cancellationToken)),
            _ => writer.AddNamedEdgesFrom(query),
        };

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(2, 0), receipt);
        Assert.Equal(2, stored.Count);
        Assert.All(
            stored,
            row =>
            {
                Assert.Equal("default", row.Label);
                Assert.Equal(0, row.Weight);
            });
    }

    /// <summary>Creates distinct generated originals for repeated endpoint pairs under all input variants.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_GeneratedBulkWithoutData_CreatesIndependentOriginals(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new EdgeInput<long>(row.Source, row.Target));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateEdges(rows),
            1 => writer.CreateEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateEdgesFrom(query),
        };

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(
            2,
            stored
                .Select(row => row.Key)
                .Distinct()
                .Count());

        Assert.All(
            stored,
            row =>
            {
                Assert.NotEqual(Guid.Empty, row.Key);
                Assert.Equal("default", row.Label);
            });
    }

    /// <summary>Creates typed generated originals without opting into returned correlation relations.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_TypedGeneratedBulk_PreservesExplicitValues(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host)
            .WithData(PublicContractContext.EdgeData);

        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row =>
                new GraphDataInput<EdgeInput<long>, ContractData>(
                    new EdgeInput<long>(row.Source, row.Target),
                    GraphValue.Specified(new ContractData(row.Label, row.Weight))));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateEdges(rows),
            1 => writer.CreateEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateEdgesFrom(query),
        };

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Weight)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(["first", "second"], stored.Select(row => row.Label));
        Assert.Equal([11, 22], stored.Select(row => row.Weight));
        Assert.Equal(
            2,
            stored
                .Select(row => row.Key)
                .Distinct()
                .Count());
    }

    /// <summary>Retains exact input correlation with native generated identities and bounded result lifetime.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteWithReferencesAsync_TypedCorrelatedCreation_ProjectsActualReturnedReferences(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host)
            .WithData(PublicContractContext.EdgeData);

        var query = host
            .Inputs
            .OrderByDescending(row => row.Id)
            .Select(row =>
                new CorrelatedEdgeInput<GraphDataInput<EdgeInput<long>, ContractData>, string>(
                    row.Correlation,
                    new GraphDataInput<EdgeInput<long>, ContractData>(
                        new EdgeInput<long>(row.Source, row.Target),
                        GraphValue.Specified(new ContractData(row.Label, row.Weight)))));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateCorrelatedEdges(rows),
            1 => writer.CreateCorrelatedEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateCorrelatedEdgesFrom(query),
        };

        GraphEffectSet<GraphCreatedEdge<long, long, Guid, string>>? borrowed = null;
        List<CreatedProjection> owned = [];
        long selectedCount = -1;

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                borrowed = references;
                selectedCount = await references
                    .Where(row => row.Correlation == "input-first")
                    .LongCountAsync(callbackCancellationToken);

                owned = await references
                    .Select(row => new CreatedProjection(row.Correlation, row.Edge.Key))
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(1L, selectedCount);
        Assert.Equal(2, owned.Count);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.All(
            owned,
            created => Assert.Equal(
                created.Correlation == "input-first"
                    ? "first"
                    : "second",
                stored.Single(edge => edge.Key == created.Key)
                    .Label));

        Assert.Equal(
            2,
            owned
                .Select(row => row.Key)
                .Distinct()
                .Count());

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Plain correlated sources publish exact generated identities without a mapped data role.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteWithReferencesAsync_CorrelatedCreationWithoutData_KeepsExactInputAssociation(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderByDescending(row => row.Id)
            .Select(row =>
                new CorrelatedEdgeInput<EdgeInput<long>, string>(
                    row.Correlation,
                    new EdgeInput<long>(
                        row.Source,
                        row.Id == 1
                            ? 2
                            : 3)));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateCorrelatedEdges(rows),
            1 => writer.CreateCorrelatedEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateCorrelatedEdgesFrom(query),
        };

        List<CreatedProjection> owned = [];

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                owned = await references
                    .Select(row => new CreatedProjection(row.Correlation, row.Edge.Key))
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, owned.Count);
        Assert.All(
            owned,
            created => Assert.Equal(
                created.Correlation == "input-first"
                    ? 2L
                    : 3L,
                stored.Single(edge => edge.Key == created.Key)
                    .Target));
    }

    /// <summary>A typed selected-field update preserves data not selected by the caller.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task UpdateAsync_Typed_UpdateChangesOnlySelectedDataAndPreservesIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var reference = await Writer(host)
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("preserved", 11), cancellationToken);

        GraphDataMutation<ContractData> data = Writer(host)
            .Edge(reference)
            .WithData(PublicContractContext.EdgeData);

        // Act
        var receipt = await data.UpdateAsync(changes => changes.Set(value => value.Weight, 0), cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(reference.Key, stored.Key);
        Assert.Equal("preserved", stored.Label);
        Assert.Equal(0, stored.Weight);
        Assert.Equal(1L, stored.Source);
        Assert.Equal(2L, stored.Target);
    }

    /// <summary>Typed replacement preserves structure and reports a repeated replacement as unchanged.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReplaceAsync_Typed_ReplaceReportsRealChangeThenUnchanged(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var reference = await Writer(host)
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("before", 11), cancellationToken);

        var data = Writer(host)
            .Edge(reference)
            .WithData(PublicContractContext.EdgeData);

        // Act
        var changed = await data.ReplaceAsync(new ContractData("after", 0), cancellationToken);
        var repeated = await data.ReplaceAsync(new ContractData("after", 0), cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, repeated.Outcome);
        Assert.Equal(reference.Key, stored.Key);
        Assert.Equal("after", stored.Label);
        Assert.Equal(0, stored.Weight);
    }

    /// <summary>Typed structural exchange reports actual replacement identities and supplied creation data.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ReplaceWithNewAsync_TypedExchange_ReplacesTheAddressedOriginalOnly(
        string target,
        int variant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var previous = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("old", 11), cancellationToken);

        var parallel = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("parallel", 22), cancellationToken);

        var named = Guid.NewGuid();
        var data = writer
            .Edge(previous)
            .WithData(PublicContractContext.EdgeData);

        if (variant == 2)
        {
            await writer
                .WithData(PublicContractContext.EdgeData)
                .AddNamedEdgeAsync(
                    named,
                    new EdgeInput<long>(2, 3),
                    new ContractData("new", 0),
                    cancellationToken);
        }

        // Act
        var receipt = variant == 1
            ? await data.ReplaceWithNewAsync(new EdgeInput<long>(2, 3), new ContractData("new", 0), cancellationToken)
            : await data.ReplaceWithNamedAsync(
                named,
                new EdgeInput<long>(2, 3),
                new ContractData("new", 0),
                cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(
            variant == 2
                ? GraphAddOutcome.AlreadyPresent
                : GraphAddOutcome.Added,
            receipt.ReplacementOutcome);

        Assert.Equal(previous.Key, receipt.Previous.Key);
        Assert.NotEqual(previous.Key, receipt.Current.Key);
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, row => row.Key == parallel.Key && row.Label == "parallel");
        Assert.Contains(
            stored,
            row => row.Key == receipt.Current.Key
                && row is { Source: 2, Target: 3, Label: "new", Weight: 0 });

        Assert.DoesNotContain(stored, row => row.Key == previous.Key);

        if (variant != 1)
        {
            Assert.Equal(named, receipt.Current.Key);
        }
    }

    /// <summary>A failure after a successful child removes every provisional group write.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_AtomicGroupFailure_RestoresEdgesAndRemainsInsideHostTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var key = Guid.NewGuid();
        await writer.AddNamedEdgeAsync(key, new EdgeInput<long>(1, 2), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, callbackCancellationToken) =>
            {
                await group
                    .WithData(PublicContractContext.EdgeData)
                    .CreateEdgeAsync(
                        new EdgeInput<long>(2, 3),
                        new ContractData("provisional", 77),
                        callbackCancellationToken);

                await group.AddNamedEdgeAsync(key, new EdgeInput<long>(3, 1), callbackCancellationToken);
            },
            cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(
            key,
            Assert.Single(stored)
                .Key);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>A completed group publishes native direct effects but leaves commit ownership with its Host.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_AtomicSuccessEffects_AreOwnedCopiesAndHostRollbackRemovesAllWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        List<Guid> owned = [];
        long count = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group.AddNamedEdgeAsync(first, new EdgeInput<long>(1, 2), callbackCancellationToken);
                    await group.AddNamedEdgeAsync(second, new EdgeInput<long>(2, 3), callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    count = await effects.DirectEdges!
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .LongCountAsync(callbackCancellationToken);

                    owned = await effects.DirectEdges!
                        .Select(change => change.Edge.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        await using var observer =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        var stored = await observer
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(2L, count);
        Assert.Equal(new[] { first, second }.Order(), owned.Order());
        Assert.Equal(0, stored);
    }

    /// <summary>An invalid final input rolls back every provisional creation from the same finite source.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_BulkInvalidFinalInput_RestoresTheCompleteAttempt(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await host
            .Inputs
            .Where(row => row.Id == 2)
            .ExecuteUpdateAsync(
                changes => changes.SetProperty(row => row.Target, 999L),
                cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new EdgeInput<long>(row.Source, row.Target));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateEdges(rows),
            1 => writer.CreateEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateEdgesFrom(query),
        };

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var nodes = await host
            .Nodes
            .AsNoTracking()
            .Select(node => node.Id)
            .ToListAsync(cancellationToken);

        // Assert
        var missing = Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(GraphReferenceRole.Node, missing.Role);
        Assert.Equal(GraphErrorCode.RequiredReferenceMissing, missing.Code);
        Assert.Equal(999L, rows[^1].Target);
        Assert.DoesNotContain(rows[^1].Target, nodes);
        Assert.Contains(rows[0].Target, nodes);
        Assert.All(rows, row => Assert.Contains(row.Source, nodes));
        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Freezes native selections and deletes logical identities rather than physical orientations.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RemoveAsync_SelectedDeletion_CombinesReferenceAndHostDataPredicates(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(
                new EdgeInput<long>(1, 2),
                new ContractData("remove", 11),
                cancellationToken);

        var retained = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(
                new EdgeInput<long>(1, 2),
                new ContractData("retain", 22),
                cancellationToken);

        var selection = writer
            .EdgesWhere(edge => edge.Source == 1)
            .WhereData<ContractEdge>(edge => edge.Weight < 20);

        // Act
        var receipt = await selection.RemoveAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, receipt.Removed);
        Assert.Equal(
            retained.Key,
            Assert.Single(stored)
                .Key);
    }

    /// <summary>A proof imports for its own role only; edited bytes and another role report the proof code.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ImportEdgeVersion_PublicVersion_RejectsEditedAndForeignRoleProofs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var reference = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("before", 11), cancellationToken);

        var exported = (await writer
                .Edge(reference)
                .WithData(PublicContractContext.EdgeData)
                .ReadVersionAsync(cancellationToken))
            .Export();

        // Act
        var imported = Record.Exception(() => writer.ImportEdgeVersion(exported));
        var edited = Record.Exception(() => writer.ImportEdgeVersion(exported.AsMemory(0, exported.Length - 1)));
        var foreignRole = Record.Exception(() => writer.ImportNodeVersion(exported));

        // Assert
        Assert.Null(imported);
        Assert.Equal(
            GraphErrorCode.InvalidVersionProof,
            Assert.IsType<GraphException>(edited)
                .Code);

        Assert.Equal(
            GraphErrorCode.InvalidVersionProof,
            Assert.IsType<GraphException>(foreignRole)
                .Code);
    }

    /// <summary>Rejects stale transported public versions before a data no-op and preserves stored values.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReplaceAsync_PublicVersion_RoundtripRejectsStaleDataNoop(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var reference = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("before", 11), cancellationToken);

        var data = writer
            .Edge(reference)
            .WithData(PublicContractContext.EdgeData);

        var exported = (await data.ReadVersionAsync(cancellationToken)).Export();
        var imported = writer.ImportEdgeVersion(exported);
        await data
            .IfVersion(imported)
            .UpdateAsync(changes => changes.Set(value => value.Weight, 22), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => data
            .IfVersion(imported)
            .ReplaceAsync(new ContractData("before", 22), cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var current = await data.ReadVersionAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(22, stored.Weight);
        Assert.NotEqual(exported, current.Export());
    }

    /// <summary>Graph-owned participation can be ensured, versioned and withdrawn through public methods.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task EnsureAsync_PublicNodeLifecycle_PreservesNoopAndAdvancesIncarnation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var node = writer.Node(9L);

        // Act
        var added = await node.EnsureAsync(cancellationToken);
        var version = await node.ReadVersionAsync(cancellationToken);
        var imported = writer.ImportNodeVersion(version.Export());
        var repeated = await node
            .IfVersion(imported)
            .EnsureAsync(cancellationToken);

        var removed = await node
            .IfVersion(imported)
            .RemoveAsync(cancellationToken);

        await node.EnsureAsync(cancellationToken);
        var recreated = await node.ReadVersionAsync(cancellationToken);
        var failure = await Record.ExceptionAsync(() => node
            .IfVersion(imported)
            .RemoveAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, repeated.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.NotEqual(version.Export(), recreated.Export());
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(4, await host.Nodes.CountAsync(cancellationToken));
    }

    /// <summary>
    /// Restrict rejects incident originals while explicit detach removes only the addressed participation.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RemoveAsync_PublicNodeRestrictAnd_DetachPreserveUnrelatedNodesAndOriginals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), cancellationToken);
        var retained = await writer.CreateEdgeAsync(new EdgeInput<long>(2, 3), cancellationToken);

        // Act
        var restricted = await Record.ExceptionAsync(() => writer
            .Node(1L)
            .RemoveAsync(cancellationToken));

        var detached = await writer
            .Node(1L)
            .DetachAsync(cancellationToken);

        var nodes = await host
            .Nodes
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var edges = await host
            .Edges
            .AsNoTracking()
            .Select(row => row.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.NodeHasEdges,
            Assert.IsType<GraphMutationRejectedException>(restricted)
                .Reason);

        Assert.Equal(GraphRemoveOutcome.Removed, detached.Outcome);
        Assert.Equal([2L, 3L], nodes);
        Assert.Equal(retained.Key, Assert.Single(edges));
    }

    /// <summary>
    /// Instance relationship clearing retains nodes and remains version-conditional through public tokens.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ClearEdgesAsync_PublicInstance_ClearPreservesNodesAndInvalidatesOldInstanceVersion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), cancellationToken);
        await writer.CreateEdgeAsync(new EdgeInput<long>(2, 3), cancellationToken);
        var instance = writer.Instance;
        var version = await instance.ReadVersionAsync(cancellationToken);
        var imported = writer.ImportInstanceVersion(version.Export());

        // Act
        var cleared = await instance
            .IfVersion(imported)
            .ClearEdgesAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => instance
            .IfVersion(imported)
            .ClearEdgesAsync(cancellationToken));

        var edges = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var nodes = await host
            .Nodes
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, cleared.Removed);
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(0, edges);
        Assert.Equal(3, nodes);
    }

    /// <summary>Inspection does not enumerate input and a failing enumerator is consumed once and disposed.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InspectSupport_FiniteSourceFailure_PreservesOriginalExceptionAndDisposesOnce(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var expected = new InvalidOperationException("consumer-source-failure");
        var enumerations = 0;
        var disposals = 0;

        IEnumerable<EdgeInput<long>> Input()
        {
            enumerations++;

            try
            {
                yield return new EdgeInput<long>(1, 2);

                throw expected;
            }
            finally
            {
                disposals++;
            }
        }

        var operation = Writer(host)
            .CreateEdges(Input());

        // Act
        operation.InspectSupport();
        var before = enumerations;
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, before);
        Assert.Same(expected, failure);
        Assert.Equal(1, enumerations);
        Assert.Equal(1, disposals);
        Assert.Equal(0, stored);
    }

    private static GraphMutationWriter<long, long, Guid> Writer(
        PublicContractContext host
    ) => host
        .Graph<PublicContractGraph>()
        .InGraph(7L)
        .Structural()
        .Mutations();

    private static async Task SeedAsync(
        PublicContractContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await host
            .Graph<PublicContractGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Nodes.AddRange(new ContractNode { Id = 1 }, new ContractNode { Id = 2 }, new ContractNode { Id = 3 });
        host.Inputs.AddRange(
            new ContractInput
            {
                Id = 1,
                Key = Guid.NewGuid(),
                Source = 1,
                Target = 2,
                Label = "first",
                Weight = 11,
                Correlation = "input-first",
            },
            new ContractInput
            {
                Id = 2,
                Key = Guid.NewGuid(),
                Source = 1,
                Target = 2,
                Label = "second",
                Weight = 22,
                Correlation = "input-second",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await host
            .Graph<PublicContractGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async IAsyncEnumerable<T> Stream<T>(
        IEnumerable<T> rows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return row;
        }

        await Task.CompletedTask;
    }

    private sealed record CreatedProjection(
        string Correlation,
        Guid Key
    );
}
