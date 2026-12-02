namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Adds the actual mapped original identity only when the definition is a multigraph.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalEdgeRow<TNodeKey, TEdgeKey>(
    TNodeKey Source,
    TNodeKey Target,
    TEdgeKey Key,
    EdgeKind Kind,
    bool SourceExists,
    bool TargetExists,
    bool SourceAdmitted,
    bool TargetAdmitted,
    bool EdgeAdmitted,
    int SourceClaims,
    int TargetClaims
) : GraphRelationalEdgeRow<TNodeKey>(
    Source,
    Target,
    Kind,
    SourceExists,
    TargetExists,
    SourceAdmitted,
    TargetAdmitted,
    EdgeAdmitted,
    SourceClaims,
    TargetClaims)
    where TNodeKey : notnull
    where TEdgeKey : notnull;
