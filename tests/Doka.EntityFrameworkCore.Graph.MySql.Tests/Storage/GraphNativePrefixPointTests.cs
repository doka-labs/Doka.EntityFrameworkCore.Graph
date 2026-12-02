namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Replays a held range's native predicate input without pretending it came from a data row.</summary>
public sealed partial class GraphNativePrefixPointTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativePrefixPointTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Retains the bound prefix even when no source row exists.</summary>
    public static TheoryData<string, bool> Ranges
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

    /// <summary>Checks exact property, range, frame and live-owner authority.</summary>
    public static TheoryData<string, string> Owners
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
                foreach (var mode in new[]
                    {
                        "property",
                        "range",
                        "frame",
                        "dispose",
                        "uncaptured",
                    })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    private static void Configure(
        ModelBuilder model,
        PrefixCodec codec,
        bool nativeNull = false
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<PrefixRow>();
        row
            .ToTable("PrefixPointRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Id)
            .ValueGeneratedNever();

        if (nativeNull)
        {
            row
                .Property(value => value.Scope)
                .HasConversion(
                    new ValueConverter<PrefixKey, long?>(
                        value => codec.EncodeNull(value),
                        value => new PrefixKey(value ?? 0)))
                .HasColumnType("bigint");
        }
        else
        {
            row
                .Property(value => value.Scope)
                .HasConversion(
                    new ValueConverter<PrefixKey, long>(
                        value => codec.Encode(value),
                        value => new PrefixKey(value)))
                .HasColumnType("bigint");
        }

        row
            .Property(value => value.Other)
            .HasConversion(
                new ValueConverter<PrefixKey, long>(
                    value => codec.Encode(value),
                    value => new PrefixKey(value)))
            .HasColumnType("bigint");

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        bool empty,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        await seed.Database.ExecuteSqlRawAsync(
            """INSERT INTO `PrefixPointRows` (`Scope`, `Id`, `Other`, `Payload`) VALUES (8, 1, 0, 'outside')""",
            cancellationToken);

        if (!empty)
        {
            await seed.Database.ExecuteSqlRawAsync(
                """INSERT INTO `PrefixPointRows` (`Scope`, `Id`, `Other`, `Payload`) VALUES (7, 1, 0, 'inside')""",
                cancellationToken);
        }
    }

    private static ValueTask<MySqlGraphMutationScope> OpenAsync(
        NativeContext context,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationScope.OpenAsync(
        context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding,
        execution,
        boundary,
        cancellationToken);

    private readonly record struct PrefixKey(long Value);

    private sealed class PrefixCodec
    {
        internal int Encoded { get; private set; }

        internal long Encode(
            PrefixKey value
        ) => value.Value
            + (Encoded++ == 0
                ? 0
                : 1);

        internal long? EncodeNull(

            // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed
            // value.
            // ReSharper disable once UnusedParameter.Local
            PrefixKey value
        )
        {
            Encoded++;

            return null;
        }

        internal void Reset() => Encoded = 0;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixRow : INativeHostEntity
    {
        public PrefixRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public PrefixKey Scope { get; set; }
        public long Id { get; set; }
        public PrefixKey Other { get; set; }
        public string Payload { get; set; } = string.Empty;
    }
}
