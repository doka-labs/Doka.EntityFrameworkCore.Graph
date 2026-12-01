namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
// that type.
// https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
/// <summary>Keeps expression composition typed without materializing either join-side entity.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphWorksetJoin<TOriginal>(
    Dictionary<string, object> Current,
    TOriginal Original
);
