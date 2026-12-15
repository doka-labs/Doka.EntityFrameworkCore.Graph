namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates protected canonical Host principals from filtered Graph participation.</summary>
public sealed partial class GraphCanonicalPrincipalProofTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphCanonicalPrincipalProofTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets true Host visibility and genuine EF-global-filter exclusion on each selected server.</summary>
    public static TheoryData<string, bool> VisibilityCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, true);
                result.Add(targets[index].Alias, false);
            }

            return result;
        }
    }

    /// <summary>Gets actual ordinary-header loss and current-predecessor advancement schedules.</summary>
    public static TheoryData<string, string> StaleCases => Cases("header", "predecessor");

    /// <summary>Gets another genuine WP owner and a different declared key as invalid borrowers.</summary>
    public static TheoryData<string, string> InvalidCases => Cases("owner", "endpoint");

    /// <summary>Gets retained-header control and real header-loss schedules for a zero-valued scalar query.</summary>
    public static TheoryData<string, bool> ScalarHeaderCases => VisibilityCases;

    /// <summary>Gets observed page, observed EOF and actual canceled-child ownership transfers.</summary>
    public static TheoryData<string, string> CanonicalTransferCases => ParentCases("page", "eof", "fault");

    /// <summary>Gets unobserved, duplicate, cyclic and different-scope parent ownership attempts.</summary>
    public static TheoryData<string, string> CanonicalOwnershipRejections => ParentCases(
        "unread",
        "duplicate",
        "cycle",
        "scope");

    private static TheoryData<string, string> Cases(
        string first,
        string second
    )
    {
        var result = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Preserve the selected native target list order when generating the fixture cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            result.Add(targets[index].Alias, first);
            result.Add(targets[index].Alias, second);
        }

        return result;
    }

    private static TheoryData<string, string> ParentCases(
        params string[] schedules
    )
    {
        var result = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Preserve the selected native target list order when generating the fixture cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var target = 0; target < targets.Count; target++)
        {
            foreach (var scheduleValue in schedules)
            {
                result.Add(targets[target].Alias, scheduleValue);
            }
        }

        return result;
    }

    private static GraphExecutionScope Execution(
        GraphBinding binding,
        CancellationToken cancellationToken
    ) => new(binding.QueryOptions with { MaxRetainedSearchStates = 2048 }, cancellationToken);

    private static GraphSourceDescriptor Node(
        GraphBinding binding
    ) => binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);

    private static GraphSourceDescriptor Edge(
        GraphBinding binding
    ) => binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

    private static MySqlGraphHostDomainProtection.DomainRequest[] Requests(
        GraphBinding binding
    ) => binding
        .Descriptor
        .HostReadProofs
        .Select(proof => new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), []))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static async Task SeedAsync(
        DbContext context,
        bool visible,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await ExecuteAsync(
            context,
            """INSERT INTO `CanonicalOwners` (`Id`,`Revision`,`Incarnation`,`Enabled`) VALUES (7,1,101,1)""",
            cancellationToken);

        await ExecuteAsync(
            context,
            $$"""
            INSERT INTO `CanonicalPrincipals` (`StorageId`,`Domain`,`Key`,`Alternate`,`Visible`)
            VALUES (101,7,2,10,{{(visible
                ? "1"
                : "0")}})
            """,
            cancellationToken);

        await ExecuteAsync(
            context,
            """
            INSERT INTO `CanonicalRelationships` (`Id`,`Domain`,`FromAlternate`,`ToAlternate`)
            VALUES (501,7,10,10)
            """,
            cancellationToken);
    }

    private static async Task ExecuteAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(cancellationToken);

        if (value is null or DBNull)
        {
            throw new InvalidOperationException("The real native scalar observation is absent.");
        }

        return Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static void Configure(
        ModelBuilder model
    ) => Configure(model, proofs: true);

    private static void Configure(
        ModelBuilder model,
        bool proofs
    )
    {
        ConfigureTables(model);
        ConfigureGraph(model, proofs);
    }

    private static void ConfigureTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("CanonicalOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Owner>()
            .HasQueryFilter(row => row.Enabled);

        model
            .Entity<Principal>()
            .ToTable("CanonicalPrincipals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Principal>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Principal>()
            .HasAlternateKey(row => new
            {
                row.Domain,
                row.Alternate,
            });

        model
            .Entity<Principal>()
            .HasQueryFilter(row => row.Visible);

        model
            .Entity<Relationship>()
            .ToTable("CanonicalRelationships")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Relationship>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Relationship>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Domain,
                row.FromAlternate,
            })
            .HasPrincipalKey(row => new
            {
                row.Domain,
                row.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<Relationship>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Domain,
                row.ToAlternate,
            })
            .HasPrincipalKey(row => new
            {
                row.Domain,
                row.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureGraph(
        ModelBuilder model,
        bool proofs
    )
    {
        model.HasGraph<CanonicalGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Owner>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Principal>(node => node
                .HasGraphKey(row => row.Domain)
                .HasNodeKey(row => row.Key)
                .WhereSource(row => row.Key != 2));

            graph.Edges<Relationship>(edge => edge
                .HasGraphKey(row => row.Domain)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            if (proofs)
            {
                graph.HasHostReadProof<long>(
                    "nodes",
                    proof => proof
                        .FromInstance<Owner>()
                        .HostNodes<Principal>());

                graph.HasHostReadProof<long>(
                    "edges",
                    proof => proof
                        .FromInstance<Owner>()
                        .Edges<Relationship>());
            }
        });
    }

    /// <summary>Uses alternate Host references whose canonical keys require actual principal navigation.</summary>
    public sealed class CanonicalGraph : GraphAccess<long, long>;

    /// <summary>Owns genuine Host version and lifetime components for the explicit source proofs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-owned version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the Host-owned lifetime token.</summary>
        public long Incarnation { get; set; }

        /// <summary>Gets or sets actual ordinary EF visibility of the proof owner.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Separates physical, canonical and alternate identities from actual EF visibility.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Principal : INativeHostEntity
    {
        /// <summary>Gets or sets the actual complete physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph domain.</summary>
        public long Domain { get; set; }

        /// <summary>Gets or sets the canonical Graph node key.</summary>
        public long Key { get; set; }

        /// <summary>Gets or sets the actual Host navigation key.</summary>
        public long Alternate { get; set; }

        /// <summary>Gets or sets actual EF global-filter visibility.</summary>
        public bool Visible { get; set; }
    }

    /// <summary>Uses complete graph-scoped Host FK tuples to reach the canonical node values.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Relationship : INativeHostEntity
    {
        /// <summary>Gets or sets the physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Domain { get; set; }

        /// <summary>Gets or sets the source Host alternate key.</summary>
        public long FromAlternate { get; set; }

        /// <summary>Gets or sets the target Host alternate key.</summary>
        public long ToAlternate { get; set; }

        /// <summary>Gets or sets the actual source navigation.</summary>
        public required Principal From { get; set; }

        /// <summary>Gets or sets the actual target navigation.</summary>
        public required Principal To { get; set; }
    }
}
