namespace Doka.Graph.Providers.Tests;

/// <summary>Compares ordinary EF materialization with native Graph capture of a shared volatile scalar.</summary>
public sealed partial class ProviderVolatileProjectedInputTests
{
    private const int InputCount = 8;
    private static readonly double[] s_expectedProviderVolatileProjectedInput1 = [0.125d, 0.25d];
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderVolatileProjectedInputTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Runs the same volatile carrier on both compilation and cached execution paths.</summary>
    public static TheoryData<string, bool> ProjectionCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets both public metadata-tag operators for each selected native target.</summary>
    public static TheoryData<string, bool> TagCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private static async Task PrepareAsync(
        VolatileContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        host.Nodes.AddRange(new VolatileNode { Id = 1 }, new VolatileNode { Id = 2 });

        for (var index = 0; index < InputCount; index++)
        {
            host.Inputs.Add(new VolatileSeed { Id = index + 1 });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<List<VolatilePayload>> CaptureAsync(
        VolatileContext host,
        CancellationToken cancellationToken
    )
    {
        var sampled = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                Sample = EF.Functions.Random(),
            });

        var inputs = sampled.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(
            new NamedEdgeInput<long, long>(row.Id, new EdgeInput<long>(1, 2)),
            GraphValue.Specified(new VolatilePayload(row.Sample, row.Sample))));

        _ = await host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs)
            .ExecuteAsync(cancellationToken);

        return await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(cancellationToken);
    }

    private sealed class NativeProjectionDiagnostics
        : DbCommandInterceptor
    {
        private readonly ITestOutputHelper _output;

        public NativeProjectionDiagnostics(
            ITestOutputHelper output
        )
        {
            _output = output;
        }

        /// <inheritdoc />
        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            _output.WriteLine("Actual EF native command:\n{0}", result.CommandText);

            return result;
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<VolatilePayload> Payload { get; } = new("providers.shared-volatile-payload");
    }

    private sealed record VolatilePayload(
        double FirstSample,
        double SameSample
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public double FirstSample { get; set; }
        public double SameSample { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileSeed
    {
        public long Id { get; set; }
    }
}
