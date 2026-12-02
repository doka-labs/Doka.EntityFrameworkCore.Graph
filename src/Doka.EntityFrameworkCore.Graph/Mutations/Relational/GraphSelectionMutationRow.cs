namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one staged selected edge and its hidden native continuation coordinate.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>(
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge,
    long Sequence
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
