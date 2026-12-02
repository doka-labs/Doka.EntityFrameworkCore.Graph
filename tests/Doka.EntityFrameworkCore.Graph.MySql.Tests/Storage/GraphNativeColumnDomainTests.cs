namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native column-domain capabilities independently of logical participation or proof data.</summary>
public sealed partial class GraphNativeColumnDomainTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphNativeColumnDomainTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses each selected real native profile.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var cases = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    /// <summary>Changes genuine installed facets without changing the retained model declaration.</summary>
    public static TheoryData<string, string> Facets
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var facet in new[] { "collation", "charset", "unsigned", "precision" })
                {
                    cases.Add(target.Alias, facet);
                }
            }

            return cases;
        }
    }

    /// <summary>Closes either the actual held table owner or its native frame.</summary>
    public static TheoryData<string, string> Lifetimes
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[] { "witness", "range", "rollback" })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses both genuine loan kinds as an adversarial input to the opposite protected-read entry.</summary>
    public static TheoryData<string, bool> LoanKinds
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Keeps each failed reservation or cancellation owned by the actual execution.</summary>
    public static TheoryData<string, bool> Limits => LoanKinds;

    private static bool IsColumns(
        string sql
    ) => sql.Contains(
        "INNER JOIN information_schema.COLUMNS AS c",
        StringComparison.Ordinal);

    private static (int Coordinate, int Use) Copied(
        GraphPrivateProofSchema.Binding binding,
        IProperty property
    )
    {
        for (var coordinate = 0; coordinate < binding.Origins.Count; coordinate++)
        {
            var use = binding
                .Origins[coordinate]
                .Uses
                .ToList()
                .FindIndex(origin =>
                    origin is GraphPrivateProofSchema.OwnerPropertyOrigin copied
                    && ReferenceEquals(copied.Property, property));

            if (use >= 0)
            {
                return (coordinate, use);
            }
        }

        throw new InvalidOperationException("The actual copied private coordinate is absent.");
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadSourceAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphSourceDescriptor source,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                source,
                range.RequireLocator(frame, source.Metadata),
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadPrivateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeMetadataObservation(
            range,
            binding.Source.Metadata,
            cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                binding,
                range,
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<DomainOwner>()
            .ToTable("ColumnDomainOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainOwner>()
            .Property(row => row.Code)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<DomainOwner>()
            .Property(row => row.Text)
            .HasMaxLength(64)
            .IsRequired()
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<DomainOwner>()
            .Property(row => row.Amount)
            .HasPrecision(9, 2);

        var key = GraphKey.Components(
            (DomainKey value) => new
            {
                value.Code,
                value.Text,
                value.Number,
                value.Amount,
            },
            parts => new DomainKey(parts.Code, parts.Text, parts.Number, parts.Amount));

        model.HasGraph<DomainGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<DomainOwner>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        row.Code,
                        row.Text,
                        row.Number,
                        row.Amount,
                    })
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ColumnDomainPrivate")));
        });
    }

    private static void ConfigureForeign(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<DomainNode>()
            .ToTable("ColumnDomainNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainNode>()
            .Property(row => row.Code)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<DomainEdge>()
            .ToTable("ColumnDomainEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainEdge>()
            .Property(row => row.FromCode)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<DomainEdge>()
            .Property(row => row.ToCode)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<DomainEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromCode)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<DomainEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToCode)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<ForeignDomainGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<DomainNode>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<DomainEdge>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ColumnDomainForeignPrivate")));
        });
    }

    private sealed class SelectionMutation : DbCommandInterceptor
    {
        internal IProperty[]? Selected { get; set; }
        internal IProperty? Replacement { get; set; }
        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Selected is { } selected
                && Replacement is { } replacement
                && IsColumns(command.CommandText))
            {
                Calls++;
                NativeCommand = command is MySqlCommand;
                selected[0] = replacement;
                Selected = null;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Supplies one copied private proof address.</summary>
    public sealed class DomainGraph : GraphAccess<long, DomainKey>;

    /// <summary>Declares every observed drift field as an actual canonical coordinate.</summary>
    public readonly record struct DomainKey(
        string Code,
        string Text,
        int Number,
        decimal Amount
    );

    /// <summary>Supplies actual FK-backed simple endpoint addresses.</summary>
    public sealed class ForeignDomainGraph : GraphAccess<long, string>;

    /// <summary>Supplies source columns with independently installed native facets.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainOwner
    {
        /// <summary>Gets or sets the mapped Id value.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the mapped Code value.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped Text value.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped Number value.</summary>
        public int Number { get; set; }

        /// <summary>Gets or sets the mapped Amount value.</summary>
        public decimal Amount { get; set; }
    }

    /// <summary>Supplies a wider actual principal domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainNode
    {
        /// <summary>Gets or sets the mapped Id value.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the mapped Code value.</summary>
        public string Code { get; set; } = string.Empty;
    }

    /// <summary>Supplies the declared narrow/wide FK correspondence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainEdge
    {
        /// <summary>Gets or sets the mapped Id value.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the mapped FromCode value.</summary>
        public string FromCode { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped ToCode value.</summary>
        public string ToCode { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped From value.</summary>
        public DomainNode From { get; set; } = null!;

        /// <summary>Gets or sets the mapped To value.</summary>
        public DomainNode To { get; set; } = null!;
    }
}
