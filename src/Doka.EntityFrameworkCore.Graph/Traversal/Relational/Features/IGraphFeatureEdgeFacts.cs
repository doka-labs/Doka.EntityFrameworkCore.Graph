namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares projected integrity facts while native adapters retain their actual original-row types.</summary>
internal interface IGraphFeatureEdgeFacts<out TNodeKey>
    where TNodeKey : notnull
{
    TNodeKey Source { get; }
    TNodeKey Target { get; }
    EdgeKind Kind { get; }
    bool SourceExists { get; }
    bool TargetExists { get; }
    bool SourceAdmitted { get; }
    bool TargetAdmitted { get; }
    bool EdgeAdmitted { get; }
    int SourceClaims { get; }
    int TargetClaims { get; }
}
