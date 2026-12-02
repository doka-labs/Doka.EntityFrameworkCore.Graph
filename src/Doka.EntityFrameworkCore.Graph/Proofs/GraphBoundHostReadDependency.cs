namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps domain normalization in the same canonical family as the owning graph.</summary>
internal sealed class GraphBoundHostReadDependency
{
    public GraphBoundHostReadDependency(
        IConventionEntityType entityType,
        GraphBoundKey domainKey,
        bool fixedDomain = false
    )
    {
        EntityType = entityType;
        DomainKey = domainKey;
        FixedDomain = fixedDomain;
    }

    internal IConventionEntityType EntityType { get; }
    internal GraphBoundKey DomainKey { get; set; }
    internal bool FixedDomain { get; }
}
