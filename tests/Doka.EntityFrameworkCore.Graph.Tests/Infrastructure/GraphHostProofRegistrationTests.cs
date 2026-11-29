namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphHostProofRegistrationTests
{
    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(IGraphHostProofRegistration))]
    [InlineData(typeof(OpenRegistration<>))]
    public void Constructor_InvalidRegistrationTypes_AreRejectedByImmutableOptions(
        Type type
    )
    {
        // Arrange
        var native = HostProofTestFixture
            .NativeOptions()
            .Options
            .FindExtension<GraphOptionsExtension>()!;

        // Act
        var error = Record.Exception(() => new GraphOptionsExtension(
            native.ProviderPolicyType,
            hostProofRegistrationType: type));

        // Assert
        Assert.Equal(
            "hostProofRegistrationType",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void ConfigureAdmission_Registration_IsIdempotentAndPreservesHostInterceptorsAndOverlayIdentity()
    {
        // Arrange
        var builder = HostProofTestFixture.NativeOptions();
        var before = builder.Options.FindExtension<GraphOptionsExtension>()!;
        var host = new HostInterceptor();
        builder.AddInterceptors(host);
        var changed = new GraphOptionsBuilder(before)
            .QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 13 })
            .Build();

        // Act
        GraphHostProofServiceRegistration.ConfigureAdmission(builder);
        GraphHostProofServiceRegistration.ConfigureAdmission(builder);
        var interceptors = builder.Options.FindExtension<CoreOptionsExtension>()!.Interceptors!.ToArray();

        // Assert
        Assert.Equal(before.HostProofRegistrationType, changed.HostProofRegistrationType);
        Assert.True(before.Info.ShouldUseSameServiceProvider(changed.Info));
        Assert.Equal(before.Info.GetServiceProviderHashCode(), changed.Info.GetServiceProviderHashCode());
        Assert.Single(interceptors, value => ReferenceEquals(value, host));
        Assert.Single(interceptors, value => value is GraphHostProofSaveAdmissionInterceptor);
    }

    [Fact]
    public void UseMySql_AFailedOptionsCallback_DoesNotPublishExtensionOrAdmissionInterceptors()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        var expected = new InvalidOperationException("Host options failed.");

        // Act
        var error = Record.Exception(() => builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs(_ => throw expected)));

        // Assert
        Assert.Same(expected, error);
        Assert.Null(builder.Options.FindExtension<GraphOptionsExtension>());
        Assert.DoesNotContain(
            builder.Options.FindExtension<CoreOptionsExtension>()
                ?.Interceptors
            ?? [],
            value => value is GraphHostProofSaveAdmissionInterceptor);
    }

    [Fact]
    public void WrapServices_PreservedCustomScopedServices_AreConstructedLazilyAndDisposedOnce()
    {
        // Arrange
        var preparer = new HostProofTestPreparer();
        var executor = new HostProofTestExecutor();
        var preparerCalls = 0;
        var executorCalls = 0;
        var services = new ServiceCollection();
        services.AddScoped<ICommandBatchPreparer>(_ =>
        {
            preparerCalls++;
            return preparer;
        });

        services.AddScoped<IBatchExecutor>(_ =>
        {
            executorCalls++;
            return executor;
        });

        // Act
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        var before = (preparerCalls, executorCalls);
        using (var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        {
            using var scope = provider.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<ICommandBatchPreparer>();
            _ = scope.ServiceProvider.GetRequiredService<IBatchExecutor>();
            _ = scope.ServiceProvider.GetRequiredService<IResettableService>();
            _ = GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(scope.ServiceProvider);
            _ = GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(scope.ServiceProvider);
            _ = GraphHostProofServiceRegistration.Original<IBatchExecutor>(scope.ServiceProvider);
        }

        // Assert
        Assert.Equal((0, 0), before);
        Assert.Equal(1, preparerCalls);
        Assert.Equal(1, executorCalls);
        Assert.Equal(1, preparer.Disposals);
        Assert.Equal(1, executor.Disposals);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("singleton")]
    [InlineData("transient")]
    [InlineData("instance")]
    [InlineData("wrong-type")]
    public void WrapServices_InvalidOriginalDescriptors_RejectWithoutActivation(
        string kind
    )
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();

        if (kind is "instance")
        {
            services.Add(ServiceDescriptor.Singleton<ICommandBatchPreparer>(new HostProofTestPreparer()));
        }
        else if (kind is not "missing")
        {
            services.Add(
                new ServiceDescriptor(
                    typeof(ICommandBatchPreparer),
                    kind is "wrong-type"
                        ? typeof(string)
                        : typeof(HostProofTestPreparer),
                    kind switch
                    {
                        "singleton" => ServiceLifetime.Singleton,
                        "transient" => ServiceLifetime.Transient,
                        _ => ServiceLifetime.Scoped,
                    }));
        }

        if (kind is "duplicate")
        {
            services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        }

        var before = services.ToArray();

        // Act
        var error = Record.Exception(() => GraphHostProofServiceRegistration.WrapServices(
            services,
            typeof(TestRegistration),
            "Test.Provider"));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(before, services);
    }

    [Fact]
    public void SaveChanges_Selected_SaveWithoutARealNativeOwnerFailsBeforeSql()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        fixture.Context.Add(
            new BasicNode
            {
                GraphId = Guid.Empty,
                Id = 11,
            });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.Context.SaveChanges());

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(0, fixture.Executor.Calls);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("additional")]
    [InlineData("foreign")]
    public void Add_FinalResolvedPreparerTopology_IsCheckedBeforeSelectedSaveSql(
        string kind
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(
            alterServices: services =>
            {
                if (kind is "missing" or "foreign")
                {
                    for (var index = services.Count - 1; index >= 0; index--)
                    {
                        if (!services[index].IsKeyedService
                            && services[index].ServiceType == typeof(ICommandBatchPreparer))
                        {
                            services.RemoveAt(index);
                        }
                    }
                }

                if (kind is "additional" or "foreign")
                {
                    services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
                }
            });

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            fixture.Context.Add(
                new BasicNode
                {
                    GraphId = Guid.Empty,
                    Id = 11,
                });

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            fixture.Context.SaveChanges();
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        if (kind is "missing")
        {
            Assert.Contains(nameof(ICommandBatchPreparer), rejected.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
            Assert.Equal(0, fixture.Executor.Calls);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void SaveChanges_ARegistrationModule_CannotClaimADifferentActualNativeProvider()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(registrationType: typeof(TestRegistration));
        fixture.Context.Add(
            new BasicNode
            {
                GraphId = Guid.Empty,
                Id = 11,
            });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.Context.SaveChanges());

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(0, fixture.Executor.Calls);
    }

    [Fact]
    public void WrapServices_RepeatedInstallation_RejectsRemovedOrDuplicatedPrivateOriginalDescriptors()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        var original = services.Single(item => item.IsKeyedService
            && item.ServiceType == typeof(ICommandBatchPreparer));

        services.Add(original);

        // Act
        var error = Record.Exception(() => GraphHostProofServiceRegistration.WrapServices(
            services,
            typeof(TestRegistration),
            "Test.Provider"));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_InvalidFactoryResults_DoNotGainAnOriginalServiceIdentity(
        bool returnsNull
    )
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();

        // WHY: The factory must be a delegate value so the cast below can erase its nullable annotation.
        // ReSharper disable once ConvertToLocalFunction
        Func<IServiceProvider, object?> invalidFactory = _ => returnsNull
            ? null
            : new object();

        // WHY: Erase nullable annotations only at this deliberately malformed external DI boundary.
        // The product must reject the actual factory result without invoking it during installation.
        services.Add(
            ServiceDescriptor.Scoped(
                typeof(ICommandBatchPreparer),
                (Func<IServiceProvider, object>)invalidFactory));

        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        // Act
        var error = Record.Exception(() =>

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(scope.ServiceProvider));

        // Assert
        Assert.NotNull(error);

        if (returnsNull)
        {
            Assert.IsType<InvalidOperationException>(error);
        }
        else
        {
            Assert.IsType<InvalidCastException>(error);
        }
    }

    [Fact]
    public void GraphHostProofRegistration_UnusedPoolReset_IsLazyAndDoesNotRequireAContextModelOrConnection()
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        GraphHostProofServiceRegistration.WrapServices(services, typeof(TestRegistration), "Test.Provider");
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var reset = scope.ServiceProvider.GetRequiredService<IResettableService>();

        // Act
        var error = Record.Exception(reset.ResetState);

        // Assert
        Assert.Null(error);
        Assert.IsType<GraphHostProofPoolReset>(reset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetStateAsync_PoolResetAndNormalScopeDisposal_DetachTheExactParticipationOnce(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var participation = new Participation();
        fixture.State.BindNativeParticipation(participation);
        fixture.State.BindNativeParticipation(participation);
        var reset = fixture
            .Context
            .GetService<IEnumerable<IResettableService>>()
            .OfType<GraphHostProofPoolReset>()
            .Single();

        // Act
        if (asynchronous)
        {
            await reset.ResetStateAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            reset.ResetState();
        }

        // WHY: This test deliberately exercises synchronous context disposal and the resulting rental/lifetime
        // boundary.
        // ReSharper disable once MethodHasAsyncOverload
        fixture.Context.Dispose();

        // WHY: Run fixture/context cleanup before asserting participation was disposed exactly once and no native
        // connection was opened.
        // ReSharper disable once DisposeOnUsingVariable
        fixture.Dispose();

        // Assert
        Assert.Equal(1, participation.Disposals);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Dispose_NormalNonpooledContextDisposal_DetachesParticipationWithoutAPoolResetAlias()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var participation = new Participation();
        fixture.State.BindNativeParticipation(participation);

        // Act
        fixture.Context.Dispose();
        var afterContext = participation.Disposals;

        // WHY: Run fixture/context cleanup before asserting participation was disposed exactly once and no native
        // connection was opened.
        // ReSharper disable once DisposeOnUsingVariable
        fixture.Dispose();

        // Assert
        Assert.Equal(1, afterContext);
        Assert.Equal(1, participation.Disposals);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void BindNativeParticipation_ALiveDifferentParticipation_CannotReplaceOrDetachTheActualRentalHandle()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var actual = new Participation();
        var other = new Participation();
        fixture.State.BindNativeParticipation(actual);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var replacement = Record.Exception(() => fixture.State.BindNativeParticipation(other));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignRelease = Record.Exception(() => fixture.State.ReleaseNativeParticipation(other));
        fixture.State.ReleaseNativeParticipation(actual);
        fixture.State.ResetState();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(replacement)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(foreignRelease)
                .Reason);

        Assert.Equal(1, actual.Disposals);
        Assert.Equal(0, other.Disposals);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void RequireAttempt_Reset_RevokesReferencesBeforeCleanupAndPreservesPrimaryAndCleanupOrder()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var primary = new InvalidOperationException("Host save failed.");
        var childCleanup = new InvalidOperationException("Child cleanup failed.");
        var rentalCleanup = new InvalidOperationException("Rental cleanup failed.");
        var owner = new HostProofTestOwner { EndFailure = childCleanup };
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        attempt.BeforeExecute(fixture.Context.GetService<IRelationalConnection>());
        attempt.RecordPrimary(primary);
        var participation = new Participation { Failure = rentalCleanup };
        fixture.State.BindNativeParticipation(participation);

        // Act
        var error = Record.Exception(fixture.State.ResetState);
        var repeated = Record.Exception(fixture.State.ResetState);

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var missing = Record.Exception(() => fixture.State.RequireAttempt());

        // Assert
        Assert.Same(primary, error);
        Assert.Null(repeated);
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(missing)
                .Reason);

        Assert.Equal(new[] { childCleanup, rentalCleanup }, owner.Cleanup);
        Assert.Equal(1, participation.Disposals);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Add_LateServiceReplacement_CannotBypassTheOrdinarySelectedSaveGuard(
        bool executor,
        bool specificOriginal,
        bool beforeGraph
    )
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        var guard = new OfflineConnectionGuard();
        var contract = executor
            ? typeof(IBatchExecutor)
            : typeof(ICommandBatchPreparer);

        var replacement = executor
            ? typeof(HostProofTestExecutor)
            : typeof(HostProofTestPreparer);

        IServiceCollection native = new ServiceCollection();
        native.AddEntityFrameworkDokaMySql();
        var original = native.Single(item => !item.IsKeyedService && item.ServiceType == contract)
                .ImplementationType
            ?? throw new InvalidOperationException("The native original has no concrete type.");

        if (beforeGraph)
        {
            Replace();
        }

        HostProofTestFixture.NativeOptions(builder);

        if (!beforeGraph)
        {
            Replace();
        }

        builder.AddInterceptors(guard);
        using var context = new MappingContext(builder.Options)
        {
            Configuration = model => HostProofTestFixture.Configure(model, true, false),
        };

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.Add(
                new BasicNode
                {
                    GraphId = Guid.Empty,
                    Id = 11,
                });

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChanges();
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(0, guard.OpenAttempts);

        void Replace()
        {
            var core = builder.Options.FindExtension<CoreOptionsExtension>() ?? new CoreOptionsExtension();
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
                core.WithReplacedService(
                    contract,
                    replacement,
                    specificOriginal
                        ? original
                        : null));
        }
    }

    [Fact]
    public void
        GetRequiredService_NativeObserverAliases_ShareActualScopedInstancesWithoutTransactionCallbackDuplication()
    {
        // Arrange
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        registrations.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        registrations.AddEntityFrameworkDokaMySql();
        var originalResets = new HashSet<ServiceDescriptor>(
            registrations.Where(item =>
                item.ServiceType == typeof(IResettableService)),
            ReferenceEqualityComparer.Instance);

        var operationalRequests = new List<Type>();
        Type[] forbidden =
        [
            typeof(ICurrentDbContext), typeof(IModel), typeof(IRelationalConnection),
            typeof(DbContext), typeof(DbConnection), typeof(IDbContextOptions),
        ];

        foreach (var type in forbidden)
        {
            for (var descriptor = registrations.Count - 1; descriptor >= 0; descriptor--)
            {
                if (!registrations[descriptor].IsKeyedService
                    && registrations[descriptor].ServiceType == type)
                {
                    registrations.RemoveAt(descriptor);
                }
            }

            registrations.Add(
                ServiceDescriptor.Scoped(
                    type,
                    _ =>
                    {
                        operationalRequests.Add(type);

                        throw new InvalidOperationException(
                            "Construction requested an operational dependency: " + type.Name);
                    }));
        }

        var registration = new MySqlGraphHostProofRegistration();
        registration.ApplyServices(registrations);
        registration.ApplyServices(registrations);

        // WHY: Other provider reset aliases legitimately construct operational EF services. Exclude
        // only those preexisting descriptors; retain the actual newly installed R/N alias factories.
        for (var index = registrations.Count - 1; index >= 0; index--)
        {
            if (originalResets.Contains(registrations[index]))
            {
                registrations.RemoveAt(index);
            }
        }

        using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        // Act
        var services = scope.ServiceProvider;
        var transaction = services.GetRequiredService<MySqlGraphHostProofTransactionObserver>();
        var connection = services.GetRequiredService<MySqlGraphHostProofConnectionObserver>();
        var command = services.GetRequiredService<IRelationalCommandDiagnosticsLogger>();
        var interceptors = services
            .GetServices<IInterceptor>()
            .ToArray();

        var state = services.GetRequiredService<GraphHostProofScopeState>();
        var resets = services
            .GetServices<IResettableService>()
            .ToArray();

        var preparer = services.GetRequiredService<ICommandBatchPreparer>();
        var executor = services.GetRequiredService<IBatchExecutor>();

        foreach (var reset in resets)
        {
            reset
                .ResetState();
        }

        // Assert
        Assert.Single(interceptors, item => ReferenceEquals(item, connection));

        // WHY: The assertion proves that the diagnostics logger is not also registered as an EF interceptor.
        // ReSharper disable once SuspiciousTypeConversion.Global
        Assert.DoesNotContain(interceptors, item => ReferenceEquals(item, command));
        Assert.DoesNotContain(interceptors, item => ReferenceEquals(item, transaction));
        Assert.Single(resets, item => ReferenceEquals(item, transaction));
        Assert.Equal(2, resets.Length);
        Assert.DoesNotContain(resets, item => ReferenceEquals(item, state));
        Assert.Same(
            state,
            Assert.Single(resets.OfType<GraphHostProofPoolReset>())
                .State);

        Assert.Same(
            state,
            Assert.IsType<GraphHostProofCommandBatchPreparer>(preparer)
                .State);

        Assert.Same(
            state,
            Assert.IsType<GraphHostProofBatchExecutor>(executor)
                .State);

        Assert.Same(
            state,
            Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(command)
                .State);

        Assert.DoesNotContain(
            interceptors,
            item => item is IDbCommandInterceptor
                && item.GetType()
                    .Assembly
                == typeof(MySqlGraphHostProofCommandDiagnostics).Assembly);

        Assert.Empty(operationalRequests);
    }

    private sealed class HostInterceptor : DbConnectionInterceptor;

    private sealed class Participation : IDisposable
    {
        internal int Disposals { get; private set; }
        internal Exception? Failure { get; init; }

        public void Dispose()
        {
            Disposals++;

            if (Failure is { } failure)
            {
                throw failure;
            }
        }
    }

    public sealed class TestRegistration : IGraphHostProofRegistration
    {
        public string ProviderName => "Test.Provider";

        public void ApplyServices(
            IServiceCollection services
        ) => GraphHostProofServiceRegistration.WrapServices(services, GetType(), ProviderName);
    }

    // WHY: The test needs an open generic type to prove that it is rejected.
    // ReSharper disable once UnusedTypeParameter
    private sealed class OpenRegistration<T> : IGraphHostProofRegistration
    {
        public string ProviderName => "Test.Provider";

        public void ApplyServices(
            IServiceCollection services
        ) => throw new NotSupportedException();
    }
}

/// <summary>Uses real EF entries/model/services and pure test-only native batching doubles.</summary>
internal sealed class HostProofTestFixture : IDisposable
{
    private readonly ServiceProvider _provider;

    internal HostProofTestFixture(
        bool selected = true,
        bool shadow = false,
        Action<ModelBuilder>? configure = null,
        Type? registrationType = null,
        Action<IServiceCollection>? alterServices = null
    )
    {
        var builder = NativeOptions();

        if (registrationType is not null)
        {
            var original = builder.Options.FindExtension<GraphOptionsExtension>()!;
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
                new GraphOptionsExtension(
                    original.ProviderPolicyType,
                    original.QueryDefaults,
                    original.QueryLimits,
                    original.QueryExecutorType,
                    original.NativeConventionType,
                    original.ReferenceProviderType,
                    original.MutationExecutorType,
                    registrationType));
        }

        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();

        for (var index = services.Count - 1; index >= 0; index--)
        {
            if (!services[index].IsKeyedService
                && (services[index].ServiceType == typeof(ICommandBatchPreparer)
                    || services[index].ServiceType == typeof(IBatchExecutor)))
            {
                services.RemoveAt(index);
            }
        }

        services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        ((IDbContextOptionsExtension)builder.Options.FindExtension<GraphOptionsExtension>()!).ApplyServices(services);
        alterServices?.Invoke(services);
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        builder
            .UseInternalServiceProvider(_provider)
            .AddInterceptors(Guard);

        Context = new MappingContext(builder.Options)
        {
            Configuration = model =>
            {
                Configure(model, selected, shadow);
                configure?.Invoke(model);
            },
        };
    }

    internal MappingContext Context { get; }
    internal OfflineConnectionGuard Guard { get; } = new();
    internal IServiceProvider Services => ((IInfrastructure<IServiceProvider>)Context).Instance;
    internal GraphHostProofScopeState State => Context.GetService<GraphHostProofScopeState>();

    internal HostProofTestPreparer Preparer => (HostProofTestPreparer)GraphHostProofServiceRegistration
        .Original<ICommandBatchPreparer>(Services);

    internal HostProofTestExecutor Executor => (HostProofTestExecutor)GraphHostProofServiceRegistration
        .Original<IBatchExecutor>(Services);

    public void Dispose()
    {
        Context.Dispose();
        _provider.Dispose();
    }

    internal static DbContextOptionsBuilder<MappingContext> NativeOptions(
        DbContextOptionsBuilder<MappingContext>? builder = null
    )
    {
        builder ??= new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        return builder;
    }

    internal static void Configure(
        ModelBuilder model,
        bool selected,
        bool shadow
    )
    {
        MappingDefinitions.ConfigureBasic(model);

        if (shadow)
        {
            model
                .Entity<BasicNode>()
                .Property<long>("ShadowStorage")
                .ValueGeneratedOnAdd();

            model
                .Entity<BasicNode>()
                .HasKey("ShadowStorage");
        }

        if (selected)
        {
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(source => source
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("RpNodeProofs"))));
        }
    }

    internal (IList<IUpdateEntry> Entries, IUpdateAdapter Adapter, IUpdateEntry Node) AddNode()
    {
        Context.Add(
            new BasicNode
            {
                Id = 11,
                GraphId = Guid.Empty,
            });

        var adapter = Context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var node = adapter.Entries.Single(entry => entry.EntityType.ClrType == typeof(BasicNode));

        return (new List<IUpdateEntry> { node }, adapter, node);
    }

    internal GraphHostProofSaveAttempt Prepare(
        IReadOnlyList<IUpdateEntry> entries,
        IReadOnlyList<GraphHostProofOutputSlot>? outputs,
        long limit,
        HostProofTestOwner? owner,
        CancellationToken cancellationToken
    )
    {
        var model = Context.Model;
        var index = GraphModelMapping.GetHostProofIndex(model);
        var admissions = entries
            .Select(entry => new GraphHostProofEntryAdmission(
                entry,
                [entry.EntityState],
                index.Find(entry.EntityType)!
                    .Properties
                    .Select(item => item.Metadata)
                    .ToArray()))
            .ToArray();

        var selectedOutputs = outputs
            ?? entries
                .SelectMany(entry => index.Find(entry.EntityType)!
                    .GeneratedOutputs
                    .Where(item => entry.HasTemporaryValue(item.Metadata)
                        || entry.IsStoreGenerated(item.Metadata)
                        || entry.IsConceptualNull(item.Metadata))
                    .Select(item => new GraphHostProofOutputSlot(entry, item)))
                .ToArray();

        var plan = GraphHostProofSavePlan.Create(
            GraphContextRental.Capture(Context, model),
            index,
            admissions,
            selectedOutputs);

        var attempt = new GraphHostProofSaveAttempt(
            plan,
            owner ?? new HostProofTestOwner(),
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = limit }, cancellationToken));

        State.Install(attempt);

        return attempt;
    }
}

internal sealed class HostProofTestPreparer : ICommandBatchPreparer, IDisposable
{
    internal Func<IList<IUpdateEntry>, IUpdateAdapter, IEnumerable<ModificationCommandBatch>>? Prepare { get; set; }
    internal IEnumerable<ModificationCommandBatch> Result { get; set; } = Array.Empty<ModificationCommandBatch>();
    internal object? Entries { get; private set; }
    internal object? Adapter { get; private set; }
    internal object? Commands { get; private set; }
    internal bool More { get; private set; }
    internal int Resets { get; private set; }
    internal int Disposals { get; private set; }
    internal Task ResetTask { get; } = Task.CompletedTask;

    public IEnumerable<ModificationCommandBatch> BatchCommands(
        IList<IUpdateEntry> entries,
        IUpdateAdapter updateAdapter
    )
    {
        Entries = entries;
        Adapter = updateAdapter;

        return Prepare?.Invoke(entries, updateAdapter) ?? Result;
    }

    public IEnumerable<ModificationCommandBatch> CreateCommandBatches(
        IEnumerable<IReadOnlyModificationCommand> commandSet,
        bool moreCommandSets
    )
    {
        Commands = commandSet;
        More = moreCommandSets;

        return Result;
    }

    public void ResetState() => Resets++;

    public Task ResetStateAsync(
        CancellationToken cancellationToken
    )
    {
        Resets++;

        return ResetTask;
    }

    public void Dispose() => Disposals++;
}

internal sealed class HostProofTestExecutor : IBatchExecutor, IDisposable
{
    internal int Calls { get; private set; }
    internal int Disposals { get; private set; }
    internal Action? BeforeReturn { get; set; }
    internal IEnumerable<ModificationCommandBatch>? Batches { get; private set; }
    internal IRelationalConnection? Connection { get; private set; }
    internal CancellationToken Token { get; private set; }
    internal Task<int> ResultTask { get; set; } = Task.FromResult(17);

    public int Execute(
        IEnumerable<ModificationCommandBatch> commandBatches,
        IRelationalConnection connection
    )
    {
        Capture(commandBatches, connection, CancellationToken.None);

        return 17;
    }

    public Task<int> ExecuteAsync(
        IEnumerable<ModificationCommandBatch> commandBatches,
        IRelationalConnection connection,
        CancellationToken cancellationToken
    )
    {
        Capture(commandBatches, connection, cancellationToken);

        return ResultTask;
    }

    public void Dispose() => Disposals++;

    private void Capture(
        IEnumerable<ModificationCommandBatch> batches,
        IRelationalConnection connection,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        Batches = batches;
        Connection = connection;
        Token = cancellationToken;
        BeforeReturn?.Invoke();
    }
}

internal sealed class HostProofTestOwner : GraphHostProofSaveOwner
{
    internal int Begins { get; private set; }
    internal int Ends { get; private set; }
    internal Exception? Primary { get; private set; }
    internal List<Exception> Cleanup { get; } = [];
    internal Exception? ValidationFailure { get; init; }
    internal Exception? EndFailure { get; init; }

    internal override void ValidateFrame(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IRelationalConnection connection
    )
    {
        rental.Validate();

        if (ValidationFailure is { } failure)
        {
            throw failure;
        }
    }

    internal override void BeginEfChild() => Begins++;

    internal override void EndEfChild()
    {
        Ends++;

        if (EndFailure is { } failure)
        {
            throw failure;
        }
    }

    internal override void RecordPrimary(
        Exception primary
    ) => Primary = primary;

    internal override void RecordCleanup(
        Exception cleanup
    ) => Cleanup.Add(cleanup);
}
