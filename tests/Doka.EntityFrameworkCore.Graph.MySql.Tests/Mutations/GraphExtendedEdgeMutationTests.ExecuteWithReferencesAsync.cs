namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
    /// <summary>Correlates returned identities with their input's stored payload rather than batch order.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteWithReferencesAsync_CorrelatedCreation_PublishesExactInputOutputsAndExpiresTheHandingScope(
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
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var input = Enumerable
            .Range(0, 4)
            .Select(index =>
                new CorrelatedEdgeInput<GraphDataInput<EdgeInput<long>, Values>, string>(
                    "input-" + index,
                    new GraphDataInput<EdgeInput<long>, Values>(
                        new EdgeInput<long>(1, 2),
                        GraphValue.Specified(new Values("input-" + index, index)))));

        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data)
            .CreateCorrelatedEdges(input);

        List<GraphCreatedEdge<long, long, long, string>>? owned = null;
        GraphEffectSet<GraphCreatedEdge<long, long, long, string>>? borrowed = null;
        var selected = 0L;
        using var observation = database.Probe.Observe();

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                borrowed = references;
                selected = await references
                    .Where(item => item.Correlation == "input-2")
                    .LongCountAsync(callbackCancellationToken);

                owned = await references.ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Id,
                row.Payload,
            })
            .ToDictionaryAsync(
                row => row.Id,
                row => row.Payload,
                cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(4, receipt.Created);
        Assert.Equal(1, selected);
        Assert.Contains(database.Probe.Commands, command => command.Sql.Contains("COUNT(", StringComparison.Ordinal));
        Assert.NotNull(owned);
        Assert.Equal(4, owned.Count);

        // WHY: Check each owned callback result against the stored original in callback order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var itemIndex = 0; itemIndex < owned.Count; itemIndex++)
        {
            var item = owned[itemIndex];
            Assert.Equal(item.Correlation, actual[item.Edge.Key]);
        }

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rolls back generated originals when the output callback fails after reading results.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteWithReferencesAsync_CorrelationCallbackFailure_RestoresTheCompleteAuthoritativePrefix(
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
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var inputs = Enumerable
            .Range(0, 3)
            .Select(index =>
                new CorrelatedEdgeInput<EdgeInput<long>, int>(index, new EdgeInput<long>(1, 2)));

        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .CreateCorrelatedEdges(inputs);

        var expected = new InvalidOperationException("Injected generated-output consumer failure.");
        var observed = 0L;

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteWithReferencesAsync(
            async (effects, callbackCancellationToken) =>
            {
                observed = await effects.LongCountAsync(callbackCancellationToken);

                throw expected;
            },
            cancellationToken));

        var actual = await host
            .Set<ExtendedEdge>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(3, observed);
        Assert.Equal(0, actual);
        Assert.NotNull(host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Retains same-column duplicates and constant typed data in exact SQL-projected correlation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteWithReferencesAsync_ProjectedTypedCorrelation_PreservesEveryNativeInputColumn(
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
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var source = host
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7 && row.Id > 1)
            .Select(row => new CorrelatedEdgeInput<GraphDataInput<EdgeInput<long>, Values>, long>(
                row.Id,
                new GraphDataInput<EdgeInput<long>, Values>(
                    new EdgeInput<long>(1, row.Id, null),
                    GraphValue.Specified(new Values("sql", row.Id)))));

        var operation = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data)
            .CreateCorrelatedEdgesFrom(source);

        List<GraphCreatedEdge<long, long, long, long>>? outputs = null;

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (effects, callbackCancellationToken) =>
            {
                outputs = await effects.ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Id,
                row.Payload,
                row.Amount,
            })
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        // Assert
        Assert.Equal(2, receipt.Created);
        Assert.NotNull(outputs);
        Assert.Equal(
            new long[] { 2, 3 },
            outputs
                .Select(row => row.Correlation)
                .Order());

        // WHY: Check every callback output against its corresponding stored edge in output order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var outputIndex = 0; outputIndex < outputs.Count; outputIndex++)
        {
            var output = outputs[outputIndex];
            Assert.Equal("sql", actual[output.Edge.Key].Payload);
            Assert.Equal(output.Correlation, actual[output.Edge.Key].Amount);
            Assert.Equal(output.Correlation, output.Edge.Target);
        }

        Assert.Empty(host.ChangeTracker.Entries());
    }
}
