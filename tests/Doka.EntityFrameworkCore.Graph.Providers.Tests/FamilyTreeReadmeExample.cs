namespace Doka.Graph.Providers.Tests;

/// <summary>The example of the Doka.EntityFrameworkCore.Graph package README.</summary>
public sealed class FamilyTreeReadmeExample
{
    private readonly FamilyTreeContext _context;

    /// <summary>Creates the example over a Host context.</summary>
    /// <param name="context">The Host context of the family tree.</param>
    public FamilyTreeReadmeExample(
        FamilyTreeContext context
    )
    {
        _context = context;
    }

    public GraphReachableQuery<Guid, Guid> DescendantsOf(
        Guid family,
        Guid person
    ) => Scope(family)
        .ReachableFrom(person);

    public Task<GraphEdgeAddReceipt<Guid, Guid, SimpleEdgeKey<Guid>>> AddParentageAsync(
        Guid family,
        Guid parent,
        Guid child,
        CancellationToken cancellationToken
    ) => Scope(family)
        .Mutations()
        .AddEdgeAsync(parent, child, cancellationToken);

    private GraphScope<Guid, Guid, SimpleEdgeKey<Guid>> Scope(
        Guid family
    ) => _context
        .Graph<FamilyTreeGraph>()
        .InGraph(family)
        .Structural();
}
