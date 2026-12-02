namespace Doka.Graph.Tests;

public sealed partial class GraphCostOracleTests
{
    /// <summary>Checks witness continuity, orientation, original endpoints and independent exact cost.</summary>
    private static void ValidateWitness(
        GraphPath<string, int, int> path,
        CostTestEdge<int, long>[] originals,
        int source,
        int target,
        GraphTraversalDirection direction,
        Expected expected
    )
    {
        Assert.Equal(source, path.Start.Key);
        Assert.Equal(target, path.End.Key);
        Assert.Equal(expected.Hops, path.Count);
        var current = source;
        var coefficient = BigInteger.Zero;
        var arcs = Expand(originals, direction);

        // WHY: Check indexed witness steps in order while carrying the previous endpoint and cumulative cost.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < path.Count; index++)
        {
            var step = path[index];
            Assert.Equal(current, step.From.Key);
            var found = false;

            // WHY: Search indexed oracle arcs directly for a matching original identity and endpoint pair.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var arcIndex = 0; arcIndex < arcs.Count; arcIndex++)
            {
                var arc = arcs[arcIndex];

                if (arc.Key == step.Edge.Key
                    && arc.From == current
                    && arc.To == step.To.Key
                    && arc.IsReversed == step.IsReversed)
                {
                    found = true;
                    coefficient += arc.Cost;

                    break;
                }
            }

            Assert.True(found, "The returned step must be an allowed orientation of its original edge.");
            var originalFound = false;

            foreach (var original in originals)
            {
                if (original.Key != step.Edge.Key)
                {
                    continue;
                }

                originalFound = true;
                Assert.Equal(original.Source, step.Edge.Source);
                Assert.Equal(original.Target, step.Edge.Target);
                Assert.Equal(original.Kind, step.Edge.Kind);

                break;
            }

            Assert.True(originalFound);
            Assert.Equal("fixture", step.Edge.Graph.Key);
            current = step.To.Key;
        }

        Assert.Equal(target, current);
        Assert.Equal(expected.Cost, coefficient);
    }

    /// <summary>Maps oracle categories only; no production arithmetic or search participates in expectation.</summary>
    private static GraphSignedCostOutcome ToSignedOutcome(
        ExpectedOutcome outcome
    ) => outcome switch
    {
        ExpectedOutcome.Found => GraphSignedCostOutcome.Found,
        ExpectedOutcome.NoRoute => GraphSignedCostOutcome.NoRoute,
        _ => GraphSignedCostOutcome.NoFiniteMinimum,
    };

    /// <summary>Names mathematical oracle outcomes independently of production enum ordinals.</summary>
    private enum ExpectedOutcome
    {
        Found,
        NoRoute,
        NoFiniteMinimum,
    }

    /// <summary>Records one independently classified cost/hop expectation.</summary>
    private readonly record struct Expected(
        ExpectedOutcome Outcome,
        BigInteger Cost,
        int Hops
    );

    /// <summary>Records an allowed original-edge orientation and its independent integer cost coefficient.</summary>
    private readonly record struct OracleArc(
        int Key,
        int From,
        int To,
        BigInteger Cost,
        bool IsReversed
    );
}
