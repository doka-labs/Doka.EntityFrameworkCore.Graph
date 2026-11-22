namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Separates selected service descriptors from actual external EF-scoped mutation instances.</summary>
public sealed class GraphMutationRegistrationTests
{
    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(IGraphProviderModelPolicy))]
    [InlineData(typeof(GraphMutationExecutor))]
    [InlineData(typeof(RegistrationExecutor))]
    [InlineData(typeof(GenericExecutor<>))]
    public void Select_MutationSelection_RequiresAClosedConcreteExecutorType(
        Type type
    )
    {
        // Arrange
        var original = Extension(null);

        // Act
        var error = Record.Exception(() => Select(original, type));

        // Assert
        Assert.Equal(
            "mutationExecutorType",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData(typeof(MutationForwardingExecutor))]
    [InlineData(typeof(GenericExecutor<int>))]
    public void ApplyServices_RepeatedApplication_KeepsOneExactScopedImplementation(
        Type type
    )
    {
        // Arrange
        var extension = Extension(type);
        IServiceCollection services = new ServiceCollection();

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var selected = first.ServiceProvider.GetRequiredService<GraphMutationExecutor>();
        var repeated = first.ServiceProvider.GetRequiredService<GraphMutationExecutor>();
        var independent = second.ServiceProvider.GetRequiredService<GraphMutationExecutor>();

        // Assert
        var descriptor = Assert.Single(services, item => item.ServiceType == typeof(GraphMutationExecutor));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(type, descriptor.ImplementationType);
        Assert.Equal(type, selected.GetType());
        Assert.Same(selected, repeated);
        Assert.NotSame(selected, independent);
    }

    [Theory]
    [InlineData("singleton")]
    [InlineData("transient")]
    [InlineData("foreign")]
    [InlineData("factory")]
    [InlineData("instance")]
    [InlineData("duplicate")]
    [InlineData("foreign-first")]
    [InlineData("foreign-last")]
    public void ApplyServices_ConflictingDescriptors_AreRejectedBeforeTheExecutorTryAdd(
        string kind
    )
    {
        // Arrange
        var extension = Extension(typeof(MutationForwardingExecutor));
        IServiceCollection services = new ServiceCollection();
        var factoryCalls = 0;
        var descriptor = kind switch
        {
            "singleton" => ServiceDescriptor.Singleton<GraphMutationExecutor, MutationForwardingExecutor>(),
            "transient" => ServiceDescriptor.Transient<GraphMutationExecutor, MutationForwardingExecutor>(),
            "foreign" or "foreign-first" => ServiceDescriptor.Scoped<GraphMutationExecutor, GenericExecutor<int>>(),
            "factory" => ServiceDescriptor.Scoped<GraphMutationExecutor>(_ =>
            {
                factoryCalls++;

                return new MutationForwardingExecutor();
            }),
            "instance" => ServiceDescriptor.Singleton<GraphMutationExecutor>(new MutationForwardingExecutor()),
            _ => ServiceDescriptor.Scoped<GraphMutationExecutor, MutationForwardingExecutor>(),
        };

        services.Add(descriptor);

        if (kind is "duplicate" or "foreign-first")
        {
            services.Add(ServiceDescriptor.Scoped<GraphMutationExecutor, MutationForwardingExecutor>());
        }
        else if (kind is "foreign-last")
        {
            services.Add(ServiceDescriptor.Scoped<GraphMutationExecutor, GenericExecutor<int>>());
        }

        var before = services
            .Where(item => item.ServiceType == typeof(GraphMutationExecutor))
            .ToArray();

        // Act
        var error = Record.Exception(() => ((IDbContextOptionsExtension)extension).ApplyServices(services));

        // Assert
        Assert.Contains(
            "matching scoped executor",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);

        Assert.Equal(before, services.Where(item => item.ServiceType == typeof(GraphMutationExecutor)));
        Assert.Equal(0, factoryCalls);
    }

    [Fact]
    public void ApplyServices_AnExistingExactDescriptor_IsPreservedInsteadOfReplaced()
    {
        // Arrange
        var extension = Extension(typeof(MutationForwardingExecutor));
        IServiceCollection services = new ServiceCollection();
        var descriptor = ServiceDescriptor.Scoped<GraphMutationExecutor, MutationForwardingExecutor>();
        services.Add(descriptor);

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);

        // Assert
        Assert.Same(descriptor, Assert.Single(services, item => item.ServiceType == typeof(GraphMutationExecutor)));
    }

    [Fact]
    public void ApplyServices_OmittedSelection_RegistersNoMutationRoute()
    {
        // Arrange
        var extension = Extension(null);
        IServiceCollection services = new ServiceCollection();
        var debug = new Dictionary<string, string>();

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        extension.Info.PopulateDebugInfo(debug);

        // Assert
        Assert.Null(extension.MutationExecutorType);
        Assert.DoesNotContain(services, item => item.ServiceType == typeof(GraphMutationExecutor));
        Assert.Equal("none", debug["Doka:Graph:MutationExecutor"]);
    }

    [Fact]
    public void Build_BudgetOverlays_PreserveSelectionSharedIdentityAndDebugShape()
    {
        // Arrange
        var extension = Extension(typeof(MutationForwardingExecutor));
        var omitted = Select(extension, null);
        var foreign = Select(extension, typeof(GenericExecutor<int>));
        var debug = new Dictionary<string, string>();
        var builder = new GraphOptionsBuilder(extension);

        // Act
        var changed = builder
            .QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 19 })
            .QueryDefaults(new GraphQueryOptions { MaxRetainedSearchStates = 7 })
            .QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = 11 })
            .Build();

        var repeated = new GraphOptionsBuilder(changed).Build();
        changed.Info.PopulateDebugInfo(debug);

        // Assert
        Assert.Equal(typeof(MutationForwardingExecutor), changed.MutationExecutorType);
        Assert.Equal(changed.MutationExecutorType, repeated.MutationExecutorType);
        Assert.Equal(extension.ProviderPolicyType, changed.ProviderPolicyType);
        Assert.Equal(extension.QueryExecutorType, changed.QueryExecutorType);
        Assert.Equal(extension.NativeConventionType, changed.NativeConventionType);
        Assert.Equal(extension.ReferenceProviderType, changed.ReferenceProviderType);
        Assert.True(extension.Info.ShouldUseSameServiceProvider(changed.Info));
        Assert.True(changed.Info.ShouldUseSameServiceProvider(extension.Info));
        Assert.Equal(extension.Info.GetServiceProviderHashCode(), changed.Info.GetServiceProviderHashCode());
        Assert.Equal(changed.Info.GetServiceProviderHashCode(), repeated.Info.GetServiceProviderHashCode());
        Assert.False(changed.Info.ShouldUseSameServiceProvider(omitted.Info));
        Assert.False(omitted.Info.ShouldUseSameServiceProvider(changed.Info));
        Assert.False(changed.Info.ShouldUseSameServiceProvider(foreign.Info));
        Assert.Equal(typeof(MutationForwardingExecutor).FullName, debug["Doka:Graph:MutationExecutor"]);
        Assert.Equal(19, changed.QueryDefaults!.MaxExaminedTransitions);
        Assert.Equal(7, changed.QueryDefaults.MaxRetainedSearchStates);
        Assert.Equal(11, changed.QueryLimits!.MaxExaminedTransitions);
    }

    [Fact]
    public async Task FindExecutor_MatchingExternalEfScope_ResolvesTheSameActualScopedForwardingInstance()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var binding = scope.Mutations()
            .Binding;

        var actual = fixture.Context.GetService<GraphMutationExecutor>();

        // Act
        var resolved = binding.FindExecutor();
        var receipt = await scope.RemoveEdgeAsync(1, 2, TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(actual, resolved);
        Assert.Same(fixture.Executor, resolved);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("additional")]
    [InlineData("foreign")]
    [InlineData("provider")]
    public async Task RemoveAsync_ExternalEfScope_ChangesAreCheckedAtTheActualTerminal(
        string kind
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(
            registerExecutor: kind is not "missing",
            configureServices: services =>
            {
                if (kind is "foreign")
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

                if (kind is "foreign" or "additional")
                {
                    services.AddScoped<GraphMutationExecutor, GenericExecutor<int>>();
                }
            });

        if (kind is "provider")
        {
            fixture.Executor.NativeProviderName = "Another.Provider";
        }

        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        if (kind is "missing" or "provider")
        {
            Assert.Equal(
                kind is "missing"
                    ? GraphQueryFailureReason.MissingExecutor
                    : GraphQueryFailureReason.ProviderMismatch,
                Assert.IsType<GraphQueryException>(error)
                    .Reason);
        }
        else
        {
            Assert.Contains(
                "exactly one native executor",
                Assert.IsType<InvalidOperationException>(error)
                    .Message,
                StringComparison.Ordinal);
        }

        Assert.All(fixture.Executors.OfType<MutationForwardingExecutor>(), executor => Assert.Equal(0, executor.Calls));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task InspectSupport_AServiceWithoutAnExplicitSelection_RemainsMissingForInquiryAndExecution()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        var extension = Select(builder.Options.FindExtension<GraphOptionsExtension>()!, null);
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(extension);
        IServiceCollection services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        services.AddScoped<GraphMutationExecutor, MutationForwardingExecutor>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var guard = new OfflineConnectionGuard();
        builder
            .UseInternalServiceProvider(provider)
            .AddInterceptors(guard);

        await using var context = new MappingContext(builder.Options)
        {
            Configuration = MappingDefinitions.ConfigureBasic,
        };

        var writer = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);
        var error = await Record.ExceptionAsync(() => writer
            .Edge(1, 2)
            .RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(
            "MutationExecutorRequired",
            Assert.Single(support.Requirements)
                .Code);

        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, guard.OpenAttempts);
    }

    private static GraphOptionsExtension Extension(
        Type? mutationType
    )
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        return Select(builder.Options.FindExtension<GraphOptionsExtension>()!, mutationType);
    }

    private static GraphOptionsExtension Select(
        GraphOptionsExtension original,
        Type? mutationType
    ) => new(
        original.ProviderPolicyType,
        original.QueryDefaults,
        original.QueryLimits,
        original.QueryExecutorType,
        original.NativeConventionType,
        original.ReferenceProviderType,
        mutationType);

    /// <summary>
    /// Provides an unrelated closed type with matching provider text and no productive implementation.
    /// </summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GenericExecutor<T> : RegistrationExecutor
    {
        /// <summary>Allows activation as an ordinary closed implementation-type descriptor.</summary>
        public GenericExecutor() { }
    }

    /// <summary>Keeps registration-only probes incapable of producing a successful native receipt.</summary>
    private abstract class RegistrationExecutor : GraphMutationExecutor
    {
        internal override string ProviderName => "Doka.EntityFrameworkCore.MySql";

        protected override Task<GraphChangeReceipt> ExecuteDataChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
                GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                GraphData<TData> mapping,
                TData values,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
                GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                GraphData<TData> mapping,
                TData values,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override GraphSupport InspectBulkCore<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            bool references
        ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<GraphAddBatchReceipt>
            ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
                Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
                    CancellationToken, Task>? consume,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        internal override Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
            GraphMutationBinding<TGraphKey> binding,
            GraphEdgeMutationOperation operation,
            string? dataName,
            Type? dataType
        ) => throw new InvalidOperationException("A registration probe cannot qualify productive mutations.");

        protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot write original edges.");

        protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
                GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot write original edge data.");

        protected override Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteRemoveCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot remove original edges.");
    }
}
