namespace Doka.Graph.Providers.Tests;

internal class ResultLookupContext<TKey> : DbContext
    where TKey : notnull
{
    private readonly ResultLookupProbe _probe;

    public ResultLookupContext(
        DbContextOptions options,
        ResultLookupProbe probe
    )
        : base(options)
    {
        _probe = probe;
    }

    protected virtual bool Installed => false;

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder
    ) => optionsBuilder.AddInterceptors(_probe);

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var nodes = model.Entity<ResultLookupNode<TKey>>();
        nodes
            .ToTable("LookupNodes")
            .HasKey(row => row.StorageId);

        nodes
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        if (typeof(TKey) == typeof(LookupCompositeKey))
        {
            nodes.Ignore(row => row.Key);
        }
        else
        {
            nodes
                .Property(row => row.Key)
                .ValueGeneratedNever();

            if (typeof(TKey) == typeof(LookupTextKey))
            {
                nodes
                    .Property<LookupTextKey>(nameof(ResultLookupNode<>.Key))
                    .HasConversion(
                        new ValueConverter<LookupTextKey, string>(
                            value => value.Value,
                            value => new LookupTextKey(value)))
                    .HasMaxLength(96)
                    .UseCollation(IdentityNativeCollation.For(Database.ProviderName));
            }
        }

        var edges = model.Entity<ResultLookupEdge<TKey>>();
        edges
            .ToTable("LookupEdges")
            .HasKey(row => row.Id);

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edges
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        edges
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<ResultLookupGraph<TKey>>(graph =>
        {
            graph
                .HasIdentity("providers.result-lookup")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            if (typeof(TKey) == typeof(LookupCompositeKey))
            {
                var key = GraphKey.Components(
                    (LookupCompositeKey value) => new
                    {
                        value.Part,
                        value.GuidPart,
                    },
                    parts => new LookupCompositeKey(parts.Part, parts.GuidPart));

                graph.Nodes<ResultLookupNode<TKey>>(node => node.HasNodeKey(
                    key,
                    row => new
                    {
                        row.Part,
                        row.GuidPart,
                    }));
            }
            else
            {
                graph.Nodes<ResultLookupNode<TKey>>(node => node.HasNodeKey(row => row.Key));
            }

            graph.Edges<ResultLookupEdge<TKey>>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            if (Installed)
            {
                graph.UseInstalledWorksets("LookupWork");
            }
        });
    }
}
