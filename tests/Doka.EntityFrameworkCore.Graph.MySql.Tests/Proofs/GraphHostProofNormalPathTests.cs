namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies automatic interception against actual scoped services and native logger behavior.</summary>
public sealed class GraphHostProofNormalPathTests
{
    private static readonly string[] s_expectedStringFirstExecutingSecondExecutingFirstExecutedSecondExecuted =
        ["first:executing", "second:executing", "first:executed", "second:executed"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphHostProofNormalPathTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> Selections
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> FaultCallbacks
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false, false);
                cases.Add(targets[index].Alias, false, true);
                cases.Add(targets[index].Alias, true, false);
                cases.Add(targets[index].Alias, true, true);
            }

            return cases;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildServiceProvider_CustomOriginalTypeOrFactory_StaysLazyScopedAndDisposedOnce(
        bool factory
    )
    {
        // Arrange
        var construction = new ConstructionProbe();
        var requests = new List<Type>();
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddSingleton(construction);

        if (factory)
        {
            registrations.AddScoped<IRelationalCommandDiagnosticsLogger>(provider =>
                new ProbeOriginal(provider.GetRequiredService<ConstructionProbe>()));
        }
        else
        {
            registrations.AddScoped<IRelationalCommandDiagnosticsLogger, ProbeOriginal>();
        }

        Type[] forbidden = [typeof(ICurrentDbContext), typeof(IModel), typeof(IRelationalConnection)];

        foreach (var type in forbidden)
        {
            registrations.Add(
                ServiceDescriptor.Scoped(
                    type,
                    _ =>
                    {
                        requests.Add(type);

                        throw new InvalidOperationException("Construction requested " + type.Name);
                    }));
        }

        var registration = new MySqlGraphHostProofRegistration();
        registration.ApplyServices(registrations);
        registration.ApplyServices(registrations);
        ProbeOriginal? original;
        bool returned;
        int before;

        // Act
        using (var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        {
            using var scope = provider.CreateScope();
            var wrapper = scope.ServiceProvider.GetRequiredService<IRelationalCommandDiagnosticsLogger>();
            before = construction.Constructors;
            returned = wrapper.ShouldLogCommandExecute(DateTimeOffset.UtcNow);
            original = GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(
                    scope.ServiceProvider)
                as ProbeOriginal;
        }

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(1, construction.Constructors);
        Assert.Equal(1, construction.Disposals);
        Assert.False(returned);
        Assert.Equal(
            1,
            Assert.IsType<ProbeOriginal>(original)
                .ExecuteChecks);

        Assert.Empty(requests);
    }

    [Theory]
    [MemberData(nameof(Selections))]
    public async Task Aggregate_ActualModelSelection_PreservesCommandAggregationAndOriginalLoggerSuppression(
        string target,
        bool selected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database, selected);
        var services = ((IInfrastructure<IServiceProvider>)context).Instance;
        var original = GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(services);
        var wrapper = context.GetService<IInterceptors>();
        var logger = context.GetService<IRelationalCommandDiagnosticsLogger>();
        var observedAt = DateTimeOffset.UtcNow;

        // Act
        var host = original.Interceptors?.Aggregate<IDbCommandInterceptor>();
        var commands = wrapper.Aggregate<IDbCommandInterceptor>();
        var result = await context.Database.ExecuteSqlRawAsync("DO 1", cancellationToken);
        var createEnabled = logger.ShouldLogCommandCreate(observedAt);
        var executeEnabled = logger.ShouldLogCommandExecute(observedAt);

        // Assert
        Assert.Same(host, commands);
        Assert.Equal(
            selected,
            !GraphModelMapping.GetHostProofIndex(context.Model)
                .IsEmpty);

        Assert.Same(wrapper, original.Interceptors);
        Assert.Same(original.Interceptors, logger.Interceptors);
        Assert.Equal(original.ShouldLogCommandCreate(observedAt), createEnabled);
        Assert.Equal(original.ShouldLogCommandExecute(observedAt), executeEnabled);
        Assert.Equal(0, result);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Fact]
    public void GetRequiredService_RelationalDiWithoutANativeProvider_PreservesARealNullHostCommandAggregate()
    {
        // Arrange
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddScoped<IDbContextOptions>(_ => new DbContextOptionsBuilder().Options);
        new EntityFrameworkRelationalServicesBuilder(registrations).TryAddCoreServices();
        var original = registrations.Single(item => !item.IsKeyedService
            && item.ServiceType == typeof(IInterceptors));

        GraphHostProofServiceRegistration.WrapServices(
            registrations,
            typeof(MySqlGraphHostProofRegistration),
            MySqlGraphOperationQualification.ProviderName);

        GraphHostProofServiceRegistration.WrapCommandDiagnostics(
            registrations,
            static services => new MySqlGraphHostProofCommandDiagnostics(services));

        using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        // Act
        var interceptors = scope.ServiceProvider.GetRequiredService<IInterceptors>();
        var aggregate = interceptors.Aggregate<IDbCommandInterceptor>();
        var logger = scope.ServiceProvider.GetRequiredService<IRelationalCommandDiagnosticsLogger>();

        // Assert
        Assert.Same(
            original,
            registrations.Single(item => !item.IsKeyedService
                && item.ServiceType == typeof(IInterceptors)));

        Assert.Null(aggregate);
        Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(logger);
    }

    [Theory]
    [InlineData("preparer")]
    [InlineData("executor")]
    [InlineData("logger")]
    public void Original_ASelfResolvingOriginalFactory_IsRejectedBeforeAWrapperCanCacheItself(
        string service
    )
    {
        // Arrange
        IServiceCollection registrations = new ServiceCollection();
        var contract = service switch
        {
            "preparer" => typeof(ICommandBatchPreparer),
            "executor" => typeof(IBatchExecutor),
            _ => typeof(IRelationalCommandDiagnosticsLogger),
        };

        registrations.Add(ServiceDescriptor.Scoped(contract, provider => provider.GetRequiredService(contract)));
        var requests = 0;
        registrations.AddScoped<ICurrentDbContext>(_ =>
        {
            requests++;

            throw new InvalidOperationException("Original resolution must not request a context.");
        });

        new MySqlGraphHostProofRegistration().ApplyServices(registrations);
        using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        object? returned = null;

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Resolve only the proposed original. Calling its forwarding methods would make
            // the unfixed regression unsafe instead of producing a controlled failing assertion.
            returned = service switch
            {
                "preparer" => GraphHostProofServiceRegistration

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .Original<ICommandBatchPreparer>(scope.ServiceProvider),
                "executor" => GraphHostProofServiceRegistration

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .Original<IBatchExecutor>(scope.ServiceProvider),
                _ => GraphHostProofServiceRegistration

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .Original<IRelationalCommandDiagnosticsLogger>(scope.ServiceProvider),
            };
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
        Assert.Null(returned);
        Assert.Equal(0, requests);
    }

    [Theory]
    [MemberData(nameof(Selections))]
    public async Task
        ExecuteNonQueryAsync_ExplicitHostNullAggregate_ObservesActualForeignConnectionFaultsWithoutAModelArgument(
            string target,
            bool canceled
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var empty = CreateContext(database, false, noHostCommands: true);
        await using var owner = CreateContext(database, true);
        var logger = empty.GetService<IRelationalCommandDiagnosticsLogger>();
        await empty.Database.ExecuteSqlRawAsync("DO 1", cancellationToken);
        var warmedAt = DateTimeOffset.UtcNow;
        var aggregate = empty
            .GetService<IInterceptors>()
            .Aggregate<IDbCommandInterceptor>();

        var originalSuppressed = !logger.ShouldLogCommandExecute(warmedAt);
        await using var transaction = await owner.Database.BeginTransactionAsync(cancellationToken);
        var connection = owner.GetService<IRelationalConnection>();
        var native = connection.DbConnection;
        var authority = MySqlGraphSessionLease.PeekAuthority(native);
        var command = owner
            .GetService<IRawSqlCommandBuilder>()
            .Build(
                canceled
                    ? "DO 1"
                    : "SELECT dg_missing_normal_path_column");

        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (canceled)
        {
            await operation.CancelAsync();
        }

        var arguments = new RelationalCommandParameterObject(
            connection,
            null,
            null,
            null,
            logger,
            CommandSource.ExecuteSqlRaw);

        // Act
        var error = await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(arguments, operation.Token));
        var retired = authority?.IsRetired;
        var stillOwned = ReferenceEquals(connection.CurrentTransaction, transaction);
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Null(aggregate);
        Assert.True(originalSuppressed);
        Assert.NotSame(native, empty.Database.GetDbConnection());
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(retired);
        Assert.True(stillOwned);

        if (canceled)
        {
            Assert.Equal(
                operation.Token,
                Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.IsType<MySqlException>(error);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Aggregate_ModelConstruction_CanExecuteARealModelLessCommandWithoutInterceptorReentry(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var options = new DbContextOptionsBuilder<ModelRouteContext>();
        options.UseMySql(
            ConnectionString(database),
            database.Target.NativeVersion,
            provider => provider.UseGraphs());

        await using var context = new ModelRouteContext(options.Options);
        database.TrackContext(context);

        // Act
        var model = context.Model;
        var aggregate = context
            .GetService<IInterceptors>()
            .Aggregate<IDbCommandInterceptor>();

        // Assert
        Assert.Equal(1, context.ModelCommands);
        Assert.Equal(0, context.CommandResult);
        Assert.False(
            GraphModelMapping.GetHostProofIndex(model)
                .IsEmpty);

        Assert.Same(
            context
                .GetService<IRelationalCommandDiagnosticsLogger>()
                .Interceptors
                ?.Aggregate<IDbCommandInterceptor>(),
            aggregate);

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection()));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SaveChangesAsync_FirstOrdinary_SaveWithEmptyProofIndexKeepsNativeGeneratedValuesAndNoEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (101)", cancellationToken);
        }

        await using var context = CreateContext(database, false);
        var node = new NativeNode
        {
            GraphId = 101,
            Id = 11,
            Enabled = true,
            Payload = "ordinary",
        };

        context.Add(node);

        // Act
        var written = await context.SaveChangesAsync(cancellationToken);
        var count = await context
            .Set<NativeNode>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, written);
        Assert.True(node.StorageId > 0);
        Assert.Equal(1, count);
        Assert.True(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .IsEmpty);

        Assert.Same(
            context
                .GetService<IRelationalCommandDiagnosticsLogger>()
                .Interceptors
                ?.Aggregate<IDbCommandInterceptor>(),
            context
                .GetService<IInterceptors>()
                .Aggregate<IDbCommandInterceptor>());

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection()));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandCanceledAsync_OriginalAsyncFaultTaskAndEveryArgument_AreForwardedExactly(
        bool canceled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var original = new ProbeOriginal(new ConstructionProbe()) { FaultTask = completion.Task };
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddScoped<IRelationalCommandDiagnosticsLogger>(_ => original);
        new MySqlGraphHostProofRegistration().ApplyServices(registrations);
        await using var provider = registrations.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });

        using var scope = provider.CreateScope();
        var wrapper = scope.ServiceProvider.GetRequiredService<IRelationalCommandDiagnosticsLogger>();
        var options = new DbContextOptionsBuilder<NativeContext>();
        options.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        await using var context = new NativeContext(options.Options);
        var connection = context.GetService<IRelationalConnection>();
        await using var command = connection.DbConnection.CreateCommand();
        var commandId = Guid.NewGuid();
        var connectionId = Guid.NewGuid();
        var failure = new InvalidOperationException("Native callback failure.");
        var started = DateTimeOffset.UtcNow;
        var duration = TimeSpan.FromTicks(17);
        Task? returned = null;
        bool completedEarly;

        // Act
        try
        {
            returned = canceled
                ? wrapper.CommandCanceledAsync(
                    connection,
                    command,
                    "DO 1",
                    context,
                    DbCommandMethod.ExecuteNonQuery,
                    commandId,
                    connectionId,
                    started,
                    duration,
                    CommandSource.ExecuteSqlRaw,
                    cancellationToken)
                : wrapper.CommandErrorAsync(
                    connection,
                    command,
                    "DO 1",
                    context,
                    DbCommandMethod.ExecuteNonQuery,
                    commandId,
                    connectionId,
                    failure,
                    started,
                    duration,
                    CommandSource.ExecuteSqlRaw,
                    cancellationToken);

            completedEarly = returned.IsCompleted;
            completion.SetResult();
            await returned.WaitAsync(cancellationToken);
        }
        finally
        {
            completion.TrySetResult();

            if (returned is not null)
            {
                _ = await Record.ExceptionAsync(() => returned.WaitAsync(cancellationToken));
            }
        }

        // Assert
        Assert.Same(completion.Task, returned);
        Assert.False(completedEarly);
        Assert.Equal(
            [
                connection,
                command,
                "DO 1",
                context,
                DbCommandMethod.ExecuteNonQuery,
                commandId,
                connectionId,
                canceled
                    ? null
                    : failure,
                started,
                duration,
                CommandSource.ExecuteSqlRaw,
                cancellationToken,
            ],
            original.FaultArguments);

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(connection.DbConnection));
    }

    [Theory]
    [MemberData(nameof(FaultCallbacks))]
    public async Task ExecuteNonQueryAsync_NativeEpochFault_IsObservedBeforeAThrowingHostCallback(
        string target,
        bool canceled,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var expected = new InvalidOperationException("The Host fault callback failed.");
        var observer = new ThrowingFaultHost(expected);
        await using var context = CreateContext(database, true, host: observer);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var connection = context.GetService<IRelationalConnection>();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection.DbConnection);
        observer.Authority = authority;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (canceled)
        {
            await operation.CancelAsync();

            if (!asynchronous)
            {
                // WHY: Synchronous EF commands have no operation-token argument. This Host
                // callback supplies a real cancellation to EF's public command catch path.
                observer.SynchronousCancellation = operation.Token;
            }
        }

        var command = context
            .GetService<IRawSqlCommandBuilder>()
            .Build(
                canceled
                    ? "DO 1"
                    : "SELECT dg_missing_normal_path_column");

        var arguments = new RelationalCommandParameterObject(
            connection,
            null,
            null,
            context,
            context.GetService<IRelationalCommandDiagnosticsLogger>(),
            CommandSource.ExecuteSqlRaw);

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(arguments, operation.Token))
            : Record.Exception(() => command.ExecuteNonQuery(arguments));

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Same(expected, error);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(observer.SawRetired);
        Assert.Equal(1, observer.Callbacks);

        if (!canceled)
        {
            Assert.IsType<MySqlException>(observer.NativeFailure);
        }

        if (asynchronous)
        {
            Assert.Equal(operation.Token, observer.CallbackToken);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsyncScope_AReusedPooledLogger_ObservesTheNewRentalsActualEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var connectionString = ConnectionString(database);
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddDbContextPool<PooledRouteContext>(
            options => options.UseMySql(
                connectionString,

                // WHY: All service-provider rentals finish before this test disposes the captured database owner.
                // ReSharper disable once AccessToDisposedClosure
                database.Target.NativeVersion,
                native => native.UseGraphs()),
            poolSize: 1);

        await using var provider = registrations.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });

        PooledRouteContext first;
        IRelationalCommandDiagnosticsLogger firstLogger;
        MySqlGraphHostProofAuthority? firstAuthority;
        GraphContextRental previousRental;

        await using (var scope = provider.CreateAsyncScope())
        {
            first = scope.ServiceProvider.GetRequiredService<PooledRouteContext>();
            firstLogger = first.GetService<IRelationalCommandDiagnosticsLogger>();
            previousRental = GraphContextRental.Capture(first, first.Model);
            await using var transaction = await first.Database.BeginTransactionAsync(cancellationToken);
            firstAuthority = MySqlGraphSessionLease.PeekAuthority(first.Database.GetDbConnection());
            await transaction.RollbackAsync(cancellationToken);
        }

        // Act
        await using var nextScope = provider.CreateAsyncScope();
        var next = nextScope.ServiceProvider.GetRequiredService<PooledRouteContext>();
        var nextLogger = next.GetService<IRelationalCommandDiagnosticsLogger>();
        await using var nextTransaction = await next.Database.BeginTransactionAsync(cancellationToken);
        var nextAuthority = MySqlGraphSessionLease.PeekAuthority(next.Database.GetDbConnection());
        var rentalError = Record.Exception(previousRental.Validate);
        var fault = await Record.ExceptionAsync(() => next.Database.ExecuteSqlRawAsync(
            "SELECT dg_missing_normal_path_column",
            cancellationToken));

        var retired = nextAuthority?.IsRetired;
        await nextTransaction.RollbackAsync(cancellationToken);

        // Assert
        var priorAuthority = Assert.IsType<MySqlGraphHostProofAuthority>(firstAuthority);

        Assert.Same(first, next);
        Assert.Same(firstLogger, nextLogger);
        Assert.NotSame(priorAuthority, nextAuthority);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(nextAuthority)
                .ObservedEfBirth);

        Assert.True(priorAuthority.IsRetired);
        Assert.True(retired);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(rentalError)
                .Code);

        Assert.IsType<MySqlException>(fault);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteNonQueryAsync_ExternalSharedProvider_KeepsScopedOriginalsAndObservesAForeignEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var options = new DbContextOptionsBuilder<NativeContext>();
        options.UseMySql(
            ConnectionString(database),
            database.Target.NativeVersion,
            native => native.UseGraphs());

        IServiceCollection registrations = new ServiceCollection();
        registrations.AddSingleton<IModelCacheKeyFactory, NativeModelCacheKeyFactory>();
        ((IDbContextOptionsExtension)options.Options.FindExtension<GraphOptionsExtension>()!)
            .ApplyServices(registrations);

        await using var provider = registrations.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });

        options.UseInternalServiceProvider(provider);
        await using var empty = new NativeContext(options.Options)
        {
            Configuration = NativeGraphDefinitions.ConfigureScalar,
            EngineVersion = database.Target.ServerVersion,
        };

        await using var owner = new NativeContext(options.Options)
        {
            Configuration = ConfigureSelected,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(empty);
        database.TrackContext(owner);
        var emptyLogger = empty.GetService<IRelationalCommandDiagnosticsLogger>();
        var ownerLogger = owner.GetService<IRelationalCommandDiagnosticsLogger>();
        await using var transaction = await owner.Database.BeginTransactionAsync(cancellationToken);
        var connection = owner.GetService<IRelationalConnection>();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection.DbConnection);
        var command = owner
            .GetService<IRawSqlCommandBuilder>()
            .Build("SELECT dg_missing_normal_path_column");

        // Act
        var error = await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(
            new RelationalCommandParameterObject(
                connection,
                null,
                null,
                null,
                emptyLogger,
                CommandSource.ExecuteSqlRaw),
            cancellationToken));

        var retired = authority?.IsRetired;
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        var emptyWrapper = Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(emptyLogger);
        var ownerWrapper = Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(ownerLogger);

        Assert.NotSame(emptyWrapper, ownerWrapper);
        Assert.NotSame(emptyWrapper.Original, ownerWrapper.Original);
        Assert.True(
            GraphModelMapping.GetHostProofIndex(empty.Model)
                .IsEmpty);

        Assert.False(
            GraphModelMapping.GetHostProofIndex(owner.Model)
                .IsEmpty);

        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(retired);
        Assert.IsType<MySqlException>(error);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Add_LateLoggerReplacement_CannotRemoveSelectedFaultObservationBeforeNativeSql(
        bool specificOriginal,
        bool beforeGraph
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>();
        var guard = new NativeOpenGuard();
        IServiceCollection native = new ServiceCollection();
        native.AddEntityFrameworkDokaMySql();
        var original = native.Single(item => !item.IsKeyedService
                    && item.ServiceType == typeof(IRelationalCommandDiagnosticsLogger))
                .ImplementationType
            ?? throw new InvalidOperationException("The native logger descriptor has no implementation type.");

        if (beforeGraph)
        {
            Replace();
        }

        options.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            provider => provider.UseGraphs());

        if (!beforeGraph)
        {
            Replace();
        }

        options.AddInterceptors(guard);
        using var context = new NativeContext(options.Options) { Configuration = ConfigureSelected };

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.Add(
                new NativeNode
                {
                    GraphId = 101,
                    Id = 11,
                    Enabled = true,
                });

            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChanges();
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(0, guard.Attempts);

        void Replace()
        {
            var core = options.Options.FindExtension<CoreOptionsExtension>() ?? new CoreOptionsExtension();
            ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                core.WithReplacedService(
                    typeof(IRelationalCommandDiagnosticsLogger),
                    typeof(HostReplacementLogger),
                    specificOriginal
                        ? original
                        : null));
        }
    }

    [Theory]
    [MemberData(nameof(Selections))]
    public async Task ExecuteScalarAsync_OriginalHostOrderScalarSuppressionAndResultReplacements_SurviveForwarding(
        string target,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var events = new List<string>();
        var first = new ResultHost("first", events, 5, 7);
        var second = new ResultHost("second", events, 6, 8);
        await using var context = CreateContext(database, true, host: first, secondHost: second);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var connection = context.GetService<IRelationalConnection>();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection.DbConnection);
        var logger = context.GetService<IRelationalCommandDiagnosticsLogger>();
        var original = GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(
            ((IInfrastructure<IServiceProvider>)context).Instance);

        var command = context
            .GetService<IRawSqlCommandBuilder>()
            .Build("SELECT dg_missing_suppressed_command");

        var arguments = new RelationalCommandParameterObject(
            connection,
            null,
            null,
            context,
            logger,
            CommandSource.ExecuteSqlRaw);

        // Act
        var result = asynchronous
            ? await command.ExecuteScalarAsync(arguments, cancellationToken)

            // WHY: The theory independently qualifies synchronous scalar dispatch and authority observation.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            : command.ExecuteScalar(arguments);

        var stillActive = authority?.IsRetired is false;
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(8L, Assert.IsType<long>(result));
        Assert.Equal(s_expectedStringFirstExecutingSecondExecutingFirstExecutedSecondExecuted, events);
        Assert.Equal(new object?[] { "unsuppressed", 6L }, first.Inputs);
        Assert.Equal(new object?[] { 5L, 7L }, second.Inputs);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(stillActive);
        Assert.Same(original.Interceptors, logger.Interceptors);
        Assert.Same(
            original.Interceptors?.Aggregate<IDbCommandInterceptor>(),
            context
                .GetService<IInterceptors>()
                .Aggregate<IDbCommandInterceptor>());

        var callbackCancellationToken = asynchronous
            ? cancellationToken
            : CancellationToken.None;

        Assert.Equal(new[] { callbackCancellationToken, callbackCancellationToken }, first.Tokens);
        Assert.Equal(new[] { callbackCancellationToken, callbackCancellationToken }, second.Tokens);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static NativeContext CreateContext(
        NativeDatabase database,
        bool selected,
        bool noHostCommands = false,
        IInterceptor? host = null,
        IInterceptor? secondHost = null
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();

        if (host is not null)
        {
            options.AddInterceptors(host);
        }

        if (secondHost is not null)
        {
            options.AddInterceptors(secondHost);
        }

        options.UseMySql(
            ConnectionString(database),
            database.Target.NativeVersion,
            provider => provider.UseGraphs());

        if (noHostCommands)
        {
            var core = options.Options.FindExtension<CoreOptionsExtension>() ?? new CoreOptionsExtension();

            // WHY: This explicit Host profile keeps its native suppression cache alive during
            // setup. It defines logger behavior; no elapsed-time performance assertion is made.
            ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                core.WithLoggingCacheTime(TimeSpan.FromDays(1)));
        }

        Action<IServiceCollection>? configureServices = noHostCommands
            ? static services => services.Replace(ServiceDescriptor.Scoped<IInterceptors, NativeNullInterceptors>())
            : null;

        database.UseOwnedServices(options, configureServices, observeSingletons: false);
        var context = new NativeContext(options.Options)
        {
            Configuration = selected
                ? ConfigureSelected
                : NativeGraphDefinitions.ConfigureScalar,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    private static string ConnectionString(
        NativeDatabase database
    )
    {
        using var routing = database.CreateContext();

        return routing.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The owned native database has no connection string.");
    }

    private static void ConfigureSelected(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.PrivateInstanceProofs(proof =>
            proof
                .Version()
                .ToTable("NormalPathInstanceProofs")));
    }

    private sealed class ConstructionProbe
    {
        internal int Constructors { get; set; }
        internal int Disposals { get; set; }
    }

    private sealed class ModelRouteContext : DbContext
    {
        public ModelRouteContext(
            DbContextOptions<ModelRouteContext> options
        )
            : base(options) { }

        internal int ModelCommands { get; private set; }
        internal int CommandResult { get; private set; }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            ConfigureSelected(modelBuilder);
            var connection = this.GetService<IRelationalConnection>();
            var logger = this.GetService<IRelationalCommandDiagnosticsLogger>();
            var command = this
                .GetService<IRawSqlCommandBuilder>()
                .Build("DO 1");

            CommandResult = command.ExecuteNonQuery(
                new RelationalCommandParameterObject(
                    connection,
                    null,
                    null,
                    null,
                    logger,
                    CommandSource.ExecuteSqlRaw));

            ModelCommands++;
        }
    }

    /// <summary>Uses one stable selected mapping while actual EF pooling supplies new context rentals.</summary>
    public sealed class PooledRouteContext : DbContext
    {
        /// <summary>Initializes the service with the borrowed Host context.</summary>
        /// <param name="options">The pool's fixed native provider options.</param>
        public PooledRouteContext(
            DbContextOptions<PooledRouteContext> options
        )
            : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureSelected(modelBuilder);
    }

    /// <summary>Supplies a replacement intent that forwards only through the preserved original contract.</summary>
    private sealed class HostReplacementLogger : MySqlGraphCommandDiagnosticsForwarder
    {
        private readonly IServiceProvider _services;

        public HostReplacementLogger(
            IServiceProvider services
        )
        {
            _services = services;
        }

        /// <inheritdoc />
        protected override IRelationalCommandDiagnosticsLogger Inner => GraphHostProofServiceRegistration
            .Original<IRelationalCommandDiagnosticsLogger>(_services);
    }

    private sealed class ProbeOriginal : MySqlGraphCommandDiagnosticsForwarder, IDisposable
    {
        private readonly ConstructionProbe _construction;

        public ProbeOriginal(
            ConstructionProbe construction
        )
        {
            _construction = construction;
            construction.Constructors++;
        }

        internal int ExecuteChecks { get; private set; }
        internal Task? FaultTask { get; init; }
        internal object?[] FaultArguments { get; private set; } = [];

        protected override IRelationalCommandDiagnosticsLogger Inner => throw new InvalidOperationException(
            "This test original has no unrequested underlying logger.");

        public void Dispose() => _construction.Disposals++;

        public override bool ShouldLogCommandExecute(
            DateTimeOffset now
        )
        {
            ExecuteChecks++;

            return false;
        }

        public override Task CommandErrorAsync(
            IRelationalConnection connection,
            DbCommand command,
            string logCommandText,
            DbContext? context,
            DbCommandMethod executeMethod,
            Guid commandId,
            Guid connectionId,
            Exception exception,
            DateTimeOffset startTime,
            TimeSpan duration,
            CommandSource commandSource,
            CancellationToken cancellationToken
        ) => CaptureFault(
        [
            connection, command, logCommandText, context, executeMethod, commandId, connectionId, exception,
            startTime, duration, commandSource, cancellationToken,
        ]);

        public override Task CommandCanceledAsync(
            IRelationalConnection connection,
            DbCommand command,
            string logCommandText,
            DbContext? context,
            DbCommandMethod executeMethod,
            Guid commandId,
            Guid connectionId,
            DateTimeOffset startTime,
            TimeSpan duration,
            CommandSource commandSource,
            CancellationToken cancellationToken
        ) => CaptureFault(
        [
            connection, command, logCommandText, context, executeMethod, commandId, connectionId, null,
            startTime, duration, commandSource, cancellationToken,
        ]);

        private Task CaptureFault(
            object?[] arguments
        )
        {
            // WHY: This oracle transfers an already-issued fault Task unchanged; observing cancellation would replace
            // the failure being tested.

            FaultArguments = arguments;

            return FaultTask ?? throw new InvalidOperationException("The test original needs an explicit fault Task.");
        }
    }

    private sealed class ThrowingFaultHost : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public ThrowingFaultHost(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal MySqlGraphHostProofAuthority? Authority { get; set; }
        internal CancellationToken? SynchronousCancellation { get; set; }
        internal int Callbacks { get; private set; }
        internal bool? SawRetired { get; private set; }
        internal Exception? NativeFailure { get; private set; }
        internal CancellationToken CallbackToken { get; private set; }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            if (SynchronousCancellation is { } cancellationToken)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            return result;
        }

        public override void CommandFailed(
            DbCommand command,
            CommandErrorEventData eventData
        ) => throw Capture(eventData.Exception, CancellationToken.None);

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        ) => throw Capture(eventData.Exception, cancellationToken);

        public override void CommandCanceled(
            DbCommand command,
            CommandEndEventData eventData
        ) => throw Capture(null, CancellationToken.None);

        public override Task CommandCanceledAsync(
            DbCommand command,
            CommandEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => throw Capture(null, cancellationToken);

        private Exception Capture(
            Exception? nativeFailure,
            CancellationToken cancellationToken
        )
        {
            Callbacks++;
            SawRetired = Authority?.IsRetired;
            NativeFailure = nativeFailure;
            CallbackToken = cancellationToken;

            return _failure;
        }
    }

    private sealed class NativeOpenGuard : DbConnectionInterceptor
    {
        internal int Attempts { get; private set; }

        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            Attempts++;

            throw new InvalidOperationException("The unsupported topology reached native opening.");
        }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(ConnectionOpening(connection, eventData, result));
    }

    private sealed class ResultHost
        : DbCommandInterceptor
    {
        private readonly long _completed;
        private readonly List<string> _events;
        private readonly string _name;
        private readonly long _supplied;

        public ResultHost(
            string name,
            List<string> events,
            long supplied,
            long completed
        )
        {
            _name = name;
            _events = events;
            _supplied = supplied;
            _completed = completed;
        }

        internal List<object?> Inputs { get; } = new(2);
        internal List<CancellationToken> Tokens { get; } = new(2);

        public override InterceptionResult<object> ScalarExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result
        ) => Executing(result, CancellationToken.None);

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(Executing(result, cancellationToken));

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public override object? ScalarExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            object? result
        ) => Executed(result, CancellationToken.None);

        public override ValueTask<object?> ScalarExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            object? result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult<object?>(Executed(result, cancellationToken));

        private InterceptionResult<object> Executing(
            InterceptionResult<object> result,
            CancellationToken cancellationToken
        )
        {
            _events.Add(_name + ":executing");
            Inputs.Add(
                result.HasResult
                    ? result.Result
                    : "unsuppressed");

            Tokens.Add(cancellationToken);

            return InterceptionResult<object>.SuppressWithResult(_supplied);
        }

        private long Executed(
            object? result,
            CancellationToken cancellationToken
        )
        {
            _events.Add(_name + ":executed");
            Inputs.Add(result);
            Tokens.Add(cancellationToken);

            return _completed;
        }
    }
}
