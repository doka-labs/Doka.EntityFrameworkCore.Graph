namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes the mapping's default ordering, completed as necessary for unique page positions.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public sealed class GraphOrderBuilder<TEntity>
    where TEntity : class
{
    private readonly List<GraphOrderDeclaration> _order;

    internal GraphOrderBuilder(
        List<GraphOrderDeclaration> order
    )
    {
        _order = order;
    }

    /// <summary>Adds an ascending mapped ordering component before necessary uniqueness completion.</summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="key">The qualified key expression for the requested effective ordering.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphOrderBuilder<TEntity> Ascending<TValue>(
        Expression<Func<TEntity, TValue>> key
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        var existing = _order.Find(item => GraphDeclarationMerge.Equivalent(item.Selection.Expression, key));

        if (existing is not null)
        {
            if (existing.Descending)
            {
                throw new InvalidOperationException("An ordering component cannot select conflicting directions.");
            }

            return this;
        }

        _order.Add(new GraphOrderDeclaration(GraphPropertySelection.Create(key), false));

        return this;
    }

    /// <summary>Adds a descending mapped ordering component before necessary uniqueness completion.</summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="key">The qualified key expression for the requested effective ordering.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphOrderBuilder<TEntity> Descending<TValue>(
        Expression<Func<TEntity, TValue>> key
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        var existing = _order.Find(item => GraphDeclarationMerge.Equivalent(item.Selection.Expression, key));

        if (existing is not null)
        {
            if (!existing.Descending)
            {
                throw new InvalidOperationException("An ordering component cannot select conflicting directions.");
            }

            return this;
        }

        _order.Add(new GraphOrderDeclaration(GraphPropertySelection.Create(key), true));

        return this;
    }
}

/// <summary>Retains explicit ordering before the compiler completes its unique native key suffix.</summary>
internal sealed record GraphOrderDeclaration(
    GraphPropertySelection Selection,
    bool Descending
);
