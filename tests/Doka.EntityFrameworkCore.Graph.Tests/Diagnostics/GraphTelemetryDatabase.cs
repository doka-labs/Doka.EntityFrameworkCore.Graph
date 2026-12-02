namespace Doka.EntityFrameworkCore.Graph.Tests;

// WHY: Releasing it runs database I/O (closing the context and its in-memory database connection), which this code
// performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Runs public terminals against an actual isolated SQLite Host, with native command capture.</summary>
internal sealed class GraphTelemetryDatabase : IAsyncDisposable
{
    private GraphTelemetryDatabase(
        TelemetryContext context,
        CommandCapture commands
    )
    {
        Context = context;
        Commands = commands;
    }

    internal TelemetryContext Context { get; }
    internal CommandCapture Commands { get; }

    internal GraphScope<long, long, long> Scope => Context
        .Graph<TelemetryGraph>()
        .InGraph(1)
        .Structural();

    public ValueTask DisposeAsync() => Context.DisposeAsync();

    internal static async Task<GraphTelemetryDatabase> CreateAsync(
        CancellationToken cancellationToken
    )
    {
        var commands = new CommandCapture();
        var options = new DbContextOptionsBuilder<TelemetryContext>()
            .UseSqlite("Data Source=:memory:", static native => native.UseGraphs())

            // WHY: This fixture owns its observer and EF service lifetime, rather than creating
            // global cached provider profiles for per-test command recorders.
            .EnableServiceProviderCaching(false)
            .AddInterceptors(commands)
            .Options;

        var context = new TelemetryContext(options);

        try
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.AddRange(
                new TelemetryNode { Id = 1 },
                new TelemetryNode { Id = 2 },
                new TelemetryNode { Id = 3 });

            context.Add(
                new TelemetryEdge
                {
                    Id = 11,
                    Source = 1,
                    Target = 2,
                    Label = "private-payload-do-not-export",
                });

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
            commands.Sql.Clear();

            return new GraphTelemetryDatabase(context, commands);
        }
        catch
        {
            await context.DisposeAsync();

            throw;
        }
    }

    internal sealed class TelemetryContext : DbContext
    {
        public TelemetryContext(
            DbContextOptions<TelemetryContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<TelemetryNode>()
                .HasKey(row => row.Id);

            model
                .Entity<TelemetryNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<TelemetryEdge>()
                .HasKey(row => row.Id);

            model
                .Entity<TelemetryEdge>()
                .Property(row => row.Label)
                .HasMaxLength(80)
                .HasDefaultValue("edge");

            model.HasGraph<TelemetryGraph>(graph =>
            {
                graph
                    .HasIdentity("private-definition-do-not-export")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<TelemetryNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<TelemetryEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal sealed class TelemetryGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal sealed class TelemetryNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal sealed class TelemetryEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Label { get; set; } = "edge";
    }

    internal sealed class CommandCapture : DbCommandInterceptor
    {
        internal List<string> Sql { get; } = [];
        internal List<string?> ActivityNames { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Sql.Add(command.CommandText);
            ActivityNames.Add(Activity.Current?.OperationName);

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Sql.Add(command.CommandText);
            ActivityNames.Add(Activity.Current?.OperationName);

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default
        )
        {
            Sql.Add(command.CommandText);
            ActivityNames.Add(Activity.Current?.OperationName);

            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
