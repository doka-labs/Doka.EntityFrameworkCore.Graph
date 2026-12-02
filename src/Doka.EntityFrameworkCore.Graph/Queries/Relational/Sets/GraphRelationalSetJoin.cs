namespace Doka.EntityFrameworkCore.Graph;

// WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
// that type.
// https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
/// <summary>Retains an origin frontier row alongside its correlated original edge during EF translation.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalSetJoin<TEntity>(
    Dictionary<string, object> Current,
    TEntity Original
);
