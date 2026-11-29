namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphSetCompositionTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices1 = [1];
    private static readonly int[] s_indices1And2And3 = [1, 2, 3];

    [Fact]
    public void Select_ProjectedReference_FilterPreservesIntermediateRowsAndExpandsCompleteKeyMembers()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeNode(1, 3), new NativeNode(2, 3), new NativeNode(1, 4) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        // Act
        var result = relation
            .Where(node => node.Key.Kind == 2 && node.Key.Id == 3)
            .Select(node => node.Key.Id)
            .Query
            .ToArray();

        // Assert
        Assert.Equal([3], result);
        Assert.DoesNotContain(
            "NodeReference",
            relation
                .Where(node => node.Key.Kind == 2)
                .Raw
                .Expression
                .ToString());

        Assert.Equal(3, rows.Count());
    }

    [Fact]
    public void WhereExists_CorrelatedExists_PreservesOriginAndMatchesCompleteResourceIdentity()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var raw = new[] { new NativeNode(1, 3), new NativeNode(2, 3), new NativeNode(1, 4) }.AsQueryable();
        var outer = GraphQueryRelation.Create(
            raw,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var inner = GraphQueryRelation.Create(
            new[] { new NativeNode(2, 3) }.AsQueryable(),
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        // Act
        var result = outer
            .WhereExists(
                inner,
                (left, right) => left.Key.Kind == right.Key.Kind && left.Key.Id == right.Key.Id)
            .Query
            .ToArray();

        // Assert
        var selected = Assert.Single(result);
        Assert.Equal(new ResourceKey(2, 3), selected.Key);
        Assert.Equal(graph, selected.Graph);
    }

    [Fact]
    public void Select_OrderedProjection_CompletesNonuniqueOrderBeforeThenbyAndRetainsHiddenIdentity()
    {
        // Arrange
        var rows = new[] { new NativeNode(2, 1), new NativeNode(1, 2), new NativeNode(1, 1) }.AsQueryable();
        Expression<Func<NativeNode, int>> kind = row => row.Kind;
        Expression<Func<NativeNode, int>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(
            rows,
            row => new ResourceKey(row.Kind, row.Id),
            [new GraphQueryOrder(kind, false), new GraphQueryOrder(id, false)]);

        // Act
        var ordered = relation
            .Order((Expression<Func<ResourceKey, int>>)(key => key.Id), true, false)
            .Order((Expression<Func<ResourceKey, int>>)(key => key.Kind), true, true)
            .Select(key => key.Id);

        var result = ordered.Query.ToArray();

        // Assert
        Assert.Equal([2, 1, 1], result);
        Assert.Equal(4, ordered.RawOrder.Count);
        Assert.True(ordered.RawOrder[0].Descending);
        Assert.True(ordered.RawOrder[1].Descending);
        Assert.False(ordered.RawOrder[2].Descending);
        Assert.False(ordered.RawOrder[3].Descending);
    }

    [Fact]
    public void Select_DefaultOrder_AppliesAtMaterializationWithoutChangingTheCompositionRoot()
    {
        // Arrange
        var rows = new[] { new NativeNode(2, 1), new NativeNode(1, 2) }.AsQueryable();
        Expression<Func<NativeNode, int>> kind = row => row.Kind;
        Expression<Func<NativeNode, int>> id = row => row.Id;
        var identity = new GraphQueryOrder(id, false);
        var relation = GraphQueryRelation.Create(
            rows,
            row => row,
            [identity],
            [new GraphQueryOrder(kind, false), identity]);

        // Act
        var original = relation
            .Query
            .Select(row => row.Id)
            .ToArray();

        var explicitOrder = relation
            .Order((Expression<Func<NativeNode, int>>)(_ => 0), false, false)
            .Query
            .Select(row => row.Id)
            .ToArray();

        // Assert
        Assert.Equal([2, 1], original);
        Assert.Equal([1, 2], explicitOrder);
        Assert.Same(kind, relation.RawOrder[0].Key);
        Assert.DoesNotContain(nameof(Queryable.OrderBy), relation.Raw.Expression.ToString());
    }

    [Fact]
    public void Select_Join_ExpandsReferenceKeyAndProjectionBeforeNativeResultFilter()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeNode(2, 3), new NativeNode(1, 3) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var host = new[] { new HostRow(2, 3, "selected"), new HostRow(1, 3, "other") }
            .AsQueryable()
            .Select(row => new
            {
                row.Kind,
                row.Id,
                row.Name,
            })
            .Where(row => row.Name != "missing");

        // Act
        var result = relation
            .Join(
                host,
                node => new
                {
                    node.Key.Kind,
                    node.Key.Id,
                },
                row => new
                {
                    row.Kind,
                    row.Id,
                },
                (node, row) => new
                {
                    node.Key,
                    row.Name,
                })
            .Where(row => row.Key.Kind == 2)
            .Select(row => row.Name)
            .Query
            .ToArray();

        // Assert
        Assert.Equal(["selected"], result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Join_ConstructorKey_JoinTranslatesAllCoordinatesWithoutRecordObjectEquality(
        bool boxed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var relation = GraphQueryRelation.Create(context.Set<BasicNode>(), row => row);

        // Act
        var joined = boxed
            ? relation.Join(
                context.Set<BasicNode>(),
                row => new ResourceKey(row.Rank, (int)row.Id),
                row => (object)new ResourceKey(row.Rank, (int)row.Id),
                (left, right) => new
                {
                    Left = left.StorageId,
                    Right = right.StorageId,
                })
            : relation.Join(
                context.Set<BasicNode>(),
                row => new ResourceKey(row.Rank, (int)row.Id),
                row => new ResourceKey(row.Rank, (int)row.Id),
                (left, right) => new
                {
                    Left = left.StorageId,
                    Right = right.StorageId,
                });

        var sql = joined.Query.ToQueryString();
        var graph = new GraphReference<int>(7);
        var raw = new[] { new NativeNode(2, 3), new NativeNode(1, 3), new NativeNode(2, 4) }.AsQueryable();
        var memory = GraphQueryRelation.Create(
            raw,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var selected = memory
            .Join(
                new[] { new HostRow(2, 3, "matched") }.AsQueryable(),
                node => node.Key,
                row => new ResourceKey(row.Kind, row.Id),
                (_, row) => row.Name)
            .Query
            .ToArray();

        // Assert
        Assert.Contains("`Rank` =", sql, StringComparison.Ordinal);
        Assert.Contains("`Id`", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(ResourceKey), sql, StringComparison.Ordinal);
        Assert.Equal(["matched"], selected);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Order_UnwrappedNullableOrderKey_RetainsTheDeclaredProviderValueCodecWithoutIo()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<NullableOrderRow>()
                .HasKey(row => row.Id);

            model
                .Entity<NullableOrderRow>()
                .Property(row => row.Code)
                .HasConversion(new ValueConverter<OrderCode, string>(code => code.Value, value => new OrderCode(value)))
                .HasColumnType("varchar(64)")
                .UseCollation("utf8mb4_unicode_ci");
        });

        var row = Expression.Parameter(typeof(NullableOrderRow), "row");
        var native = Expression.Property(row, nameof(NullableOrderRow.Code));
        var graph = Expression.Constant(new GraphReference<int>(7));
        var reference = typeof(NodeReference<int, OrderCode>)
            .GetConstructors()[0];

        var selector = Expression.Lambda<Func<NullableOrderRow, NodeReference<int, OrderCode>>>(
            Expression.New(reference, graph, Expression.Convert(native, typeof(OrderCode))),
            row);

        var field = Expression.Lambda<Func<NullableOrderRow, OrderCode?>>(native, row);
        var codec = context.Model.FindEntityType(typeof(NullableOrderRow))!.FindProperty(nameof(NullableOrderRow.Code))!
            .GetRelationalTypeMapping()
            .Converter;

        var relation = GraphQueryRelation.Create(
            context.Set<NullableOrderRow>(),
            selector,
            [new GraphQueryOrder(field, false, PositionConverter: codec)]);

        // Act
        var ordered = relation.Order(
            (Expression<Func<NodeReference<int, OrderCode>, OrderCode>>)(node => node.Key),
            true,
            false);

        // Assert
        var converter = Assert.IsType<ValueConverter>(ordered.RawOrder[0].PositionConverter, exactMatch: false);
        Assert.Equal(typeof(OrderCode), converter.ModelClrType);
        Assert.Equal(typeof(string), converter.ProviderClrType);
        Assert.Equal(typeof(OrderCode), ordered.RawOrder[0].Key.ReturnType);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Join_HostGroupProjection_KeepsItsActualInputShapeDuringComposition()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeNode(2, 3), new NativeNode(1, 3) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var host = new[] { new HostRow(2, 3, "first"), new HostRow(2, 4, "second") }
            .AsQueryable()
            .GroupBy(row => row.Kind)
            .Select(group => new
            {
                Kind = group.Key,
                Count = group.Count(),
            });

        // Act
        var result = relation
            .Join(
                host,
                node => node.Key.Kind,
                group => group.Kind,
                (node, group) => new
                {
                    node.Key.Id,
                    group.Count,
                })
            .Query
            .ToArray();

        // Assert
        var item = Assert.Single(result);
        Assert.Equal(3, item.Id);
        Assert.Equal(2, item.Count);
    }

    [Fact]
    public void Where_OrientedStepMemberExpansion_PreservesTheCoreStepViewsAndOriginalEdge()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeEdge(1, 2, false), new NativeEdge(1, 2, true) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new GraphStep<int, int, int>(
                new EdgeReference<int, int, int>(graph, 9, row.Source, row.Target, EdgeKind.Undirected),
                row.Reversed));

        // Act
        var actual = relation
            .Where(step => step.From.Key == 2
                && step.To.Key == 1
                && step.Edge.Source == 1
                && step.Edge.Target == 2
                && step.IsReversed)
            .Query
            .ToArray();

        var projected = relation
            .Where(step => step.From.Key == 2)
            .Select(step => new
            {
                From = step.From.Key,
                To = step.To.Key,
                step.Edge.Key,
            })
            .Query
            .ToArray();

        // Assert
        var step = Assert.Single(actual);
        var item = Assert.Single(projected);
        Assert.Equal(step.From.Key, item.From);
        Assert.Equal(step.To.Key, item.To);
        Assert.Equal(step.Edge.Key, item.Key);
        Assert.Equal(1, step.Edge.Source);
        Assert.True(step.IsReversed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_OrientedStepConstructor_RejectsAnInvalidOriginalEdge(
        bool reversed
    )
    {
        // Arrange
        var edge = default(EdgeReference<int, string, int>);

        // Act
        var failure = Record.Exception(() =>
        {
            _ = new GraphStep<int, string, int>(edge, reversed);
        });

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Fact]
    public async Task DisposeAsync_SharedReadOwner_IsCreatedOnceAndAllCleanupRunsWhenOneOwnerFails()
    {
        // Arrange
        var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);
        var key = new object();
        var cleanup = new InvalidOperationException("native cleanup witness");
        var events = new List<string>();
        var first = context.GetOrCreate(key, () => new Owner("first", events));
        var borrowed = context.GetOrCreate<Owner>(key, () => throw new InvalidOperationException("must not construct"));
        context.GetOrCreate(new object(), () => new Owner("second", events, cleanup));

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => context
            .DisposeAsync()
            .AsTask());

        await context.DisposeAsync();

        // Assert
        Assert.Same(first, borrowed);
        Assert.Same(cleanup, failure);
        Assert.Equal(["second", "first"], events);
        Assert.Throws<ObjectDisposedException>(() => context.GetOrCreate(key, () => first));
    }

    [Fact]
    public async Task OpenAsync_ReachableModifiers_PreserveAccumulatedOutputFiltersInBothOrders()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var raw = s_indices1And2And3.AsQueryable();

        GraphReachableQuery<int, int> Root(
            bool include
        )
        {
            var relation = GraphQueryRelation.Create(
                raw.Where(key => include || key != 1),
                key => new NodeReference<int, int>(graph, key));

            var connections = GraphQueryRelation.Create(
                raw.Where(key => include || key != 1),
                key => new GraphConnection<int, int>(new NodeReference<int, int>(graph, key), key == 2));

            return new GraphReachableQuery<int, int>(
                Plan(relation),
                new UnusedEntities(),
                Root,
                () => new GraphQuery<GraphConnection<int, int>>(Plan(connections)));
        }

        var query = Root(false)
            .Where(node => node.Key != 2)
            .IncludingAnchor()
            .Where(node => node.Key < 3)
            .SelectConnections();

        var reversed = Root(false)
            .IncludingAnchor()
            .Where(node => node.Key != 2)
            .Where(node => node.Key < 3)
            .SelectConnections();

        await using var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var actual = (await query.OpenAsync(context, CancellationToken.None)).Query.ToArray();
        var reverseActual = (await reversed.OpenAsync(context, CancellationToken.None)).Query.ToArray();

        // Assert
        Assert.Equal(
            1,
            Assert.Single(actual)
                .Node.Key);

        Assert.False(actual[0].IsDirect);
        Assert.Equal(actual, reverseActual);
    }

    [Fact]
    public async Task OpenAsync_ConnectionSelfPairModifier_PreservesPriorOutputPredicates()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var raw = s_indices1And2And3.AsQueryable();

        GraphConnectionQuery<int, int> Root(
            bool include
        )
        {
            var relation = GraphQueryRelation.Create(
                raw.Where(key => include || key != 1),
                key => new GraphConnectionPair<int, int>(
                    new NodeReference<int, int>(graph, 1),
                    new NodeReference<int, int>(graph, key),
                    key == 2));

            return new GraphConnectionQuery<int, int>(Plan(relation), Root);
        }

        var query = Root(false)
            .Where(pair => pair.Target.Key != 2)
            .IncludingSelfPairs()
            .Where(pair => pair.Target.Key < 3);

        await using var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var actual = (await query.OpenAsync(context, CancellationToken.None)).Query.ToArray();

        // Assert
        var pair = Assert.Single(actual);
        Assert.Equal(1, pair.Source.Key);
        Assert.Equal(1, pair.Target.Key);
    }

    [Fact]
    public async Task Describe_MetadataDescription_AppliesTheSamePipelineWithoutOpeningTheNativeRead()
    {
        // Arrange
        var rows = new[] { new NativeNode(2, 3), new NativeNode(1, 3), new NativeNode(1, 2) }.AsQueryable();
        Expression<Func<NativeNode, int>> kind = row => row.Kind;
        Expression<Func<NativeNode, int>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(
            rows,
            row => row,
            [new GraphQueryOrder(kind, false), new GraphQueryOrder(id, false)]);

        var opens = 0;
        var plan = new GraphQueryPlan<NativeNode>(
            new GraphQueryOptions(),
            relation,
            rows.Provider,
            "metadata-test",
            [],
            () => { },
            _ => GraphSupport.Supported,
            (_, _) =>
            {
                opens++;

                return ValueTask.FromResult(relation);
            },
            describe: () => relation);

        var query = new GraphQuery<NativeNode>(plan)
            .Where(row => row.Id > 2)
            .OrderByDescending(row => row.Kind)
            .Select(row => row.Kind);

        await using var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var description = query.Plan.Describe();
        var opensAfterDescription = opens;
        var opened = await query.OpenAsync(context, CancellationToken.None);

        // Assert
        Assert.Equal(0, opensAfterDescription);
        Assert.Equal(1, opens);
        Assert.Equal([2, 1], description.Query.ToArray());
        Assert.Equal(description.Query.ToArray(), opened.Query.ToArray());
        Assert.Equal(description.RawOrder.Count, opened.RawOrder.Count);
        Assert.True(description.HasStableIdentity);
    }

    [Theory]
    [InlineData(SetQueryOperation.List)]
    [InlineData(SetQueryOperation.Explore)]
    [InlineData(SetQueryOperation.Any)]
    [InlineData(SetQueryOperation.Count)]
    [InlineData(SetQueryOperation.Stream)]
    [InlineData(SetQueryOperation.Page)]
    [InlineData(SetQueryOperation.ExplorePage)]
    public async Task ToListAsync_CanceledTerminals_DoNotValidateDescribeOrOpenAFailingRead(
        SetQueryOperation operation
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var rows = s_indices1.AsQueryable();
        var validations = 0;
        var descriptions = 0;
        var opens = 0;
        var metadataFailure = new InvalidOperationException("Metadata must not run after pre-cancellation.");
        var plan = new GraphQueryPlan<int>(
            new GraphQueryOptions(),
            rows,
            rows.Provider,
            "cancelled-metadata",
            [],
            () => validations++,
            _ => GraphSupport.Supported,
            (_, _) =>
            {
                opens++;

                throw metadataFailure;
            },
            describe: () =>
            {
                descriptions++;

                throw metadataFailure;
            });

        var query = new GraphQuery<int>(plan);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            switch (operation)
            {
                case SetQueryOperation.List:
                    await query.ToListAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Explore:
                    await query.ExploreAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Any:
                    await query.AnyAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Count:
                    await query.LongCountAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Stream:
                    await foreach (var _ in query
                        .AsAsyncEnumerable(cancellation.Token)

                        // WHY: AsAsyncEnumerable already receives the same token;
                        // keep the enumeration cancellation contract explicit.
                        // ReSharper disable once RedundantWithCancellation
                        .WithCancellation(cancellation.Token))
                    {
                        Assert.Fail("A canceled stream must not produce output.");
                    }

                    break;
                case SetQueryOperation.Page:
                    await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellation.Token);
                    break;
                case SetQueryOperation.ExplorePage:
                    await query.ExplorePageAsync(new GraphPageRequest.Offset(0, 1), cancellation.Token);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(0, validations);
        Assert.Equal(0, descriptions);
        Assert.Equal(0, opens);
    }

    [Fact]
    public void Binding_PositionBindingReadsOnlyDeclaredKey_CoordinatesAndIgnoresUnmappedMembers()
    {
        // Arrange
        FingerprintKey.UnmappedGetterReads = 0;
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<FingerprintInstance>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<FingerprintNode>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<FingerprintEdge>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            var key = GraphKey.Components(
                (FingerprintKey value) => new { value.Id },
                parts => new FingerprintKey { Id = parts.Id });

            model.HasGraph<FingerprintGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<FingerprintInstance>(instance => instance.HasGraphKey(key, row => new { row.Id }));
                graph.Nodes<FingerprintNode>(node => node
                    .HasGraphKey(key, row => new { Id = row.GraphId })
                    .HasNodeKey(key, row => new { row.Id }));

                graph.Edges<FingerprintEdge>(edge => edge
                    .HasGraphKey(key, row => new { Id = row.GraphId })
                    .HasEdgeKey(row => row.StorageId)
                    .HasSource(key, row => new { Id = row.FromId })
                    .HasTarget(key, row => new { Id = row.ToId }));
            });
        });

        var access = context.Graph<FingerprintGraph>();
        var graphArgument = new FingerprintKey(7, "graph-first");
        var anchorArgument = new FingerprintKey(3, "anchor-first");
        var first = access
            .InGraph(graphArgument)
            .Structural()
            .ReachableFrom(anchorArgument);

        var equivalent = access
            .InGraph(new FingerprintKey(7, "graph-unused-different"))
            .Structural()
            .ReachableFrom(new FingerprintKey(3, "anchor-unused-different"));

        var changedGraph = access
            .InGraph(new FingerprintKey(8, "graph-first"))
            .Structural()
            .ReachableFrom(new FingerprintKey(3, "anchor-first"));

        var changedAnchor = access
            .InGraph(new FingerprintKey(7, "graph-first"))
            .Structural()
            .ReachableFrom(new FingerprintKey(4, "anchor-first"));

        // Act
        var binding = Binding(first);
        var equalBinding = Binding(equivalent);
        var differentGraph = Binding(changedGraph);
        var differentAnchor = Binding(changedAnchor);
        graphArgument.MoveTo(8);
        var mutatedGraph = Binding(first);
        graphArgument.MoveTo(7);
        anchorArgument.MoveTo(4);
        var mutatedAnchor = Binding(first);

        // Assert
        Assert.Equal(binding, equalBinding);
        Assert.NotEqual(binding, differentGraph);
        Assert.NotEqual(binding, differentAnchor);
        Assert.NotEqual(binding, mutatedGraph);
        Assert.NotEqual(binding, mutatedAnchor);
        Assert.Equal(0, FingerprintKey.UnmappedGetterReads);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Binding_ReusedQueryBinding_ObservesChangedByteArrayAnchorValuesBetweenCalls()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<FingerprintInstance>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<BinaryFingerprintNode>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<BinaryFingerprintNode>()
                .Property(row => row.Key)
                .HasColumnType("varbinary(64)");

            model
                .Entity<BinaryFingerprintEdge>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<BinaryFingerprintEdge>()
                .Property(row => row.From)
                .HasColumnType("varbinary(64)");

            model
                .Entity<BinaryFingerprintEdge>()
                .Property(row => row.To)
                .HasColumnType("varbinary(64)");

            model.HasGraph<BinaryFingerprintGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<FingerprintInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BinaryFingerprintNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Key));

                graph.Edges<BinaryFingerprintEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.StorageId)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To));
            });
        });

        byte[] anchor = [1, 2];
        var query = context
            .Graph<BinaryFingerprintGraph>()
            .InGraph(7)
            .Structural()
            .ReachableFrom(anchor);

        // Act
        var original = Binding(query);
        anchor[1] = 3;
        var changed = Binding(query);

        // Assert
        Assert.NotEqual(original, changed);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static string Binding<T>(
        GraphQuery<T> query
    ) => GraphQueryFingerprint.Create(query.Plan.RootPositionBinding, query.Plan.PositionExpressions, []);

    private static GraphQueryPlan<T> Plan<T>(
        GraphQueryRelation<T> relation
    ) => new(
        new GraphQueryOptions(),
        relation,
        relation.Raw.Provider,
        "composition-test",
        [],
        () => { },
        _ => GraphSupport.Supported,
        (_, _) => ValueTask.FromResult(relation),
        describe: () => relation);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryFingerprintGraph : GraphAccess<int, byte[], int>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryFingerprintNode
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public byte[] Key { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryFingerprintEdge
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public byte[] From { get; set; } = [];
        public byte[] To { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintGraph : GraphAccess<FingerprintKey, FingerprintKey, int>;

    public sealed class FingerprintKey
    {
        public FingerprintKey()
        {
            Unused = "canonical";
        }

        public FingerprintKey(
            int id,
            string unused
        )
        {
            Id = id;
            Unused = unused;
        }

        public static int UnmappedGetterReads { get; set; }

        public int Id { get; set; }
        public string Unused { get; }

        // WHY: The test asserts that Graph never reads this getter.
        // ReSharper disable once UnusedMember.Global
        public int Unmapped
        {
            get
            {
                UnmappedGetterReads++;

                throw new InvalidOperationException(
                    "An unmapped key getter must not be evaluated for key "
                    + Id.ToString(CultureInfo.InvariantCulture)
                    + ".");
            }
        }

        public void MoveTo(
            int id
        ) => Id = id;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintInstance
    {
        public int Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintNode
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public int Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintEdge
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public int FromId { get; set; }
        public int ToId { get; set; }
    }

    private sealed class UnusedEntities : GraphNodeEntityProjection<int, int>
    {
        internal override GraphQueryRelation<TEntity> Project<TEntity>(
            GraphQueryRelation<NodeReference<int, int>> nodes
        ) => throw new InvalidOperationException("This test does not select Host entities.");
    }

    private readonly record struct OrderCode(
        string Value
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class NullableOrderRow
    {
        public int Id { get; set; }
        public OrderCode? Code { get; set; }
    }

    private sealed record NativeEdge(
        int Source,
        int Target,
        bool Reversed
    );

    private sealed record NativeNode(
        int Kind,
        int Id
    );

    private sealed record ResourceKey(
        int Kind,
        int Id
    );

    private sealed record HostRow(
        int Kind,
        int Id,
        string Name
    );

    private sealed class Owner : IAsyncDisposable
    {
        private readonly List<string> _events;
        private readonly Exception? _failure;
        private readonly string _name;

        internal Owner(
            string name,
            List<string> events,
            Exception? failure = null
        )
        {
            _name = name;
            _events = events;
            _failure = failure;
        }

        public ValueTask DisposeAsync()
        {
            _events.Add(_name);

            return _failure is null
                ? ValueTask.CompletedTask
                : ValueTask.FromException(_failure);
        }
    }
}
