# Changelog

All notable changes to this project are documented in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow the rules in [Versioning](VERSIONING.md).

## [Unreleased]

## [10.1.0] - 2026-12-17

A minor release that makes a reachability delta of one save fast and lets an
application check the commands of every save. The database structures are
unchanged and the public API only gained members; to update from 10.0.1,
change the package version.

### Added

- `GraphMutationCapture.SaveChangesAsync` runs one Host save and hands over
  its delta. Graph derives the delta from the edge changes of the save, so its
  cost no longer depends on the unrelated edges of the graph instance. It
  needs no change journal and works on all providers, also for multigraphs
  ([details](docs/performance/scalability.md#delta-of-one-save)).
- `IGraphSaveCommandsInterceptor` checks a save once before its first command
  and each batch with exactly its own entries. While such an interceptor is
  registered, Graph rejects every save whose EF Core command services are
  replaced or wrapped, also on a model without a graph, so the check cannot be
  skipped.
  Checking every batch only with its own entries keeps the cost linear in the
  size of the save
  ([details](docs/architecture.md#checking-the-commands-of-a-save)).

### Changed

- On MariaDB and MySQL, a Host save with direct changes verifies its added and
  removed edges in pages. Before, each edge needed several statements. Within
  `SaveChangesAsync`, Graph no longer reads the removed edges a second time
  after the save: the absence of triggers and referential actions, proved
  before the save, and the row count that EF Core requires for every delete
  already prove their removal.

### Fixed

- A reachability delta without a change journal could take time that grew with
  the square of the graph instance size. It reads the facts of the whole
  instance, and every page of that read evaluated the join for all remaining
  rows. Each page now covers at most 128 frontier rows
  ([details](docs/performance/scalability.md#delta-capture-without-a-journal)).
- The delta now uses single statements instead of pages for more mappings on
  all providers: if the primary key of a node, or of an edge in a multigraph,
  lies within its mapped key, for example a key that is unique across all
  graph instances. On MariaDB and MySQL, multigraphs used pages before in
  every case.
- On MariaDB, a delta in an instance with about 500 or more edge sources used
  a step-by-step search instead of one recursive statement, even for a small
  change, because it compared all sources with `max_recursive_iterations`.
- On PostgreSQL, SQLite and SQL Server, the direct changes of a group no
  longer include the edges of another graph or graph instance that the same
  Host save changed.
- On MariaDB and MySQL, a coordinated Host save maintains the private proofs of
  the nodes and edges it inserts and deletes, as on the other providers.
  Before, deleting such an owner failed on the foreign key of its proof, and
  an inserted owner had no proof until the next `InitializePrivateProofsAsync`.
- On MariaDB and MySQL, a group that requested direct changes and a delta with
  its own query options failed with a duplicate temporary table. Both now take
  their tables from the same execution.

## [10.0.1] - 2026-12-16

A patch release for MariaDB and MySQL. The public API and the database
structures are unchanged; to update from 10.0.0, change the package version.

### Fixed

- On MariaDB and MySQL, graph reads and writes no longer depend on
  `max_sort_length` of the Host session. With keys longer than that setting,
  reachability changes from the change journal could report paths as removed
  that never existed, and paged reads could repeat or omit rows; MariaDB 11.8
  and later rejected the operation instead. The default of 1024 bytes affects
  only very long keys. Graph sets the length for its own statements and leaves
  the session unchanged
  ([details](docs/guides/provider-setup.md#sort-length-on-mariadb-and-mysql)).
- The documentation now names a limitation that 10.0.0 already had: on MariaDB
  and MySQL, concurrent mutation groups of different instances can deadlock
  while these instances have no edges, and the application repeats the unit of
  work
  ([details](docs/guides/provider-setup.md#concurrent-groups-of-different-instances-on-mariadb-and-mysql)).

## [10.0.0] - 2026-12-15

The first stable version. It adds typed graph operations to existing EF Core
10 models on MariaDB, MySQL, PostgreSQL, SQLite and SQL Server; the sections
of the two release candidates list the complete content. To update from
10.0.0-rc.2, change the package version: the public API only gained members.
From this version on, a breaking change needs a new major version.

### Added

- `ComposeGraph` joins an EF Core query of the application to a graph relation
  for filtering, ordering and paging in one database query
  ([guide](docs/guides/query-composition.md)).
- `GraphReachabilityDeltaRequest.IncludingCyclicSelfPairs()` reports a self
  pair as added or removed when a mutation group closes or opens the last path
  of at least one edge back to the node, with the meaning it has for
  `ConnectionsFrom` and `ConnectionsTo`; combining it with
  `IncludingSelfPairs()` throws `InvalidOperationException`.
- `GraphEdgeMutation.RemoveUsingHostAsync` runs a callback of the application
  that cleans up its own rows of an edge, and then removes the edge, within one
  rollback boundary.
- `GraphMutationEffects.ReadAllAsync` returns the receipt, the reachability
  changes and the direct edge changes of a mutation group as one
  `GraphMutationSnapshot` that stays valid after the callback.
- `AddEdgeAsync` and `RemoveEdgeAsync` on `GraphMutationCapture` change one
  edge and pass its effects to a callback without opening a group.
- `GraphMutationWriter.RequiredIsolation` returns the isolation level that the
  provider requires for graph writes.
- `GraphModelBuilder.PreferChangeJournal()` requests an optional change journal
  for reachability effects of local changes: EF Core migrations install it on
  MariaDB and MySQL, and PostgreSQL, SQLite and SQL Server derive it inside the
  transaction; `GraphMutationWriter.HasMappedChangeJournal` tells whether the
  model owns an installed journal
  ([when to enable it](docs/performance/scalability.md#optional-change-journal)).
- `Doka.EntityFrameworkCore.Graph.MySql`: `UseMariaDbChangeJournal()` requires
  the journal on MariaDB, and `InstallGraphJournal`, `RemoveGraphJournal` and
  `EnableGraphJournal` manage it by hand.
- `Doka.EntityFrameworkCore.Graph.MySql` installs the journal through typed,
  guarded operations when the application uses
  `Doka.EntityFrameworkCore.SafeMigrations.MySql` from 10.8.0; applications
  without SafeMigrations get no additional dependency
  ([guide](docs/guides/migrations.md#guarded-journal-integration)).
- `UseMySqlGraphCascadeGuards()` allows adjacency with several cascading paths
  to an edge on MySQL 9.6 and later without the server option
  `innodb_native_foreign_keys=ON`
  ([details](docs/decisions/D-049-integrated-adjacency-reads-and-host-writes.md#mysql-foreign-key-handling)).

### Changed

- Reachability effects of a mutation group compare only the origins that the
  change can affect, and mixed node and edge inserts of one coordinated save
  are verified in batches, where the mapping allows it.
- Small mutation groups on MariaDB and MySQL need fewer database commands.
- `Doka.EntityFrameworkCore.Graph.MySql` accepts more
  [physical key types](docs/guides/provider-setup.md#physical-keys-on-mysql-and-mariadb)
  for protected writes, independent of the logical graph key.

### Fixed

- `Doka.EntityFrameworkCore.Graph.MySql` respects an incomplete EF Core
  discriminator mapping also when the root type has no mapped subtypes, and
  structure validation reports a missing endpoint instead of rejecting the
  request.
- `Doka.EntityFrameworkCore.Graph.Sqlite` expands reachability effects from the
  affected nodes instead of scanning all nodes repeatedly.
- `Doka.EntityFrameworkCore.Graph.MySql` takes the size of a temporary column
  from the column type when the mapping sets no separate length.

## [10.0.0-rc.2] - 2026-12-11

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

### Fixed

- `Doka.EntityFrameworkCore.Graph`: generated snapshots, migration designers and
  compiled models name graph access types and node-index sort-key types by
  string tokens instead of `typeof` values. A graph access type from another
  namespace, such as the SCIM store graph, no longer breaks the build of
  unedited migration files, and a same-name type in the migration namespace is
  no longer bound in its place. Files generated by 10.0.0-rc.1 stay readable.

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

[Unreleased]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/compare/v10.0.1...HEAD
[10.1.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/compare/v10.0.1...v10.1.0
[10.0.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/compare/v10.0.0...v10.0.1
[10.0.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/compare/v10.0.0-rc.2...v10.0.0
[10.0.0-rc.2]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/compare/v10.0.0-rc.1...v10.0.0-rc.2
[10.0.0-rc.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/releases/tag/v10.0.0-rc.1
