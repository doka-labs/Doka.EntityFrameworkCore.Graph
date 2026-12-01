namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    public static TheoryData<string, bool> ExecutionModes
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

    public static TheoryData<string, bool, bool> CompletionModes
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> LoggerGates
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> ReaderModes
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "sync");
                cases.Add(target.Alias, "async-complete");
                cases.Add(target.Alias, "async-pending");
            }

            return cases;
        }
    }

    /// <summary>Preserves the actual scoped logger under a private key and changes only test logging gates.</summary>
    private static (LoggerEpochContext Context, ServiceProvider Provider, CommandLoggerGate Gate) CreateLoggedContext(
        NativeDatabase database,
        bool creation,
        bool execution,
        IInterceptor? host = null
    )
    {
        using var routing = database.CreateContext();
        var options = new DbContextOptionsBuilder<LoggerEpochContext>();

        if (host is not null)
        {
            options.AddInterceptors(host);
        }

        options.UseMySql(
            routing.Database.GetConnectionString()!,
            database.Target.NativeVersion,
            native => native.UseGraphs());

        options.AddInterceptors(database.Probe);
        MySqlGraphHostProofTransactionObserver.Configure(options);
        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();

        // WHY: EF requires singleton interceptors in the external provider rather than options
        // when UseInternalServiceProvider is used. Keep the same actual materialization observer.
        services.AddSingleton<IInterceptor>(NativeCommandProbe.SharedMaterialization);
        var original = services.Single(descriptor => !descriptor.IsKeyedService
            && descriptor.ServiceType == typeof(IRelationalCommandDiagnosticsLogger));

        if (original.Lifetime is not ServiceLifetime.Scoped)
        {
            throw new InvalidOperationException("The actual native command logger must remain scoped.");
        }

        var key = new object();
        services.Remove(original);
        services.Add(
            original.ImplementationType is { } type
                ? ServiceDescriptor.DescribeKeyed(original.ServiceType, key, type, original.Lifetime)
                : ServiceDescriptor.DescribeKeyed(
                    original.ServiceType,
                    key,
                    (scope, _) => original.ImplementationFactory!(scope),
                    original.Lifetime));

        services.AddScoped<IRelationalCommandDiagnosticsLogger>(scope =>
        {
            var proxy = DispatchProxy.Create<IRelationalCommandDiagnosticsLogger, CommandLoggerGate>();

            // WHY: DispatchProxy.Create returns a generated subtype of CommandLoggerGate.
            // ReSharper disable once SuspiciousTypeConversion.Global
            var gate = (CommandLoggerGate)proxy;
            gate.Inner = scope.GetRequiredKeyedService<IRelationalCommandDiagnosticsLogger>(key);
            gate.Creation = creation;
            gate.Execution = execution;

            return proxy;
        });

        ((IDbContextOptionsExtension)options.Options.FindExtension<GraphOptionsExtension>()!).ApplyServices(services);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        options.UseInternalServiceProvider(provider);
        var context = new LoggerEpochContext(options.Options);
        database.TrackContext(context);

        // WHY: Native fault observation preserves this test gate as its exact scoped original.
        // Follow that explicit composition contract; never bypass arbitrary logger layers or errors.
        var diagnostics = Assert.IsType<IGraphHostProofCommandDiagnostics>(
            context.GetService<IRelationalCommandDiagnosticsLogger>(),
            exactMatch: false);

        var actual = Assert.IsType<CommandLoggerGate>(diagnostics.Original, exactMatch: false);
        var scopedServices = context.GetInfrastructure();
        Assert.Same(
            actual,
            GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(scopedServices));

        Assert.Same(scopedServices.GetRequiredKeyedService<IRelationalCommandDiagnosticsLogger>(key), actual.Inner);

        return (context, provider, actual);
    }

    /// <summary>Selects lifecycle observation through the existing declaration without claiming readiness.</summary>
    private static void ConfigureSelected(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.PrivateInstanceProofs(proof =>
            proof
                .Version()
                .ToTable("EpochInstanceProofs")));
    }

    /// <summary>Places the final bridge around Host callbacks while retaining native services.</summary>
    private static NativeContext CreateContext(
        NativeDatabase database,
        IInterceptor? host = null,
        bool trailing = false
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();

        if (!trailing
            && host is not null)
        {
            options.AddInterceptors(host);
        }

        database.ConfigureOptions(options, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(options);

        if (trailing && host is not null)
        {
            options.AddInterceptors(host);
        }

        var context = new NativeContext(options.Options)
        {
            Configuration = ConfigureSelected,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    /// <summary>Uses the selected model without adding a model-cache replacement to its external provider.</summary>
    public sealed class LoggerEpochContext : DbContext
    {
        public LoggerEpochContext(
            DbContextOptions<LoggerEpochContext> options
        )
            : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureSelected(modelBuilder);
    }

    /// <summary>Overrides only native logger gates while forwarding its actual interface calls in tests.</summary>
    public class CommandLoggerGate : DispatchProxy
    {
        internal IRelationalCommandDiagnosticsLogger Inner
        {
            get => field ?? throw new InvalidOperationException("The native logger proxy has not been initialized.");
            set;
        }

        internal bool Creation { get; set; }
        internal bool Execution { get; set; }
        internal Dictionary<string, int> Calls { get; } = new(StringComparer.Ordinal);

        /// <inheritdoc />
        protected override object? Invoke(
            MethodInfo? targetMethod,
            object?[]? args
        )
        {
            var method = targetMethod
                ?? throw new InvalidOperationException("The test proxy requires its real method.");

            Calls[method.Name] = Calls.GetValueOrDefault(method.Name) + 1;

            if (method.Name is "ShouldLogCommandCreate")
            {
                return Creation;
            }

            if (method.Name is "ShouldLogCommandExecute")
            {
                return Execution;
            }

            try
            {
                return method.Invoke(Inner, args);
            }
            catch (TargetInvocationException invocation) when (invocation.InnerException is { } original)
            {
                // WHY: Test reflection must not manufacture a wrapper around a real native/Host
                // exception while the production adapter's unchanged-object contract is being checked.
                GraphReadCleanup.Throw(original);

                throw;
            }
        }
    }

    /// <summary>Runs a real nested Host fault from command creation while execution callbacks are gated off.</summary>
    private sealed class CreationReenteringHostFault : DbCommandInterceptor
    {
        private bool _entered;
        internal DbContext? Other { get; set; }
        internal string Trigger { get; init; } = ReenteringHostFault.GraphInsert;
        internal Exception? Swallowed { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (!_entered
                && result.CommandText == Trigger
                && Other is { } other)
            {
                _entered = true;

                try
                {
                    other.Database.ExecuteSqlRaw("SELECT `MissingEpochColumn` FROM `NativeGraphs`");
                }
                catch (Exception failure)
                {
                    Swallowed = failure;
                }
            }

            return result;
        }
    }

    /// <summary>Supplies a genuine already-open native transaction only when testing real suppression.</summary>
    private sealed class HostBeginObserver : DbTransactionInterceptor
    {
        internal DbTransaction? Replacement { get; set; }
        internal int Starts { get; private set; }
        internal int Started { get; private set; }

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            Starts++;

            return ValueTask.FromResult(
                Replacement is { } native
                    ? InterceptionResult<DbTransaction>.SuppressWithResult(native)
                    : result);
        }

        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        )
        {
            Started++;

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Fails actual EF child cleanup once, leaving the Graph marker's later compensation available.</summary>
    private sealed class SavepointCleanupFaults : DbTransactionInterceptor
    {
        internal bool Armed { get; set; }
        internal bool RollbackObserved { get; private set; }
        internal bool ReleaseObserved { get; private set; }
        internal Exception RollbackFailure { get; } = new InvalidOperationException("EF child rollback failed.");
        internal Exception ReleaseFailure { get; } = new InvalidOperationException("EF child release failed.");

        public override InterceptionResult RollingBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && !RollbackObserved)
            {
                RollbackObserved = true;

                throw RollbackFailure;
            }

            return result;
        }

        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(RollingBackToSavepoint(transaction, eventData, result));

        public override InterceptionResult ReleasingSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && !ReleaseObserved)
            {
                ReleaseObserved = true;

                throw ReleaseFailure;
            }

            return result;
        }

        public override ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(ReleasingSavepoint(transaction, eventData, result));
    }
}
