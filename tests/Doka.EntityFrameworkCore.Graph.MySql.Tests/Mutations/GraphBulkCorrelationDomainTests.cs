namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves the exact caller domain independently of input capture and Host property defaults.</summary>
public sealed class GraphBulkCorrelationDomainTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphBulkCorrelationDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the same two representations on every selected joint native engine.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var data = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

    /// <summary>
    /// Does not inherit case-insensitive connection comparison for binary staged correlation strings.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteWithReferencesAsync_StringCorrelation_KeepsTheReferenceBinaryComparison(
        string target,
        bool staged
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync("SET NAMES utf8mb4 COLLATE utf8mb4_unicode_ci", cancellationToken);
        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    InputCapture = staged
                        ? GraphInputCaptureStrategy.DatabaseStaging
                        : GraphInputCaptureStrategy.AdaptiveDirect,
                },
            },
        };

        var rows = new[]
        {
            new CorrelatedEdgeInput<EdgeInput<long>, string>("ALPHA", new EdgeInput<long>(1, 2)),
            new CorrelatedEdgeInput<EdgeInput<long>, string>("alpha", new EdgeInput<long>(1, 3)),
        };

        var operation = host
            .Graph<DomainGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
            .Mutations()
            .CreateCorrelatedEdges(rows);

        List<long> selected = [];

        // Act
        await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                selected = await references
                    .Where(row => row.Correlation == "alpha")
                    .Select(row => row.Edge.Target)
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Equal(new long[] { 3 }, selected);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Retains the declared native decimal scale through composed correlation arithmetic.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteWithReferencesAsync_DecimalCorrelation_PreservesExactCallerValuesAndNativeComposition(
        string target,
        bool staged
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    InputCapture = staged
                        ? GraphInputCaptureStrategy.DatabaseStaging
                        : GraphInputCaptureStrategy.AdaptiveDirect,
                },
            },
        };

        var rows = new[]
        {
            new CorrelatedEdgeInput<EdgeInput<long>, decimal>(1.123456789m, new EdgeInput<long>(1, 2)),
        };

        var operation = host
            .Graph<DomainGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
            .Mutations()
            .CreateCorrelatedEdges(rows);

        List<decimal> selected = [];
        List<decimal> original = [];
        var mapping = GraphMutationCorrelationMapping.Resolve(host, typeof(decimal));
        await using var oracle = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        oracle.Transaction = transaction.GetDbTransaction();
        oracle.CommandText = $$"""SELECT CAST(1.123456789 AS {{mapping.StoreType}}) / 3.0""";
        var expected = Convert.ToDecimal(
            await oracle.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);

        // Act
        await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                original = await references
                    .Select(row => row.Correlation)
                    .ToListAsync(callbackCancellationToken);

                selected = await references
                    .Select(row => row.Correlation / 3m)
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Equal(1.123456789m, Assert.Single(original));
        Assert.Equal(expected, Assert.Single(selected));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Preserves the whole CLR decimal domain instead of the Host default precision.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteWithReferencesAsync_DecimalCorrelation_RoundtripsExtremesAndMixedScales(
        string target,
        bool staged
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    InputCapture = staged
                        ? GraphInputCaptureStrategy.DatabaseStaging
                        : GraphInputCaptureStrategy.AdaptiveDirect,
                },
            },
        };

        const decimal tiny = 0.0000000000000000000000000001m;
        decimal[] values =
        [
            decimal.MinValue, decimal.MaxValue, tiny, 0m, 123.456789m,
            0.1234567890123456789012345678m,
        ];

        var rows = values.Select(value => new CorrelatedEdgeInput<EdgeInput<long>, decimal>(
            value,
            new EdgeInput<long>(1, 2)));

        var operation = host
            .Graph<DomainGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
            .Mutations()
            .CreateCorrelatedEdges(rows);

        List<decimal> captured = [];
        var selected = 0L;

        // Act
        await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                captured = await references
                    .Select(row => row.Correlation)
                    .ToListAsync(callbackCancellationToken);

                selected = await references
                    .Where(row => row.Correlation == tiny)
                    .LongCountAsync(callbackCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Equal(values.Order(), captured.Order());
        Assert.Equal(1L, selected);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<DomainEdge>()
            .ToTable("CorrelationDomainEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model.HasGraph<DomainGraph>(graph =>
        {
            graph
                .HasIdentity("native.correlation-domain")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<DomainEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });
    }

    /// <summary>Declares an independent generated-original graph for native correlation-domain qualification.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainGraph : GraphAccess<long, long, long>;

    /// <summary>Represents one native independently generated original.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainEdge
    {
        /// <summary>Gets or sets the actual generated physical and logical key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph-instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source key.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the target key.</summary>
        public long Target { get; set; }
    }
}
