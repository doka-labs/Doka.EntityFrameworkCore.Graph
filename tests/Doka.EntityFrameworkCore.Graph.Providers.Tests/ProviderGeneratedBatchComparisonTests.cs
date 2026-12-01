namespace Doka.Graph.Providers.Tests;

/// <summary>Compares complete rowwise and bundled generated readback, including compound logical identities.</summary>
public sealed partial class ProviderGeneratedBatchComparisonTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderGeneratedBatchComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets plain/typed input and both real readback strategies for every selected native target.</summary>
    public static TheoryData<string, bool, bool> Cases
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                data.Add(target.Alias, false, false);
                data.Add(target.Alias, false, true);
                data.Add(target.Alias, true, false);
                data.Add(target.Alias, true, true);
            }

            return data;
        }
    }

    private static GraphQueryOptions Options(
        bool bundled
    ) => new()
    {
        Algorithms = new GraphAlgorithmOptions
        {
            MutationComparison = new GraphMutationComparisonOptions
            {
                GeneratedCapture = bundled
                    ? GraphGeneratedCaptureStrategy.BundledReadback
                    : GraphGeneratedCaptureStrategy.Rowwise,
            },
        },
    };

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BatchGraph : GraphAccess<long, long, BatchKey>
    {
        internal static GraphData<BatchData> Data { get; } = new("providers.batch-data");
    }

    private readonly record struct BatchKey(
        long Id,
        string Token
    );

    private sealed record BatchData(
        string Payload,
        long Amount
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BatchNode
    {
        public long Id { get; set; }
        public bool Enabled { get; set; } = true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BatchEdge
    {
        public long Id { get; set; }
        public string Token { get; set; } = string.Empty;
        public long Source { get; set; }
        public long Target { get; set; }
        public string Payload { get; set; } = string.Empty;
        public long Amount { get; set; }
    }
}
