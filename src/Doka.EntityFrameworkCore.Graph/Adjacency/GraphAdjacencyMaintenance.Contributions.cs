namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphAdjacencyMaintenance
{
    internal static GraphAdjacencyContributionEvidence ObservePublication(
        GraphAdjacencyContributionEvidence evidence,
        GraphAdjacencyPublishedRow row,
        int? orientation,
        int expected
    )
    {
        if (row.Proof is GraphAdjacencyEffectProof.Unproven)
        {
            return evidence;
        }

        if (row.Inserted is < 0 or > 1
            || row.Proof is not (GraphAdjacencyEffectProof.Readback
                or GraphAdjacencyEffectProof.ExactProtectedStatement)
            || (row.Proof is GraphAdjacencyEffectProof.ExactProtectedStatement && row.Inserted != 1))
        {
            throw ContributionFailure("A publication row lacks an exact native tuple effect or readback witness.");
        }

        return orientation is { } ordinal
            ? ObserveOrientation(evidence, ordinal, expected, true)
            : evidence with { Owner = true };
    }

    internal static void RequireOrientationOrdinal(
        int orientation,
        int expected
    )
    {
        if (orientation < 0
            || orientation >= expected
            || expected is < 1 or > 2)
        {
            throw ContributionFailure("A retained original has an invalid native orientation ordinal.");
        }
    }

    internal static GraphAdjacencyContributionEvidence ObserveOrientation(
        GraphAdjacencyContributionEvidence evidence,
        int orientation,
        int expected,
        bool matches
    )
    {
        RequireOrientationOrdinal(orientation, expected);
        var bit = 1U << orientation;

        if (!matches
            || (evidence.Orientations & bit) != 0)
        {
            throw ContributionFailure("A retained original has a wrong or repeated complete orientation witness.");
        }

        return evidence with
        {
            Count = checked(evidence.Count + 1),
            Orientations = evidence.Orientations | bit,
        };
    }

    internal static GraphAdjacencyContributionEvidence ObserveNativeOrientation(
        GraphAdjacencyContributionEvidence evidence,
        byte orientation,
        byte storedKind,
        EdgeKind expectedKind,
        int expectedCount,
        bool matchesOriginal,
        bool isSelf,
        bool reciprocal
    )
    {
        var matches = orientation == evidence.Count
            && storedKind == (byte)expectedKind
            && matchesOriginal
            && (expectedKind is not EdgeKind.Undirected
                || (isSelf == (expectedCount == 1) && (expectedCount != 2 || reciprocal)));

        return ObserveOrientation(evidence, orientation, expectedCount, matches);
    }

    internal static GraphAdjacencyContributionEvidence RequireContribution(
        GraphAdjacencyContributionEvidence evidence,
        int expected
    ) => IsCompleteContribution(evidence, expected)
        ? evidence
        : throw ContributionFailure("A retained original is missing its complete native owner/orientation relation.");

    internal static bool IsCompleteContribution(
        GraphAdjacencyContributionEvidence evidence,
        int expected
    ) => expected is 1 or 2
        && evidence.Owner
        && evidence.Count == expected
        && evidence.Orientations == (1U << expected) - 1;

    internal static async ValueTask<GraphAdjacencyContributionEvidence> ReadContributionAsync<TRows>(
        TRows rows,
        GraphAdjacencyOriginalReferences references,
        CancellationToken cancellationToken
    )
        where TRows : struct, IGraphAdjacencyContributionRows
    {
        if (!await rows
            .ReadOwnerAsync(references, cancellationToken)
            .ConfigureAwait(false))
        {
            throw ContributionFailure("Validated adjacency coverage is missing its complete actual original witness.");
        }

        var evidence = await rows
            .ReadOrientationsAsync(references, cancellationToken)
            .ConfigureAwait(false);

        return RequireContribution(evidence with { Owner = true }, rows.OrientationCount);
    }

    internal static GraphAdjacencyContributionDefect InspectContribution(
        GraphAdjacencyAggregateEvidence evidence,
        bool multigraph,
        int expected
    )
    {
        var defect = GraphAdjacencyContributionDefect.None;

        if (expected is < 1 or > 2
            || evidence.Orientations != expected
            || evidence.FirstOrientation != 1
            || evidence.SecondOrientation != expected - 1
            || evidence.WrongOrientations != 0)
        {
            defect |= GraphAdjacencyContributionDefect.Orientations;
        }

        if (evidence.Owners
            != (multigraph
                ? 1
                : 0)
            || evidence.WrongOwners != 0
            || evidence.OriginalMaps != 1
            || evidence.PositiveOriginalMaps != 1)
        {
            defect |= GraphAdjacencyContributionDefect.OwnerOrMap;
        }

        return defect;
    }

    private static GraphMutationRejectedException ContributionFailure(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
