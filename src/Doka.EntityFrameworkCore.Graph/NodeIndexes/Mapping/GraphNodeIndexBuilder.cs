namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Assigns common optional-index ownership, visibility, membership, and storage roles.</summary>
/// <typeparam name="TSelf">The concrete builder retained by fluent configuration.</typeparam>
/// <typeparam name="TEntity">The existing mapped node source.</typeparam>
[PublicAPI]
public abstract class GraphNodeIndexBuilder<TSelf, TEntity>
    where TSelf : GraphNodeIndexBuilder<TSelf, TEntity>
    where TEntity : class
{
    internal GraphNodeIndexBuilder(
        GraphNodeIndexDeclaration declaration
    )
    {
        IndexDeclaration = declaration;
    }

    internal GraphNodeIndexDeclaration IndexDeclaration { get; }

    /// <summary>Explicitly selects process or database index storage.</summary>
    /// <param name="storage">The selected index storage form.</param>
    /// <returns>This builder.</returns>
    public TSelf UseStorage(
        GraphNodeIndexStorage storage
    )
    {
        if (!Enum.IsDefined(storage))
        {
            throw new ArgumentOutOfRangeException(nameof(storage));
        }

        IndexDeclaration.Storage = storage;

        return (TSelf)this;
    }

    /// <summary>Explicitly selects a captured fixed snapshot or coordinated synchronous maintenance.</summary>
    /// <param name="visibility">The selected change-visibility contract.</param>
    /// <returns>This builder.</returns>
    public TSelf WithVisibility(
        GraphNodeIndexVisibility visibility
    )
    {
        if (!Enum.IsDefined(visibility))
        {
            throw new ArgumentOutOfRangeException(nameof(visibility));
        }

        IndexDeclaration.Visibility = visibility;

        return (TSelf)this;
    }

    /// <summary>Restricts index membership without changing structural graph participation.</summary>
    /// <param name="predicate">The mapped, provider-qualified membership predicate.</param>
    /// <returns>This builder.</returns>
    public TSelf Where(
        Expression<Func<TEntity, bool>> predicate
    )
    {
        IndexDeclaration.Membership = GraphDeclarationMerge.Select(
            IndexDeclaration.Membership,
            predicate,
            "NodeIndex.Membership");

        return (TSelf)this;
    }

    /// <summary>Assigns the explicit prefix and schema of database-owned index tables.</summary>
    /// <param name="tablePrefix">The prefix for the header, generation, and node tables.</param>
    /// <param name="schema">The explicit schema, or null for the provider default.</param>
    /// <returns>This builder.</returns>
    public TSelf ToTables(
        string tablePrefix,
        string? schema
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tablePrefix);
        IndexDeclaration.TablePrefix = tablePrefix;
        IndexDeclaration.Schema = schema;

        return (TSelf)this;
    }
}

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

/// <summary>Assigns a typed mapped scalar or explicit component sort key.</summary>
/// <typeparam name="TEntity">The existing mapped node source.</typeparam>
/// <typeparam name="TSortKey">The complete typed sort-key value.</typeparam>
[PublicAPI]
public sealed class GraphOrderedIndexBuilder<TEntity, TSortKey>
    : GraphNodeIndexBuilder<GraphOrderedIndexBuilder<TEntity, TSortKey>, TEntity>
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
