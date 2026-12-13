namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes graph rules over an existing EF model without requiring host entity inheritance.</summary>
/// <typeparam name="TGraph">The graph access definition type, independent of host entity inheritance.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public sealed class GraphModelBuilder<TGraph>
    where TGraph : GraphAccess
{
    internal GraphModelBuilder(
        GraphDefinitionDeclaration declaration
    )
    {
        Declaration = declaration;
    }

    internal GraphDefinitionDeclaration Declaration { get; }

    /// <summary>Declares optional finite host-write coverage under an existing complete instance proof owner.</summary>
    /// <typeparam name="TDomainKey">The complete canonical graph key type.</typeparam>
    /// <param name="name">The stable name of this coverage contract within the definition.</param>
    /// <param name="configure">Selects existing sources, proof ownership and mapped dependency domains.</param>
    /// <returns>This builder for declaration composition.</returns>
    /// <remarks>
    /// Every relevant dependency writer must preserve the declared proof scope. Metadata alone
    /// grants no save permission or validated baseline and cannot certify arbitrary host writer code.
    /// </remarks>
    public GraphModelBuilder<TGraph> HasHostReadProof<TDomainKey>(
        string name,
        Action<GraphHostReadProofBuilder<TDomainKey>> configure
    )
        where TDomainKey : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var declaration = new GraphHostReadProofDeclaration(name, typeof(TDomainKey));

        configure(new GraphHostReadProofBuilder<TDomainKey>(declaration));
        var existing = Declaration.HostReadProofs.Find(proof => proof.Name == name);

        if (existing is not null
            && !existing.EquivalentTo(declaration))
        {
            throw new InvalidOperationException($"The host-read proof '{name}' is already configured differently.");
        }

        if (existing is null)
        {
            Declaration.HostReadProofs.Add(declaration);
        }

        return this;
    }

    /// <summary>Requests provider-managed change capture where the mapping supports it.</summary>
    /// <returns>This builder for further configuration.</returns>
    /// <remarks>
    /// Apply ordinary EF migrations before writing. A provider without a qualified journal uses
    /// exact comparison. Conflicting ownership remains an error. This preference cannot weaken
    /// a provider-specific requirement. Check the writer for the resolved model choice.
    /// </remarks>
    public GraphModelBuilder<TGraph> PreferChangeJournal()
    {
        Declaration.PreferChangeJournal = true;

        return this;
    }

    /// <summary>Declares directed edges as the graph's stable mapped kind.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphModelBuilder<TGraph> IsDirected()
    {
        if (Declaration.Kind is { } configured
            && configured != GraphKind.Directed)
        {
            throw new InvalidOperationException("A graph definition cannot select conflicting structural kinds.");
        }

        Declaration.Kind = GraphKind.Directed;

        return this;
    }

    /// <summary>Declares one undirected relationship per edge, traversable in both directions.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphModelBuilder<TGraph> IsUndirected()
    {
        if (Declaration.Kind is { } configured
            && configured != GraphKind.Undirected)
        {
            throw new InvalidOperationException("A graph definition cannot select conflicting structural kinds.");
        }

        Declaration.Kind = GraphKind.Undirected;

        return this;
    }

    /// <summary>Declares explicit coexistence of directed and undirected edges in one mapping.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphModelBuilder<TGraph> IsMixed()
    {
        if (Declaration.Kind is { } configured
            && configured != GraphKind.Mixed)
        {
            throw new InvalidOperationException("A graph definition cannot select conflicting structural kinds.");
        }

        Declaration.Kind = GraphKind.Mixed;

        return this;
    }

    /// <summary>
    /// Explicitly enables independent parallel edge identities instead of simple-graph set semantics.
    /// </summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphModelBuilder<TGraph> IsMultigraph()
    {
        Declaration.IsMultigraph = true;

        return this;
    }

    /// <summary>Explicitly permits stored self-edges, independently of self-reachability query behavior.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphModelBuilder<TGraph> AllowSelfEdges()
    {
        Declaration.AllowSelfEdges = true;

        return this;
    }

    /// <summary>Assigns the stable graph-definition identity used to distinguish mappings.</summary>
    /// <param name="identity">The stable identity of this graph definition.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphModelBuilder<TGraph> HasIdentity(
        string identity
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identity);
        Declaration.Identity = GraphDeclarationMerge.Select(Declaration.Identity, identity, "Identity");

        return this;
    }

    /// <summary>Assigns one fixed graph-instance key when row sources have no instance-key column.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="key">The fixed graph-instance key supplied explicitly by the mapping.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphModelBuilder<TGraph> FixedInstance<TKey>(
        TKey key
    )
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        var value = new GraphFixedInstanceDeclaration<TKey>(key);
        Declaration.FixedInstance = GraphDeclarationMerge.Select(
            Declaration.FixedInstance,
            value,
            "FixedInstance");

        return this;
    }

    /// <summary>Describes the mapped host source defining graph instances.</summary>
    /// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void Instances<TEntity>(
        Action<InstanceBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(new InstanceBuilder<TEntity>(Declaration.Source(typeof(TEntity), GraphSourceKind.Instance)));
    }

    /// <summary>Describes the explicitly named EF source defining graph instances.</summary>
    /// <typeparam name="TEntity">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void Instances<TEntity>(
        string entityTypeName,
        Action<InstanceBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        configure(
            new InstanceBuilder<TEntity>(
                Declaration.Source(
                    typeof(TEntity),
                    GraphSourceKind.Instance,
                    entityTypeName)));
    }

    /// <summary>Describes a separate node participation source and its explicit key roles.</summary>
    /// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void Nodes<TEntity>(
        Action<NodeBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(new NodeBuilder<TEntity>(Declaration.Source(typeof(TEntity), GraphSourceKind.Node)));
    }

    /// <summary>Describes node participation from one explicitly named EF source.</summary>
    /// <typeparam name="TEntity">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void Nodes<TEntity>(
        string entityTypeName,
        Action<NodeBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        configure(new NodeBuilder<TEntity>(Declaration.Source(typeof(TEntity), GraphSourceKind.Node, entityTypeName)));
    }

    /// <summary>Describes host-owned node existence requiring coordinated lifecycle mutations.</summary>
    /// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void HostNodes<TEntity>(
        Action<NodeBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(new NodeBuilder<TEntity>(Declaration.Source(typeof(TEntity), GraphSourceKind.HostNode)));
    }

    /// <summary>Describes host-owned node existence from one explicitly named EF source.</summary>
    /// <typeparam name="TEntity">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void HostNodes<TEntity>(
        string entityTypeName,
        Action<NodeBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        configure(
            new NodeBuilder<TEntity>(
                Declaration.Source(typeof(TEntity), GraphSourceKind.HostNode, entityTypeName)));
    }

    /// <summary>Describes an existing EF edge source and its explicit graph roles.</summary>
    /// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void Edges<TEntity>(
        Action<EdgeBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(new EdgeBuilder<TEntity>(Declaration.Source(typeof(TEntity), GraphSourceKind.Edge)));
    }

    /// <summary>Describes graph edges from one explicitly named EF source.</summary>
    /// <typeparam name="TEntity">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void Edges<TEntity>(
        string entityTypeName,
        Action<EdgeBuilder<TEntity>> configure
    )
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        configure(new EdgeBuilder<TEntity>(Declaration.Source(typeof(TEntity), GraphSourceKind.Edge, entityTypeName)));
    }

    /// <summary>Describes temporal input policy only for mappings that opt into temporal behavior.</summary>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    public void Time(
        Action<GraphTimeBuilder> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);
        var declaration = Declaration.Time?.Clone() ?? new GraphTimeDeclaration();
        configure(new GraphTimeBuilder(declaration));
        Declaration.Time = declaration;
    }
}
