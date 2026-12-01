namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains native result identity beside an explicitly requested detached Host entity.</summary>
internal sealed class GraphRelationalEntityResult<TEntity>
    where TEntity : class
{
    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    [UsedImplicitly]
    public Dictionary<string, object> Result { get; init; } = null!;

    [UsedImplicitly]
    public TEntity Entity { get; init; } = null!;
}
