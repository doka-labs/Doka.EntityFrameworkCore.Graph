# Doka.EntityFrameworkCore.Graph

[![CI](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/actions/workflows/ci.yml/badge.svg)](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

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
- Graph runs inside the transaction of the application, never commits it, and
  limits each search by optional time, work and memory budgets.

## Contents

- [When to consider](#when-to-consider)
- [Status](#status)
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

## Status

`10.0.0-rc.1` is the first pre-release of the .NET 10 line; until the stable
`10.0.0`, the public API can change as [Versioning](VERSIONING.md) describes.
[Support and qualification](docs/support-and-qualification.md) lists the
supported platforms and which versions receive fixes.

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

.NET 10 and EF Core 10 with one of the providers in
[Support and qualification](docs/support-and-qualification.md#platform-matrix).
Building the repository uses the SDK pinned in `global.json`; the database
tests and the samples start servers with Testcontainers and need Docker.

## Installation

Install the adapter of your provider; it brings the other packages:

```sh
dotnet add package Doka.EntityFrameworkCore.Graph.MySql
```

The other adapters are `Doka.EntityFrameworkCore.Graph.Postgres`,
`Doka.EntityFrameworkCore.Graph.Sqlite` and
`Doka.EntityFrameworkCore.Graph.SqlServer`.

## Quick start

Register Graph on the provider and use the typed access of a mapped graph
inside a transaction of the application:

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseMySql(connectionString, serverVersion, provider => provider.UseGraphs())
    .Options;

await using var context = new FamilyTreeContext(options);
await using var transaction = await context.Database.BeginTransactionAsync(
    IsolationLevel.RepeatableRead, cancellationToken);

var graph = context.Graph<FamilyTreeGraph>().InGraph(familyId).Structural();
await graph.Mutations().AddEdgeAsync(parentId, childId, cancellationToken);
var descendants = await graph.ReachableFrom(parentId).ToListAsync(cancellationToken);

await transaction.CommitAsync(cancellationToken);
```

The [family tree sample](samples/Doka.Graph.FamilyTree.Consumer/README.md)
contains the mapping of `FamilyTreeGraph`. PostgreSQL, SQLite and SQL Server
write under `Serializable`; the
[provider setup](docs/guides/provider-setup.md) lists the isolation, retry and
permission requirements of each provider.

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
