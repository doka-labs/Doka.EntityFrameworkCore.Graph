namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies automatic interception against actual scoped services and native logger behavior.</summary>
public sealed partial class GraphHostProofNormalPathTests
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
}
