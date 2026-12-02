namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the one native proof resolver used by protection and controlled Host saves.</summary>
public sealed partial class GraphHostProofStoreTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on the selected Testcontainers servers.</param>
    public GraphHostProofStoreTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses distinct and shared Host components on every selected native profile.</summary>
    public static TheoryData<string, bool> Compositions => GraphHostProofSaveTests.Compositions;

    /// <summary>Uses every selected native profile without changing its Host defaults.</summary>
    public static TheoryData<string> Targets => GraphHostProofSaveTests.Targets;

    private static MySqlGraphHostDomainProtection.DomainRequest[] ProofRequests(
        GraphBinding binding,
        object graphKey
    )
    {
        var requests = new MySqlGraphHostDomainProtection.DomainRequest[binding.Descriptor.HostReadProofs.Count];

        for (var index = 0; index < requests.Length; index++)
        {
            // WHY: Initial protection captures the real full-range/header cohort before WP
            // discovers rows. The tests later obtain actual membership through SourceRead pages.
            requests[index] = new MySqlGraphHostDomainProtection.DomainRequest(
                binding,
                binding.Descriptor.HostReadProofs[index],
                GraphInstanceKey.FromTracked(binding.Descriptor.GraphKeyType, graphKey),
                []);
        }

        return requests;
    }

    private static void ConfigureBinary(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureBinaryOwner(model);
        model.HasGraph<BinaryGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<BinaryOwner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "binary-proof",
                proof => proof
                    .FromInstance<BinaryOwner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>());
        });
    }

    private static void ConfigureBinaryOwner(
        ModelBuilder model
    )
    {
        model
            .Entity<BinaryOwner>()
            .ToTable("BinaryProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<BinaryOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var revision = model
            .Entity<BinaryOwner>()
            .Property(row => row.Revision)
            .HasColumnType("varbinary(32)");

        // WHY: Pin Enumerable so C# 14 cannot insert Span conversions that the expression interpreter rejects.
        revision.Metadata.SetValueComparer(
            new ValueComparer<byte[]>(
                (first, second) => ReferenceEquals(first, second)
                    || (first != null && second != null && Enumerable.SequenceEqual(first, second)),
                value => value.Length,
                value => value));
    }

    private static void ConfigureConstant(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureBinaryOwner(model);
        var shape = GraphKey.Components(
            (ConstantGraphKey value) => new
            {
                value.Partition,
                value.GraphId,
            },
            parts => new ConstantGraphKey(parts.Partition, parts.GraphId));

        model.HasGraph<ConstantGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<BinaryOwner>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Partition = 7L,
                        GraphId = row.Id,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Partition = 7L,
                        row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Partition = 7L,
                        row.GraphId,
                    })
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<ConstantGraphKey>(
                "constant-proof",
                proof => proof
                    .FromInstance<BinaryOwner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>());
        });
    }

    private static void ConfigureText(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<TextOwner>()
            .ToTable("TextProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextOwner>()
            .Property(row => row.Id)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<TextOwner>()
            .Property(row => row.Revision)
            .HasMaxLength(80);

        model
            .Entity<TextNode>()
            .ToTable("TextProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<TextNode>()
            .Property(row => row.GraphId)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<TextEdge>()
            .ToTable("TextProofEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.FromId,
                row.ToId,
            });

        model
            .Entity<TextEdge>()
            .Property(row => row.GraphId)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<TextGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<TextOwner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<TextNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<TextEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<string>(
                "text-proof",
                proof => proof
                    .FromInstance<TextOwner>()
                    .Nodes<TextNode>()
                    .Edges<TextEdge>());
        });
    }

    private sealed class BinaryParameterMutation : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal int Mutations { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && command.CommandText.Contains("BinaryProofOwners", StringComparison.Ordinal)
                && command.CommandText.Contains("@expected", StringComparison.Ordinal))
            {
                for (var index = 0; index < command.Parameters.Count; index++)
                {
                    if (command.Parameters[index].Value is byte[] bytes)
                    {
                        bytes[0] = 99;
                        Mutations++;
                        Armed = false;
                        break;
                    }
                }
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Declares an explicit constant instance coordinate without a coarser proof-domain policy.</summary>
    public sealed class ConstantGraph : GraphAccess<ConstantGraphKey, long>;

    /// <summary>Preserves one explicit constant coordinate and one actual mapped graph coordinate.</summary>
    /// <param name="Partition">The explicit canonical partition coordinate.</param>
    /// <param name="GraphId">The mapped native graph coordinate.</param>
    public readonly record struct ConstantGraphKey(
        long Partition,
        long GraphId
    );

    /// <summary>Declares text graph domains whose native equality folds case.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextGraph : GraphAccess<string, long>;

    /// <summary>Owns a Host proof in a native case-insensitive text domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextOwner
    {
        /// <summary>Gets or sets its complete mapped domain.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets its opaque version.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets its nonreusing Host lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Provides nodes in the same actual text domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextNode
    {
        /// <summary>Gets or sets its complete graph domain.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets its typed node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Provides simple directed text-domain edges.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextEdge
    {
        /// <summary>Gets or sets its complete graph domain.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets its typed source identity.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets its typed target identity.</summary>
        public long ToId { get; set; }
    }

    /// <summary>Declares a Host-owned binary version with its own unchanged lifetime component.</summary>
    public sealed class BinaryGraph : GraphAccess<long, long>;

    /// <summary>Uses a deliberately shallow Host comparer to exercise proof snapshot ownership.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryOwner
    {
        /// <summary>Gets or sets the actual complete native owner key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host's mutable binary version.</summary>
        public byte[] Revision { get; set; } = [];

        /// <summary>Gets or sets its suitable nonreusing Host lifetime.</summary>
        public long Incarnation { get; set; }
    }
}
