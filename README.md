# Doka.EntityFrameworkCore.Graph

[![CI](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/actions/workflows/ci.yml/badge.svg)](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/actions/workflows/ci.yml)
[![NuGet Core](https://img.shields.io/nuget/v/Doka.Graph.svg?label=NuGet%20Core)](https://www.nuget.org/packages/Doka.Graph)
[![NuGet EF Core](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Graph.svg?label=NuGet%20EF%20Core)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph)
[![NuGet MySQL / MariaDB](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Graph.MySql.svg?label=NuGet%20MySQL%20%2F%20MariaDB)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.MySql)
[![NuGet PostgreSQL](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Graph.Postgres.svg?label=NuGet%20PostgreSQL)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Postgres)
[![NuGet SQLite](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Graph.Sqlite.svg?label=NuGet%20SQLite)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Sqlite)
[![NuGet SQL Server](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Graph.SqlServer.svg?label=NuGet%20SQL%20Server)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.SqlServer)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Line coverage](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/quality/badges/line-coverage.svg)](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/quality/coverage.html)
[![Branch coverage](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/quality/badges/branch-coverage.svg)](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/quality/coverage.html)
[![Quality gate](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/quality/badges/quality-gate.svg)](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/quality/gates.html)

Typed graph operations for existing Entity Framework Core models on .NET 10,
with native execution on MariaDB, MySQL, PostgreSQL, SQLite and SQL Server.

- Host entities keep their mappings, keys, converters, filters and unit of
  work; a separate `GraphAccess` type describes each graph, and entities do
  not inherit from it.
- Directed, undirected and mixed graphs offer direct neighbors,
  reachability, paths, set results with paging, and explicit atomic
  mutations with net effects.
- Optional layers add exact `long` and `decimal` costs, UTC validity,
  calendar recurrence, time-dependent journeys and k-d or ordered node
  indexes.
- An optional change journal keeps local reachability effects cheap in large
  graphs on MariaDB and MySQL.
- Graph runs inside the transaction of the application, never commits it, and
  limits each search by optional time, work and memory budgets.

## Contents

- [When to consider](#when-to-consider)
- [Release lines](#release-lines)
- [Packages](#packages)
- [Requirements](#requirements)
- [Installation](#installation)
- [Quick start](#quick-start)
- [Documentation](#documentation)
- [Community and support](#community-and-support)
- [License](#license)

## When to consider

Consider Doka.EntityFrameworkCore.Graph when the graph data already lives in
the relational database of an EF Core application and you need:

- reachability, paths, costs or journeys over those rows without copying them
  into a second store;
- graph changes in the same transaction as the other changes of the
  application, with exact net effects; or
- one model that runs on several relational engines.

Another tool fits better when you need:

- a graph database with its own query language for graph-first workloads:
  [Neo4j](https://github.com/neo4j/neo4j) (GPL-3.0 community edition) or the
  PostgreSQL extension [Apache AGE](https://github.com/apache/age)
  (Apache-2.0);
- graph tables and `MATCH` queries in SQL Server alone:
  [SQL Graph](https://learn.microsoft.com/en-us/sql/relational-databases/graphs/sql-graph-overview);
- graph algorithms over in-memory data without a database:
  [QuikGraph](https://github.com/KeRNeLith/QuikGraph) (MS-PL); or
- a single hand-written recursive query: EF Core
  [SQL queries](https://learn.microsoft.com/en-us/ef/core/querying/sql-queries)
  with a recursive common table expression.

Trimming and native AOT are not qualified, and SQL Server is a secondary
target. [Limitations](docs/limitations.md) lists every known limit by
responsibility.

## Release lines

| Line | Framework | Status |
| --- | --- | --- |
| `10.x` | .NET 10 and EF Core 10 | active, released from `main` |

The major version follows .NET and EF Core; [Versioning](VERSIONING.md)
describes what a minor or patch version can change. [Support and
qualification](docs/support-and-qualification.md#maintenance) states which
versions receive fixes.

## Packages

| Package | Content |
| --- | --- |
| `Doka.Graph` | Graph identities, rules, values and algorithms without EF Core |
| `Doka.EntityFrameworkCore.Graph` | EF Core mapping, typed access, queries, mutations and maintenance |
| `Doka.EntityFrameworkCore.Graph.MySql` | Native execution on MariaDB and MySQL |
| `Doka.EntityFrameworkCore.Graph.Postgres` | Native execution on PostgreSQL |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | Native execution on SQLite |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | Native execution on SQL Server, a secondary target |

## Requirements

| Component | Supported |
| --- | --- |
| .NET | 10 |
| EF Core | 10.0.16 and later 10.0 releases |
| MariaDB | 10.11, 11.4, 11.8 and 12.3, primary target |
| MySQL | 8.4 and 9.7; multiple cascading paths to an edge on 9.6+ need [adjacency guards](docs/decisions/D-049-integrated-adjacency-reads-and-host-writes.md#mysql-foreign-key-handling) or native InnoDB keys |
| PostgreSQL | 15, 16, 17, 18 and 19 |
| SQLite | 3.46.1 or later, file and in-memory |
| SQL Server | 2019, 2022 and 2025, secondary target with the qualified routes |
| Trimming and native AOT | not qualified |

[Support and qualification](docs/support-and-qualification.md#platform-matrix)
lists the provider versions and what the tests execute. Building the
repository uses the SDK pinned in `global.json`; the database tests and the
samples start servers with Testcontainers and need Docker.

## Installation

Install the adapter of your provider; it brings the other packages:

```sh
dotnet add package Doka.EntityFrameworkCore.Graph.MySql
```

The other adapters are `Doka.EntityFrameworkCore.Graph.Postgres`,
`Doka.EntityFrameworkCore.Graph.Sqlite` and
`Doka.EntityFrameworkCore.Graph.SqlServer`.

## Quick start

A graph maps onto entities the model already has. The family tree below keeps
its `Family`, `Person` and `Parentage` entities and their keys; a separate
`GraphAccess` type describes the graph:

```csharp
public sealed class Person
{
    public Guid FamilyId { get; set; }
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class Parentage
{
    public Guid FamilyId { get; set; }
    public Guid ParentId { get; set; }
    public Guid ChildId { get; set; }
}

public sealed class FamilyTreeGraph : GraphAccess<Guid, Guid>;

public sealed class FamilyTreeContext : DbContext
{
    public FamilyTreeContext(DbContextOptions<FamilyTreeContext> options)
        : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Keys and relationships of Family, Person and Parentage as usual.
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
}
```

Register Graph on the provider and use the typed access inside a transaction
of the application:

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseMySql(connectionString, serverVersion, provider => provider.UseGraphs())
    .Options;

await using var context = new FamilyTreeContext(options);
var graph = context.Graph<FamilyTreeGraph>().InGraph(familyId).Structural();
var writer = graph.Mutations();
await using var transaction = await context.Database.BeginTransactionAsync(
    writer.RequiredIsolation, cancellationToken);

await writer.AddEdgeAsync(parentId, childId, cancellationToken);
var descendants = await graph.ReachableFrom(parentId).ToListAsync(cancellationToken);

await transaction.CommitAsync(cancellationToken);
```

PostgreSQL, SQLite and SQL Server write under `Serializable`; the
[provider setup](docs/guides/provider-setup.md) lists the isolation, retry and
permission requirements of each provider. The
[family tree sample](samples/Doka.Graph.FamilyTree.Consumer/README.md) is the
complete program.

### Neighbors, reachability and connections

Queries read direct neighbors, reachable nodes and connection pairs, page
through them and join them to Host entities:

```csharp
var parents = await graph.IncomingNeighborsOf(personId).ToListAsync(cancellationToken);
var ancestors = await graph.ReachableTo(personId).SelectEntities<Person>().ToListAsync(cancellationToken);
var cycles = await graph.ConnectionsFrom(n => true).IncludingCyclicSelfPairs().ToListAsync(cancellationToken);
```

The [SCIM sample](samples/Doka.Graph.Scim.Consumer/README.md) joins transitive
group memberships to directory entries.

### Paths, costs and journeys

Shortest paths, exact `long` and `decimal` cost paths and time-dependent
journeys return an explicit outcome instead of throwing for a missing route:

```csharp
var cheapest = await network
    .AsOf(instant)
    .WithCosts(RoutingGraph.Fare)
    .PathsBetween(source, target)
    .MinimumAsync(cancellationToken);
```

The [routing sample](samples/Doka.Graph.Routing.Consumer/README.md) shows
costs, availability windows and earliest-arrival journeys.

### Mutations

Edge and node changes run atomically in the transaction of the application,
which Graph never commits, and report their net effect:

```csharp
await graph.Mutations().Edge(parentId, childId).RemoveAsync(cancellationToken);
```

**Scope your own EF queries.** `InGraph(key)` scopes Graph operations. If you
look up an edge directly through a `DbSet`, include the graph key alongside
the endpoints. Omitting it can match another graph and cause a full table
scan. See [edge lookups and indexes](docs/guides/migrations.md#edge-lookups-and-indexes).

A mutation group can report which nodes became reachable or unreachable. If
the group consists of the tracked changes of one save, call `SaveChangesAsync`
on the capture: Graph then derives the delta from the saved edge changes, on
all providers and without a journal
([delta of one save](docs/performance/scalability.md#delta-of-one-save)). A
library that must check what a save sends registers an
`IGraphSaveCommandsInterceptor`
([checking what a save sends](docs/guides/provider-setup.md#checking-what-a-save-sends)).

For other frequent local changes in a large graph on MariaDB or MySQL, an
optional change journal replaces the comparison of the whole graph; its
triggers add work to every writer of the mapped tables:

```csharp
modelBuilder.HasGraph<FamilyTreeGraph>(graph =>
{
    // Identity and roles as in the mapping above.
    graph.PreferChangeJournal();
});
```

The [scalability guide](docs/performance/scalability.md#optional-change-journal)
describes when the journal pays off, and the
[migration guide](docs/guides/migrations.md#automatic-change-journal) how EF
Core migrations install it.

[Errors and failure information](docs/guides/errors.md) describes how to
decide whether the transaction is still usable after a failed write.

### Host queries over graph relations

`ComposeGraph` joins an EF Core query of the application to a graph relation,
so that filtering, sorting and paging run in one database query:

```csharp
var page = await people
    .ComposeGraph(
        graph.ReachableFrom(personId).Select(node => new { node.Key }),
        (rows, reachable) => rows
            .Where(person => reachable.Any(node => node.Key == person.Id))
            .OrderBy(person => person.DisplayName)
            .ThenBy(person => person.Id)
            .Take(50))
    .ToListAsync(cancellationToken);
```

The [query composition guide](docs/guides/query-composition.md) covers joins,
counts and the rules for both sources.

### Node indexes

Named k-d and ordered indexes answer nearest, range and minimum queries over
node values:

```csharp
using var priority = await graph.OrderedIndex<long?>("priority").RefreshAsync(cancellationToken);
var first = await priority.MinimumAsync(cancellationToken);
```

The [node index guide](docs/guides/node-indexes.md) covers declaration,
refresh and queries.

## Documentation

- [Documentation](docs/README.md): guides from provider setup to online
  rebuilding, troubleshooting, limitations, architecture, security and the
  release process.
- [API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/):
  every public type and member and the meaning of every error code.
- [Architecture decisions](docs/decisions/README.md): the reasons behind the
  contracts.
- [Samples](samples/README.md): runnable programs for a family tree, SCIM
  group membership, routing with costs and journeys, and node indexes.
- [Changelog](CHANGELOG.md) and [roadmap](ROADMAP.md).

## Community and support

Doka.EntityFrameworkCore.Graph follows the organization-wide policies of Doka
Labs and adds what applies to it only:

- [Support channels and maintenance](SUPPORT.md)
- [Contributing](CONTRIBUTING.md)
- [Code of Conduct](https://github.com/doka-labs/.github/blob/main/CODE_OF_CONDUCT.md)
- [Security policy and private vulnerability reporting](SECURITY.md)
- [Governance and responsibilities](https://github.com/doka-labs/.github/blob/main/GOVERNANCE.md)

The project is maintained by Dominic Kalkbrenner; roles and decisions are
described in the governance.

## License

The code is MIT-licensed. See [LICENSE](LICENSE). The
[Code of Conduct](https://github.com/doka-labs/.github/blob/main/CODE_OF_CONDUCT.md#attribution)
is separately licensed under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).
