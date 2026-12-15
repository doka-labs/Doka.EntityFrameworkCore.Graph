# Doka.EntityFrameworkCore.Graph

Adds typed graph operations to existing Entity Framework Core models: direct
neighbors, reachability, paths, costs, time windows, journeys and atomic
mutations over the entities, keys and unit of work the application already
has. It builds on [Doka.Graph](https://www.nuget.org/packages/Doka.Graph) and needs one provider package,
such as [Doka.EntityFrameworkCore.Graph.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.MySql).

## Features

- Map a graph onto existing entities with `HasGraph<TGraph>`; keys, converters and filters stay as they are
- Query direct neighbors, reachable nodes and connection pairs, with paging and joins to Host entities
- Find shortest paths, exact `long` and `decimal` cost paths and time-dependent journeys
- Add, change and remove edges and nodes atomically in the transaction of the application, which Graph never commits
- Report which nodes became reachable or unreachable through a change
- Join EF Core queries of the application to graph relations with `ComposeGraph`
- Search k-d and ordered node indexes
- Limit searches by time, work and memory budgets per context or per call

## Compatibility

| Package | .NET | EF Core |
| --- | --- | --- |
| `10.x` | .NET 10 | 10.0.16 and later 10.0 releases |

## Installation

The package targets `net10.0` and depends on `Doka.Graph` and
`Microsoft.EntityFrameworkCore.Relational`, which NuGet installs with it. The
application adds the Graph adapter of its provider, which brings this package.

```sh
dotnet add package Doka.EntityFrameworkCore.Graph
```

## Getting started

The example maps a family tree onto existing entities and reads the
descendants of a person:

```csharp
public sealed class FamilyTreeGraph : GraphAccess<Guid, Guid>;

protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    // The entity mappings of Family, Person and Parentage stay unchanged.
    modelBuilder.HasGraph<FamilyTreeGraph>(graph =>
    {
        graph.HasIdentity("family-tree.parentage").IsDirected();
        graph.Instances<Family>(source => source.HasGraphKey(row => row.Id));
        graph.HostNodes<Person>(source => source
            .HasGraphKey(row => row.FamilyId)
            .HasNodeKey(row => row.Id)
            .HasEntity(row => row));
        graph.Edges<Parentage>(source => source
            .HasGraphKey(row => row.FamilyId)
            .HasSource(row => row.ParentId)
            .HasTarget(row => row.ChildId));
    });
}

var descendants = await context
    .Graph<FamilyTreeGraph>()
    .InGraph(familyId)
    .Structural()
    .ReachableFrom(personId)
    .ToListAsync(cancellationToken);
```

## Examples

### Add an edge

The example adds a parent-to-child relation in the Host transaction, without
committing it:

```csharp
await context
    .Graph<FamilyTreeGraph>()
    .InGraph(familyId)
    .Structural()
    .Mutations()
    .AddEdgeAsync(parentId, childId, cancellationToken);
```

### Find the cheapest route

The example finds the path with the lowest exact fare at an instant:

```csharp
var result = await context
    .Graph<RoutingGraph>()
    .InGraph(networkId)
    .AsOf(instant)
    .WithCosts(RoutingGraph.Fare)
    .PathsBetween(source, target)
    .MinimumAsync(cancellationToken);
```

### Read an ordered node index

The example reads the node with the lowest priority from a named index:

```csharp
using var priority = await scope
    .OrderedIndex<long?>("priority")
    .RefreshAsync(cancellationToken);

var first = await priority.MinimumAsync(cancellationToken);
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Graph](https://www.nuget.org/packages/Doka.Graph) | Graph identities, rules, values, options and failure information without EF Core |
| [Doka.EntityFrameworkCore.Graph.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.MySql) | Native execution on MariaDB and MySQL |
| [Doka.EntityFrameworkCore.Graph.Postgres](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Postgres) | Native execution on PostgreSQL |
| [Doka.EntityFrameworkCore.Graph.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Sqlite) | Native execution on SQLite |
| [Doka.EntityFrameworkCore.Graph.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.SqlServer) | Native execution on SQL Server, a secondary target |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/README.md)
- [Provider setup](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/provider-setup.md)
- [Query composition](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/query-composition.md)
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
