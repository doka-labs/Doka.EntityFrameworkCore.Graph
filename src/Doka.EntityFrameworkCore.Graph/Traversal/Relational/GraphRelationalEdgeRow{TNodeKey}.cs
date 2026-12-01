namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Projects endpoint facts without inventing a simple edge identity for missing native endpoints.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal record GraphRelationalEdgeRow<TNodeKey>(
    TNodeKey Source,
    TNodeKey Target,
    EdgeKind Kind,
    bool SourceExists,
    bool TargetExists,
    bool SourceAdmitted,
    bool TargetAdmitted,
    bool EdgeAdmitted,
    int SourceClaims,
    int TargetClaims
) : IGraphFeatureEdgeFacts<TNodeKey>
    where TNodeKey : notnull;
