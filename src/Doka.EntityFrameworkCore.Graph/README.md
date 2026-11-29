# Doka.EntityFrameworkCore.Graph

Adds typed graph operations to existing Entity Framework Core models: direct
neighbors, reachability, paths, costs, time windows, journeys and atomic
mutations over the entities, keys and unit of work the application already
has. It builds on [Doka.Graph](https://www.nuget.org/packages/Doka.Graph) and needs one provider package, such as
[Doka.EntityFrameworkCore.Graph.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.MySql).

## Installation

The package targets `net10.0` and depends on `Doka.Graph` and
`Microsoft.EntityFrameworkCore.Relational`, which NuGet installs with it. The
application adds the Graph provider package of its database.

```sh
dotnet add package Doka.EntityFrameworkCore.Graph
```

## Usage

```csharp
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
```

The example selects the graph of one family in a family tree, queries the
descendants of a person and adds a parent-to-child relation in the Host
transaction, without committing it.

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/README.md)
- [Provider setup](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/provider-setup.md)
- [Node indexes](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/node-indexes.md)
- [Errors and failure information](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/errors.md)
- [Family tree sample](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/samples/Doka.Graph.FamilyTree.Consumer/README.md)
- [API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/)

## Feedback and support

Report problems and ideas in the
[issues](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/issues); the
[support policy](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/SUPPORT.md)
describes the channels and what is maintained.

## License

The package is licensed under `MIT`; see
[LICENSE](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/LICENSE).
