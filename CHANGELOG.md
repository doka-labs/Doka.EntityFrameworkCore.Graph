# Changelog

All notable changes to this project are documented in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow the rules in [Versioning](VERSIONING.md).

## [Unreleased]

### Added

- `Doka.EntityFrameworkCore.Graph`: `GraphRegistration.IsGraphRegistered(options)`
  tells a library on top of Graph whether the host registered graphs through
  `UseGraphs()`, before the model is built.
- `Doka.EntityFrameworkCore.Graph`: `IncludingCyclicSelfPairs()` on `ConnectionsFrom`
  and `ConnectionsTo` returns a node with itself only when a path of at least
  one edge leads back to it, direct exactly for a self edge. Combining it with
  `IncludingSelfPairs()` throws `InvalidOperationException`.

### Changed

- `Doka.EntityFrameworkCore.Graph`, `.Sqlite` and `.SqlServer` require EF Core
  from 10.0.16 instead of 10.0.15, and `Doka.EntityFrameworkCore.Graph.SqlServer`
  requires `System.Security.Cryptography.Pkcs` from 10.0.16 instead of 10.0.15,
  the December 2026 servicing release.
- `Doka.EntityFrameworkCore.Graph.MySql` requires `Doka.EntityFrameworkCore.MySql`
  `[10.7.1,10.8.0)` instead of `[10.7.0,10.8.0)`. Version 10.7.1 fixes an
  `Include` of several sibling collections under split queries.
- A reachability read over a work area ends after the first expansion that
  finds no further edge, without the transfer and clear commands of an empty
  next round; MariaDB and MySQL also skip their warning checks for them.

## [10.0.0-rc.1] - 2026-12-02

### Added

- `Doka.Graph`: graph identities, rules and values without EF Core, with directed, undirected and mixed graphs, simple graphs and multigraphs, reachability, fewest-hop paths, exact `long` and `decimal` cost paths, UTC validity, calendar recurrence and time-dependent journeys.
- `Doka.Graph`: one execution scope per search with optional limits for elapsed time, examined transitions and retained states, exact and exploratory results, and stable error codes in `GraphErrorCode`.
- `Doka.EntityFrameworkCore.Graph`: graph definitions over existing EF Core entities with typed access through `Graph<TAccess>()` and `InGraph(...)`, keeping the keys, converters, filters and unit of work of the application.
- `Doka.EntityFrameworkCore.Graph`: direct neighbors, reachability, paths, relational set results with paging, counts and exported positions, and costs, validity and journeys on the database.
- `Doka.EntityFrameworkCore.Graph`: single and bulk edge mutations, atomic groups with net reachability effects, version proofs, node and instance lifecycle, and coordinated Host saves inside the transaction of the application.
- `Doka.EntityFrameworkCore.Graph`: validation, write-paused and online rebuilding of derived storage with recovery, optional k-d and ordered node indexes, schema through EF Core migrations, and activities and metrics of the `Doka.EntityFrameworkCore.Graph` source.
- `Doka.EntityFrameworkCore.Graph.MySql`, `.Postgres`, `.Sqlite` and `.SqlServer`: native execution for MariaDB and MySQL, PostgreSQL, SQLite and, as a secondary target, SQL Server.
- `Doka.EntityFrameworkCore.Graph.MySql`: adjacency on MySQL 9.6 and later requires the server option `innodb_native_foreign_keys=ON`, because the default SQL-layer foreign key handling can leave rows of a cascading delete behind.
- All six packages carry their own package icon.

[Unreleased]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/compare/v10.0.0-rc.1...HEAD
[10.0.0-rc.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/releases/tag/v10.0.0-rc.1
