namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises native physical parent inputs without acquiring logical source participation.</summary>
public sealed partial class GraphPhysicalParentInputTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphPhysicalParentInputTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets every original owner whose disposal must revoke a borrowed parent row.</summary>
    public static TheoryData<string, string> LifetimeCases
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var owner in new[] { "page", "range", "frame" })
                {
                    result.Add(target.Alias, owner);
                }
            }

            return result;
        }
    }

    private static GraphSourceDescriptor Parent(
        GraphBinding binding
    ) => binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(NativeEdge));

    private static void Configure(
        ModelBuilder model,
        LocatorCodec codec
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeEdge>()
            .HasKey(row => new
            {
                row.GraphId,
                row.StorageId,
            });

        model
            .Entity<NativeEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever()
            .HasColumnType("bigint unsigned")
            .HasConversion(new ValueConverter<long, ulong>(value => codec.Encode(value), value => codec.Decode(value)));
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        await seed.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (702)", cancellationToken);
        await seed.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`, `GraphId`, `Id`, `TenantId`, `Enabled`)
            VALUES (1, 702, 1, 0, 1), (2, 702, 2, 0, 1)
            """,
            cancellationToken);

        await seed.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeEdges` (`GraphId`, `StorageId`, `FromId`, `ToId`, `TenantId`, `Enabled`)
            VALUES (702, 101, 1, 2, 0, 1)
            """,
            cancellationToken);
    }

    private sealed class LocatorCodec
    {
        internal int Encoded { get; private set; }
        internal int Decoded { get; private set; }

        internal ulong Encode(
            long value
        )
        {
            Encoded++;

            return checked((ulong)(value * 10));
        }

        internal long Decode(
            ulong value
        )
        {
            Decoded++;

            return checked((long)(value / 10));
        }

        internal void Reset()
        {
            Encoded = 0;
            Decoded = 0;
        }
    }
}
