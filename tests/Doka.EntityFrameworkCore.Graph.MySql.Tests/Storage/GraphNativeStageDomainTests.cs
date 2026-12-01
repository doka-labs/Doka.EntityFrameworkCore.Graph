namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires actual temporary images, original metadata and borrowed source lifetimes.</summary>
public sealed partial class GraphNativeStageDomainTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeStageDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses actual source families whose distinct wire and producer paths need native qualification.</summary>
    public static TheoryData<string, string> SourceProfiles => Cases(["varchar", "enum", "binary", "timestamp"]);

    /// <summary>Uses genuine native metadata completion, cleanup and callback schedules.</summary>
    public static TheoryData<string, string> Faults => Cases(
        ["wrapped", "suppressed", "rewrite", "dispose-source", "cancel", "cleanup"]);

    /// <summary>Cannot transfer schema authority through another actual owner or property reference.</summary>
    public static TheoryData<string, string> Lifetimes => Cases(
        ["frame", "binding", "layout", "field", "source-disposed", "table-disposed", "domains-disposed", "rollback"]);

    private static TheoryData<string, string> Cases(
        string[] modes
    )
    {
        var cases = new TheoryData<string, string>();
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var mode in modes)
            {
                cases.Add(target.Alias, mode);
            }
        }

        return cases;
    }

    private static GraphObservedRelationLayout Layout(
        GraphBinding binding
    )
    {
        var dependent = binding.Descriptor.Sources.Single(source => source.SourceKey is not null);

        return GraphWorksetDescriptor.ObservedLayout(binding.Descriptor, dependent, dependent.SourceKey!);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphObservedRelationLayout layout,
        MySqlGraphPhysicalSource.Range range,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
            frame,
            observation,
            binding,
            layout.Source,
            range.RequireLocator(frame, layout.Source.Metadata),
            layout
                .Fields
                .Select(field => field.Origin)
                .ToArray(),
            cancellationToken);
    }

    private static Type GraphType(
        string profile
    ) => profile switch
    {
        "binary" => typeof(StageGraph<byte[]>),
        "timestamp" => typeof(StageGraph<DateTime>),
        _ => typeof(StageGraph<string>),
    };

    private static void Configure(
        ModelBuilder model,
        string profile
    )
    {
        if (profile is "binary")
        {
            Configure<byte[]>(model, "varbinary(16)");
        }
        else if (profile is "timestamp")
        {
            Configure<DateTime>(model, "timestamp(6)");
        }
        else
        {
            Configure<string>(
                model,
                profile is "enum"
                    ? "enum('a','\u00e9','z')"
                    : "varchar(32)");
        }
    }

    private static void Configure<TKey>(
        ModelBuilder model,
        string columnType
    )
        where TKey : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_bin");

        model
            .Entity<StageNode<TKey>>()
            .ToTable("StageDomainNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StageNode<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StageNode<TKey>>()
            .Property(row => row.Value)
            .HasColumnType(columnType)
            .IsRequired();

        model
            .Entity<StageEdge<TKey>>()
            .ToTable("StageDomainEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StageEdge<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StageEdge<TKey>>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<StageEdge<TKey>>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<StageGraph<TKey>>(graph =>
        {
            graph
                .HasIdentity("stage.native.domains")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<StageNode<TKey>>(source => source.HasNodeKey(row => row.Value));
            graph.Edges<StageEdge<TKey>>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    /// <summary>Declares an actual principal canonical family for native stage observation.</summary>
    public sealed class StageGraph<TKey> : GraphAccess<long, TKey>
        where TKey : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class StageNode<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public required TKey Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class StageEdge<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public required StageNode<TKey> From { get; set; }
        public required StageNode<TKey> To { get; set; }
    }

    private sealed class ForgedMetadataReader : ForwardingDbDataReader
    {
        private readonly Exception? _cleanup;

        public ForgedMetadataReader(
            DbDataReader inner,
            Exception? cleanup
        )
            : base(inner)
        {
            _cleanup = cleanup;
        }

        public override string GetString(
            int ordinal
        ) => "forged native metadata";

        protected override async ValueTask DisposeReaderAsync()
        {
            await Inner.DisposeAsync();
            if (_cleanup is not null)
            {
                throw _cleanup;
            }
        }
    }
}
