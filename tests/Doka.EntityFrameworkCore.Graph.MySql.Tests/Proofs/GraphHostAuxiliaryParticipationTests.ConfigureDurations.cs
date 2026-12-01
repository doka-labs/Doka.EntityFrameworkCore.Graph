namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryParticipationTests
{
    private static void ConfigureDurations(
        ModelBuilder model
    )
    {
        ConfigureParents(model);
        model
            .Entity<Edge>()
            .ToTable("AuxiliaryEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Edge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Duration>()
            .ToTable("AuxiliaryDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Duration>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Duration>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model.HasGraph<DurationGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled));

            graph.Edges<Edge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromKey)
                .HasTarget(row => row.ToKey)
                .WhereSource(row => row.Enabled)
                .Durations(
                    DurationGraph.Travel,
                    duration => duration.Segments<Duration>(section => section
                        .HasEdgeKey(row => row.EdgeKey)
                        .WhereSource(row => row.Enabled)
                        .HasWindow(row => row.Start, row => row.End)
                        .HasKind(row => row.Kind)
                        .HasBaseDuration(row => row.Base)
                        .HasLinearOrigin(row => row.Origin)
                        .HasLinearRate(row => row.Change, row => row.Elapsed))));

            graph.HasHostReadProof<long>(
                "duration-domain",
                proof => proof
                    .FromInstance<OwnerEntity>()
                    .HostNodes<Parent>()
                    .Edges<Edge>()
                    .DurationSections<Duration>());
        });
    }

    private static void ConfigureAtomic(
        ModelBuilder model
    )
    {
        ConfigureParents(model);
        model
            .Entity<SimpleEdge>()
            .ToTable("AuxiliarySimpleEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SimpleEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleEdge>()
            .Property(row => row.Direction)
            .HasMaxLength(16)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<AtomicWindow>()
            .ToTable("AuxiliaryAtomicWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AtomicWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AtomicWindow>()
            .Property(row => row.Owner)
            .HasConversion(
                new ValueConverter<SimpleEdgeKey<long>, string>(
                    value => AtomicGraph.Encode(value),
                    value => AtomicGraph.Decode(value)))
            .HasMaxLength(96)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<AtomicGraph>(graph =>
        {
            graph.IsMixed();
            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled));

            graph.Edges<SimpleEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromKey)
                .HasTarget(row => row.ToKey)
                .HasKind(row => row.Direction, "outbound", "mutual")
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<AtomicWindow>(window => window
                        .HasEdgeKey(row => row.Owner)
                        .WhereSource(row => row.Enabled)
                        .HasWindow(row => row.Start, row => row.End))));

            graph.HasHostReadProof<long>(
                "atomic-domain",
                proof => proof
                    .FromInstance<OwnerEntity>()
                    .HostNodes<Parent>()
                    .Edges<SimpleEdge>()
                    .Windows<AtomicWindow>());
        });
    }

    /// <summary>Uses separate mapped instance, public node and physical row identities.</summary>
    public sealed class AuxiliaryGraph : GraphAccess<long, long>;

    /// <summary>
    /// Uses two inherited auxiliary levels with a physical rule identity distinct from its canonical key.
    /// </summary>
    public sealed class RuleGraph : GraphAccess<long, long>;

    /// <summary>Uses a named original edge as the independent parent of a duration profile.</summary>
    public sealed class DurationGraph : GraphAccess<long, long, long>
    {
        /// <summary>Identifies the explicitly configured duration profile.</summary>
        public static readonly GraphDurations Travel = new("travel");
    }

    /// <summary>Uses an opaque Host converter for an auxiliary simple-edge owner.</summary>
    public sealed class AtomicGraph : GraphAccess<long, long>
    {
        /// <summary>Encodes the Host representation with reversed hexadecimal endpoint positions.</summary>
        /// <param name="value">The complete typed canonical owner.</param>
        /// <returns>The reversible Host storage value.</returns>
        public static string Encode(
            SimpleEdgeKey<long> value
        ) => FormattableString.Invariant($"v:{(int)value.Kind}:{value.Second:X}:{value.First:X}");

        /// <summary>Decodes only the Host-owned representation through its actual configured converter.</summary>
        /// <param name="value">The stored Host value.</param>
        /// <returns>The complete typed canonical owner.</returns>
        public static SimpleEdgeKey<long> Decode(
            string value
        )
        {
            var parts = value.Split(':');

            if (parts is not ["v", _, _, _])
            {
                throw new ArgumentException("The Host owner value has an invalid complete shape.", nameof(value));
            }

            return new SimpleEdgeKey<long>(
                long.Parse(parts[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                long.Parse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                (EdgeKind)int.Parse(parts[1], CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Stores the actual selected mapped proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OwnerEntity
    {
        /// <summary>Gets or sets the complete graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the selected Host version.</summary>
        public long Version { get; set; }

        /// <summary>Gets or sets the independent selected Host incarnation.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Stores a scoped parent independently of its public node key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Parent
    {
        /// <summary>Gets or sets the complete physical primary key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node key referenced by interval rows.</summary>
        public long NodeKey { get; set; }

        /// <summary>Gets or sets ordinary parent source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores interval rows with no independent graph-scope column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window
    {
        /// <summary>Gets or sets the complete physical primary key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the optional explicitly mapped graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the declared canonical parent node identity.</summary>
        public long ParentKey { get; set; }

        /// <summary>Gets or sets ordinary child source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive lower interval bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive upper interval bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Stores recurrence owners whose complete graph scope is inherited from their nodes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical rule identity referenced by exception intervals.</summary>
        public long RuleKey { get; set; }

        /// <summary>Gets or sets the canonical parent node key.</summary>
        public long ParentKey { get; set; }

        /// <summary>Gets or sets ordinary rule source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the first available interval's start.</summary>
        public DateTime FirstFrom { get; set; }

        /// <summary>Gets or sets the first available interval's end.</summary>
        public DateTime FirstUntil { get; set; }

        /// <summary>Gets or sets the elapsed repeat period.</summary>
        public TimeSpan Period { get; set; }
    }

    /// <summary>Stores an exception interval with no direct graph or node address.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RuleWindow
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the declared canonical recurrence owner.</summary>
        public long RuleKey { get; set; }

        /// <summary>Gets or sets ordinary exception source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive lower interval bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive upper interval bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Stores a named original with explicit graph scope and ordinary source participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        /// <summary>Gets or sets the actual original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node key.</summary>
        public long FromKey { get; set; }

        /// <summary>Gets or sets the target node key.</summary>
        public long ToKey { get; set; }

        /// <summary>Gets or sets ordinary original source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores finite duration rows whose graph scope is inherited from their named original.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Duration
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the declared canonical edge owner.</summary>
        public long EdgeKey { get; set; }

        /// <summary>Gets or sets ordinary duration source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive departure bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive departure bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets the finite duration section kind.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets the reference duration.</summary>
        public TimeSpan Base { get; set; }

        /// <summary>Gets or sets the reference instant for a linear section.</summary>
        public DateTime Origin { get; set; }

        /// <summary>Gets or sets the signed rate numerator.</summary>
        public long Change { get; set; }

        /// <summary>Gets or sets the positive elapsed-tick denominator.</summary>
        public long Elapsed { get; set; }
    }

    /// <summary>Stores actual mixed simple originals with custom textual structural-kind constants.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleEdge
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the first canonical endpoint.</summary>
        public long FromKey { get; set; }

        /// <summary>Gets or sets the second canonical endpoint.</summary>
        public long ToKey { get; set; }

        /// <summary>Gets or sets the custom mapped structural kind.</summary>
        public string Direction { get; set; } = string.Empty;

        /// <summary>Gets or sets ordinary original participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores an auxiliary row whose complete owner is one converted atomic property.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AtomicWindow
    {
        /// <summary>Gets or sets the complete physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the typed atomic canonical owner.</summary>
        public SimpleEdgeKey<long> Owner { get; set; }

        /// <summary>Gets or sets ordinary child participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the inclusive availability bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive availability bound.</summary>
        public DateTime? End { get; set; }
    }
}
