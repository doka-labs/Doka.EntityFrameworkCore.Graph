namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    private async Task<NativeDatabase> CreateDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var connection = new MySqlConnection(
            context.Database.GetDbConnection()
                .ConnectionString);

        await connection.OpenAsync(cancellationToken);

        // WHY: These committed baseline rows precede the tested frame. Selected Host-save
        // admission is tested elsewhere; setup must not fabricate its still-separate coordinator.
        await ExecuteAsync(
            connection,
            """
            INSERT INTO `HostProofOwners` (`Id`,`Revision`,`Incarnation`)
            VALUES
            (7,0,UNHEX('01010101010101010101010101010101')),(8,0,UNHEX('02020202020202020202020202020202')),
            (9,0,UNHEX('03030303030303030303030303030303'))
            """,
            cancellationToken);

        await ExecuteAsync(
            connection,
            "INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES (11,7),(21,8),(31,9)",
            cancellationToken);

        await ExecuteAsync(
            connection,
            "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (600,6),(800,8),(900,9)",
            cancellationToken);

        return database;
    }

    private static MySqlGraphHostDomainProtection.DomainRequest Request(
        GraphBinding binding,
        long key = 7
    )
    {
        var proof = binding.Descriptor.HostReadProofs.Single();
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);

        return new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            proof,
            GraphInstanceKey.Of(key),
            [new MySqlGraphHostDomainProtection.SourceAddress(source, [11L])]);
    }

    private static async Task<int> ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        ConfigureTables(model);
        Define<HostGraph>(model);
        Define<OtherHostGraph>(model);
    }

    private static void ConfigureTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("HostProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("HostProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .HasIndex(row => row.DomainId);

        model
            .Entity<Rule>()
            .ToTable("HostProofRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Rule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Rule>()
            .HasIndex(row => row.DomainId);

        model
            .Entity<Rule>()
            .HasOne<Node>()
            .WithMany(row => row.Rules)
            .HasForeignKey(row => row.NodeId);

        model
            .Entity<Barrier>()
            .ToTable("HostProofBarriers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Barrier>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Barrier>()
            .HasIndex(row => row.DomainId);
    }

    private static void Define<TGraph>(
        ModelBuilder model
    )
        where TGraph : GraphAccess<long, long>
    {
        model.HasGraph<TGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<Owner>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Node>(node => node
                .HasGraphKey(row => row.DomainId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Rules.Any(rule => rule.Enabled)));

            graph.HasHostReadProof<long>(
                "host-domain",
                proof => proof
                    .FromInstance<Owner>()
                    .HostNodes<Node>()
                    .Dependency<Rule>(row => row.DomainId)
                    .Dependency<Barrier>(row => row.DomainId));
        });
    }

    private static void ConfigurePrivate(
        ModelBuilder model,
        string mode
    )
    {
        ConfigureTables(model);
        model.HasGraph<PrivateHostGraph>(graph =>
        {
            graph.IsDirected();

            if (mode is "fixed")
            {
                graph.FixedInstance(7L);
            }
            else
            {
                graph.Instances<Owner>(owner =>
                {
                    owner.HasGraphKey(row => row.Id);

                    if (mode is "mixed" or "mixed-global")
                    {
                        owner.HasVersion(row => row.Revision);
                    }

                    if (mode is "mixed-reverse" or "mixed-global-reverse")
                    {
                        owner.HasIncarnation(row => row.Incarnation);
                    }

                    if (mode is "mixed" or "mixed-reverse" or "private" or "private-split")
                    {
                        owner.PrivateProofs(proof =>
                        {
                            if (mode is "mixed-reverse" or "private" or "private-split")
                            {
                                proof.Version();
                            }

                            if (mode is "mixed" or "private")
                            {
                                proof.Incarnation();
                            }

                            proof.ToTable("HostSourcePrivateProofs");
                        });
                    }
                });
            }

            graph.HostNodes<Node>(node =>
            {
                node.HasNodeKey(row => row.Id);

                if (mode is not "fixed")
                {
                    node.HasGraphKey(row => row.DomainId);
                }
            });

            if (mode is "mixed-global" or "mixed-global-reverse" or "private-split" or "global" or "fixed")
            {
                graph.PrivateInstanceProofs(proof =>
                {
                    if (mode is "mixed-global-reverse" or "global" or "fixed")
                    {
                        proof.Version();
                    }

                    if (mode is "mixed-global" or "private-split" or "global" or "fixed")
                    {
                        proof.Incarnation();
                    }

                    proof.ToTable("HostGlobalPrivateProofs");
                });
            }

            graph.HasHostReadProof<long>(
                "private-host-domain",
                proof =>
                {
                    if (mode is "global" or "fixed")
                    {
                        proof.FromPrivateInstance();
                    }
                    else
                    {
                        proof.FromInstance<Owner>();
                    }

                    proof.HostNodes<Node>();

                    if (mode is "fixed")
                    {
                        proof.FixedDependency<Barrier>();
                    }
                    else
                    {
                        proof.Dependency<Barrier>(row => row.DomainId);
                    }
                });
        });
    }

    private static void ConfigureComposite(
        ModelBuilder model,
        bool literal
    )
    {
        model
            .Entity<CompositeOwner>()
            .ToTable("CompositeOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.Id,
            });

        model
            .Entity<CompositeOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .ToTable("CompositeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .HasIndex(row => new
            {
                row.TenantId,
                row.GraphId,
            });

        model
            .Entity<CompositeNode>()
            .HasIndex(row => row.GraphId);

        model
            .Entity<CompositeBarrier>()
            .ToTable("CompositeBarriers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeBarrier>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeBarrier>()
            .HasIndex(row => new
            {
                row.TenantId,
                row.GraphId,
            });

        var shape = GraphKey.Components(
            (Domain key) => new
            {
                key.Tenant,
                key.Id,
            },
            parts => new Domain(parts.Tenant, parts.Id));

        model.HasGraph<CompositeGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CompositeOwner>(owner => owner
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Tenant = row.TenantId,
                        row.Id,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeNode>(node =>
            {
                node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Enabled);

                if (literal)
                {
                    node.HasGraphKey(
                        shape,
                        row => new
                        {
                            Tenant = 1L,
                            Id = row.GraphId,
                        });
                }
                else
                {
                    node.HasGraphKey(
                        shape,
                        row => new
                        {
                            Tenant = row.TenantId,
                            Id = row.GraphId,
                        });
                }
            });

            graph.HasHostReadProof<Domain>(
                "composite-host-domain",
                proof => proof
                    .FromInstance<CompositeOwner>()
                    .HostNodes<CompositeNode>()
                    .DependencyComponents(
                        shape,
                        (CompositeBarrier row) => new
                        {
                            Tenant = row.TenantId,
                            Id = row.GraphId,
                        }));
        });
    }
}
