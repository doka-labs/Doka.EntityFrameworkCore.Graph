namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphRelationalQueryExecutorTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public async Task ContainsNodeAsync_Membership_ClosesOnlyTheStructuralSource(
        bool exists,
        bool admitted,
        bool expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var request = Request(context, GraphStructuralOperation.ContainsNode);
        var source = new ProbeSource
        {
            Exists = exists,
            Admitted = admitted,
        };

        var executor = new ProbeExecutor(source);

        // Act
        var result = await executor.ContainsNodeAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, result);
        Assert.Equal(1, executor.StructuralSources);
        Assert.Equal(0, executor.FeatureSources);
        Assert.Equal(1, source.Inspections);
        Assert.Equal(1, source.Disposals);
        Assert.Equal(0, source.EdgeOpens);
    }

    [Fact]
    public async Task ContainsNodeAsync_Membership_PreservesPrimaryAndCleanupExceptionIdentity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var request = Request(context, GraphStructuralOperation.ContainsNode);
        var primary = new InvalidOperationException("native read failed");
        var cleanup = new IOException("native release failed");
        var source = new ProbeSource
        {
            ReadFailure = primary,
            CleanupFailure = cleanup,
        };

        var executor = new ProbeExecutor(source);

        // Act
        var failure = await Assert.ThrowsAsync<AggregateException>(() =>
            executor.ContainsNodeAsync(request, TestContext.Current.CancellationToken));

        // Assert
        Assert.Collection(
            failure.InnerExceptions,
            error => Assert.Same(primary, error),
            error => Assert.Same(cleanup, error));

        Assert.Equal(1, source.Disposals);
        Assert.Equal(0, executor.FeatureSources);
    }

    [Fact]
    public async Task ContainsNodeAsync_CancellationDuringNativeInspection_RetainsTokenAndReleasesSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var cancellation = new CancellationTokenSource();
        var request = Request(context, GraphStructuralOperation.ContainsNode);
        var source = new ProbeSource { BeforeInspection = cancellation.Cancel };
        var executor = new ProbeExecutor(source);

        // Act
        var failure =
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                executor.ContainsNodeAsync(request, cancellation.Token));

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(1, source.Disposals);
        Assert.Equal(0, source.EdgeOpens);
    }

    [Fact]
    public async Task ContainsNodeAsync_PrecanceledTerminal_DoesNotCreateNativeOwners()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var request = Request(context, GraphStructuralOperation.ContainsNode);
        var source = new ProbeSource();
        var executor = new ProbeExecutor(source);

        // Act
        var failure =
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                executor.ContainsNodeAsync(request, cancellation.Token));

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(0, executor.StructuralSources);
        Assert.Equal(0, executor.FeatureSources);
        Assert.Equal(0, source.Disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindPathAsync_ReflexivePaths_UseCoreAndReleaseTheNativeOwner(
        bool shortest
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var request = Request(
            context,
            shortest
                ? GraphStructuralOperation.ShortestPath
                : GraphStructuralOperation.FindPath);

        var source = new ProbeSource();
        var executor = new ProbeExecutor(source);

        // Act
        var result = await executor.FindPathAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<Guid, long, SimpleEdgeKey<long>>>(result.Path);
        Assert.Empty(path);
        Assert.Equal(7, path.Start.Key);
        Assert.Equal(request.Binding.Graph, path.Start.Graph);
        Assert.Equal(2, source.Inspections);
        Assert.Equal(0, source.EdgeOpens);
        Assert.Equal(1, source.Disposals);
        Assert.Equal(0, executor.FeatureSources);
    }

    private static GraphStructuralRequest<Guid, long, SimpleEdgeKey<long>> Request(
        MappingContext context,
        GraphStructuralOperation operation
    )
    {
        var read = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .CaptureReadRequest();

        return new GraphStructuralRequest<Guid, long, SimpleEdgeKey<long>>(
            read.Binding,
            operation,
            7,
            7,
            false,
            read.ExplicitStructural,
            read.NodePredicates,
            read.EdgePredicates,
            read.NodeDataPredicates,
            read.EdgeDataPredicates,
            read.Direction,
            read.AsOfUtc);
    }

    private sealed class ProbeExecutor : GraphRelationalQueryExecutor
    {
        private readonly ProbeSource _source;

        public ProbeExecutor(
            ProbeSource source
        )
        {
            _source = source;
        }

        internal int StructuralSources { get; private set; }
        internal int FeatureSources { get; private set; }

        public override string ProviderName => "Doka.EntityFrameworkCore.MySql";

        protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
        ) => GraphSupport.Supported;

        protected override IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
            CreateSource<TGraphKey, TNodeKey, TEdgeKey>(
                GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
            )
        {
            StructuralSources++;
            _source.Graph = (GraphReference<Guid>)(object)request.Binding.Graph;

            return (IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>)(object)_source;
        }

        protected override IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
            CreateCostSource<TGraphKey, TNodeKey, TEdgeKey, TCost>(
                GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request
            )
        {
            FeatureSources++;

            throw new InvalidOperationException("A structural terminal must not create a cost owner.");
        }

        protected override IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
            CreateJourneySource<TGraphKey, TNodeKey, TEdgeKey>(
                GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
            )
        {
            FeatureSources++;

            throw new InvalidOperationException("A structural terminal must not create a journey owner.");
        }
    }

    private sealed class ProbeSource : IGraphRelationalReadSource<Guid, long, SimpleEdgeKey<long>>
    {
        internal bool Exists { get; init; } = true;
        internal bool Admitted { get; init; } = true;
        internal Exception? ReadFailure { get; init; }
        internal Exception? CleanupFailure { get; init; }
        internal Action? BeforeInspection { get; init; }
        internal int Inspections { get; private set; }
        internal int Disposals { get; private set; }
        internal int EdgeOpens { get; private set; }

        public GraphReference<Guid> Graph { get; set; }
        public GraphRules Rules { get; } = new(GraphKind.Directed);
        public IEqualityComparer<long> NodeComparer => EqualityComparer<long>.Default;
        public IEqualityComparer<SimpleEdgeKey<long>> EdgeComparer => EqualityComparer<SimpleEdgeKey<long>>.Default;

        public ValueTask<GraphNodeInspection<long>> InspectNodeAsync(
            long key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            Inspections++;
            BeforeInspection?.Invoke();
            execution.Checkpoint(cancellationToken);

            if (ReadFailure is { } failure)
            {
                return ValueTask.FromException<GraphNodeInspection<long>>(failure);
            }

            return ValueTask.FromResult(
                Exists
                    ? new GraphNodeInspection<long>(key, Admitted)
                    : default);
        }

        public ValueTask<IGraphEdgeCursor<long, SimpleEdgeKey<long>>> OpenEdgesAsync(
            long canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            EdgeOpens++;

            throw new InvalidOperationException("A membership or reflexive terminal must not open an edge cursor.");
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;

            return CleanupFailure is { } failure
                ? ValueTask.FromException(failure)
                : ValueTask.CompletedTask;
        }
    }
}
