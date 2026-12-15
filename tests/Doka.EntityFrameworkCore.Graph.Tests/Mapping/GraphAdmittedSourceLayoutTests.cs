namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks actual auxiliary owner images without fabricating principal populations.</summary>
public sealed partial class GraphAdmittedSourceLayoutTests
{
    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    /// <summary>Declares actual simple-edge auxiliary chains with opaque and complete owner controls.</summary>
    internal static void Configure(
        ModelBuilder model,
        bool installed,
        bool complete
    )
    {
        ConfigureImageTables(model);

        model
            .Entity<ImageDuration>()
            .Property(row => row.Duration)
            .HasConversion(value => value.Ticks, value => TimeSpan.FromTicks(value));

        foreach (var type in new[] { typeof(ImageWindow), typeof(ImageRule), typeof(ImageDuration) })
        {
            if (complete)
            {
                model
                    .Entity(type)
                    .Ignore("Owner");

                model
                    .Entity(type)
                    .Property<int>("OwnerFirst");

                model
                    .Entity(type)
                    .Property<int>("OwnerSecond");

                model
                    .Entity(type)
                    .Property<EdgeKind>("OwnerKind")
                    .HasConversion<byte>();
            }
            else
            {
                model
                    .Entity(type)
                    .Property<SimpleEdgeKey<int>>("Owner")
                    .HasConversion(
                        new ValueConverter<SimpleEdgeKey<int>, string>(value => Encode(value), value => Decode(value)))
                    .HasColumnType("varchar(80)")
                    .HasMaxLength(80);
            }
        }

        var shape = GraphKey.Components(
            (SimpleEdgeKey<int> key) => new
            {
                key.First,
                key.Second,
                key.Kind,
            },
            parts => new SimpleEdgeKey<int>(parts.First, parts.Second, parts.Kind));

        model.HasGraph<ImageGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<ImageNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<ImageEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ImageWindow>(window =>
                    {
                        if (complete)
                        {
                            window.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    First = EF.Property<int>(row, "OwnerFirst"),
                                    Second = EF.Property<int>(row, "OwnerSecond"),
                                    Kind = EF.Property<EdgeKind>(row, "OwnerKind"),
                                });
                        }
                        else
                        {
                            window.HasEdgeKey(row => row.Owner);
                        }

                        window.HasWindow(row => row.FromUtc, row => row.UntilUtc);
                    })
                    .Recurring<ImageRule>(rule =>
                    {
                        if (complete)
                        {
                            rule.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    First = EF.Property<int>(row, "OwnerFirst"),
                                    Second = EF.Property<int>(row, "OwnerSecond"),
                                    Kind = EF.Property<EdgeKind>(row, "OwnerKind"),
                                });
                        }
                        else
                        {
                            rule.HasEdgeKey(row => row.Owner);
                        }

                        rule
                            .HasRuleKey(row => row.Id)
                            .OnClearDeleteRow()
                            .Read(row => new GraphRecurrence.UtcPeriodic(
                                new GraphTimeWindow(row.FromUtc, row.UntilUtc),
                                TimeSpan.FromDays(1),
                                new GraphRecurrenceBounds(1, null, null)))
                            .Exceptions<ImageExclusion>(exception => exception
                                .HasRuleKey(row => row.RuleId)
                                .HasWindow(row => row.FromUtc, row => row.UntilUtc));
                    }))
                .Durations(
                    ImageGraph.Travel,
                    duration => duration.Segments<ImageDuration>(section =>
                    {
                        if (complete)
                        {
                            section.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    First = EF.Property<int>(row, "OwnerFirst"),
                                    Second = EF.Property<int>(row, "OwnerSecond"),
                                    Kind = EF.Property<EdgeKind>(row, "OwnerKind"),
                                });
                        }
                        else
                        {
                            section.HasEdgeKey(row => row.Owner);
                        }

                        section
                            .HasWindow(row => row.FromUtc, row => row.UntilUtc)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.Duration);
                    })));

            if (installed)
            {
                graph.UseInstalledWorksets("ImageIW");
            }
        });
    }

    private static void ConfigureImageTables(
        ModelBuilder model
    )
    {
        model
            .Entity<ImageNode>()
            .ToTable("ImageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ImageEdge>()
            .ToTable("ImageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ImageEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<ImageEdge>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<ImageWindow>()
            .ToTable("ImageWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageRule>()
            .ToTable("ImageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageExclusion>()
            .ToTable("ImageExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageDuration>()
            .ToTable("ImageDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageDuration>()
            .Property(row => row.Kind)
            .HasConversion<byte>();
    }

    /// <summary>Provides an opaque whole-key encoder; metadata never invokes it to invent inverse components.</summary>
    public static string Encode(
        SimpleEdgeKey<int> value
    ) => value.First.ToString(CultureInfo.InvariantCulture)
        + "|"
        + value.Second.ToString(CultureInfo.InvariantCulture)
        + "|"
        + ((int)value.Kind).ToString(CultureInfo.InvariantCulture);

    /// <summary>Restores test data only; image selection uses declared metadata rather than this function.</summary>
    public static SimpleEdgeKey<int> Decode(
        string value
    )
    {
        var parts = value.Split('|');

        return new SimpleEdgeKey<int>(
            int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture),
            (EdgeKind)int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    /// <summary>Declares a simple graph with opaque and complete component owner controls.</summary>
    public sealed class ImageGraph : GraphAccess<long, int>
    {
        /// <summary>Gets the actual duration profile.</summary>
        public static GraphDurations Travel { get; } = new("image");
    }

    /// <summary>Provides mapped node identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageNode
    {
        /// <summary>Gets or sets node identity.</summary>
        public int Id { get; set; }
    }

    /// <summary>Provides an actual simple-edge parent with a separate physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageEdge
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets source identity.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets target identity.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets structural kind.</summary>
        public EdgeKind Kind { get; set; }
    }

    /// <summary>Provides a real edge-owned window.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageWindow
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an opaque edge owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets inclusive start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets exclusive end.</summary>
        public DateTime UntilUtc { get; set; }
    }

    /// <summary>Provides an actual edge-owned recurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageRule
    {
        /// <summary>Gets or sets physical and recurrence identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an opaque edge owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets first start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets first end.</summary>
        public DateTime UntilUtc { get; set; }
    }

    /// <summary>Provides a deeper child of the declared recurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageExclusion
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual recurrence owner.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets inclusive start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets exclusive end.</summary>
        public DateTime UntilUtc { get; set; }
    }

    /// <summary>Provides an actual edge-owned duration child.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageDuration
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an opaque edge owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets inclusive start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets exclusive end.</summary>
        public DateTime UntilUtc { get; set; }

        /// <summary>Gets or sets duration kind.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets nonnegative duration.</summary>
        public TimeSpan Duration { get; set; }
    }
}
