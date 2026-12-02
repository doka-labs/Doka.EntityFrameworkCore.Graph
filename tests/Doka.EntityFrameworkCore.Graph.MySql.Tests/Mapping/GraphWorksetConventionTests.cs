namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks host-wide converters against private native workspace semantics.</summary>
public sealed partial class GraphWorksetConventionTests
{
    private static readonly Guid s_hostToken = new("00112233-4455-6677-8899-aabbccddeeff");
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly's independently owned native databases.</summary>
    public GraphWorksetConventionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Runs the same bounded native frontier against an ordinary or supplied compiled model.</summary>
    internal static async Task<FrontierObservation> ReadFrontierAsync(
        ConventionContext context,
        CancellationToken cancellationToken
    )
    {
        var binding = context
            .Graph<ConventionGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        await using var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        long[] next =
        [
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
        ];

        List<long> actual = [];
        List<(long First, long Last)> sequences = [];
        long[] seed;
        var exhausted = false;

        await workset.SeedAsync(1, cancellationToken);
        using (var portion = await workset.ReadCurrentAsync(2, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            seed = portion!.Nodes.ToArray();
        }

        using var seedEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        var added = await workset.AddNextBatchAsync(next, cancellationToken);
        var advanced = await workset.AdvanceAsync(cancellationToken);

        // WHY: The fixed page bound also makes an incorrect continuation terminate as a failed assertion.
        for (var page = 0; page < 12; page++)
        {
            using var portion = await workset.ReadCurrentAsync(2, cancellationToken);

            if (portion is null)
            {
                exhausted = true;

                break;
            }

            actual.AddRange(portion.Nodes);
            sequences.Add((portion.FirstSequence, portion.LastSequence));
        }

        // WHY: Dispose the workset before constructing the observation so its RetainedRecords value represents
        // completed cleanup.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        return new FrontierObservation(
            seed,
            seedEnd is null,
            added,
            advanced,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            actual.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            sequences.ToArray(),
            exhausted,
            execution.RetainedRecords);
    }

    internal static ConventionContext CreateContext(
        NativeDatabase database,
        IModel? model = null
    )
    {
        var builder = new DbContextOptionsBuilder<ConventionContext>();
        database.ConfigureOptions(builder, pooling: false, reset: true);

        if (model is not null)
        {
            builder.UseModel(model);
        }

        // WHY: This distinct context type gets its own normal EF model cache entry and no fixture-owned lifetime.
        return new ConventionContext(builder.Options);
    }

    private static Type ProviderType(
        IProperty property
    ) => property.GetTypeMapping()
            .Converter?.ProviderClrType
        ?? property.ClrType;

    internal static async Task SeedAsync(
        ConventionContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.Add(
            new ConventionInstance
            {
                StorageId = 1,
                GraphId = 7,
            });

        for (var value = 1; value <= 12; value++)
        {
            context.Add(
                new ConventionNode
                {
                    StorageId = value,
                    GraphId = 7,
                    Id = value,
                    Enabled = true,
                    HostToken = s_hostToken,
                });

            if (value < 12)
            {
                context.Add(
                    new ConventionEdge
                    {
                        StorageId = value,
                        GraphId = 7,
                        FromId = value,
                        ToId = value + 1,
                    });
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    /// <summary>Captures native frontier results without deriving the tests' literal expected ordering.</summary>
    internal sealed record FrontierObservation(
        long[] Seed,
        bool SeedExhausted,
        long Added,
        bool Advanced,
        long[] Nodes,
        (long First, long Last)[] Sequences,
        bool Exhausted,
        long? RetainedRecords
    );

    /// <summary>Provides scalar logical long identities through the ordinary typed graph entry point.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionGraph : GraphAccess<long, long>;

    /// <summary>A physical integer locator with a separately converted logical graph key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionInstance
    {
        /// <summary>Gets or sets the host's physical primary key.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the converted logical graph identity.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>A host node retaining all three globally configured conversion families.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionNode
    {
        /// <summary>Gets or sets the host's physical primary key.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the converted graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the converted canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets a host flag represented as YES or NO.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets a host Guid represented with an explicit host prefix.</summary>
        public Guid HostToken { get; set; }
    }

    /// <summary>A host edge whose physical integer identity is independent of its converted endpoints.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionEdge
    {
        /// <summary>Gets or sets the host's physical primary key.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the converted graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the converted source identity.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the converted target identity.</summary>
        public long ToId { get; set; }
    }

    /// <summary>Makes lexicographic provider order observably different from numeric sequence order.</summary>
    public sealed class HostLongConverter : ValueConverter<long, string>
    {
        /// <summary>Converts host longs using an invariant, unpadded decimal representation.</summary>
        public HostLongConverter() : base(
            value => value.ToString(CultureInfo.InvariantCulture),
            value => long.Parse(value, CultureInfo.InvariantCulture)) { }
    }

    /// <summary>Makes raw SQL boolean values observably different from the host's storage contract.</summary>
    public sealed class HostBooleanConverter : ValueConverter<bool, string>
    {
        /// <summary>Converts host flags to explicit YES and NO strings.</summary>
        public HostBooleanConverter() : base(
            value => value
                ? "YES"
                : "NO",
            value => value == "YES") { }
    }

    /// <summary>Distinguishes host Guid storage from the workspace's operation identifier mapping.</summary>
    public sealed class HostGuidConverter : ValueConverter<Guid, string>
    {
        /// <summary>Converts host Guids through a bounded prefixed representation.</summary>
        public HostGuidConverter() : base(
            value => "host:" + value.ToString("N"),
            value => Guid.ParseExact(value.Substring(5), "N")) { }
    }
}
