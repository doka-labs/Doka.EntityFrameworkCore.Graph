using System.Collections;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Doka.Graph.Providers.Tests;

/// <summary>Compares complete mutation paths through native storage and the public effect consumers.</summary>
public sealed class ProviderMutationComparisonTests
{
    private static readonly string[] s_expectedProviderMutationComparison1 = new[] { "first", "second" };
    private static readonly string[] s_expectedProviderMutationComparison2 = new[] { "edge", "edge" };
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderMutationComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets native finite-source cases for both explicitly selected V12 representations.</summary>
    public static TheoryData<string, int, bool> Inputs
    {
        get
        {
            var data = new TheoryData<string, int, bool>();

            foreach (var target in ProviderTarget.Selected())
            {
                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source, false);
                    data.Add(target.Alias, source, true);
                }
            }

            return data;
        }
    }

    /// <summary>Gets every finite input form with plain or explicitly mapped data.</summary>
    public static TheoryData<string, int, bool, bool> OrdinaryInputs
    {
        get
        {
            var data = new TheoryData<string, int, bool, bool>();

            foreach (var target in ProviderTarget.Selected())
            {
                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source, false, false);
                    data.Add(target.Alias, source, false, true);
                    data.Add(target.Alias, source, true, false);
                    data.Add(target.Alias, source, true, true);
                }
            }

            return data;
        }
    }

    /// <summary>Gets native targets and both complete initial-view representations.</summary>
    public static TheoryData<string, bool> Strategies
    {
        get
        {
            var data = new TheoryData<string, bool>();

            foreach (var target in ProviderTarget.Selected())
            {
                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

    /// <summary>Retains native comparison domains when generated outputs require correlation staging.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Inputs))]
    public async Task RequestedCorrelationsUseTheExactNativeInputDomain(
        string target,
        int source,
        bool databaseStaging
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

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(Options(databaseStaging))
            .Mutations();

        var query = host
            .Inputs
            .OrderByDescending(row => row.Id)
            .Select(row =>
                new CorrelatedEdgeInput<EdgeInput<long>, string>(
                    row.Correlation,
                    new EdgeInput<long>(
                        1L,
                        row.Id == 1
                            ? 2L
                            : 3L)));

        var rows = await query.ToListAsync(token);
        var operation = source switch
        {
            0 => writer.CreateCorrelatedEdges(rows),
            1 => writer.CreateCorrelatedEdges(Stream(rows, token)),
            _ => writer.CreateCorrelatedEdgesFrom(query),
        };

        var inputTables = -1L;
        List<GraphCreatedEdge<long, long, long, string>> created = [];

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, cancellation) =>
            {
                created = await references.ToListAsync(cancellation);
                inputTables = await InputTablesAsync(host, database.Target, cancellation);
            },
            token);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToDictionaryAsync(row => row.Id, token);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, created.Count);
        Assert.Equal(
            2,
            created
                .Select(row => row.Edge.Key)
                .Distinct()
                .Count());

        Assert.All(
            created,
            row => Assert.Equal(
                row.Correlation == "first"
                    ? 2L
                    : 3L,
                stored[row.Edge.Key].Target));

        Assert.True(inputTables > 0);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            "MUTATION_INPUT_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V12-output-fallback",
                    target,
                    source,
                    databaseStaging,
                    rows = receipt.Created,
                    inputTables,
                    includesCatalogProbe = true,
                }));
    }

    /// <summary>Consumes the real small-input direct path without requesting native correlation output.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(OrdinaryInputs))]
    public async Task OrdinaryExecuteUsesDirectCaptureOnlyForSmallFiniteSources(
        string target,
        int source,
        bool databaseStaging,
        bool typedData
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

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(Options(databaseStaging))
            .Mutations();

        GraphBulkMutation<GraphCreateBatchReceipt> operation;

        if (typedData)
        {
            var query = host
                .Inputs
                .OrderBy(row => row.Id)
                .Select(row =>
                    new GraphDataInput<EdgeInput<long>, ProviderEdgeData>(
                        new EdgeInput<long>(row.Source, row.Target),
                        GraphValue.Specified<ProviderEdgeData>(new ProviderEdgeData(row.Correlation))));

            var rows = await query.ToListAsync(token);
            var dataWriter = writer.WithData(ProviderGraph.EdgeData);
            operation = source switch
            {
                0 => dataWriter.CreateEdges(rows),
                1 => dataWriter.CreateEdges(Stream(rows, token)),
                _ => dataWriter.CreateEdgesFrom(query),
            };
        }
        else
        {
            var query = host
                .Inputs
                .OrderBy(row => row.Id)
                .Select(row => new EdgeInput<long>(row.Source, row.Target));

            var rows = await query.ToListAsync(token);
            operation = source switch
            {
                0 => writer.CreateEdges(rows),
                1 => writer.CreateEdges(Stream(rows, token)),
                _ => writer.CreateEdgesFrom(query),
            };
        }

        GraphCreateBatchReceipt? receipt = null;
        var inputTables = -1L;

        // Act
        await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, cancellation) =>
                {
                    receipt = await operation.ExecuteAsync(cancellation);
                },
                async (_, cancellation) =>
                {
                    inputTables = await InputTablesAsync(host, database.Target, cancellation);
                },
                token);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(token);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, row => Assert.Equal(6L, row.Target));
        Assert.Equal(
            typedData
                ? s_expectedProviderMutationComparison1
                : s_expectedProviderMutationComparison2,
            stored
                .Select(row => row.Label)
                .Order());

        Assert.Equal(databaseStaging || source == 2, inputTables > 0);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        _output.WriteLine(
            "MUTATION_INPUT_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V12",
                    target,
                    source,
                    databaseStaging,
                    typedData,
                    rows = receipt!.Created,
                    inputTables,
                    includesCatalogProbeAndOuterDirectGroup = true,
                }));
    }

    /// <summary>Never writes a complete prefix when the finite source fails at its final disposal.</summary>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task SourceDisposalFailurePrecedesEveryAuthoritativeEffect(
        string target,
        bool databaseStaging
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

        var expected = new InvalidOperationException("The finite source failed while releasing its final owner.");
        var source = new FailingDisposalSource(expected);
        var operation = ProviderSeed
            .Scope(host)
            .WithQueryOptions(Options(databaseStaging))
            .Mutations()
            .CreateEdges(source);

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(token));
        var stored = await host
            .Edges
            .AsNoTracking()
            .LongCountAsync(token);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(0, stored);
        Assert.Equal(1, source.Disposals);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Preserves the actual beginning through alternative paths, parallel originals and detachment.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Strategies))]
    public async Task ReconstructedOldFactsPreserveFilteredGroupNetDeltas(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            token,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 3),
            ProviderSeed.Edge(14, 3, 4),
            ProviderSeed.Edge(15, 4, 1),
            ProviderSeed.Edge(16, 1, 2));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        var selected = writer
            .ReachabilityDelta()
            .Targets(node => node.Key != 1L);

        List<long> added = [];
        List<long> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(selected)
            .ExecuteAsync(
                async (group, cancellation) =>
                {
                    await group
                        .Edge(12L)
                        .RemoveAsync(cancellation);

                    await group.AddNamedEdgeAsync(17L, new EdgeInput<long>(2, 5), cancellation);
                    await group
                        .Node(3L)
                        .DetachAsync(cancellation);
                },
                async (effects, cancellation) =>
                {
                    added = await effects.Reachability!
                        .Added
                        .Where(pair => pair.Source.Key == 1L)
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(cancellation);

                    removed = await effects
                        .Reachability
                        .Removed
                        .Where(pair => pair.Source.Key == 1L)
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(cancellation);
                },
                token);

        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(token);

        // Assert
        Assert.Equal(new long[] { 5 }, added.Order());
        Assert.Equal(new long[] { 3, 4 }, removed.Order());
        Assert.Equal(new long[] { 2, 5 }, reached.Order());
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            "MUTATION_DELTA_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V14",
                    target,
                    reconstruct,
                    initialNodes = 6,
                    initialOriginals = 6,
                    initialNonselfPairs = 12,
                    outputOrigin = 1,
                    added = added.Count,
                    removed = removed.Count,
                }));
    }

    private static GraphQueryOptions Options(
        bool databaseStaging
    ) => new()
    {
        Algorithms = new GraphAlgorithmOptions
        {
            MutationComparison = new GraphMutationComparisonOptions
            {
                InputCapture = databaseStaging
                    ? GraphInputCaptureStrategy.DatabaseStaging
                    : GraphInputCaptureStrategy.AdaptiveDirect,
            },
        },
    };

    /// <summary>Excludes reflexive pairs after an actual origin is removed in either delta representation.</summary>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task RemovingAnOriginDoesNotReportImplicitSelfPairs(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        List<GraphReachabilityChange<long, long>> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .ExecuteAsync(
                async (group, cancellation) =>
                {
                    await group
                        .Node(1L)
                        .DetachAsync(cancellation);
                },
                async (effects, cancellation) =>
                {
                    removed = await effects.Reachability!.Removed.ToListAsync(cancellation);
                },
                token);

        // Assert
        var lost = Assert.Single(removed);
        Assert.Equal(1L, lost.Source.Key);
        Assert.Equal(2L, lost.Target.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Captures old origin selection before a callback changes its Host-subquery membership.</summary>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task OldOriginSelectionDoesNotReexecuteAgainstChangedHostAttributes(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Source, 1L),
                token);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        var selection = writer
            .ReachabilityDelta()
            .Sources(node => host.Inputs.Any(row => row.Source == node.Key));

        List<long> added = [];
        List<long> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(selection)
            .ExecuteAsync(
                async (group, cancellation) =>
                {
                    await group.AddNamedEdgeAsync(12L, new EdgeInput<long>(1, 3), cancellation);
                    await host
                        .Inputs
                        .Where(row => row.Id == 1)
                        .ExecuteUpdateAsync(
                            update => update
                                .SetProperty(row => row.Source, 99L),
                            cancellation);
                },
                async (effects, cancellation) =>
                {
                    added = await effects.Reachability!
                        .Added
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(cancellation);

                    removed = await effects
                        .Reachability
                        .Removed
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(cancellation);
                },
                token);

        // Assert
        Assert.Empty(added);
        Assert.Equal(new long[] { 2 }, removed);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Compensates the mutation after old-fact reconstruction and a failing delta consumer.</summary>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task DeltaConsumerFailureRestoresOriginalsAndPreservesTheOuterHostPrefix(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Correlation, "outer-prefix"),
                token);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        var expected = new InvalidOperationException("Delta consumer failed after reading the exact old relation.");
        var observed = -1L;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .ExecuteAsync(
                async (group, cancellation) =>
                {
                    await group
                        .Edge(11L)
                        .RemoveAsync(cancellation);
                },
                async (effects, cancellation) =>
                {
                    observed = await effects.Reachability!.Removed.LongCountAsync(cancellation);

                    throw expected;
                },
                token));

        var stored = await host
            .Edges
            .AsNoTracking()
            .Select(row => row.Id)
            .ToListAsync(token);

        var prefix = await host
            .Inputs
            .Where(row => row.Id == 1)
            .Select(row => row.Correlation)
            .SingleAsync(token);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1L, observed);
        Assert.Equal(new long[] { 11 }, stored);
        Assert.Equal("outer-prefix", prefix);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(GraphFailures.Inspect(expected)!.CleanupFailures);
    }

    private static async Task<long> InputTablesAsync(
        DbContext host,
        ProviderTarget target,
        CancellationToken token
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = target.IsSqlite
            ? "SELECT COUNT(*) FROM sqlite_temp_master WHERE type = 'table' AND name LIKE 'dg_input_%'"
            : target.IsPostgres
                ? "SELECT COUNT(*) FROM pg_catalog.pg_class WHERE relnamespace = pg_my_temp_schema() "
                + "AND relname LIKE 'dg_input_%'"
                : "SELECT COUNT_BIG(*) FROM tempdb.sys.tables AS t WHERE t.name LIKE '#dg_input_%' "
                + "AND EXISTS (SELECT 1 FROM sys.dm_tran_locks AS l WHERE l.request_session_id = @@SPID "
                + "AND l.resource_database_id = DB_ID('tempdb') "
                + "AND l.resource_associated_entity_id = t.object_id)";

        var count = await command.ExecuteScalarAsync(token);

        return Convert.ToInt64(count, CultureInfo.InvariantCulture);
    }

    private static async IAsyncEnumerable<T> Stream<T>(
        IReadOnlyList<T> rows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        for (var index = 0; index < rows.Count; index++)
        {
            await Task.CompletedTask;

            cancellationToken.ThrowIfCancellationRequested();

            yield return rows[index];
        }
    }

    private sealed class FailingDisposalSource : IEnumerable<EdgeInput<long>>
    {
        private readonly Exception _failure;

        public FailingDisposalSource(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal int Disposals { get; private set; }
        public IEnumerator<EdgeInput<long>> GetEnumerator() => new Cursor(this, _failure);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Cursor : IEnumerator<EdgeInput<long>>
        {
            private readonly Exception _failure;
            private readonly FailingDisposalSource _owner;

            private int _position;

            public Cursor(
                FailingDisposalSource owner,
                Exception failure
            )
            {
                _owner = owner;
                _failure = failure;
            }

            public EdgeInput<long> Current => new(1L, 2L);
            object IEnumerator.Current => Current;
            public bool MoveNext() => ++_position <= 2;
            public void Reset() => throw new NotSupportedException();

            public void Dispose()
            {
                _owner.Disposals++;

                throw _failure;
            }
        }
    }
}
