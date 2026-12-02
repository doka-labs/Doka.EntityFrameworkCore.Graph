namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps native parent and child occurrences in one EF query without entity materialization.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalFeaturePair<TParent, TChild>(
    TParent Parent,
    TChild Child
);
