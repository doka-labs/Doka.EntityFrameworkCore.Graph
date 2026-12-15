namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Assigns a typed mapped scalar or explicit component sort key.</summary>
/// <typeparam name="TEntity">The existing mapped node source.</typeparam>
/// <typeparam name="TSortKey">The complete typed sort-key value.</typeparam>
[PublicAPI]
public sealed class
    GraphOrderedIndexBuilder<TEntity, TSortKey> : GraphNodeIndexBuilder<GraphOrderedIndexBuilder<TEntity, TSortKey>,
    TEntity>
    where TEntity : class
{
    internal GraphOrderedIndexBuilder(
        GraphNodeIndexDeclaration declaration
    ) : base(declaration) { }

    /// <summary>Assigns one existing mapped scalar as the complete sort key.</summary>
    /// <param name="key">The mapped sort-key property.</param>
    /// <returns>This builder.</returns>
    public GraphOrderedIndexBuilder<TEntity, TSortKey> Key(
        Expression<Func<TEntity, TSortKey>> key
    )
    {
        IndexDeclaration.SortKey = GraphDeclarationMerge.Select(
            IndexDeclaration.SortKey,
            GraphPropertySelection.Create(key),
            "NodeIndex.SortKey");

        return this;
    }

    /// <summary>Assigns the existing explicitly mapped components of a typed composite sort key.</summary>
    /// <typeparam name="TComponentKey">The nonnull component-key shape matching this sort-key type.</typeparam>
    /// <typeparam name="TParts">The mapped component projection shape.</typeparam>
    /// <param name="shape">The typed split/composition contract.</param>
    /// <param name="parts">The mapped component projection.</param>
    /// <returns>This builder.</returns>
    public GraphOrderedIndexBuilder<TEntity, TSortKey> Key<TComponentKey, TParts>(
        GraphKeyShape<TComponentKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TComponentKey : notnull
    {
        if (typeof(TComponentKey) != typeof(TSortKey))
        {
            throw new ArgumentException("The component shape must preserve the declared sort-key type.", nameof(shape));
        }

        IndexDeclaration.SortKey = GraphDeclarationMerge.Select(
            IndexDeclaration.SortKey,
            GraphComponentSelection.Create(shape, parts),
            "NodeIndex.SortKey");

        return this;
    }

    /// <summary>Selects ascending or descending lexicographic component order.</summary>
    /// <param name="descending">Whether the sort-key order is descending.</param>
    /// <returns>This builder.</returns>
    public GraphOrderedIndexBuilder<TEntity, TSortKey> Descending(
        bool descending
    )
    {
        IndexDeclaration.Descending = descending;

        return this;
    }

    /// <summary>Explicitly assigns placement of nullable sort-key components.</summary>
    /// <param name="nullOrder">The selected null-placement contract.</param>
    /// <returns>This builder.</returns>
    public GraphOrderedIndexBuilder<TEntity, TSortKey> Nulls(
        GraphNodeIndexNullOrder nullOrder
    )
    {
        if (!Enum.IsDefined(nullOrder))
        {
            throw new ArgumentOutOfRangeException(nameof(nullOrder));
        }

        IndexDeclaration.NullOrder = nullOrder;

        return this;
    }
}
