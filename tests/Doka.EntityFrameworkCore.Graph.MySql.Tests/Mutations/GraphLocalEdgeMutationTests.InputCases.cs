namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Gets independent supplied-null/default/omitted cases on every selected native profile.</summary>
    public static TheoryData<string, int> InputCases
    {
        get
        {
            var data = new TheoryData<string, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, 0);
                data.Add(targets[index].Alias, 1);
                data.Add(targets[index].Alias, 2);
            }

            return data;
        }
    }

    /// <summary>Gets directed and undirected named originals, including self edges and explicit key zero.</summary>
    public static TheoryData<string, EdgeKind, bool> NamedCases
    {
        get
        {
            var data = new TheoryData<string, EdgeKind, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, EdgeKind.Directed, false);
                data.Add(targets[index].Alias, EdgeKind.Directed, true);
                data.Add(targets[index].Alias, EdgeKind.Undirected, false);
                data.Add(targets[index].Alias, EdgeKind.Undirected, true);
            }

            return data;
        }
    }

    /// <summary>Gets actual server SQL defaults and computed destinations independently of typed data roles.</summary>
    public static TheoryData<string, bool, bool> ServerCreationCases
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

    /// <summary>Gets native matching and conflicting explicit-null claims on every selected profile.</summary>
    public static TheoryData<string, bool> NullClaimCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets two independent selected-proof operation variants on every native profile.</summary>
    public static TheoryData<string, bool> ProofCases => GraphMutationRollbackTests.OriginalEffects;

    /// <summary>Gets unknown, outside-closure and protected canonical dependency-domain input variants.</summary>
    public static TheoryData<string, int> AffectedDomainCases => InputCases;

    /// <summary>Gets explicit native snapshot-isolation OFF and ON profiles on every selected server.</summary>
    public static TheoryData<string, bool> NativeSnapshotCases => GraphMutationRollbackTests.OriginalEffects;

    internal static void Configure(
        ModelBuilder model
    ) => ConfigureSource(model, writablePayload: true);

    private static void ConfigureSource(
        ModelBuilder model,
        bool writablePayload
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);

        // WHY: A nonzero server default distinguishes omission from an explicitly supplied CLR zero.
        model
            .Entity<NativeEdge>()
            .Property(row => row.TenantId)
            .HasDefaultValue(42L);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue("fallback")
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<LocalGraph>(graph =>
        {
            graph
                .HasIdentity("local.original.writer")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId)
                    .HasData(
                        OptionalData,
                        data =>
                        {
                            if (writablePayload)
                            {
                                data.MapOptional(value => value.Payload, row => row.Payload);
                            }

                            data.MapOptional(value => value.Tenant, row => row.TenantId);
                        });
            });
        });
    }

    private static void ConfigureRequired(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .IsRequired();

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null);
    }

    private static void ConfigureSqlDefault(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null)
            .HasDefaultValueSql("'sql-fallback'");
    }

    private static void ConfigureComputed(
        ModelBuilder model
    )
    {
        // WHY: A computed output is not a writable input role. The typed variant still maps
        // its independent tenant input and must not evaluate an unmapped payload getter.
        ConfigureSource(model, writablePayload: false);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null)
            .HasComputedColumnSql("CONCAT(`FromId`, ':', `ToId`)");
    }

    private static void ConfigureComputedDataAssignment(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null)
            .HasComputedColumnSql("CONCAT(`FromId`, ':', `ToId`)");
    }

    private static void ConfigureNamed(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<LocalOriginal>()
            .ToTable("LocalOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LocalOriginal>()
            .Property(row => row.LogicalId)
            .ValueGeneratedNever();

        model.HasGraph<LocalNamedGraph>(graph =>
        {
            graph
                .HasIdentity("local.named.writer")
                .IsMixed()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<LocalOriginal>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.LogicalId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasKind(row => row.Kind));
        });
    }

    private static void ConfigureTph(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<LocalOriginal>()
            .ToTable("LocalTphOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LocalOriginal>()
            .Property(row => row.LogicalId)
            .ValueGeneratedNever();

        model
            .Entity<LocalOriginal>()
            .HasDiscriminator<string>("OriginalType")
            .HasValue<LocalOriginal>("base")
            .HasValue<LocalTphOriginal>("selected");

        model.HasGraph<LocalTphGraph>(graph =>
        {
            graph
                .HasIdentity("local.tph.writer")
                .IsMixed()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<LocalTphOriginal>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.LogicalId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasKind(row => row.Kind));
        });
    }

    internal static void ConfigureProof(
        ModelBuilder model
    ) => ConfigureProofSources(model, edgeDependency: false);

    private static void ConfigureProofWithEdgeDependency(
        ModelBuilder model
    ) => ConfigureProofSources(model, edgeDependency: true);

    private static void ConfigureProofSources(
        ModelBuilder model,
        bool edgeDependency
    )
    {
        Configure(model);
        model
            .Entity<LocalProofOwner>()
            .ToTable("LocalProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<LocalProofOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<LocalProofOwner>()
            .Property(row => row.Revision)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_bin");

        model
            .Entity<NativeAccessRule>()
            .ToTable("NativeAccessRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.NodeId,
                row.TenantId,
            });

        model
            .Entity<NativeAccessRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<LocalProofGraph>(graph =>
        {
            graph
                .HasIdentity("local.protected.writer")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LocalProofOwner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasData(
                    OptionalData,
                    data => data.MapOptional(value => value.Tenant, row => row.TenantId)));

            graph.HasHostReadProof<long>(
                "local-proof",
                proof =>
                {
                    proof
                        .FromInstance<LocalProofOwner>()
                        .Nodes<NativeNode>()
                        .Edges<NativeEdge>()
                        .Dependency<NativeAccessRule>(row => row.GraphId);

                    if (edgeDependency)
                    {
                        proof.Dependency<NativeEdge>(row => row.TenantId);
                    }
                });
        });
    }
}
