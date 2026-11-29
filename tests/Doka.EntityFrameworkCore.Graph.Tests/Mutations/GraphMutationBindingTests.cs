namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphMutationBindingTests
{
    [Fact]
    public void Mutations_DescriptionAndInquiry_PreservePayloadGettersAndDoNotOpenConnections()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var values = new MutationProbeValues();

        // Act
        var writer = scope.Mutations();
        var addressed = writer
            .Edge(1, 2)
            .WithData(MutationForwardingFixture.Probe);

        var request = addressed.CreateAddRequest(new EdgeInput<long>(1, 2), values);
        var support = addressed.InspectSupport(GraphEdgeMutationOperation.Ensure);

        // Assert
        Assert.Same(values, request.Values);
        Assert.Equal(0, values.Reads);
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Empty(support.Requirements);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void CreateAddRequest_DerivedAddressesAndDataClaims_DoNotMutateTheOriginalWriterOrEachOther()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        var first = writer.Edge(1, 2);
        var second = writer.Edge(3, 4);
        var input = new EdgeInput<long>(1, 2);

        // Act
        var data = first
            .WithData(MutationForwardingFixture.Note)
            .CreateAddRequest(input, null);

        var plain = first.CreateAddRequest(input);
        var other = second.CreateRemoveRequest();

        // Assert
        Assert.Equal(new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed), data.Operation.Key);
        Assert.Equal(data.Operation.Key, plain.Key);
        Assert.Equal(new SimpleEdgeKey<long>(3, 4, EdgeKind.Directed), other.Key);
        Assert.Same(input, plain.Structure);
        Assert.Same(input, data.Operation.Structure);
        Assert.Null(data.Values);
        Assert.False(plain.ReferenceOperand.IsSpecified);
        Assert.Same(plain.Binding, data.Operation.Binding);
        Assert.Same(plain.Binding, other.Binding);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveEdgeAsync_SimpleComfortTerminals_ForwardOneRequestTokenAndOrdinaryReceipt(
        bool remove
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        object receipt = remove
            ? await scope.RemoveEdgeAsync(11, 22, cancellationToken)
            : await scope.AddEdgeAsync(11, 22, cancellationToken);

        // Assert
        if (remove)
        {
            var result = Assert.IsType<GraphEdgeRemoveReceipt<Guid, long, SimpleEdgeKey<long>>>(receipt);
            Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, result.Outcome);
            Assert.Equal(new SimpleEdgeKey<long>(11, 22, EdgeKind.Directed), result.Key);
            Assert.IsType<GraphEdgeRemoveRequest<Guid, long, SimpleEdgeKey<long>>>(fixture.Executor.LastRequest);
        }
        else
        {
            var result = Assert.IsType<GraphEdgeAddReceipt<Guid, long, SimpleEdgeKey<long>>>(receipt);
            Assert.Equal(GraphAddOutcome.AlreadyPresent, result.Outcome);
            Assert.Equal(scope.Reference, result.Edge.Graph);
            Assert.Equal(11, result.Edge.Source);
            Assert.Equal(22, result.Edge.Target);
            Assert.Equal(EdgeKind.Directed, result.Edge.Kind);
            Assert.IsType<GraphEdgeAddRequest<Guid, long, SimpleEdgeKey<long>>>(fixture.Executor.LastRequest);
        }

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(cancellationToken, fixture.Executor.LastToken);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task AddNamedEdgeAsync_NamedDataAddition_PreservesDefaultIndependentKeyAndExplicitNullableNull()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureScim);
        var scope = fixture
            .Context
            .Graph<ScimGraph>()
            .InGraph(new ScopeKey(Guid.Empty, Guid.Empty));

        var input = new EdgeInput<ResourceKey>(new ResourceKey(0, 11), new ResourceKey(1, 22));
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var receipt = await scope
            .Mutations()
            .WithData(ScimGraph.Note)
            .AddNamedEdgeAsync(default, input, null, cancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeDataAddRequest<ScopeKey, ResourceKey, MembershipId, string?>>(
            fixture.Executor.LastRequest);

        Assert.Equal(default, request.Operation.Key);
        Assert.Same(input, request.Operation.Structure);
        Assert.Same(ScimGraph.Note, request.Mapping);
        Assert.Null(request.Values);
        Assert.False(request.Operation.ReferenceOperand.IsSpecified);
        Assert.Equal(default, receipt.Edge.Key);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal(cancellationToken, fixture.Executor.LastToken);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task AddNamedEdgeAsync_OptionalPayloadMembers_PreserveOmissionSeparatelyFromExplicitNull()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureScim);
        var writer = fixture
            .Context
            .Graph<ScimGraph>()
            .InGraph(new ScopeKey(Guid.Empty, Guid.Empty))
            .Mutations();

        var structure = new EdgeInput<ResourceKey>(new ResourceKey(0, 11), new ResourceKey(1, 22));
        var values = new OptionalRelationValues(GraphValue.Omitted<string>(), GraphValue.Specified<string?>(null));

        // Act
        var receipt = await writer
            .WithData(ScimGraph.OptionalRelations)
            .AddNamedEdgeAsync(default, structure, values, TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<
            GraphEdgeDataAddRequest<ScopeKey, ResourceKey, MembershipId, OptionalRelationValues>>(
            fixture.Executor.LastRequest);

        Assert.Same(values, request.Values);
        Assert.False(request.Values.Origin.IsSpecified);
        Assert.True(request.Values.Note.IsSpecified);
        Assert.Null(request.Values.Note.Value);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task EnsureAsync_CompleteReferenceDescription_IsRetainedSeparatelyFromExplicitStructureClaim()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureScim);
        var scope = fixture
            .Context
            .Graph<ScimGraph>()
            .InGraph(new ScopeKey(Guid.Empty, Guid.Empty));

        var key = new MembershipId(Guid.NewGuid());
        var reference = new EdgeReference<ScopeKey, ResourceKey, MembershipId>(
            scope.Reference,
            key,
            new ResourceKey(0, 1),
            new ResourceKey(1, 2),
            EdgeKind.Directed);

        var input = new EdgeInput<ResourceKey>(new ResourceKey(0, 3), new ResourceKey(1, 4));

        // Act
        var receipt = await scope
            .Mutations()
            .Edge(reference)
            .EnsureAsync(input, TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeAddRequest<ScopeKey, ResourceKey, MembershipId>>(
            fixture.Executor.LastRequest);

        Assert.True(request.ReferenceOperand.IsSpecified);
        Assert.Equal(reference.Source, request.ReferenceOperand.Value.Source);
        Assert.Equal(reference.Target, request.ReferenceOperand.Value.Target);
        Assert.Same(input, request.Structure);
        Assert.Equal(key, receipt.Edge.Key);
        Assert.Equal(input.Source, receipt.Edge.Source);
        Assert.Equal(input.Target, receipt.Edge.Target);
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Fact]
    public async Task RemoveAsync_DeliberatelyExtractedForeignKey_IsALocalAddressWithoutRecoveredProvenance()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var relative = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(
            new GraphReference<Guid>(Guid.NewGuid()),
            new SimpleEdgeKey<long>(8, 9, EdgeKind.Directed),
            8,
            9,
            EdgeKind.Directed);

        // Act
        var receipt = await scope
            .Mutations()
            .Edge(relative.Key)
            .RemoveAsync(TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeRemoveRequest<Guid, long, SimpleEdgeKey<long>>>(
            fixture.Executor.LastRequest);

        Assert.False(request.ReferenceOperand.IsSpecified);
        Assert.Equal(relative.Key, receipt.Key);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Fact]
    public async Task AddEdgeAsync_SimpleDataExtension_UsesTheSameTypedAddressedTerminal()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        var input = new EdgeInput<long>(7, 8);
        var values = new MutationProbeValues();

        // Act
        var receipt = await writer
            .WithData(MutationForwardingFixture.Probe)
            .AddEdgeAsync(input, values, TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeDataAddRequest<Guid, long, SimpleEdgeKey<long>, MutationProbeValues>>(
            fixture.Executor.LastRequest);

        Assert.Same(input, request.Operation.Structure);
        Assert.Same(values, request.Values);
        Assert.Equal(0, values.Reads);
        Assert.Equal(new SimpleEdgeKey<long>(7, 8, EdgeKind.Directed), receipt.Edge.Key);
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Fact]
    public void Mutations_MutationBinding_CapturesResolvedCallDefaultsAndHostLimitsWithoutStartingWork()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(
            graphOptions: options => options
                .QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 19,
                        MaxRetainedSearchStates = 17,
                    })
                .QueryLimits(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 13,
                        MaxElapsedTime = TimeSpan.FromSeconds(5),
                    }));

        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var call = new GraphQueryOptions
        {
            MaxExaminedTransitions = 7,
            MaxRetainedSearchStates = 23,
        };

        // Act
        var original = scope.Mutations()
            .Binding;

        var derived = scope
            .WithQueryOptions(call)
            .Mutations()
            .Binding;

        // Assert
        Assert.Equal(13, original.Options.MaxExaminedTransitions);
        Assert.Equal(17, original.Options.MaxRetainedSearchStates);
        Assert.Equal(7, derived.Options.MaxExaminedTransitions);
        Assert.Equal(23, derived.Options.MaxRetainedSearchStates);
        Assert.Equal(TimeSpan.FromSeconds(5), derived.Options.MaxElapsedTime);
        Assert.Same(original.Context, derived.Context);
        Assert.Equal(original.Graph, derived.Graph);
        Assert.Equal(0, fixture.Executor.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EnsureAsync_RequiredMissingOperands_PreserveTheActualCoreTypeCodeRoleAndObject(
        int role
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var expected = new GraphReferenceException((GraphReferenceRole)role, "Qualified missing operand.");
        fixture.Executor.Failure = expected;
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.EnsureAsync(
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        var actual = Assert.IsType<GraphReferenceException>(error);
        Assert.Same(expected, actual);
        Assert.Equal(GraphErrorCode.RequiredReferenceMissing, actual.Code);
        Assert.Equal((GraphReferenceRole)role, actual.Role);
        Assert.Null(GraphFailures.Inspect(actual));
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EnsureAsync_Qualified_ConflictsPreserveMutationCategoryReasonAndOriginalFailure(
        int reason
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var expected = new GraphMutationRejectedException((GraphMutationRejectionReason)reason, "Qualified conflict.");
        fixture.Executor.Failure = expected;
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.EnsureAsync(
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        var actual = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Same(expected, actual);
        Assert.Equal(GraphErrorCode.MutationRejected, actual.Code);
        Assert.Equal((GraphMutationRejectionReason)reason, actual.Reason);
        Assert.Null(GraphFailures.Inspect(actual));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveAsync_CommonForwarding_DoesNotWrapProviderOrCancellationFailures(
        bool canceled
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var expected = canceled
            ? (Exception)new OperationCanceledException(cancellation.Token)
            : new DataException("Native producer fault.");

        fixture.Executor.Failure = expected;
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellation.Token));

        // Assert
        Assert.Same(expected, error);
        Assert.Equal(cancellation.Token, fixture.Executor.LastToken);
        Assert.Null(GraphFailures.Inspect(expected));
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Fact]
    public void Dispose_Receipts_AreImmutableValuesThatRemainUsableAfterContextDisposal()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var key = new SimpleEdgeKey<long>(3, 4, EdgeKind.Directed);
        var edge = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(scope.Reference, key, 3, 4, EdgeKind.Directed);

        // Act
        var added = new GraphEdgeAddReceipt<Guid, long, SimpleEdgeKey<long>>(GraphAddOutcome.Added, edge);
        var removed = new GraphEdgeRemoveReceipt<Guid, long, SimpleEdgeKey<long>>(GraphRemoveOutcome.Removed, key);
        fixture.Context.Dispose();
        var error = Record.Exception(added.Edge.EnsureValid);

        // Assert
        Assert.Null(error);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(key, removed.Key);
        Assert.All(
            added
                .GetType()
                .GetProperties(),
            property => Assert.Null(property.SetMethod));

        Assert.All(
            removed
                .GetType()
                .GetProperties(),
            property => Assert.Null(property.SetMethod));
    }
}

/// <summary>Provides actual EF bindings with one pure forwarding double, never native mutation proof.</summary>
internal sealed class MutationForwardingFixture : IDisposable
{
    private readonly ServiceProvider _services;

    internal MutationForwardingFixture(
        Action<ModelBuilder>? configure = null,
        Action<GraphOptionsBuilder>? graphOptions = null,
        bool registerExecutor = true,
        Action<IServiceCollection>? configureServices = null
    )
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=GraphAcceptance;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native =>
            {
                if (graphOptions is null)
                {
                    native.UseGraphs();
                }
                else
                {
                    native.UseGraphs(graphOptions);
                }
            });

        var original = builder.Options.FindExtension<GraphOptionsExtension>()!;
        var selected = new GraphOptionsExtension(
            original.ProviderPolicyType,
            original.QueryDefaults,
            original.QueryLimits,
            original.QueryExecutorType,
            original.NativeConventionType,
            original.ReferenceProviderType,
            typeof(MutationForwardingExecutor));

        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(selected);
        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();
        ((IDbContextOptionsExtension)selected).ApplyServices(services);

        if (!registerExecutor)
        {
            for (var index = services.Count - 1; index >= 0; index--)
            {
                if (!services[index].IsKeyedService
                    && services[index].ServiceType == typeof(GraphMutationExecutor))
                {
                    services.RemoveAt(index);
                }
            }
        }

        configureServices?.Invoke(services);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        builder
            .UseInternalServiceProvider(_services)
            .AddInterceptors(Guard);

        Context = new MappingContext(builder.Options)
        {
            Configuration = configure ?? MappingDefinitions.ConfigureBasic,
        };

        // WHY: Configure the exact real EF-scoped double used by forwarding, never a separately created
        // object or a factory that hides its descriptor. Ambiguous scopes remain visible to negative tests.
        Executors = Context
            .GetService<IEnumerable<GraphMutationExecutor>>()
            .ToArray();
    }

    internal static GraphData<string?> Note { get; } = new("note");
    internal static GraphData<MutationProbeValues> Probe { get; } = new("probe");

    internal MappingContext Context { get; }
    internal OfflineConnectionGuard Guard { get; } = new();
    internal IReadOnlyList<GraphMutationExecutor> Executors { get; }

    internal MutationForwardingExecutor Executor => Executors is [MutationForwardingExecutor executor]
        ? executor
        : throw new InvalidOperationException("The fixture does not have exactly one forwarding executor.");

    public void Dispose()
    {
        Context.Dispose();
        _services.Dispose();
        Assert.Equal(0, Guard.OpenAttempts);
    }

    internal static void ConfigureData(
        ModelBuilder model
    )
    {
        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
            .HasData(Note, data => data.Value(row => row.Note))
            .HasData(Probe, data => data.Map(value => value.Note, row => row.Note))));
    }
}

/// <summary>Makes accidental payload evaluation observable without a host entity or native source.</summary>
public sealed class MutationProbeValues
{
    public int Reads { get; private set; }

    // WHY: The type mirrors the nullable Note column this value is mapped to.
    // ReSharper disable once ReturnTypeCanBeNotNullable
    public string? Note
    {
        get
        {
            Reads++;
            throw new InvalidOperationException("Common preparation must not evaluate the payload.");
        }
    }
}

/// <summary>Captures typed forwarding, without existence, creation, conflict or rollback semantics.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class MutationForwardingExecutor : GraphMutationExecutor
{
    /// <summary>Creates the actual scoped forwarding service used by the offline EF fixture.</summary>
    public MutationForwardingExecutor() { }

    internal override string ProviderName => NativeProviderName;
    internal string NativeProviderName { get; set; } = "Doka.EntityFrameworkCore.MySql";
    internal int Calls { get; private set; }
    internal int QualificationCalls { get; private set; }
    internal object? LastRequest { get; private set; }
    internal CancellationToken LastToken { get; private set; }
    internal Exception? Failure { get; set; }
    internal GraphSupport Support { get; set; } = GraphSupport.Supported;

    protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
    {
        QualificationCalls++;

        return Support;
    }

    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
    {
        Capture(request, cancellationToken);

        return Failure is { } failure
            ? Task.FromException<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>(failure)
            : Task.FromResult(Receipt(request));
    }

    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        )
    {
        Capture(request, cancellationToken);

        return Failure is { } failure
            ? Task.FromException<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>(failure)
            : Task.FromResult(Receipt(request.Operation));
    }

    protected override Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteRemoveCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
    {
        Capture(request, cancellationToken);

        return Failure is { } failure
            ? Task.FromException<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>(failure)
            : Task.FromResult(
                new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                    GraphRemoveOutcome.AlreadyAbsent,
                    request.Key));
    }

    protected override Task<GraphChangeReceipt> ExecuteDataChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override GraphSupport InspectBulkCore<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<GraphAddBatchReceipt>
        ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
                CancellationToken, Task>? consume,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    internal override Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
        CancellationToken cancellationToken
    ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    private void Capture(
        object request,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        LastRequest = request;
        LastToken = cancellationToken;
    }

    private static GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey> Receipt<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(
        GraphAddOutcome.AlreadyPresent,
        new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
            request.Binding.Graph,
            request.Key,
            request.Structure.Source,
            request.Structure.Target,
            request.Binding.ResolveKind(request.Structure)));
}
