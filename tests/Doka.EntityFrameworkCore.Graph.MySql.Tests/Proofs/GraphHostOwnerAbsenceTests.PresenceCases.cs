namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    /// <summary>Checks missing/present owners and one physical component shared by both selected roles.</summary>
    public static TheoryData<string, bool, bool> PresenceCases
    {
        get
        {
            var result = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false, false);
                result.Add(targetValue.Alias, false, true);
                result.Add(targetValue.Alias, true, false);
                result.Add(targetValue.Alias, true, true);
            }

            return result;
        }
    }

    /// <summary>Checks an own write into the held missing domain against a disjoint own write.</summary>
    public static TheoryData<string, bool> EffectCases => GraphHostProofSaveTests.Compositions;

    /// <summary>Uses every accepted source/global/private/fixed selected-owner composition.</summary>
    public static TheoryData<string, string> PrivateCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[]
            {
                "mixed",
                "mixed-reverse",
                "mixed-global",
                "mixed-global-reverse",
                "private",
                "private-split",
                "global",
                "fixed",
            };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Checks binding, effect and release boundaries on the original native frame.</summary>
    public static TheoryData<string, string> LifetimeCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "replacement", "late", "disposed" };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Separates genuine request cancellation from independent real reader cleanup failure.</summary>
    public static TheoryData<string, bool> FaultCases => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks native text aliases and a literal canonical coordinate on independent physical keys.</summary>
    public static TheoryData<string, string> CompositeCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "empty", "ci-present", "ci-insert", "literal" };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Checks actual owner presence, scalar tokens and native equality against a Host-returned view.</summary>
    public static TheoryData<string, string> OwnerReaderCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "hide", "value", "comparison" };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Checks actual requested-domain inclusion and retained physical-owner equality separately.</summary>
    public static TheoryData<string, bool> FalseOwnerCases => GraphHostProofSaveTests.Compositions;

    private static MySqlGraphHostDomainProtection.DomainRequest Request(
        GraphBinding binding
    ) => new(binding, binding.Descriptor.HostReadProofs.Single(), GraphInstanceKey.Of(7L), []);

    private static Task<int> SeedAsync(
        DbContext context,
        bool present,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        present
            ? """
            INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`)
            VALUES (60,6,0,1006),(70,7,0,1007),(80,8,0,1008),(100,10,0,1010)
            """
            : """
            INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`)
            VALUES (60,6,0,1006),(80,8,0,1008),(100,10,0,1010)
            """,
        cancellationToken);

    private static async Task ExecuteFrameAsync(
        MySqlGraphMutationScope frame,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = frame.Lease.NativeConnection.CreateCommand();
        command.Transaction = frame.Lease.NativeTransaction as MySqlTransaction
            ?? throw new InvalidOperationException("The actual native Host transaction is missing.");

        command.CommandText = sql;

        await command.ExecuteNonQueryAsync(cancellationToken);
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
        ModelBuilder model,
        bool combined
    )
    {
        ConfigureTables(model);
        model.HasGraph<AbsenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<Owner>(owner =>
            {
                owner
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision);

                if (combined)
                {
                    owner.HasIncarnation(row => row.Revision);
                }
                else
                {
                    owner.HasIncarnation(row => row.Incarnation);
                }
            });

            graph.HostNodes<Node>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>(
                "actual-owner",
                proof => proof
                    .FromInstance<Owner>()
                    .HostNodes<Node>());
        });
    }

    private static void ConfigureTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("AbsenceOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.RowId);

        model
            .Entity<Owner>()
            .Property(row => row.RowId)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("AbsenceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private static void ConfigureComposite(
        ModelBuilder model
    )
    {
        model
            .Entity<CompositeOwner>()
            .ToTable("CompositeAbsenceOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.RowId);

        model
            .Entity<CompositeOwner>()
            .Property(row => row.RowId)
            .ValueGeneratedNever();

        model
            .Entity<CompositeOwner>()
            .Property(row => row.GraphId)
            .HasMaxLength(40)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<CompositeNode>()
            .ToTable("CompositeAbsenceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .Property(row => row.GraphId)
            .HasMaxLength(40)
            .UseCollation("utf8mb4_unicode_ci");

        var shape = GraphKey.Components(
            (CompositeDomain key) => new
            {
                key.Tenant,
                key.Id,
            },
            parts => new CompositeDomain(parts.Tenant, parts.Id));

        model.HasGraph<CompositeAbsenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CompositeOwner>(owner => owner
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Tenant = 1L,
                        Id = row.GraphId,
                    })
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeNode>(node => node
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        row.Tenant,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<CompositeDomain>(
                "complete-native-domain",
                proof => proof
                    .FromInstance<CompositeOwner>()
                    .HostNodes<CompositeNode>());
        });
    }

    private static void ConfigureNullable(
        ModelBuilder model
    )
    {
        ConfigureTables(model);
        model.HasGraph<NullableAbsenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<Owner>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.NullableRevision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Node>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>(
                "nullable-value",
                proof => proof
                    .FromInstance<Owner>()
                    .HostNodes<Node>());
        });
    }
}
