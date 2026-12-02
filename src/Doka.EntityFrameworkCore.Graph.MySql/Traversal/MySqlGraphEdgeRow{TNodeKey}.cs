namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Projects endpoint facts without inventing a simple edge identity for missing native endpoints.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal record MySqlGraphEdgeRow<TNodeKey>(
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
