namespace Doka.EntityFrameworkCore.Graph;

public partial class NodeBuilder<TEntity>
    where TEntity : class
{
    /// <summary>Describes one optional named k-d index over this existing node source.</summary>
    /// <param name="name">The stable index name within this graph definition.</param>
    /// <param name="configure">The explicit coordinates, membership, storage, and visibility mapping.</param>
    /// <returns>This node builder.</returns>
    public NodeBuilder<TEntity> HasKdIndex(
        string name,
        Action<GraphKdIndexBuilder<TEntity>> configure
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var declaration = new GraphNodeIndexDeclaration(name, GraphNodeIndexKind.Kd, null);
        configure(new GraphKdIndexBuilder<TEntity>(declaration));
        AddIndex(declaration);

        return this;
    }

    /// <summary>Describes one optional named ordered index over this existing node source.</summary>
    /// <typeparam name="TSortKey">The complete mapped sort-key type.</typeparam>
    /// <param name="name">The stable index name within this graph definition.</param>
    /// <param name="configure">The explicit sort-key, membership, storage, and visibility mapping.</param>
    /// <returns>This node builder.</returns>
    public NodeBuilder<TEntity> HasOrderedIndex<TSortKey>(
        string name,
        Action<GraphOrderedIndexBuilder<TEntity, TSortKey>> configure
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var declaration = new GraphNodeIndexDeclaration(name, GraphNodeIndexKind.Ordered, typeof(TSortKey));
        configure(new GraphOrderedIndexBuilder<TEntity, TSortKey>(declaration));
        AddIndex(declaration);

        return this;
    }

    /// <summary>Publishes a complete declaration only after its configuration callback succeeds.</summary>
    private void AddIndex(
        GraphNodeIndexDeclaration declaration
    )
    {
        var existing = Declaration.Indexes?.Find(index =>
            StringComparer.Ordinal.Equals(index.Name, declaration.Name));

        if (existing is not null)
        {
            if (!existing.EquivalentTo(declaration))
            {
                throw new InvalidOperationException("A node source already declares this index differently.");
            }

            return;
        }

        (Declaration.Indexes ??= []).Add(declaration);
    }
}
