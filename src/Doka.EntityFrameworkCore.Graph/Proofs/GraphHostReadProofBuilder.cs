namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Declares finite host-write coverage for an existing graph proof owner.</summary>
/// <typeparam name="TDomainKey">The complete canonical graph key type.</typeparam>
public sealed class GraphHostReadProofBuilder<TDomainKey>
    where TDomainKey : notnull
{
    private readonly GraphHostReadProofDeclaration _declaration;

    internal GraphHostReadProofBuilder(
        GraphHostReadProofDeclaration declaration
    )
    {
        _declaration = declaration;
    }

    /// <summary>Selects the existing instance source and its configured host/private proof components.</summary>
    /// <typeparam name="TEntity">The exact mapped instance CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> FromInstance<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class
    {
        if (_declaration.PrivateOwner)
        {
            throw new InvalidOperationException("A read proof already selects the private instance owner.");
        }

        _declaration.Owner = GraphDeclarationMerge.Select(
            _declaration.Owner,
            new GraphHostReadSourceSelection(typeof(TEntity), GraphSourceKind.Instance, entityTypeName),
            "HostReadProof.Owner");

        return this;
    }

    /// <summary>Selects the existing definition-wide private instance proof owner.</summary>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> FromPrivateInstance()
    {
        if (_declaration.Owner is not null)
        {
            throw new InvalidOperationException("A read proof already selects a mapped instance owner.");
        }

        _declaration.PrivateOwner = true;

        return this;
    }

    /// <summary>Covers an exact existing node source without changing its source predicates.</summary>
    /// <typeparam name="TEntity">The mapped node CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> Nodes<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class =>
        Source<TEntity>(GraphSourceKind.Node, entityTypeName);

    /// <summary>Covers an exact existing host-population source.</summary>
    /// <typeparam name="TEntity">The mapped host-node CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> HostNodes<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class =>
        Source<TEntity>(GraphSourceKind.HostNode, entityTypeName);

    /// <summary>Covers an exact existing edge source.</summary>
    /// <typeparam name="TEntity">The mapped edge CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> Edges<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class =>
        Source<TEntity>(GraphSourceKind.Edge, entityTypeName);

    /// <summary>Covers one exact existing interval source without inheriting its parent's coverage.</summary>
    /// <typeparam name="TEntity">The mapped interval CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> Windows<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class => Source<TEntity>(GraphSourceKind.Window, entityTypeName);

    /// <summary>Covers one exact existing recurrence source without inheriting its parent's coverage.</summary>
    /// <typeparam name="TEntity">The mapped recurrence CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> Recurrences<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class => Source<TEntity>(GraphSourceKind.Recurrence, entityTypeName);

    /// <summary>Covers one exact existing duration-section source with its own complete writer coverage.</summary>
    /// <typeparam name="TEntity">The mapped duration-section CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> DurationSections<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class => Source<TEntity>(GraphSourceKind.DurationSection, entityTypeName);

    /// <summary>Covers every write of an exact dependency root using the definition's existing fixed graph
    /// key.</summary>
    /// <typeparam name="TEntity">The mapped dependency CLR type.</typeparam>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    /// <remarks>Requires a fixed graph definition; variable-instance definitions require a domain projection.</remarks>
    public GraphHostReadProofBuilder<TDomainKey> FixedDependency<TEntity>(
        string? entityTypeName = null
    )
        where TEntity : class =>
        Dependency(typeof(TEntity), entityTypeName, null);

    /// <summary>Maps every write of an exact dependency root to its complete canonical domain key.</summary>
    /// <typeparam name="TEntity">The mapped dependency CLR type.</typeparam>
    /// <param name="domainKey">A mapped scalar domain property.</param>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> Dependency<TEntity>(
        Expression<Func<TEntity, TDomainKey>> domainKey,
        string? entityTypeName = null
    )
        where TEntity : class =>
        Dependency(typeof(TEntity), entityTypeName, GraphPropertySelection.Create(domainKey));

    /// <summary>Maps an explicit complete component domain using the ordinary canonical key shape.</summary>
    /// <typeparam name="TEntity">The mapped dependency CLR type.</typeparam>
    /// <typeparam name="TParts">The typed component projection.</typeparam>
    /// <param name="shape">The reversible canonical domain shape.</param>
    /// <param name="domainKey">The mapped component projection.</param>
    /// <param name="entityTypeName">The exact EF name for a shared root, when needed.</param>
    /// <returns>This coverage builder.</returns>
    public GraphHostReadProofBuilder<TDomainKey> DependencyComponents<TEntity, TParts>(
        GraphKeyShape<TDomainKey, TParts> shape,
        Expression<Func<TEntity, TParts>> domainKey,
        string? entityTypeName = null
    )
        where TEntity : class =>
        Dependency(typeof(TEntity), entityTypeName, GraphComponentSelection.Create(shape, domainKey));

    private GraphHostReadProofBuilder<TDomainKey> Source<TEntity>(
        GraphSourceKind kind,
        string? name
    )
        where TEntity : class
    {
        var source = new GraphHostReadSourceSelection(typeof(TEntity), kind, name);

        if (!_declaration.Sources.Contains(source))
        {
            _declaration.Sources.Add(source);
        }

        return this;
    }

    private GraphHostReadProofBuilder<TDomainKey> Dependency(
        Type type,
        string? name,
        GraphSelection? key
    )
    {
        var existing = _declaration.Dependencies.Find(item => item.EntityType == type
            && item.EntityTypeName == name
            && GraphDeclarationMerge.Equivalent(item.DomainKey, key));

        if (existing is not null)
        {
            return this;
        }

        _declaration.Dependencies.Add(new GraphHostReadDependencyDeclaration(type, name, key));

        return this;
    }
}
