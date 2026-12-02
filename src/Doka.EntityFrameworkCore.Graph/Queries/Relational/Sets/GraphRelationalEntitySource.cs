namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps a source's mapped Host projection beside its original native matching coordinates.</summary>
internal sealed class GraphRelationalEntitySource<TSource, TEntity>
    where TSource : class
    where TEntity : class
{
    public TSource Original { get; init; } = null!;
    public TEntity Entity { get; init; } = null!;
}
