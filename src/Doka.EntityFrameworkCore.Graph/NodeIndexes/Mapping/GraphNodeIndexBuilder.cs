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
