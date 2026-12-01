namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Keeps native parent and child occurrences in one EF query without entity materialization.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphFeaturePair<TParent, TChild>(
    TParent Parent,
    TChild Child
);
