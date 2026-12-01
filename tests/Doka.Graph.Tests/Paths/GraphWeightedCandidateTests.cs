namespace Doka.Graph.Tests;

/// <summary>Checks real weighted candidate ownership, exact compensation and failure boundaries.</summary>
public sealed partial class GraphWeightedCandidateTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_expectedEdgeKeysOneToThree = [1, 2, 3];
    private static readonly int[] s_expectedEdgeKeysTwentyAndOneTwenty = [20, 120];
    private static readonly int[] s_expectedEdgeKeysTwentyTwoElevenThirty = [22, 11, 30];
    private readonly ITestOutputHelper _output;

    public GraphWeightedCandidateTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Names the reference and independent signed candidate combinations.</summary>
    public static IEnumerable<TheoryDataRow<int>> SignedStrategies
    {
        get
        {
            // WHY: Yield the signed strategy's literal case codes directly from this fixture-owned inventory.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var strategy in new[]
                {
                    0,
                    1,
                    2,
                    5,
                    6,
                })
            {
                yield return new TheoryDataRow<int>(strategy);
            }
        }
    }

    /// <summary>Names exact/compact and duplicate/indexed nonnegative combinations.</summary>
    public static IEnumerable<TheoryDataRow<int>> NonnegativeStrategies
    {
        get
        {
            // WHY: Yield the four literal nonnegative strategy codes directly from this fixture-owned inventory.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var strategy in new[] { 0, 4, 8, 12 })
            {
                yield return new TheoryDataRow<int>(strategy);
            }
        }
    }

    /// <summary>Supplies actual owner failures for signed and nonnegative candidate routes.</summary>
    public static IEnumerable<TheoryDataRow<int>> FailureStrategies
    {
        get
        {
            // WHY: Yield the literal failure-route codes directly from this fixture-owned inventory.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var candidate in new[]
                {
                    0,
                    1,
                    2,
                    5,
                    6,
                    8,
                    12,
                    16,
                    20,
                    24,
                    28,
                })
            {
                yield return new TheoryDataRow<int>(candidate);
            }
        }
    }

    /// <summary>Continues throwing after the first hash failure so compensation cannot re-enter Host code.</summary>
    private sealed class PersistentWorklistComparer : IEqualityComparer<int>
    {
        internal int? FailAfterSuccessfulHashes { get; set; }
        internal Exception Failure { get; } = new InvalidOperationException("persistent-worklist-comparer-sentinel");

        public bool Equals(
            int left,
            int right
        ) => left == right;

        public int GetHashCode(
            int value
        )
        {
            if (FailAfterSuccessfulHashes is { } remaining)
            {
                if (remaining == 0)
                {
                    throw Failure;
                }

                FailAfterSuccessfulHashes = remaining - 1;
            }

            return value;
        }
    }

    /// <summary>Models an actual qualified key-comparison failure without changing the priority order.</summary>
    private sealed class FaultingNodeComparer : IEqualityComparer<int>
    {
        internal bool Armed { get; set; }
        internal Exception Failure { get; } = new InvalidOperationException("native-key-comparer-sentinel");

        public bool Equals(
            int left,
            int right
        ) => left == right;

        public int GetHashCode(
            int value
        )
        {
            if (Armed)
            {
                throw Failure;
            }

            return value;
        }
    }
}
