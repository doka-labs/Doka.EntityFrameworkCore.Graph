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
