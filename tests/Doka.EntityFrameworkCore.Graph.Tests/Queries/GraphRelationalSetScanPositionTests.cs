namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks bounded scan continuation independently of optional graph-owned address facts.</summary>
public sealed class GraphRelationalSetScanPositionTests
{
    [Fact]
    public void TryCreate_FixedIntegerScope_IsOmittedFromTheVaryingNativeSeekWithoutChangingItsFilter()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<IntegerScope>()
                .ToTable("SeekScopes")
                .HasKey(row => row.Id);

            model
                .Entity<IntegerNode>()
                .ToTable("SeekNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<IntegerEdge>()
                .ToTable("SeekEdges")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model.HasGraph<IntegerGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<IntegerScope>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<IntegerNode>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<IntegerEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        });

        var descriptor = OfflineModelFixture.Descriptor<IntegerGraph>(context);
        var source = OfflineModelFixture.Source<IntegerNode>(descriptor, GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        Expression<Func<IntegerNode, object?[]>> projection = row => new object?[] { row.Id };
        var root = context
            .Set<IntegerNode>()
            .Where(row => row.GraphId == 7)
            .OrderBy(row => row.GraphId)
            .ThenBy(row => row.Id);

        // Act
        var position = GraphRelationalSetScanPosition.TryCreate(source, projection, source.Metadata, execution);
        position?.MoveAfter([100L]);
        var sql = position
            ?.After(root)
            .ToQueryString();

        var fields = position?.Projection.Body is NewArrayExpression values
            ? values.Expressions.Count
            : 0;

        position?.Dispose();

        // Assert
        Assert.NotNull(position);
        Assert.NotNull(sql);
        Assert.Contains("`GraphId` =", sql, StringComparison.Ordinal);
        Assert.Contains("`Id` >", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("`GraphId` >", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(" OR ", sql, StringComparison.Ordinal);
        Assert.Equal(2, fields);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void TryCreate_IntegerPhysicalPosition_PreservesTheSourceFilterAndReleasesItsSingleReservation()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var source = OfflineModelFixture.Source<BasicNode>(descriptor, GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        Expression<Func<BasicNode, object?[]>> projection = row => new object?[] { row.Id };
        var original = context
            .Set<BasicNode>()
            .Where(row => row.TenantId == 7)
            .OrderBy(row => row.StorageId);

        // Act
        var position = GraphRelationalSetScanPosition.TryCreate(source, projection, source.Metadata, execution);
        position?.MoveAfter([100L]);
        var sql = position
            ?.After(original)
            .ToQueryString();

        var advanced = position?.TryNextFrontier();
        var retained = execution.RetainedRecords;
        position?.Dispose();

        // Assert
        Assert.NotNull(position);
        Assert.NotNull(sql);
        Assert.Contains("`TenantId` =", sql, StringComparison.Ordinal);
        Assert.Contains("`StorageId` >", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", sql, StringComparison.Ordinal);
        Assert.False(advanced);
        Assert.Equal(1L, retained);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void TryCreate_JoinedPosition_ContinuesByFrontierSequenceBeforeTheOriginalPhysicalKey()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var source = OfflineModelFixture.Source<BasicEdge>(descriptor, GraphSourceKind.Edge);
        var metadata = descriptor.Workset.RequireResult(descriptor);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // WHY: The query-only carrier is bound to an operation-local native relation in production.
        // An ordinary DbSet root has no physical table mapping, even for compilation-only tests.
        var current = context
            .Set<Dictionary<string, object>>(metadata.Name)
            .FromSqlRaw("SELECT * FROM `ScanPositionCurrent`");

        var carrier = typeof(GraphRelationalSetJoin<BasicEdge>);
        var frontier = Expression.Parameter(typeof(Dictionary<string, object>), "frontier");
        var edge = Expression.Parameter(typeof(BasicEdge), "edge");

        // WHY: Production declares constructor-to-member bindings explicitly so EF can reduce
        // Current/Original access through the joined projection before translating EF.Property.
        var selector =
            Expression.Lambda<Func<Dictionary<string, object>, BasicEdge, GraphRelationalSetJoin<BasicEdge>>>(
                Expression.New(
                    carrier
                        .GetConstructors()
                        .Single(),
                    [frontier, edge],
                    carrier.GetProperty("Current")!,
                    carrier.GetProperty("Original")!),
                frontier,
                edge);

        var joined = current

            // WHY: Both query translations consume this expression before the captured context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            .SelectMany(_ => context.Set<BasicEdge>(), selector)
            .OrderBy(row => EF.Property<long>(row.Current, "Sequence"))
            .ThenBy(row => row.Original.StorageId);

        Expression<Func<GraphRelationalSetJoin<BasicEdge>, object?[]>> projection = row
            => new object?[] { row.Original.FromId, row.Original.ToId };

        // Act
        var position = GraphRelationalSetScanPosition.TryCreate(source, projection, metadata, execution);
        var initial = position?.TryNextFrontier();
        position?.MoveAfter([7L, 100L]);
        var sql = position
            ?.After(joined)
            .ToQueryString();

        var advanced = position?.TryNextFrontier();
        var later = position
            ?.After(joined)
            .ToQueryString();

        var exhausted = position?.TryNextFrontier();
        position?.MoveAfter([8L, 1L]);
        var restarted = position
            ?.After(joined)
            .ToQueryString();

        var coordinateCount = position?.Projection.Body is NewArrayExpression payload
            ? payload.Expressions.Count
            : 0;

        position?.Dispose();

        // Assert
        Assert.NotNull(position);
        Assert.NotNull(sql);
        Assert.Contains("`Sequence` =", sql, StringComparison.Ordinal);
        Assert.Contains("`StorageId` >", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(" OR ", sql, StringComparison.Ordinal);
        Assert.False(initial);
        Assert.True(advanced);
        Assert.NotNull(later);
        Assert.Contains("`Sequence` >", later, StringComparison.Ordinal);
        Assert.DoesNotContain("`StorageId` >", later, StringComparison.Ordinal);
        Assert.False(exhausted);
        Assert.NotNull(restarted);
        Assert.Contains("`Sequence` =", restarted, StringComparison.Ordinal);
        Assert.Contains("`StorageId` >", restarted, StringComparison.Ordinal);
        Assert.Equal(4, coordinateCount);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryCreate_CodecOrViewMapping_RetainsTheExistingReferenceScan(
        bool view
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);

            if (view)
            {
                model
                    .Entity<BasicNode>()
                    .ToView("BasicNodeReadView");
            }
            else
            {
                model
                    .Entity<BasicNode>()
                    .Property(row => row.StorageId)
                    .HasConversion<string>()
                    .HasMaxLength(128);
            }
        });

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var source = OfflineModelFixture.Source<BasicNode>(descriptor, GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        Expression<Func<BasicNode, object?[]>> projection = row => new object?[] { row.Id };

        // Act
        using var position = GraphRelationalSetScanPosition.TryCreate(source, projection, source.Metadata, execution);

        // Assert
        Assert.Null(position);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphRelationalSetScanPosition_IncompletePosition_IsRejectedBeforeAnyRetainedStateIsAcquired()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var source = OfflineModelFixture.Source<BasicNode>(descriptor, GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        Expression<Func<BasicNode, object?[]>> projection = row => new object?[] { row.Id };
        using var position = GraphRelationalSetScanPosition.TryCreate(source, projection, source.Metadata, execution);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => position?.MoveAfter([]));

        // Assert
        Assert.NotNull(position);
        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.QualificationUndetermined, query.Reason);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private sealed class IntegerGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IntegerScope
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IntegerNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IntegerEdge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
