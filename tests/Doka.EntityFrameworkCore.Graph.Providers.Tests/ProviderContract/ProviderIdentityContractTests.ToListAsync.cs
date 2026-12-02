namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderIdentityContractTests
{
    /// <summary>Forces native continuation beyond 128 incidences for Guid, binary and text locators.</summary>
    [Theory]
    [MemberData(nameof(LocatorTargets))]
    public async Task ToListAsync_NativeLocatorContinuation_PreservesEveryIncidentOriginal(
        string target,
        string locator
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var probe = new IdentitySeekProbe();
        await using var host = CreateSeekContext(database, locator, probe);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await SeedSeekAsync(host, cancellationToken);
        var graph = host
            .Graph<SeekIdentityGraph>()
            .InGraph(1L);

        probe.Reset();

        // Act
        var reached = await graph
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var originals = await graph
            .OutgoingOrientedEdgesOf(1)
            .ToListAsync(cancellationToken);

        // WHY: Set relations use their own SQL producer. A complete pair proof to an existing
        // isolated node must exhaust the 160-incidence cursor, including its native continuation.
        var exhausted = await graph
            .PathsBetween(1, 162)
            .FindAsync(cancellationToken);

        var seekCommands = probe.SeekCommands;

        // Assert
        Assert.Equal(
            Enumerable
                .Range(2, 160)
                .Select(value => (long)value),
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            Enumerable
                .Range(1, 160)
                .Select(value => (long)value),
            originals
                .Select(step => step.Edge.Key)
                .Order());

        Assert.Equal(GraphPathOutcome.NoRoute, exhausted.Outcome);
        Assert.True(seekCommands > 0, "The test must execute a native dg_seek_ continuation predicate.");
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Compares graph aliases with an independent SQL oracle under explicit native collations.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_NativeAliasAndWorkspaceEquality_MatchTheIndependentSqlOracle(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<CollatedIdentityContext>(options => new CollatedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var fold = database.Target.IsSqlite;
        host.AddRange(
            new CollatedIdentityNode { Id = "Alpha" },
            new CollatedIdentityNode { Id = "Beta" },
            new CollatedIdentityNode { Id = "Gamma" });

        // WHY: EF's tracked string key comparison does not establish dependencies for differently
        // cased aliases. Persist native principals before their NOCASE-dependent edge rows.
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        host.AddRange(
            new CollatedIdentityEdge
            {
                Id = 1,
                From = fold
                    ? "ALPHA"
                    : "Alpha",
                To = fold
                    ? "BETA"
                    : "Beta",
            },
            new CollatedIdentityEdge
            {
                Id = 2,
                From = fold
                    ? "beta"
                    : "Beta",
                To = fold
                    ? "GAMMA"
                    : "Gamma",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var origin = fold
            ? "alpha"
            : "Alpha";

        var expected = await AliasOracleAsync(host, origin, cancellationToken);
        var graph = host
            .Graph<CollatedIdentityGraph>()
            .InGraph(1L);

        // Act
        var reached = await graph
            .ReachableFrom(origin)
            .ToListAsync(cancellationToken);

        var aliasCount = await NativeAliasCountAsync(host, "alpha", cancellationToken);
        var missingAlias = fold
            ? null
            : await Record.ExceptionAsync(() => graph
                .ReachableFrom("alpha")
                .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(s_expectedProviderIdentityContract1, expected.Order(StringComparer.Ordinal));
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            reached
                .Select(node => node.Key)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            fold
                ? 1L
                : 0L,
            aliasCount);

        if (!fold)
        {
            Assert.Equal(
                GraphReferenceRole.Node,
                Assert.IsType<GraphReferenceException>(missingAlias)
                    .Role);
        }

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rejects an installed workspace coordinate with a conflicting actual native collation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_ChangedInstalledWorkspaceCollation_IsRejectedBeforeQueryResults(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<CollatedIdentityContext>(options => new CollatedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(
            new CollatedIdentityNode { Id = "Alpha" },
            new CollatedIdentityNode { Id = "Beta" },
            new CollatedIdentityEdge
            {
                Id = 1,
                From = "Alpha",
                To = "Beta",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await RecreateWorkspaceWithDifferentCollationAsync(host, database.Target, cancellationToken);
        var graph = host
            .Graph<CollatedIdentityGraph>()
            .InGraph(1L);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .ReachableFrom("Alpha")
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rejects nontranslatable caller predicates without invoking their bodies or returning results.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_CallerPredicateWithoutSqlTranslation_NeverFallsBackToLocalExecution(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<CollatedIdentityContext>(options => new CollatedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(
            new CollatedIdentityNode { Id = "Alpha" },
            new CollatedIdentityNode { Id = "Beta" },
            new CollatedIdentityEdge
            {
                Id = 1,
                From = "Alpha",
                To = "Beta",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var probe = new CallerPredicateProbe();
        var graph = host
            .Graph<CollatedIdentityGraph>()
            .InGraph(1L);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .WhereTraversalNodes(node => probe.Accepts(node.Key))
            .ReachableFrom("Alpha")
            .ToListAsync(cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure, exactMatch: false);
        Assert.Equal(0, probe.Calls);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
