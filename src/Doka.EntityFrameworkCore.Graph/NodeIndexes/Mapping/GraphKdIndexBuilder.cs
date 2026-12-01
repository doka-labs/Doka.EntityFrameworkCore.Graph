namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Assigns ordered mapped double coordinates to a named k-d index.</summary>
/// <typeparam name="TEntity">The existing mapped node source.</typeparam>
[PublicAPI]
public sealed class GraphKdIndexBuilder<TEntity> : GraphNodeIndexBuilder<GraphKdIndexBuilder<TEntity>, TEntity>
    where TEntity : class
{
    internal GraphKdIndexBuilder(
        GraphNodeIndexDeclaration declaration
    ) : base(declaration) { }

    /// <summary>Appends one explicit coordinate axis in its declared order.</summary>
    /// <param name="coordinate">The mapped double-valued coordinate or explicit conversion.</param>
    /// <returns>This builder.</returns>
    public GraphKdIndexBuilder<TEntity> Axis(
        Expression<Func<TEntity, double>> coordinate
    )
    {
        ArgumentNullException.ThrowIfNull(coordinate);
        IndexDeclaration.Coordinates.Add(coordinate);

        return this;
    }
}
