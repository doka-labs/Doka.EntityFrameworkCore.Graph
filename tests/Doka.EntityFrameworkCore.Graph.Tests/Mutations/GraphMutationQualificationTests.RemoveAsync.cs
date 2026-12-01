namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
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
}
