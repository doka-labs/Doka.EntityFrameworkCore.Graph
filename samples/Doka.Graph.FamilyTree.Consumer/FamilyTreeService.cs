namespace Doka.Graph.FamilyTree.Consumer;

/// <summary>Composes family views and direct relationship mutations over the public Graph API.</summary>
public sealed class FamilyTreeService
{
    private readonly FamilyTreeContext _context;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="context">The Host unit of work; the Host owns transaction, save and commit boundaries.</param>
    public FamilyTreeService(
        FamilyTreeContext context
    )
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>Describes distinct ancestors without including the queried person itself.</summary>
    /// <param name="family">The complete family instance.</param>
    /// <param name="person">The required local person key.</param>
    /// <returns>A composable reverse reached-node query with typed references.</returns>
    public GraphReachableQuery<Guid, Guid> AncestorsOf(
        Guid family,
        Guid person
    ) =>
        Scope(family)
            .ReachableTo(person);

    /// <summary>Describes distinct descendants, deduplicating shared descendants in a family diamond.</summary>
    /// <param name="family">The complete family instance.</param>
    /// <param name="person">The required local person key.</param>
    /// <returns>A composable forward reached-node query.</returns>
    public GraphReachableQuery<Guid, Guid> DescendantsOf(
        Guid family,
        Guid person
    ) =>
        Scope(family)
            .ReachableFrom(person);

    /// <summary>Describes only the directly stored parents of one person.</summary>
    /// <param name="family">The complete family instance.</param>
    /// <param name="person">The required child key.</param>
    /// <returns>The distinct direct predecessor query.</returns>
    public GraphNodeQuery<Guid, Guid> ParentsOf(
        Guid family,
        Guid person
    ) =>
        Scope(family)
            .IncomingNeighborsOf(person);

    /// <summary>Describes only the directly stored children of one person.</summary>
    /// <param name="family">The complete family instance.</param>
    /// <param name="person">The required parent key.</param>
    /// <returns>The distinct direct successor query.</returns>
    public GraphNodeQuery<Guid, Guid> ChildrenOf(
        Guid family,
        Guid person
    ) =>
        Scope(family)
            .OutgoingNeighborsOf(person);

    /// <summary>Explicitly requests ordinary Person objects as no-tracking ancestor output.</summary>
    /// <param name="family">The complete family instance.</param>
    /// <param name="person">The required local person key.</param>
    /// <returns>A composable Host entity projection; attaching and saving remain Host responsibilities.</returns>
    public GraphQuery<Person> AncestorPeople(
        Guid family,
        Guid person
    ) =>
        AncestorsOf(family, person)
            .SelectEntities<Person>();

    /// <summary>Ensures one direct parent-to-child relation without changing other parents.</summary>
    /// <param name="family">The complete family instance.</param>
    /// <param name="parent">The required local parent key.</param>
    /// <param name="child">The required local child key.</param>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The actual added or already-present relation; this does not commit the Host transaction.</returns>
    public Task<GraphEdgeAddReceipt<Guid, Guid, SimpleEdgeKey<Guid>>> AddParentageAsync(
        Guid family,
        Guid parent,
        Guid child,
        CancellationToken cancellationToken
    ) =>
        Scope(family)
            .Mutations()
            .AddEdgeAsync(parent, child, cancellationToken);

    /// <summary>Ensures a relation while preserving and checking both bound references' family provenance.</summary>
    /// <param name="family">The complete destination family instance.</param>
    /// <param name="parent">A parent reference from this complete graph/store/family.</param>
    /// <param name="child">A child reference from this complete graph/store/family.</param>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The actual direct mutation receipt after required endpoint rechecks.</returns>
    /// <exception cref="ArgumentException">A reference belongs to another family or is only relative.</exception>
    public Task<GraphEdgeAddReceipt<Guid, Guid, SimpleEdgeKey<Guid>>> AddParentageAsync(
        Guid family,
        NodeReference<Guid, Guid> parent,
        NodeReference<Guid, Guid> child,
        CancellationToken cancellationToken
    )
    {
        var graph = Scope(family);

        // WHY: NodeKey delegates complete reference validation to Graph. Reading .Key directly
        // would erase provenance and could silently reinterpret a reference from another family.
        return graph
            .Mutations()
            .AddEdgeAsync(graph.NodeKey(parent), graph.NodeKey(child), cancellationToken);
    }

    /// <summary>Removes only the selected direct parent relation, retaining any other parent and route.</summary>
    /// <param name="family">The complete family instance.</param>
    /// <param name="parent">The required local parent key.</param>
    /// <param name="child">The required local child key.</param>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The removed or already-absent receipt; Host rollback remains available.</returns>
    public Task<GraphEdgeRemoveReceipt<Guid, Guid, SimpleEdgeKey<Guid>>> RemoveParentageAsync(
        Guid family,
        Guid parent,
        Guid child,
        CancellationToken cancellationToken
    ) =>
        Scope(family)
            .Mutations()
            .Edge(parent, child)
            .RemoveAsync(cancellationToken);

    private GraphScope<Guid, Guid, SimpleEdgeKey<Guid>> Scope(
        Guid family
    ) =>
        _context
            .Graph<FamilyTreeGraph>()
            .InGraph(family)
            .Structural();
}
