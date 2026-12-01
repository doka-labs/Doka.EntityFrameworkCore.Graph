namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphRawSourceLineageTests
{
    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<RawLineageInstance>()
            .ToTable("RawLineageGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RawLineageInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RawLineageNode>()
            .ToTable("RawLineageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RawLineageNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RawLineageEdge>()
            .ToTable("RawLineageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<RawLineageEdge>()
            .HasQueryFilter(row => row.Visible);

        model.HasGraph<RawLineageGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RawLineageInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<RawLineageNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<RawLineageEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Enabled);

                source.Costs(GraphCosts.Int64("zero"), cost => cost.Read(row => row.Cost));
            });
        });
    }

    private sealed class NullReadState
    {
        internal int Calls;
        internal Exception? Failure;
    }

    /// <summary>Uses the public null-conversion contract without changing converter expressions at runtime.</summary>
    public sealed class NullFallbackConverter : ValueConverter<int?, int>
    {
        public NullFallbackConverter()
            : base(
                value => value ?? -1,
                value => Read(value)) { }

        /// <summary>Gets the null-conversion behavior consumed by ordinary EF and the native model reader.</summary>
        public override bool ConvertsNulls => true;

        /// <summary>Reads the actual default provider value and records one model conversion.</summary>
        public static int? Read(
            int value
        )
        {
            if (s_nullReads.Value is { } state)
            {
                Interlocked.Increment(ref state.Calls);

                if (state.Failure is { } failure)
                {
                    throw failure;
                }
            }

            return value == 0
                ? 17
                : value;
        }
    }

    private sealed class TypedPointRedirect : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal int RewrittenCommands { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.Contains("`Id`", StringComparison.Ordinal))
            {
                return ValueTask.FromResult(result);
            }

            var points = command
                .Parameters
                .Cast<DbParameter>()
                .Where(parameter =>
                    parameter
                        .ParameterName
                        .TrimStart('@')
                        .StartsWith("doka_point_0_", StringComparison.Ordinal))
                .ToArray();

            if (points.Length != 0)
            {
                foreach (var point in points)
                {
                    point.Value = 102L;
                }

                Armed = false;
                RewrittenCommands++;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Keeps original graph identities injective despite an unrelated lossy physical locator.</summary>
    public sealed class RawLineageGraph : GraphAccess<long, int, long>;

    /// <summary>Selects only the declared derived source in one physical discriminator table.</summary>
    public sealed class TphRawLineageGraph : GraphAccess<long, int, long>;

    /// <summary>Supplies actual optional table-sharing ownership with an independently stored shared field.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RawLineagePrincipal : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineagePrincipal()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the shared physical key.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the principal-shared nullable field.</summary>
        public int? SharedNumber { get; set; }

        /// <summary>Gets or sets the optional dependent presence.</summary>
        public RawLineageEdge? Detail { get; set; }
    }

    /// <summary>Supplies a genuine derived discriminator branch without materializing any Host instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DerivedRawLineageEdge : RawLineageEdge;

    /// <summary>Supplies actual graph population storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RawLineageInstance : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineageInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies independent structural endpoint identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RawLineageNode : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineageNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the structural identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Maps several genuine native addresses to one model locator without merging graph identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class RawLineageEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public RawLineageEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the deliberately lossy physical locator.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independently injective logical original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source endpoint identity.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint identity.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets one actual scalar consumer input.</summary>
        public long Cost { get; set; }

        /// <summary>Gets or sets ordinary Host filter participation.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets graph source filter participation.</summary>
        public bool Enabled { get; set; }
    }
}
