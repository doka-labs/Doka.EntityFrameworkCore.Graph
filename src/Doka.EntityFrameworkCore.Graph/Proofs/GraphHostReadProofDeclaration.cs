namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one explicit finite coverage declaration until actual model binding.</summary>
internal sealed class GraphHostReadProofDeclaration
{
    public GraphHostReadProofDeclaration(
        string name,
        Type domainKeyType
    )
    {
        Name = name;
        DomainKeyType = domainKeyType;
        Sources = [];
        Dependencies = [];
    }

    internal string Name { get; }
    internal Type DomainKeyType { get; }
    internal GraphHostReadSourceSelection? Owner { get; set; }
    internal bool PrivateOwner { get; set; }
    internal List<GraphHostReadSourceSelection> Sources { get; }
    internal List<GraphHostReadDependencyDeclaration> Dependencies { get; }

    internal bool EquivalentTo(
        GraphHostReadProofDeclaration other
    ) => Name == other.Name
        && DomainKeyType == other.DomainKeyType
        && Owner == other.Owner
        && PrivateOwner == other.PrivateOwner
        && Sources
            .OrderBy(source => source.ToString(), StringComparer.Ordinal)
            .SequenceEqual(other.Sources.OrderBy(source => source.ToString(), StringComparer.Ordinal))
        && Dependencies.Count == other.Dependencies.Count
        && Dependencies.All(dependency =>
            other.Dependencies.Any(candidate => dependency.EntityType == candidate.EntityType
                && dependency.EntityTypeName == candidate.EntityTypeName
                && GraphDeclarationMerge.Equivalent(dependency.DomainKey, candidate.DomainKey)));
}

/// <summary>Identifies an existing graph source without inventing a second source or predicate.</summary>
internal sealed record GraphHostReadSourceSelection(
    Type EntityType,
    GraphSourceKind Kind,
    string? EntityTypeName
);

/// <summary>Retains one complete domain projection over an exact mapped host root.</summary>
internal sealed record GraphHostReadDependencyDeclaration(
    Type EntityType,
    string? EntityTypeName,
    GraphSelection? DomainKey
);

/// <summary>Holds actual convention metadata only during the existing compiler pass.</summary>
internal sealed class GraphBoundHostReadProof
{
    public GraphBoundHostReadProof(
        GraphHostReadProofDeclaration declaration,
        GraphBoundSource? owner,
        IReadOnlyList<GraphBoundSource> sources,
        IReadOnlyList<GraphBoundHostReadDependency> dependencies
    )
    {
        Declaration = declaration;
        Owner = owner;
        Sources = sources;
        Dependencies = dependencies;
    }

    internal GraphHostReadProofDeclaration Declaration { get; }
    internal GraphBoundSource? Owner { get; }
    internal IReadOnlyList<GraphBoundSource> Sources { get; }
    internal IReadOnlyList<GraphBoundHostReadDependency> Dependencies { get; }
}

/// <summary>Keeps domain normalization in the same canonical family as the owning graph.</summary>
internal sealed class GraphBoundHostReadDependency
{
    public GraphBoundHostReadDependency(
        IConventionEntityType entityType,
        GraphBoundKey domainKey,
        bool fixedDomain = false
    )
    {
        EntityType = entityType;
        DomainKey = domainKey;
        FixedDomain = fixedDomain;
    }

    internal IConventionEntityType EntityType { get; }
    internal GraphBoundKey DomainKey { get; set; }
    internal bool FixedDomain { get; }
}
