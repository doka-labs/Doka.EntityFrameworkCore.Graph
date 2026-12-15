namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    private int _profileRows;
    private Dictionary<TNodeKey, ProfilePage>? _profiles;

    private void Remember(
        IGraphFeaturePage<TNodeKey> page,
        TNodeKey current,
        GraphTraversalDirection direction,
        GraphRelationalAvailabilityPreparation<TNodeKey>.AvailabilityPage availability,
        GraphJourneyNodeFacts<TNodeKey>[] targets,
        IGraphDurationContributionSource?[] durations
    )
    {
        // WHY: Bound the index to one projection page across all revisits. Never spend an explicit host
        // retention budget on optional indexing. The session already owns the payloads and their releases.
        if (page.Count > 128 - _profileRows
            || _profiles?.ContainsKey(current) is true)
        {
            return;
        }

        Retain(1L + 3L * page.Count);
        var locators = new object?[page.Count][];

        for (var index = 0; index < locators.Length; index++)
        {
            locators[index] = page.Rows[index].Locator;
        }

        _profiles ??= new Dictionary<TNodeKey, ProfilePage>(NodeComparer);
        _profiles.Add(current, new ProfilePage(page.Source, direction, locators, availability, targets, durations));
        _profileRows += page.Count;
    }

    private sealed record ProfilePage(
        GraphSourceDescriptor Source,
        GraphTraversalDirection Direction,
        object?[][] Locators,
        GraphRelationalAvailabilityPreparation<TNodeKey>.AvailabilityPage Availability,
        GraphJourneyNodeFacts<TNodeKey>[] Targets,
        IGraphDurationContributionSource?[] Durations
    )
    {
        internal bool Matches(
            IGraphFeaturePage<TNodeKey> page,
            GraphEdgeBatch<TNodeKey, TEdgeKey> structural,
            GraphTraversalDirection direction,
            IEqualityComparer<TNodeKey> comparer
        )
        {
            if (!ReferenceEquals(Source, page.Source)
                || Locators.Length != page.Count
                || Direction != direction)
            {
                return false;
            }

            for (var index = 0; index < Locators.Length; index++)
            {
                var inspection = Targets[index].Inspection;
                var arc = structural[index];

                if (inspection.IsAdmitted != arc.IsNodeAdmitted
                    || !comparer.Equals(inspection.CanonicalKey, arc.Neighbor)
                    || !Locators[index]
                        .AsSpan()
                        .SequenceEqual(page.Rows[index].Locator))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
