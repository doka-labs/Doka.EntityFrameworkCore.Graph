namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphMutationQualificationTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesUnrestrictedMutationScopeRequiredNativeHostTransactionRequired =
    [
        "UnrestrictedMutationScopeRequired", "NativeHostTransactionRequired",
    ];

    [Fact]
    public void InspectSupport_UnknownReferenceAlias_SupportIsReportedWithoutAffectingPlainLocalKeyInquiry()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(model =>
            GraphReferenceBindingTests.ConfigureText(model, false));

        var source = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("ALPHA");

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var reference = new EdgeReference<string, long, SimpleEdgeKey<long>>(
            source.Reference,
            key,
            1,
            2,
            EdgeKind.Directed);

        var writer = consumer.Mutations();

        // Act
        var addressed = writer
            .Edge(reference)
            .InspectSupport(GraphEdgeMutationOperation.Remove);

        var plain = writer
            .Edge(key)
            .InspectSupport(GraphEdgeMutationOperation.Remove);

        // Assert
        Assert.Equal(GraphSupportStatus.Undetermined, addressed.Status);
        Assert.Contains(addressed.Requirements, requirement => requirement.Code == "GraphInstanceComparisonRequired");
        Assert.Equal(GraphSupportStatus.Supported, plain.Status);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_UnknownNonexactReference_CannotReachAnAlreadyAbsentNativeCore()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(model =>
            GraphReferenceBindingTests.ConfigureText(model, false));

        var source = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("ALPHA");

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var reference = new EdgeReference<string, long, SimpleEdgeKey<long>>(
            source.Reference,
            key,
            1,
            2,
            EdgeKind.Directed);

        var operation = consumer
            .Mutations()
            .Edge(reference);

        // Act
        var error = await Record.ExceptionAsync(() => operation.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_ExactProviderValues_AllowAnIdempotentReferenceTerminalUnderDefaultTextMapping()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(model =>
            GraphReferenceBindingTests.ConfigureText(model, false));

        var source = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("alpha");

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var reference = new EdgeReference<string, long, SimpleEdgeKey<long>>(
            source.Reference,
            key,
            1,
            2,
            EdgeKind.Directed);

        var operation = consumer
            .Mutations()
            .Edge(reference);

        // Act
        var receipt = await operation.RemoveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(key, receipt.Key);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Edge_DescriptionAndInquiry_NeverExecuteADeclaredKeyComparisonCallback()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureCountingComparison);
        var source = fixture
            .Context
            .Graph<CountingReferenceGraph>()
            .InGraph("alpha");

        var consumer = fixture
            .Context
            .Graph<CountingReferenceGraph>()
            .InGraph("ALPHA");

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var reference = new EdgeReference<string, long, SimpleEdgeKey<long>>(
            source.Reference,
            key,
            1,
            2,
            EdgeKind.Directed);

        CountingReferenceGraph.Comparisons = 0;

        // Act
        var description = consumer
            .Mutations()
            .Edge(reference);

        var support = description.InspectSupport(GraphEdgeMutationOperation.Remove);

        // Assert
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Equal(0, CountingReferenceGraph.Comparisons);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_MissingExecutorInspection_ReportsARequirementWithoutClaimingAProductiveRoute()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(registerExecutor: false);
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(
            "MutationExecutorRequired",
            Assert.Single(support.Requirements)
                .Code);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_MissingExecutorTerminal_RejectsBeforeAnyNativeWork()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(registerExecutor: false);
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        var actual = Assert.IsType<GraphQueryException>(error);
        Assert.Equal(GraphErrorCode.ExecutionPrerequisiteMissing, actual.Code);
        Assert.Equal(GraphQueryFailureReason.MissingExecutor, actual.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_DuplicateExecutors_CannotBeHiddenByLastRegistrationResolution()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(
            configureServices: services =>
                services.AddScoped<GraphMutationExecutor, MutationForwardingExecutor>());

        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Contains(
            "exactly one native executor",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);

        Assert.All(
            fixture.Executors,
            executor =>
                Assert.Equal(
                    0,
                    Assert.IsType<MutationForwardingExecutor>(executor)
                        .Calls));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_AForeignProviderExecutor_CannotReceiveAMutationRequest()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        fixture.Executor.NativeProviderName = "Another.Provider";
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.ProviderMismatch,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(GraphSupportStatus.Unsupported, GraphQueryFailureReason.UnsupportedCombination)]
    [InlineData(GraphSupportStatus.Undetermined, GraphQueryFailureReason.QualificationUndetermined)]
    public async Task RemoveAsync_AnUnqualifiedNativeRoute_IsRejectedBeforeTheTypedCore(
        GraphSupportStatus status,
        GraphQueryFailureReason expected
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        fixture.Executor.Support = new GraphSupport(status, [new GraphSupportRequirement("QualifiedNativeRoute")]);
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(1, fixture.Executor.QualificationCalls);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_CommonAndNativeRequirements_AreCombinedWithoutLosingEitherDimension()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        fixture.Executor.Support = new GraphSupport(
            GraphSupportStatus.Conditional,
            [new GraphSupportRequirement("NativeHostTransactionRequired")]);

        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .WhereTraversalNodes(node => node.Key != 5)
            .Mutations()
            .Edge(1, 2);

        // Act
        var support = edge.InspectSupport(GraphEdgeMutationOperation.Remove);

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(
            s_namesUnrestrictedMutationScopeRequiredNativeHostTransactionRequired,
            support.Requirements.Select(requirement => requirement.Code));

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("type")]
    public async Task EnsureAsync_ATypedDataClaim_RequiresItsExactDeclaredNameAndPayloadType(
        string mismatch
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        var note = new GraphData<string?>(
            mismatch is "name"
                ? "unknown"
                : "probe");

        // Act
        var error = await Record.ExceptionAsync(() => edge
            .WithData(note)
            .EnsureAsync(new EdgeInput<long>(1, 2), null, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("node")]
    [InlineData("edge")]
    [InlineData("node-data")]
    [InlineData("edge-data")]
    public async Task RemoveAsync_TraversalRestrictions_CannotBeReinterpretedAsMutationSourceSelection(
        string restriction
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var restricted = restriction switch
        {
            "node" => scope.WhereTraversalNodes(node => node.Key != 5),
            "edge" => scope.WhereTraversalEdges(edge => edge.Target != 5),
            "node-data" => scope.WhereTraversalNodeData<BasicNode>(node => node.Id != 5),
            _ => scope.WhereTraversalEdgeData<BasicEdge>(edge => edge.ToId != 5),
        };

        // Act
        var error = await Record.ExceptionAsync(() => restricted
            .Structural()
            .Mutations()
            .Edge(1, 2)
            .RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_TemporalMapping_RequiresTheExplicitStructuralMutationView()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureRoutes);
        var edge = fixture
            .Context
            .Graph<RouteGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(Guid.Empty);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_ExplicitStructuralView_SatisfiesOnlyTheCommonTemporalViewRequirement()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureRoutes);
        var writer = fixture
            .Context
            .Graph<RouteGraph>()
            .InGraph(Guid.Empty)
            .Structural()
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);

        // Assert
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_CommonPresenceQualification_DoesNotDemandHypotheticalInsertOnlyValues()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicEdge>()
                .Property<string>("RequiredCreationValue")
                .IsRequired();
        });

        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);

        // Assert
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Empty(support.Requirements);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("instance")]
    [InlineData("definition")]
    [InlineData("store")]
    public async Task ExecuteRemoveAsync_AnAdversarialReferenceRequest_IsCheckedAgainEvenForAnAlreadyAbsentCore(
        string mismatch
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureForeignDefinition);
        var context = fixture.Context;
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var foreignGraph = mismatch switch
        {
            "relative" => new GraphReference<Guid>(Guid.Empty),
            "instance" => context
                .Graph<BasicGraph>()
                .InGraph(Guid.NewGuid())
                .Reference,
            "definition" => context
                .Graph<ForeignMutationGraph>()
                .InGraph(Guid.Empty)
                .Reference,
            _ => OtherStoreReference(context),
        };

        var reference = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(foreignGraph, key, 1, 2, EdgeKind.Directed);
        var request = new GraphEdgeRemoveRequest<Guid, long, SimpleEdgeKey<long>>(
            scope.Mutations()
                .Binding,
            key,
            GraphValue.Specified(reference));

        // Act
        var error = await Record.ExceptionAsync(() => fixture.Executor.ExecuteRemoveAsync(
            request,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            "reference",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("node")]
    [InlineData("edge")]
    public async Task ExecuteRemoveAsync_AForgedInternalRequest_CannotBypassTheDefinitionKeyTypes(
        string mismatch
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var binding = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Binding;

        // Act
        var error = await Record.ExceptionAsync(() => mismatch is "node"
            ? fixture.Executor.ExecuteRemoveAsync(
                new GraphEdgeRemoveRequest<Guid, string, SimpleEdgeKey<string>>(
                    binding,
                    new SimpleEdgeKey<string>("first", "second", EdgeKind.Directed),
                    default),
                TestContext.Current.CancellationToken)
            : fixture.Executor.ExecuteRemoveAsync(
                new GraphEdgeRemoveRequest<Guid, long, Guid>(
                    binding,
                    Guid.Empty,
                    default),
                TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
    }

    [Fact]
    public async Task RemoveAsync_AStoredWriter_CannotOutliveItsOriginalContextRental()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // WHY: This test deliberately exercises synchronous context disposal and the resulting rental/lifetime
        // boundary.
        // ReSharper disable once MethodHasAsyncOverload
        fixture.Context.Dispose();

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(error)
                .Code);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_AContextPoolRerental_DoesNotReviveAStoredMutationWriter()
    {
        // Arrange
        var guard = new OfflineConnectionGuard();
        var services = new ServiceCollection();
        services.AddDbContextPool<MappingContext>(options => OfflineModelFixture.Configure(options, guard), 1);
        await using var provider = services.BuildServiceProvider();
        var firstRental = provider.CreateScope();
        var first = firstRental.ServiceProvider.GetRequiredService<MappingContext>();
        var edge = first
            .Graph<MixedGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2, EdgeKind.Directed);

        firstRental.Dispose();
        using var secondRental = provider.CreateScope();
        var second = secondRental.ServiceProvider.GetRequiredService<MappingContext>();

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(first, second);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(error)
                .Code);

        Assert.Equal(0, guard.OpenAttempts);
    }

    [Fact]
    public async Task RemoveAsync_ChangedConnectionConfiguration_IsRecheckedBeforeAStoredTerminal()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        fixture.Context.Database.SetConnectionString("Server=127.0.0.1;Database=AnotherGraph;UserID=offline;");

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnsureAsync_CanceledTerminals_PreserveTheOriginalSignalBeforeExecutorOrPayloadWork(
        bool data
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        var values = new MutationProbeValues();

        // Act
        var error = await Record.ExceptionAsync(() => data
            ? edge
                .WithData(MutationForwardingFixture.Probe)
                .EnsureAsync(new EdgeInput<long>(1, 2), values, cancellation.Token)
            : edge.RemoveAsync(cancellation.Token));

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0, values.Reads);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task AddNamedEdgeAsync_IndependentlyNamedAddition_IsNotAnAnonymousSimpleEdgeShortcut()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var error = await Record.ExceptionAsync(() => writer.AddNamedEdgeAsync(
            new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed),
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task AddEdgeAsync_AMixedDefinition_RequiresExplicitStructuralIntentBeforeExecution()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureMixed);
        var writer = fixture
            .Context
            .Graph<MixedGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var error = await Record.ExceptionAsync(() => writer.AddEdgeAsync(
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            "structure",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(EdgeKind.Directed)]
    [InlineData(EdgeKind.Undirected)]
    public async Task AddEdgeAsync_ExplicitMixedKindAndOriginalEndpointOrder_ReachTheSameTypedTerminal(
        EdgeKind kind
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureMixed);
        var writer = fixture
            .Context
            .Graph<MixedGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        var structure = new EdgeInput<long>(22, 11, kind);

        // Act
        var receipt = await writer.AddEdgeAsync(structure, TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeAddRequest<Guid, long, SimpleEdgeKey<long>>>(fixture.Executor.LastRequest);

        Assert.Same(structure, request.Structure);
        Assert.Equal(22, request.Key.First);
        Assert.Equal(11, request.Key.Second);
        Assert.Equal(kind, request.Key.Kind);
        Assert.Equal(request.Key, receipt.Edge.Key);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InspectSupport_UnknownPublic_SupportOperationsAreArgumentErrorsWithoutANativeCall(
        bool addressed
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var error = Record.Exception(() => addressed
            ? writer
                .Edge(1, 2)
                .InspectSupport((GraphEdgeMutationOperation)99)
            : writer.InspectSupport((GraphMutationOperation)99));

        // Assert
        Assert.Equal(
            "operation",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("remove")]
    public void Constructor_UnknownReceiptOutcomes_CannotBePublishedAsSuccessfulOperationFacts(
        string receipt
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var graph = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Reference;

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var edge = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(graph, key, 1, 2, EdgeKind.Directed);

        // Act
        var error = Record.Exception(() =>
        {
            if (receipt is "add")
            {
                _ = new GraphEdgeAddReceipt<Guid, long, SimpleEdgeKey<long>>((GraphAddOutcome)99, edge);
            }
            else
            {
                _ = new GraphEdgeRemoveReceipt<Guid, long, SimpleEdgeKey<long>>((GraphRemoveOutcome)99, key);
            }
        });

        // Assert
        Assert.Equal(
            "outcome",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    public void Constructor_UnknownMutationRejectionReasons_DoNotEnterTheCommonErrorCatalog(
        int reason
    )
    {
        // Arrange
        var invalid = (GraphMutationRejectionReason)reason;

        // Act
        var error = Record.Exception(() => new GraphMutationRejectedException(invalid, "Invalid reason."));

        // Assert
        Assert.Equal(
            "reason",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }

    private static void ConfigureForeignDefinition(
        ModelBuilder model
    )
    {
        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<ForeignMutationGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<BasicNode>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<BasicEdge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(value => value.FromId)
                .HasTarget(value => value.ToId));
        });
    }

    private static void ConfigureMixed(
        ModelBuilder model
    )
    {
        MappingDefinitions.ConfigureBasicHost(model);
        model.HasGraph<MixedGraph>(graph =>
        {
            graph.IsMixed();
            graph.Instances<BasicScope>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<BasicNode>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<BasicEdge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(value => value.FromId)
                .HasTarget(value => value.ToId)
                .HasKind(value => value.Kind));
        });
    }

    private static GraphReference<Guid> OtherStoreReference(
        MappingContext context
    )
    {
        var original = context.Database.GetConnectionString();
        context.Database.SetConnectionString("Server=127.0.0.1;Database=AnotherGraph;UserID=offline;");

        try
        {
            return context
                .Graph<BasicGraph>()
                .InGraph(Guid.Empty)
                .Reference;
        }
        finally
        {
            context.Database.SetConnectionString(original);
        }
    }

    private static void ConfigureCountingComparison(
        ModelBuilder model
    )
    {
        GraphReferenceBindingTests.ConfigureText(model, false);
        Configure(
            model
                .Entity<GraphReferenceBindingTests.TextReferenceInstance>()
                .Property(row => row.Id));

        Configure(
            model
                .Entity<GraphReferenceBindingTests.TextReferenceNode>()
                .Property(row => row.GraphId));

        Configure(
            model
                .Entity<GraphReferenceBindingTests.TextReferenceEdge>()
                .Property(row => row.GraphId));

        model.HasGraph<CountingReferenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<GraphReferenceBindingTests.TextReferenceInstance>(source =>
                source.HasGraphKey(row => row.Id));

            graph.Nodes<GraphReferenceBindingTests.TextReferenceNode>(source =>
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

            graph.Edges<GraphReferenceBindingTests.TextReferenceEdge>(source =>
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
        });

        static void Configure(
            PropertyBuilder<string> property
        ) => property.Metadata.SetValueComparer(
            new ValueComparer<string>(
                (left, right) => CountingReferenceGraph.Compare(left, right),
                value => StringComparer.OrdinalIgnoreCase.GetHashCode(value),
                value => value));
    }

    /// <summary>Provides observable callbacks solely to detect accidental execution during metadata inquiry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CountingReferenceGraph : GraphAccess<string, long>
    {
        internal static int Comparisons;

        public static bool Compare(
            string? left,
            string? right
        )
        {
            Comparisons++;

            return StringComparer.OrdinalIgnoreCase.Equals(left, right);
        }
    }

    /// <summary>Provides an independent definition over the same host rows for reference-boundary tests.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ForeignMutationGraph : GraphAccess<Guid, long>;
}
