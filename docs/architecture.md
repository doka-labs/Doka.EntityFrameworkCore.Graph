# Architecture

## System context

```mermaid
flowchart LR
  accTitle: System context
  accDescr: The shipped packages and the registry packages each takes directly.
  pkg_Doka_EntityFrameworkCore_Graph["Doka.EntityFrameworkCore.Graph"]
  pkg_Doka_EntityFrameworkCore_Graph_MySql["Doka.EntityFrameworkCore.Graph.MySql"]
  pkg_Doka_EntityFrameworkCore_Graph_MySql_SafeMigrations["Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations"]
  pkg_Doka_EntityFrameworkCore_Graph_Postgres["Doka.EntityFrameworkCore.Graph.Postgres"]
  pkg_Doka_EntityFrameworkCore_Graph_SqlServer["Doka.EntityFrameworkCore.Graph.SqlServer"]
  pkg_Doka_EntityFrameworkCore_Graph_Sqlite["Doka.EntityFrameworkCore.Graph.Sqlite"]
  pkg_Doka_Graph["Doka.Graph"]
  reg_Doka_EntityFrameworkCore_MySql(["Doka.EntityFrameworkCore.MySql"])
  reg_Doka_EntityFrameworkCore_SafeMigrations_MySql(["Doka.EntityFrameworkCore.SafeMigrations.MySql"])
  reg_Microsoft_EntityFrameworkCore_Relational(["Microsoft.EntityFrameworkCore.Relational"])
  reg_Microsoft_EntityFrameworkCore_SqlServer(["Microsoft.EntityFrameworkCore.SqlServer"])
  reg_Microsoft_EntityFrameworkCore_Sqlite(["Microsoft.EntityFrameworkCore.Sqlite"])
  reg_MySqlConnector(["MySqlConnector"])
  reg_Npgsql_EntityFrameworkCore_PostgreSQL(["Npgsql.EntityFrameworkCore.PostgreSQL"])
  reg_System_Security_Cryptography_Pkcs(["System.Security.Cryptography.Pkcs"])
  pkg_Doka_EntityFrameworkCore_Graph --> reg_Microsoft_EntityFrameworkCore_Relational
  pkg_Doka_EntityFrameworkCore_Graph_MySql --> reg_Doka_EntityFrameworkCore_MySql
  pkg_Doka_EntityFrameworkCore_Graph_MySql --> reg_MySqlConnector
  pkg_Doka_EntityFrameworkCore_Graph_MySql_SafeMigrations --> reg_Doka_EntityFrameworkCore_SafeMigrations_MySql
  pkg_Doka_EntityFrameworkCore_Graph_Postgres --> reg_Npgsql_EntityFrameworkCore_PostgreSQL
  pkg_Doka_EntityFrameworkCore_Graph_SqlServer --> reg_Microsoft_EntityFrameworkCore_SqlServer
  pkg_Doka_EntityFrameworkCore_Graph_SqlServer --> reg_System_Security_Cryptography_Pkcs
  pkg_Doka_EntityFrameworkCore_Graph_Sqlite --> reg_Microsoft_EntityFrameworkCore_Sqlite
```

## Shipped packages

| Package | Responsibility |
| --- | --- |
| `Doka.Graph` | graph identities, structural rules, exact costs, validity, recurrence, journeys, node index values and the search algorithms, without EF Core |
| `Doka.EntityFrameworkCore.Graph` | EF Core mapping and model qualification, typed access, queries, mutations, coordinated Host saves, maintenance, design-time metadata and the portable relational execution |
| `Doka.EntityFrameworkCore.Graph.MySql` | native execution, protection and maintenance on MariaDB and MySQL |
| `Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations` | guarded installation and removal of the change journal through SafeMigrations; no package of its own, it ships inside `Doka.EntityFrameworkCore.Graph.MySql` ([D-082](decisions/D-082-bundled-safemigrations-journal-companion.md)) |
| `Doka.EntityFrameworkCore.Graph.Postgres` | registration and native session rules on PostgreSQL over the portable relational execution |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | registration and native session rules on SQLite over the portable relational execution |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | registration and native session rules on SQL Server over the portable relational execution |

## Runtime composition

An application registers Graph once per context configuration with
`UseGraphs` on the provider builder; `GraphOptionsBuilder` holds the query
defaults and hard limits of every operation of that configuration. EF Core
finalizes the model once, and Graph qualifies its graph mappings at that point;
the qualified model is immutable and shared by all contexts and graph
instances that use it.

Per unit of work, the application owns the context and its transaction.
`context.Graph<TAccess>()` selects a mapped `GraphAccess` definition and
`InGraph(key)` returns a `GraphScope` for one graph instance. A scope and the
queries built from it are immutable deferred descriptions; building them
performs no database work. Each terminal call runs one operation: it borrows
the context, connection and current transaction through `GraphContextRental`,
binds one execution budget, may create temporary workspaces, and releases
everything it created when it ends. Graph never opens, commits or retries the
transaction and never calls `SaveChanges`.

## Read flow

```mermaid
flowchart LR
  accTitle: Read flow
  accDescr: A query built from GraphScope runs at its terminal through the provider adapter and the search algorithms of Doka.Graph and returns typed results.
  scope["GraphScope"] --> query["GraphReachableQuery"]
  query --> adapter["Doka.EntityFrameworkCore.Graph.MySql"]
  adapter --> search["Doka.Graph"]
  search --> adapter
  adapter --> failure["GraphQueryException"]
```

1. The terminal binds the current Host transaction and one execution budget;
   a stream starts on the first element and keeps consuming elapsed time while
   the consumer pauses.
2. Required references are checked first; a later `Take(0)`, an empty output
   filter or `Any` does not skip them.
3. The adapter reads only the structure, cost and time fields the request
   needs; traversal predicates restrict the search, output predicates only the
   result.
4. The algorithm of `Doka.Graph` owns the answer and its witnesses;
   reconstruction, prefetch, paging and counting consume the same budget.
5. The operation returns typed results or ends with a `GraphQueryException`,
   and releases its readers and workspaces; the tracked entities and the
   transaction of the Host stay untouched.

The diagram names the MariaDB and MySQL adapter; the PostgreSQL, SQLite and
SQL Server adapters take its place through the portable relational execution
of `Doka.EntityFrameworkCore.Graph`.

## Mutation flow

```mermaid
flowchart LR
  accTitle: Mutation flow
  accDescr: GraphMutationWriter validates the change, the provider adapter writes it under protection, GraphAdjacencyMaintenance keeps the derived storage, and the Host transaction stays open.
  scope["GraphScope"] --> writer["GraphMutationWriter"]
  writer --> adapter["Doka.EntityFrameworkCore.Graph.MySql"]
  adapter --> adjacency["GraphAdjacencyMaintenance"]
  adjacency --> adapter
```

1. The writer binds the request, its input and the Host transaction before the
   writes that depend on them, and enumerates a finite input at most once.
2. Typed values keep the difference between an omitted and an explicit value.
3. The adapter checks the preconditions under protection and writes the
   original edges together with the configured adjacency and proofs; a no-op
   still satisfies its preconditions.
4. A compound change is validated at its end state.
5. Reachability effects are computed only when requested, from the state at
   the beginning and the end of the group, or from the changes that an
   admitted change journal recorded in the same transaction
   ([D-080](decisions/D-080-transactional-change-journal.md)).
6. A failure reports whether the Host transaction is usable, rolled back to a
   private savepoint or must be aborted, together with the original and the
   cleanup errors.
7. The Host commits or retries; a database rollback does not reset tracked
   objects or external side effects.

## Coordinated Host save flow

```mermaid
flowchart LR
  accTitle: Coordinated Host save flow
  accDescr: GraphHostSaveExtensions wraps the SaveChanges call of the Host and lets GraphHostAdjacencyTransition withdraw and republish the affected derived storage around it.
  host["DbContext"] --> save["GraphHostSaveExtensions"]
  save --> transition["GraphHostAdjacencyTransition"]
  transition --> adapter["Doka.EntityFrameworkCore.Graph.MySql"]
  adapter --> host
```

1. `SaveGraphHostChangesAsync` classifies the tracked changes that affect
   graph sources, proofs or adjacency.
2. The transition captures every affected before-image and withdraws the
   affected derived rows under protection.
3. The save delegate of the Host runs `SaveChanges`.
4. The transition checks the persisted outputs and publishes the derived rows
   again; local changes maintain only their affected witnesses.

The save keeps private proofs in step with their owners. The proofs of deleted
nodes and edges are retired before the delegate runs, and those of inserted
ones are initialized after it, as Graph writes do. A new graph instance keeps
its explicit initialization with `InitializePrivateProofsAsync` and
`RebuildAsync`.

## Checking the commands of a save

Graph wraps the EF Core services that prepare and execute the commands of a
save. It rejects other wrappers of these services in every save that its
proofs need, and in every save of a context with an
`IGraphSaveCommandsInterceptor`, also when the model has no graph. An
application that must check what a save sends, for example a library that
guards an approved write set, implements `IGraphSaveCommandsInterceptor`
instead of such a wrapper. It registers the interceptor like any EF Core
interceptor, with `AddInterceptors` or as an `IInterceptor` service of the
context.

- `SavingCommands` runs once per save attempt, after every
  `SaveChangesInterceptor` and before the first command.
- `ExecutingBatch` runs before each command batch and receives the entries of
  exactly that batch. A value that other code changes during the save reaches
  the check of its own batch before it is sent.

Checking only the entries of the batch keeps the cost of a save linear in its
size. Checking the whole save before every command would cost the square of
its size on SQLite, which sends every command on its own. An exception from
either method aborts the save before the affected batch is sent; Graph
restores its own state as for any other failed save. The calls happen in
every save of a context configured with `UseGraphs`, also when the save
changes no graph. A replaced or wrapped command service would skip the
check, so such a save fails before its first command. Code that runs
during the save can change the state of an entry after EF Core built its
command, so a check judges an entry by being in the batch, not only by its
current state.

## Host-owned edge removal flow

```mermaid
flowchart LR
  accTitle: Host-owned edge removal flow
  accDescr: GraphEdgeMutation protects the edge, runs the callback of the Host once, checks the result and removes the edge through the provider adapter.
  writer["GraphMutationWriter"] --> edge["GraphEdgeMutation"]
  edge --> host["DbContext"]
  host --> edge
  edge --> adapter["Doka.EntityFrameworkCore.Graph.MySql"]
```

Use `writer.Edge(key).RemoveUsingHostAsync(hostChange, cancellationToken)`
inside the same Host transaction. Graph checks versions and locks the edge
before invoking the callback once. An absent edge returns `AlreadyAbsent`
without invoking the callback. The callback must leave the edge unchanged,
withdraw its Host-owned feature rows and explicitly save tracked changes
through `SaveGraphHostChangesAsync`. Do not replace the edge, including
with a new row that has an identical stored image.

Graph reads back the protected edge, rejects a missing or changed image,
and checks for remaining Host-owned rows. It removes its own features and
the original through the ordinary removal path, including adjacency,
proofs and requested effects. The mutation boundary covers the callback
and Graph writes together. The Host remains responsible for tracked state
after rollback and for any external effects outside the transaction.

## Maintenance flow

```mermaid
flowchart LR
  accTitle: Maintenance flow
  accDescr: GraphMaintenance validates, plans and rebuilds derived storage; an online rebuild runs as separately committed GraphRebuildPhase steps.
  scope["GraphScope"] --> maintenance["GraphMaintenance"]
  maintenance --> plan["GraphRebuildPlan"]
  plan --> phase["GraphRebuildPhase"]
  phase --> receipt["GraphRebuildReceipt"]
```

1. `Validate` and `PlanRebuild` inspect the configured derived storage and
   change no graph facts; on the portable adapters they still need the
   isolation of a mutation.
2. `Rebuild` checks the current state again and rebuilds under protection.
3. An online rebuild captures, activates and cleans up in phases that the
   Host commits one by one; recovery inspects the current ownership and either
   aborts an inactive capture or continues the cleanup.

## Cross-cutting boundaries

### Security and privacy

Graph runs with the rights and the transaction of the Host and treats page
positions and imported version proofs as untrusted input; the
[security design](security/security-design.md) describes the trust boundaries,
threats and controls.

### Diagnostics

Graph publishes the activity and the metrics of each logical operation
through `ActivitySource` and `Meter` without application values, and observes
nothing without a listener, as the [diagnostics guide](guides/diagnostics.md)
describes.

### Trimming and deployment

Calendar recurrence reads time zone metadata at run time and is marked
`RequiresDynamicCode` and `RequiresUnreferencedCode`; trimming and native AOT
are a [limitation](limitations.md).

## Verification architecture

### Source responsibilities

#### Doka.Graph

```mermaid
flowchart LR
  accTitle: Areas of Doka.Graph
  accDescr: The areas of Doka.Graph and which area depends on which.
  area__root_["(root)"]
  area_Costs["Costs"]
  area_Durations["Durations"]
  area_Execution["Execution"]
  area_Failures["Failures"]
  area_Identity["Identity"]
  area_Journeys["Journeys"]
  area_Mutations["Mutations"]
  area_OrderedIndexes["OrderedIndexes"]
  area_Paths["Paths"]
  area_Properties["Properties"]
  area_Recurrences["Recurrences"]
  area_SpatialIndexes["SpatialIndexes"]
  area_Structure["Structure"]
  area_Traversal["Traversal"]
  area_Validity["Validity"]
  area_Costs --> area_Execution
  area_Costs --> area_Failures
  area_Costs --> area_Structure
  area_Costs --> area_Traversal
  area_Durations --> area_Execution
  area_Durations --> area_Failures
  area_Durations --> area_Journeys
  area_Durations --> area_Recurrences
  area_Durations --> area_Traversal
  area_Durations --> area_Validity
  area_Execution --> area_Failures
  area_Execution --> area_Journeys
  area_Execution --> area_Paths
  area_Execution --> area_Traversal
  area_Identity --> area_Structure
  area_Journeys --> area_Durations
  area_Journeys --> area_Execution
  area_Journeys --> area_Failures
  area_Journeys --> area_Identity
  area_Journeys --> area_Paths
  area_Journeys --> area_Structure
  area_Journeys --> area_Traversal
  area_Journeys --> area_Validity
  area_Mutations --> area_Structure
  area_OrderedIndexes --> area_Execution
  area_OrderedIndexes --> area_Identity
  area_Paths --> area_Costs
  area_Paths --> area_Execution
  area_Paths --> area_Failures
  area_Paths --> area_Identity
  area_Paths --> area_Structure
  area_Paths --> area_Traversal
  area_Recurrences --> area_Execution
  area_Recurrences --> area_Journeys
  area_Recurrences --> area_Traversal
  area_Recurrences --> area_Validity
  area_SpatialIndexes --> area_Execution
  area_SpatialIndexes --> area_Identity
  area_Structure --> area_Failures
  area_Traversal --> area_Execution
  area_Traversal --> area_Failures
  area_Traversal --> area_Identity
  area_Traversal --> area_Paths
  area_Traversal --> area_Structure
  area_Validity --> area_Execution
  area_Validity --> area_Journeys
  area_Validity --> area_Traversal
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Costs` | `Execution`, `Failures`, `Structure`, `Traversal` |
| `Durations` | `Execution`, `Failures`, `Journeys`, `Recurrences`, `Traversal`, `Validity` |
| `Execution` | `Failures`, `Journeys`, `Paths`, `Traversal` |
| `Failures` | - |
| `Identity` | `Structure` |
| `Journeys` | `Durations`, `Execution`, `Failures`, `Identity`, `Paths`, `Structure`, `Traversal`, `Validity` |
| `Mutations` | `Structure` |
| `OrderedIndexes` | `Execution`, `Identity` |
| `Paths` | `Costs`, `Execution`, `Failures`, `Identity`, `Structure`, `Traversal` |
| `Properties` | - |
| `Recurrences` | `Execution`, `Journeys`, `Traversal`, `Validity` |
| `SpatialIndexes` | `Execution`, `Identity` |
| `Structure` | `Failures` |
| `Traversal` | `Execution`, `Failures`, `Identity`, `Paths`, `Structure` |
| `Validity` | `Execution`, `Journeys`, `Traversal` |

| Area | Decisions |
| --- | --- |
| `(root)` | [D-017](decisions/D-017-project-and-testing-baseline.md), [D-029](decisions/D-029-native-driver-security-floor-and-locked-restore.md), [D-067](decisions/D-067-targeted-public-api-analysis-exceptions.md) |
| `Costs` | [D-020](decisions/D-020-exact-cost-arithmetic.md), [D-022](decisions/D-022-exact-static-cost-search.md), [D-052](decisions/D-052-public-native-cost-execution.md) |
| `Durations` | [D-024](decisions/D-024-exact-duration-profiles.md), [D-036](decisions/D-036-exact-journey-search-and-source-proofs.md), [D-054](decisions/D-054-public-native-journeys.md) |
| `Execution` | [D-002](decisions/D-002-shared-search-resource-accounting.md), [D-019](decisions/D-019-shared-search-budget-execution.md), [D-036](decisions/D-036-exact-journey-search-and-source-proofs.md), [D-037](decisions/D-037-common-failures-and-boundary-metadata.md), [D-058](decisions/D-058-native-logical-operation-telemetry.md), [D-063](decisions/D-063-qualified-bulk-and-delta-representations.md), [D-065](decisions/D-065-request-local-structural-comparison-routes.md) |
| `Failures` | [D-037](decisions/D-037-common-failures-and-boundary-metadata.md) |
| `Identity` | [D-016](decisions/D-016-structural-identity-and-graph-rules.md), [D-039](decisions/D-039-qualified-graph-reference-comparison.md) |
| `Journeys` | [D-036](decisions/D-036-exact-journey-search-and-source-proofs.md), [D-054](decisions/D-054-public-native-journeys.md), [D-055](decisions/D-055-qualified-journey-continuation-pruning.md), [D-056](decisions/D-056-qualified-journey-target-arrival-bound.md), [D-068](decisions/D-068-journey-interval-dominance.md) |
| `Mutations` | - |
| `OrderedIndexes` | [D-070](decisions/D-070-optional-node-index-ownership.md) |
| `Paths` | [D-021](decisions/D-021-structural-traversal-and-read-ownership.md), [D-022](decisions/D-022-exact-static-cost-search.md), [D-052](decisions/D-052-public-native-cost-execution.md), [D-061](decisions/D-061-exact-weighted-comparison-paths.md) |
| `Properties` | - |
| `Recurrences` | [D-006](decisions/D-006-calendar-nonexistent-local-times.md), [D-007](decisions/D-007-calendar-window-boundary-composition.md), [D-008](decisions/D-008-unusable-generated-calendar-windows.md), [D-009](decisions/D-009-calendar-ambiguous-local-times.md), [D-010](decisions/D-010-calendar-ambiguous-boundary-pairing.md), [D-011](decisions/D-011-calendar-missing-target-days.md), [D-012](decisions/D-012-recurrence-occurrence-counting.md), [D-013](decisions/D-013-recurrence-end-bounds.md), [D-023](decisions/D-023-utc-recurrence-and-coverage.md), [D-025](decisions/D-025-calendar-clock-map-and-recurrence-execution.md), [D-036](decisions/D-036-exact-journey-search-and-source-proofs.md) |
| `SpatialIndexes` | [D-070](decisions/D-070-optional-node-index-ownership.md) |
| `Structure` | [D-016](decisions/D-016-structural-identity-and-graph-rules.md) |
| `Traversal` | [D-021](decisions/D-021-structural-traversal-and-read-ownership.md), [D-022](decisions/D-022-exact-static-cost-search.md), [D-032](decisions/D-032-native-reachability-path-qualification.md), [D-034](decisions/D-034-stable-traversal-predicate-dependencies.md), [D-036](decisions/D-036-exact-journey-search-and-source-proofs.md), [D-037](decisions/D-037-common-failures-and-boundary-metadata.md) |
| `Validity` | [D-018](decisions/D-018-utc-and-interval-validity.md), [D-023](decisions/D-023-utc-recurrence-and-coverage.md), [D-053](decisions/D-053-public-native-temporal-validity.md) |

`Structure` and `Identity` own the graph rules that every other area
consumes; `Costs`, `Validity`, `Recurrences`, `Durations` and `Journeys` are
the optional layers, and `Execution` owns the budget and the accounting of
every search.

#### Doka.EntityFrameworkCore.Graph

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Graph
  accDescr: The areas of Doka.EntityFrameworkCore.Graph and which area depends on which.
  area__root_["(root)"]
  area_Access["Access"]
  area_Adjacency["Adjacency"]
  area_Costs["Costs"]
  area_Data["Data"]
  area_Design["Design"]
  area_Diagnostics["Diagnostics"]
  area_Durations["Durations"]
  area_Edges["Edges"]
  area_Indexes["Indexes"]
  area_Infrastructure["Infrastructure"]
  area_Instances["Instances"]
  area_Journeys["Journeys"]
  area_Maintenance["Maintenance"]
  area_Mapping["Mapping"]
  area_Mutations["Mutations"]
  area_NodeIndexes["NodeIndexes"]
  area_Nodes["Nodes"]
  area_Proofs["Proofs"]
  area_Properties["Properties"]
  area_Queries["Queries"]
  area_Reachability["Reachability"]
  area_Recurrences["Recurrences"]
  area_Storage["Storage"]
  area_Traversal["Traversal"]
  area_Validity["Validity"]
  area_Values["Values"]
  area_Worksets["Worksets"]
  area_Access --> area_Infrastructure
  area_Access --> area_Mapping
  area_Access --> area_Queries
  area_Access --> area_Traversal
  area_Adjacency --> area_Indexes
  area_Adjacency --> area_Infrastructure
  area_Adjacency --> area_Maintenance
  area_Adjacency --> area_Mapping
  area_Adjacency --> area_Mutations
  area_Adjacency --> area_Traversal
  area_Costs --> area_Access
  area_Costs --> area_Data
  area_Costs --> area_Diagnostics
  area_Costs --> area_Mapping
  area_Costs --> area_Mutations
  area_Costs --> area_Queries
  area_Data --> area_Mapping
  area_Design --> area_Access
  area_Design --> area_Adjacency
  area_Design --> area_Durations
  area_Design --> area_Indexes
  area_Design --> area_Mapping
  area_Design --> area_NodeIndexes
  area_Design --> area_Proofs
  area_Design --> area_Worksets
  area_Durations --> area_Data
  area_Durations --> area_Mapping
  area_Edges --> area_Costs
  area_Edges --> area_Data
  area_Edges --> area_Durations
  area_Edges --> area_Mapping
  area_Edges --> area_Validity
  area_Indexes --> area_Adjacency
  area_Indexes --> area_Design
  area_Indexes --> area_Infrastructure
  area_Indexes --> area_Mapping
  area_Indexes --> area_Proofs
  area_Infrastructure --> area_Access
  area_Infrastructure --> area_Adjacency
  area_Infrastructure --> area_Costs
  area_Infrastructure --> area_Design
  area_Infrastructure --> area_Indexes
  area_Infrastructure --> area_Mapping
  area_Infrastructure --> area_Mutations
  area_Infrastructure --> area_Proofs
  area_Infrastructure --> area_Queries
  area_Instances --> area_Mapping
  area_Journeys --> area_Access
  area_Journeys --> area_Diagnostics
  area_Journeys --> area_Durations
  area_Journeys --> area_Mapping
  area_Journeys --> area_Queries
  area_Maintenance --> area_Access
  area_Maintenance --> area_Adjacency
  area_Maintenance --> area_Costs
  area_Maintenance --> area_Diagnostics
  area_Maintenance --> area_Mapping
  area_Maintenance --> area_Mutations
  area_Maintenance --> area_NodeIndexes
  area_Maintenance --> area_Queries
  area_Maintenance --> area_Traversal
  area_Mapping --> area_Access
  area_Mapping --> area_Adjacency
  area_Mapping --> area_Costs
  area_Mapping --> area_Data
  area_Mapping --> area_Design
  area_Mapping --> area_Durations
  area_Mapping --> area_Edges
  area_Mapping --> area_Indexes
  area_Mapping --> area_Infrastructure
  area_Mapping --> area_Instances
  area_Mapping --> area_NodeIndexes
  area_Mapping --> area_Nodes
  area_Mapping --> area_Proofs
  area_Mapping --> area_Queries
  area_Mapping --> area_Recurrences
  area_Mapping --> area_Validity
  area_Mapping --> area_Worksets
  area_Mutations --> area_Access
  area_Mutations --> area_Adjacency
  area_Mutations --> area_Costs
  area_Mutations --> area_Data
  area_Mutations --> area_Diagnostics
  area_Mutations --> area_Durations
  area_Mutations --> area_Infrastructure
  area_Mutations --> area_Maintenance
  area_Mutations --> area_Mapping
  area_Mutations --> area_NodeIndexes
  area_Mutations --> area_Proofs
  area_Mutations --> area_Queries
  area_Mutations --> area_Storage
  area_Mutations --> area_Traversal
  area_Mutations --> area_Values
  area_Mutations --> area_Worksets
  area_NodeIndexes --> area_Access
  area_NodeIndexes --> area_Costs
  area_NodeIndexes --> area_Design
  area_NodeIndexes --> area_Diagnostics
  area_NodeIndexes --> area_Indexes
  area_NodeIndexes --> area_Mapping
  area_NodeIndexes --> area_Mutations
  area_NodeIndexes --> area_Nodes
  area_NodeIndexes --> area_Proofs
  area_NodeIndexes --> area_Queries
  area_NodeIndexes --> area_Storage
  area_NodeIndexes --> area_Traversal
  area_NodeIndexes --> area_Values
  area_NodeIndexes --> area_Worksets
  area_Nodes --> area_Mapping
  area_Nodes --> area_NodeIndexes
  area_Nodes --> area_Validity
  area_Proofs --> area_Access
  area_Proofs --> area_Costs
  area_Proofs --> area_Design
  area_Proofs --> area_Diagnostics
  area_Proofs --> area_Indexes
  area_Proofs --> area_Infrastructure
  area_Proofs --> area_Maintenance
  area_Proofs --> area_Mapping
  area_Proofs --> area_Mutations
  area_Proofs --> area_NodeIndexes
  area_Proofs --> area_Queries
  area_Proofs --> area_Storage
  area_Proofs --> area_Traversal
  area_Queries --> area_Access
  area_Queries --> area_Costs
  area_Queries --> area_Design
  area_Queries --> area_Diagnostics
  area_Queries --> area_Indexes
  area_Queries --> area_Journeys
  area_Queries --> area_Mapping
  area_Queries --> area_Mutations
  area_Queries --> area_Storage
  area_Queries --> area_Traversal
  area_Queries --> area_Values
  area_Queries --> area_Worksets
  area_Reachability --> area_Access
  area_Reachability --> area_Indexes
  area_Reachability --> area_Mapping
  area_Reachability --> area_Queries
  area_Reachability --> area_Storage
  area_Reachability --> area_Traversal
  area_Reachability --> area_Worksets
  area_Recurrences --> area_Data
  area_Recurrences --> area_Mapping
  area_Recurrences --> area_Validity
  area_Storage --> area_Access
  area_Storage --> area_Adjacency
  area_Storage --> area_Indexes
  area_Storage --> area_Mapping
  area_Storage --> area_Mutations
  area_Storage --> area_NodeIndexes
  area_Storage --> area_Proofs
  area_Storage --> area_Queries
  area_Storage --> area_Traversal
  area_Storage --> area_Worksets
  area_Traversal --> area_Access
  area_Traversal --> area_Adjacency
  area_Traversal --> area_Costs
  area_Traversal --> area_Durations
  area_Traversal --> area_Indexes
  area_Traversal --> area_Journeys
  area_Traversal --> area_Mapping
  area_Traversal --> area_Mutations
  area_Traversal --> area_Proofs
  area_Traversal --> area_Queries
  area_Validity --> area_Mapping
  area_Validity --> area_Recurrences
  area_Worksets --> area_Adjacency
  area_Worksets --> area_Indexes
  area_Worksets --> area_Mapping
  area_Worksets --> area_Mutations
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Access` | `Infrastructure`, `Mapping`, `Queries`, `Traversal` |
| `Adjacency` | `Indexes`, `Infrastructure`, `Maintenance`, `Mapping`, `Mutations`, `Traversal` |
| `Costs` | `Access`, `Data`, `Diagnostics`, `Mapping`, `Mutations`, `Queries` |
| `Data` | `Mapping` |
| `Design` | `Access`, `Adjacency`, `Durations`, `Indexes`, `Mapping`, `NodeIndexes`, `Proofs`, `Worksets` |
| `Diagnostics` | - |
| `Durations` | `Data`, `Mapping` |
| `Edges` | `Costs`, `Data`, `Durations`, `Mapping`, `Validity` |
| `Indexes` | `Adjacency`, `Design`, `Infrastructure`, `Mapping`, `Proofs` |
| `Infrastructure` | `Access`, `Adjacency`, `Costs`, `Design`, `Indexes`, `Mapping`, `Mutations`, `Proofs`, `Queries` |
| `Instances` | `Mapping` |
| `Journeys` | `Access`, `Diagnostics`, `Durations`, `Mapping`, `Queries` |
| `Maintenance` | `Access`, `Adjacency`, `Costs`, `Diagnostics`, `Mapping`, `Mutations`, `NodeIndexes`, `Queries`, `Traversal` |
| `Mapping` | `Access`, `Adjacency`, `Costs`, `Data`, `Design`, `Durations`, `Edges`, `Indexes`, `Infrastructure`, `Instances`, `NodeIndexes`, `Nodes`, `Proofs`, `Queries`, `Recurrences`, `Validity`, `Worksets` |
| `Mutations` | `Access`, `Adjacency`, `Costs`, `Data`, `Diagnostics`, `Durations`, `Infrastructure`, `Maintenance`, `Mapping`, `NodeIndexes`, `Proofs`, `Queries`, `Storage`, `Traversal`, `Values`, `Worksets` |
| `NodeIndexes` | `Access`, `Costs`, `Design`, `Diagnostics`, `Indexes`, `Mapping`, `Mutations`, `Nodes`, `Proofs`, `Queries`, `Storage`, `Traversal`, `Values`, `Worksets` |
| `Nodes` | `Mapping`, `NodeIndexes`, `Validity` |
| `Proofs` | `Access`, `Costs`, `Design`, `Diagnostics`, `Indexes`, `Infrastructure`, `Maintenance`, `Mapping`, `Mutations`, `NodeIndexes`, `Queries`, `Storage`, `Traversal` |
| `Properties` | - |
| `Queries` | `Access`, `Costs`, `Design`, `Diagnostics`, `Indexes`, `Journeys`, `Mapping`, `Mutations`, `Storage`, `Traversal`, `Values`, `Worksets` |
| `Reachability` | `Access`, `Indexes`, `Mapping`, `Queries`, `Storage`, `Traversal`, `Worksets` |
| `Recurrences` | `Data`, `Mapping`, `Validity` |
| `Storage` | `Access`, `Adjacency`, `Indexes`, `Mapping`, `Mutations`, `NodeIndexes`, `Proofs`, `Queries`, `Traversal`, `Worksets` |
| `Traversal` | `Access`, `Adjacency`, `Costs`, `Durations`, `Indexes`, `Journeys`, `Mapping`, `Mutations`, `Proofs`, `Queries` |
| `Validity` | `Mapping`, `Recurrences` |
| `Values` | - |
| `Worksets` | `Adjacency`, `Indexes`, `Mapping`, `Mutations` |

| Area | Decisions |
| --- | --- |
| `(root)` | [D-029](decisions/D-029-native-driver-security-floor-and-locked-restore.md), [D-067](decisions/D-067-targeted-public-api-analysis-exceptions.md) |
| `Access` | [D-001](decisions/D-001-mapping-metadata-ownership-and-lifetimes.md), [D-026](decisions/D-026-typed-ef-roles-and-model-qualification.md), [D-038](decisions/D-038-shared-native-session-lifetime.md), [D-039](decisions/D-039-qualified-graph-reference-comparison.md) |
| `Adjacency` | [D-040](decisions/D-040-positive-native-compact-identities.md), [D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md), [D-057](decisions/D-057-shared-relational-provider-execution.md) |
| `Costs` | [D-052](decisions/D-052-public-native-cost-execution.md) |
| `Data` | - |
| `Design` | [D-028](decisions/D-028-runtime-and-generated-graph-model-metadata.md), [D-039](decisions/D-039-qualified-graph-reference-comparison.md), [D-040](decisions/D-040-positive-native-compact-identities.md), [D-041](decisions/D-041-finite-host-read-proof-coverage.md), [D-043](decisions/D-043-retained-native-creation-facts.md), [D-076](decisions/D-076-type-token-model-annotations.md) |
| `Diagnostics` | [D-058](decisions/D-058-native-logical-operation-telemetry.md) |
| `Durations` | - |
| `Edges` | - |
| `Indexes` | [D-027](decisions/D-027-model-index-ownership-and-schema-reconciliation.md) |
| `Infrastructure` | [D-027](decisions/D-027-model-index-ownership-and-schema-reconciliation.md), [D-028](decisions/D-028-runtime-and-generated-graph-model-metadata.md), [D-043](decisions/D-043-retained-native-creation-facts.md), [D-074](decisions/D-074-graph-registration-query.md) |
| `Instances` | - |
| `Journeys` | [D-054](decisions/D-054-public-native-journeys.md) |
| `Maintenance` | [D-059](decisions/D-059-online-rebuild-capture-set.md) |
| `Mapping` | [D-001](decisions/D-001-mapping-metadata-ownership-and-lifetimes.md), [D-026](decisions/D-026-typed-ef-roles-and-model-qualification.md), [D-028](decisions/D-028-runtime-and-generated-graph-model-metadata.md), [D-037](decisions/D-037-common-failures-and-boundary-metadata.md), [D-039](decisions/D-039-qualified-graph-reference-comparison.md), [D-041](decisions/D-041-finite-host-read-proof-coverage.md), [D-043](decisions/D-043-retained-native-creation-facts.md), [D-076](decisions/D-076-type-token-model-annotations.md), [D-080](decisions/D-080-transactional-change-journal.md) |
| `Mutations` | [D-003](decisions/D-003-bounded-input-and-command-batches.md), [D-051](decisions/D-051-public-atomic-mutations-and-effects.md), [D-053](decisions/D-053-public-native-temporal-validity.md), [D-057](decisions/D-057-shared-relational-provider-execution.md), [D-058](decisions/D-058-native-logical-operation-telemetry.md), [D-059](decisions/D-059-online-rebuild-capture-set.md), [D-063](decisions/D-063-qualified-bulk-and-delta-representations.md), [D-075](decisions/D-075-cyclic-self-pairs.md), [D-078](decisions/D-078-operation-local-delta-frontiers.md), [D-079](decisions/D-079-qualified-relational-execution.md) |
| `NodeIndexes` | [D-070](decisions/D-070-optional-node-index-ownership.md), [D-076](decisions/D-076-type-token-model-annotations.md) |
| `Nodes` | - |
| `Proofs` | [D-041](decisions/D-041-finite-host-read-proof-coverage.md), [D-042](decisions/D-042-explicit-host-save-coordination.md), [D-045](decisions/D-045-authoritative-native-read-inputs-and-results.md), [D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md), [D-057](decisions/D-057-shared-relational-provider-execution.md) |
| `Properties` | - |
| `Queries` | [D-001](decisions/D-001-mapping-metadata-ownership-and-lifetimes.md), [D-030](decisions/D-030-native-structural-reads-and-host-view-ownership.md), [D-032](decisions/D-032-native-reachability-path-qualification.md), [D-034](decisions/D-034-stable-traversal-predicate-dependencies.md), [D-037](decisions/D-037-common-failures-and-boundary-metadata.md), [D-039](decisions/D-039-qualified-graph-reference-comparison.md), [D-050](decisions/D-050-public-relational-set-results.md), [D-053](decisions/D-053-public-native-temporal-validity.md), [D-057](decisions/D-057-shared-relational-provider-execution.md), [D-058](decisions/D-058-native-logical-operation-telemetry.md), [D-061](decisions/D-061-exact-weighted-comparison-paths.md), [D-062](decisions/D-062-qualified-existential-and-result-basis-candidates.md), [D-063](decisions/D-063-qualified-bulk-and-delta-representations.md), [D-075](decisions/D-075-cyclic-self-pairs.md), [D-078](decisions/D-078-operation-local-delta-frontiers.md), [D-080](decisions/D-080-transactional-change-journal.md) |
| `Reachability` | [D-031](decisions/D-031-typed-worksets-and-session-lifetimes.md), [D-032](decisions/D-032-native-reachability-path-qualification.md) |
| `Recurrences` | - |
| `Storage` | [D-003](decisions/D-003-bounded-input-and-command-batches.md), [D-057](decisions/D-057-shared-relational-provider-execution.md), [D-059](decisions/D-059-online-rebuild-capture-set.md), [D-063](decisions/D-063-qualified-bulk-and-delta-representations.md), [D-066](decisions/D-066-explicit-test-lanes-and-timeout-ownership.md) |
| `Traversal` | [D-052](decisions/D-052-public-native-cost-execution.md), [D-053](decisions/D-053-public-native-temporal-validity.md), [D-054](decisions/D-054-public-native-journeys.md), [D-059](decisions/D-059-online-rebuild-capture-set.md) |
| `Validity` | - |
| `Values` | - |
| `Worksets` | [D-031](decisions/D-031-typed-worksets-and-session-lifetimes.md) |

`Mapping` qualifies the model, `Access` and `Queries` build the deferred
requests, `Mutations`, `Proofs` and `Adjacency` own the writes and the derived
storage, and `Traversal` holds the portable relational execution that the
PostgreSQL, SQLite and SQL Server adapters use.

#### Doka.EntityFrameworkCore.Graph.MySql

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Graph.MySql
  accDescr: The areas of Doka.EntityFrameworkCore.Graph.MySql and which area depends on which.
  area__root_["(root)"]
  area_Adjacency["Adjacency"]
  area_Costs["Costs"]
  area_Extensions["Extensions"]
  area_Journal["Journal"]
  area_Journeys["Journeys"]
  area_Maintenance["Maintenance"]
  area_Mapping["Mapping"]
  area_Mutations["Mutations"]
  area_NodeIndexes["NodeIndexes"]
  area_PrivateProofInitialization["PrivateProofInitialization"]
  area_Proofs["Proofs"]
  area_Properties["Properties"]
  area_Queries["Queries"]
  area_Reachability["Reachability"]
  area_Storage["Storage"]
  area_Traversal["Traversal"]
  area_Versioning["Versioning"]
  area_Worksets["Worksets"]
  area_Adjacency --> area_Costs
  area_Adjacency --> area_Maintenance
  area_Adjacency --> area_Mapping
  area_Adjacency --> area_Mutations
  area_Adjacency --> area_NodeIndexes
  area_Adjacency --> area_PrivateProofInitialization
  area_Adjacency --> area_Proofs
  area_Adjacency --> area_Storage
  area_Adjacency --> area_Traversal
  area_Adjacency --> area_Versioning
  area_Costs --> area_Mutations
  area_Costs --> area_Storage
  area_Costs --> area_Traversal
  area_Extensions --> area_Costs
  area_Extensions --> area_Journal
  area_Extensions --> area_Mapping
  area_Extensions --> area_Proofs
  area_Extensions --> area_Storage
  area_Extensions --> area_Worksets
  area_Journal --> area_Adjacency
  area_Journal --> area_Mapping
  area_Journal --> area_Queries
  area_Journal --> area_Storage
  area_Journal --> area_Worksets
  area_Journeys --> area_Traversal
  area_Maintenance --> area_Adjacency
  area_Maintenance --> area_Mapping
  area_Maintenance --> area_NodeIndexes
  area_Maintenance --> area_Proofs
  area_Maintenance --> area_Storage
  area_Maintenance --> area_Traversal
  area_Maintenance --> area_Worksets
  area_Mapping --> area_Adjacency
  area_Mapping --> area_Journal
  area_Mapping --> area_NodeIndexes
  area_Mapping --> area_Storage
  area_Mapping --> area_Worksets
  area_Mutations --> area_Adjacency
  area_Mutations --> area_Costs
  area_Mutations --> area_Journal
  area_Mutations --> area_Maintenance
  area_Mutations --> area_Mapping
  area_Mutations --> area_NodeIndexes
  area_Mutations --> area_PrivateProofInitialization
  area_Mutations --> area_Proofs
  area_Mutations --> area_Queries
  area_Mutations --> area_Storage
  area_Mutations --> area_Traversal
  area_Mutations --> area_Versioning
  area_Mutations --> area_Worksets
  area_NodeIndexes --> area_Mapping
  area_NodeIndexes --> area_Mutations
  area_NodeIndexes --> area_Proofs
  area_NodeIndexes --> area_Queries
  area_NodeIndexes --> area_Storage
  area_PrivateProofInitialization --> area_Maintenance
  area_PrivateProofInitialization --> area_Mutations
  area_PrivateProofInitialization --> area_NodeIndexes
  area_PrivateProofInitialization --> area_Proofs
  area_PrivateProofInitialization --> area_Storage
  area_PrivateProofInitialization --> area_Traversal
  area_PrivateProofInitialization --> area_Versioning
  area_PrivateProofInitialization --> area_Worksets
  area_Proofs --> area_Adjacency
  area_Proofs --> area_Costs
  area_Proofs --> area_Journal
  area_Proofs --> area_Mutations
  area_Proofs --> area_NodeIndexes
  area_Proofs --> area_PrivateProofInitialization
  area_Proofs --> area_Queries
  area_Proofs --> area_Storage
  area_Proofs --> area_Traversal
  area_Queries --> area_Adjacency
  area_Queries --> area_Journal
  area_Queries --> area_Mapping
  area_Queries --> area_NodeIndexes
  area_Queries --> area_PrivateProofInitialization
  area_Queries --> area_Reachability
  area_Queries --> area_Storage
  area_Queries --> area_Traversal
  area_Queries --> area_Worksets
  area_Reachability --> area_Mapping
  area_Reachability --> area_Storage
  area_Reachability --> area_Traversal
  area_Reachability --> area_Worksets
  area_Storage --> area_Adjacency
  area_Storage --> area_Journal
  area_Storage --> area_Maintenance
  area_Storage --> area_Mapping
  area_Storage --> area_Mutations
  area_Storage --> area_NodeIndexes
  area_Storage --> area_PrivateProofInitialization
  area_Storage --> area_Proofs
  area_Storage --> area_Queries
  area_Storage --> area_Reachability
  area_Storage --> area_Traversal
  area_Storage --> area_Versioning
  area_Storage --> area_Worksets
  area_Traversal --> area_Adjacency
  area_Traversal --> area_Maintenance
  area_Traversal --> area_Mapping
  area_Traversal --> area_NodeIndexes
  area_Traversal --> area_Proofs
  area_Traversal --> area_Queries
  area_Traversal --> area_Storage
  area_Traversal --> area_Worksets
  area_Versioning --> area_Maintenance
  area_Versioning --> area_Mutations
  area_Versioning --> area_NodeIndexes
  area_Versioning --> area_PrivateProofInitialization
  area_Versioning --> area_Storage
  area_Versioning --> area_Traversal
  area_Versioning --> area_Worksets
  area_Worksets --> area_Adjacency
  area_Worksets --> area_Journal
  area_Worksets --> area_Maintenance
  area_Worksets --> area_Mapping
  area_Worksets --> area_NodeIndexes
  area_Worksets --> area_Storage
  area_Worksets --> area_Traversal
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Adjacency` | `Costs`, `Maintenance`, `Mapping`, `Mutations`, `NodeIndexes`, `PrivateProofInitialization`, `Proofs`, `Storage`, `Traversal`, `Versioning` |
| `Costs` | `Mutations`, `Storage`, `Traversal` |
| `Extensions` | `Costs`, `Journal`, `Mapping`, `Proofs`, `Storage`, `Worksets` |
| `Journal` | `Adjacency`, `Mapping`, `Queries`, `Storage`, `Worksets` |
| `Journeys` | `Traversal` |
| `Maintenance` | `Adjacency`, `Mapping`, `NodeIndexes`, `Proofs`, `Storage`, `Traversal`, `Worksets` |
| `Mapping` | `Adjacency`, `Journal`, `NodeIndexes`, `Storage`, `Worksets` |
| `Mutations` | `Adjacency`, `Costs`, `Journal`, `Maintenance`, `Mapping`, `NodeIndexes`, `PrivateProofInitialization`, `Proofs`, `Queries`, `Storage`, `Traversal`, `Versioning`, `Worksets` |
| `NodeIndexes` | `Mapping`, `Mutations`, `Proofs`, `Queries`, `Storage` |
| `PrivateProofInitialization` | `Maintenance`, `Mutations`, `NodeIndexes`, `Proofs`, `Storage`, `Traversal`, `Versioning`, `Worksets` |
| `Proofs` | `Adjacency`, `Costs`, `Journal`, `Mutations`, `NodeIndexes`, `PrivateProofInitialization`, `Queries`, `Storage`, `Traversal` |
| `Properties` | - |
| `Queries` | `Adjacency`, `Journal`, `Mapping`, `NodeIndexes`, `PrivateProofInitialization`, `Reachability`, `Storage`, `Traversal`, `Worksets` |
| `Reachability` | `Mapping`, `Storage`, `Traversal`, `Worksets` |
| `Storage` | `Adjacency`, `Journal`, `Maintenance`, `Mapping`, `Mutations`, `NodeIndexes`, `PrivateProofInitialization`, `Proofs`, `Queries`, `Reachability`, `Traversal`, `Versioning`, `Worksets` |
| `Traversal` | `Adjacency`, `Maintenance`, `Mapping`, `NodeIndexes`, `Proofs`, `Queries`, `Storage`, `Worksets` |
| `Versioning` | `Maintenance`, `Mutations`, `NodeIndexes`, `PrivateProofInitialization`, `Storage`, `Traversal`, `Worksets` |
| `Worksets` | `Adjacency`, `Journal`, `Maintenance`, `Mapping`, `NodeIndexes`, `Storage`, `Traversal` |

| Area | Decisions |
| --- | --- |
| `(root)` | [D-029](decisions/D-029-native-driver-security-floor-and-locked-restore.md), [D-082](decisions/D-082-bundled-safemigrations-journal-companion.md) |
| `Adjacency` | [D-040](decisions/D-040-positive-native-compact-identities.md), [D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md), [D-057](decisions/D-057-shared-relational-provider-execution.md) |
| `Costs` | - |
| `Extensions` | - |
| `Journal` | [D-080](decisions/D-080-transactional-change-journal.md) |
| `Journeys` | [D-054](decisions/D-054-public-native-journeys.md) |
| `Maintenance` | [D-053](decisions/D-053-public-native-temporal-validity.md) |
| `Mapping` | [D-027](decisions/D-027-model-index-ownership-and-schema-reconciliation.md), [D-046](decisions/D-046-host-physical-mapping-stability.md) |
| `Mutations` | [D-053](decisions/D-053-public-native-temporal-validity.md), [D-063](decisions/D-063-qualified-bulk-and-delta-representations.md), [D-075](decisions/D-075-cyclic-self-pairs.md) |
| `NodeIndexes` | - |
| `PrivateProofInitialization` | - |
| `Proofs` | [D-042](decisions/D-042-explicit-host-save-coordination.md), [D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md), [D-051](decisions/D-051-public-atomic-mutations-and-effects.md), [D-053](decisions/D-053-public-native-temporal-validity.md) |
| `Properties` | - |
| `Queries` | - |
| `Reachability` | [D-032](decisions/D-032-native-reachability-path-qualification.md), [D-057](decisions/D-057-shared-relational-provider-execution.md) |
| `Storage` | [D-030](decisions/D-030-native-structural-reads-and-host-view-ownership.md), [D-031](decisions/D-031-typed-worksets-and-session-lifetimes.md), [D-032](decisions/D-032-native-reachability-path-qualification.md), [D-035](decisions/D-035-native-writer-read-basis-qualification.md), [D-038](decisions/D-038-shared-native-session-lifetime.md), [D-039](decisions/D-039-qualified-graph-reference-comparison.md), [D-040](decisions/D-040-positive-native-compact-identities.md), [D-044](decisions/D-044-native-protection-before-savepoint.md), [D-045](decisions/D-045-authoritative-native-read-inputs-and-results.md), [D-046](decisions/D-046-host-physical-mapping-stability.md), [D-047](decisions/D-047-current-source-and-host-read-views.md), [D-048](decisions/D-048-current-native-upper-bounds-for-physical-pages.md), [D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md), [D-079](decisions/D-079-qualified-relational-execution.md), [D-081](decisions/D-081-mixed-host-insert-verification.md) |
| `Traversal` | [D-030](decisions/D-030-native-structural-reads-and-host-view-ownership.md), [D-034](decisions/D-034-stable-traversal-predicate-dependencies.md), [D-035](decisions/D-035-native-writer-read-basis-qualification.md), [D-047](decisions/D-047-current-source-and-host-read-views.md), [D-053](decisions/D-053-public-native-temporal-validity.md) |
| `Versioning` | - |
| `Worksets` | [D-031](decisions/D-031-typed-worksets-and-session-lifetimes.md) |

`Storage` owns the native session lease, the write protection and the command
diagnostics that `Traversal`, `Mutations`, `Proofs` and `Maintenance` share.

#### Doka.EntityFrameworkCore.Graph.Postgres

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Graph.Postgres
  accDescr: The areas of Doka.EntityFrameworkCore.Graph.Postgres and which area depends on which.
  area__root_["(root)"]
  area_Extensions["Extensions"]
  area_Mapping["Mapping"]
  area_Mutations["Mutations"]
  area_Proofs["Proofs"]
  area_Properties["Properties"]
  area_Queries["Queries"]
  area_Storage["Storage"]
  area_Extensions --> area_Mapping
  area_Extensions --> area_Mutations
  area_Extensions --> area_Proofs
  area_Extensions --> area_Queries
  area_Extensions --> area_Storage
  area_Mapping --> area_Queries
  area_Mutations --> area_Storage
  area_Proofs --> area_Storage
  area_Queries --> area_Storage
  area_Storage --> area_Queries
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Extensions` | `Mapping`, `Mutations`, `Proofs`, `Queries`, `Storage` |
| `Mapping` | `Queries` |
| `Mutations` | `Storage` |
| `Proofs` | `Storage` |
| `Properties` | - |
| `Queries` | `Storage` |
| `Storage` | `Queries` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Extensions` | - |
| `Mapping` | - |
| `Mutations` | - |
| `Proofs` | - |
| `Properties` | - |
| `Queries` | [D-057](decisions/D-057-shared-relational-provider-execution.md) |
| `Storage` | - |

#### Doka.EntityFrameworkCore.Graph.Sqlite

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Graph.Sqlite
  accDescr: The areas of Doka.EntityFrameworkCore.Graph.Sqlite and which area depends on which.
  area__root_["(root)"]
  area_Extensions["Extensions"]
  area_Mapping["Mapping"]
  area_Mutations["Mutations"]
  area_Proofs["Proofs"]
  area_Properties["Properties"]
  area_Queries["Queries"]
  area_Storage["Storage"]
  area_Extensions --> area_Mapping
  area_Extensions --> area_Mutations
  area_Extensions --> area_Proofs
  area_Extensions --> area_Queries
  area_Extensions --> area_Storage
  area_Mapping --> area_Queries
  area_Mutations --> area_Storage
  area_Proofs --> area_Storage
  area_Queries --> area_Storage
  area_Storage --> area_Queries
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Extensions` | `Mapping`, `Mutations`, `Proofs`, `Queries`, `Storage` |
| `Mapping` | `Queries` |
| `Mutations` | `Storage` |
| `Proofs` | `Storage` |
| `Properties` | - |
| `Queries` | `Storage` |
| `Storage` | `Queries` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Extensions` | - |
| `Mapping` | - |
| `Mutations` | - |
| `Proofs` | - |
| `Properties` | - |
| `Queries` | [D-057](decisions/D-057-shared-relational-provider-execution.md) |
| `Storage` | - |

#### Doka.EntityFrameworkCore.Graph.SqlServer

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Graph.SqlServer
  accDescr: The areas of Doka.EntityFrameworkCore.Graph.SqlServer and which area depends on which.
  area__root_["(root)"]
  area_Extensions["Extensions"]
  area_Mapping["Mapping"]
  area_Mutations["Mutations"]
  area_Proofs["Proofs"]
  area_Queries["Queries"]
  area_Storage["Storage"]
  area_Extensions --> area_Mapping
  area_Extensions --> area_Mutations
  area_Extensions --> area_Proofs
  area_Extensions --> area_Queries
  area_Extensions --> area_Storage
  area_Mapping --> area_Queries
  area_Mutations --> area_Storage
  area_Proofs --> area_Storage
  area_Queries --> area_Storage
  area_Storage --> area_Queries
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Extensions` | `Mapping`, `Mutations`, `Proofs`, `Queries`, `Storage` |
| `Mapping` | `Queries` |
| `Mutations` | `Storage` |
| `Proofs` | `Storage` |
| `Queries` | `Storage` |
| `Storage` | `Queries` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Extensions` | - |
| `Mapping` | - |
| `Mutations` | [D-015](decisions/D-015-secondary-sql-server-investment.md) |
| `Proofs` | - |
| `Queries` | [D-015](decisions/D-015-secondary-sql-server-investment.md) |
| `Storage` | [D-015](decisions/D-015-secondary-sql-server-investment.md) |

The three portable adapters have the same areas: `Extensions` registers
Graph, and `Storage`, `Queries`, `Mutations` and `Proofs` supply the native
session, comparison and locking rules of their engine.

### Test responsibilities and fixture ownership

```mermaid
flowchart LR
  accTitle: Verification
  accDescr: The packages that verify shipped packages, and the shipped packages their code depends on.
  pkg_Doka_EntityFrameworkCore_Graph["Doka.EntityFrameworkCore.Graph"]
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks["Doka.EntityFrameworkCore.Graph.Benchmarks"]
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks_Tests["Doka.EntityFrameworkCore.Graph.Benchmarks.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_Consumer_Tests["Doka.EntityFrameworkCore.Graph.Consumer.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_Migrations_Tests["Doka.EntityFrameworkCore.Graph.Migrations.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_MySql["Doka.EntityFrameworkCore.Graph.MySql"]
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Coexistence_Tests["Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_MySql_SafeMigrations_Tests["Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Stress_Tests["Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Tests["Doka.EntityFrameworkCore.Graph.MySql.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_Postgres["Doka.EntityFrameworkCore.Graph.Postgres"]
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Stress_Tests["Doka.EntityFrameworkCore.Graph.Providers.Stress.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Tests["Doka.EntityFrameworkCore.Graph.Providers.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_SafeMigrations_Tests["Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_SqlServer["Doka.EntityFrameworkCore.Graph.SqlServer"]
  pkg_Doka_EntityFrameworkCore_Graph_Sqlite["Doka.EntityFrameworkCore.Graph.Sqlite"]
  pkg_Doka_EntityFrameworkCore_Graph_Tests["Doka.EntityFrameworkCore.Graph.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_Tooling_Tests["Doka.EntityFrameworkCore.Graph.Tooling.Tests"]
  pkg_Doka_Graph["Doka.Graph"]
  pkg_Doka_Graph_FamilyTree_Consumer["Doka.Graph.FamilyTree.Consumer"]
  pkg_Doka_Graph_Indexes_Consumer["Doka.Graph.Indexes.Consumer"]
  pkg_Doka_Graph_Routing_Consumer["Doka.Graph.Routing.Consumer"]
  pkg_Doka_Graph_Scim_Consumer["Doka.Graph.Scim.Consumer"]
  pkg_Doka_Graph_Tests["Doka.Graph.Tests"]
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks --> pkg_Doka_EntityFrameworkCore_Graph_Postgres
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks --> pkg_Doka_EntityFrameworkCore_Graph_Sqlite
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Benchmarks_Tests --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Consumer_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Consumer_Tests --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Graph_Consumer_Tests --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Migrations_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Migrations_Tests --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Graph_Migrations_Tests --> pkg_Doka_EntityFrameworkCore_Graph_Postgres
  pkg_Doka_EntityFrameworkCore_Graph_Migrations_Tests --> pkg_Doka_EntityFrameworkCore_Graph_SqlServer
  pkg_Doka_EntityFrameworkCore_Graph_Migrations_Tests --> pkg_Doka_EntityFrameworkCore_Graph_Sqlite
  pkg_Doka_EntityFrameworkCore_Graph_Migrations_Tests --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Coexistence_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Coexistence_Tests --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Coexistence_Tests --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_MySql_SafeMigrations_Tests --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Stress_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Tests --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Graph_MySql_Tests --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Stress_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Tests --> pkg_Doka_EntityFrameworkCore_Graph_Postgres
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Tests --> pkg_Doka_EntityFrameworkCore_Graph_SqlServer
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Tests --> pkg_Doka_EntityFrameworkCore_Graph_Sqlite
  pkg_Doka_EntityFrameworkCore_Graph_Providers_Tests --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Tests --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Graph_Tests --> pkg_Doka_EntityFrameworkCore_Graph_Postgres
  pkg_Doka_EntityFrameworkCore_Graph_Tests --> pkg_Doka_EntityFrameworkCore_Graph_SqlServer
  pkg_Doka_EntityFrameworkCore_Graph_Tests --> pkg_Doka_EntityFrameworkCore_Graph_Sqlite
  pkg_Doka_EntityFrameworkCore_Graph_Tests --> pkg_Doka_Graph
  pkg_Doka_EntityFrameworkCore_Graph_Tooling_Tests --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_Graph_FamilyTree_Consumer --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_Graph_FamilyTree_Consumer --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_Graph_FamilyTree_Consumer --> pkg_Doka_Graph
  pkg_Doka_Graph_Indexes_Consumer --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_Graph_Indexes_Consumer --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_Graph_Indexes_Consumer --> pkg_Doka_Graph
  pkg_Doka_Graph_Routing_Consumer --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_Graph_Routing_Consumer --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_Graph_Routing_Consumer --> pkg_Doka_Graph
  pkg_Doka_Graph_Scim_Consumer --> pkg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_Graph_Scim_Consumer --> pkg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_Graph_Scim_Consumer --> pkg_Doka_Graph
  pkg_Doka_Graph_Tests --> pkg_Doka_Graph
```

`tests/Shared` holds the sources that several test projects compile: the
pinned image manifest reader and the container policy in `Containers`, the
MariaDB and MySQL server and fixtures in `MySql`, the provider target catalog
in `Providers`, and the family tree, scalability and comparison scenarios.
`Doka.EntityFrameworkCore.Graph.MySql.Tests` owns the native MariaDB and MySQL
cases, `Doka.EntityFrameworkCore.Graph.Providers.Tests` owns
`ProviderDatabaseFixture` and the PostgreSQL, SQLite and SQL Server cases.
`Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests` and
`Doka.EntityFrameworkCore.Graph.Providers.Stress.Tests` run the 10,000- and
100,000-edge workloads on those fixtures, and
`Doka.EntityFrameworkCore.Graph.Tooling.Tests` checks container startup of
fixtures, samples and benchmark databases and the BenchmarkDotNet Dry jobs.
The [test guide](../tests/README.md#test-groups) lists the test groups and the
commands.

## Architectural invariants

1. `Doka.Graph` does not use `Doka.EntityFrameworkCore.Graph`.
2. `Doka.EntityFrameworkCore.Graph` does not use `Doka.EntityFrameworkCore.Graph.MySql`.
3. `Doka.EntityFrameworkCore.Graph.Postgres` does not use `Doka.EntityFrameworkCore.Graph.MySql`.
4. `Doka.EntityFrameworkCore.Graph.Sqlite` does not use `Doka.EntityFrameworkCore.Graph.MySql`.
5. `Doka.EntityFrameworkCore.Graph.SqlServer` does not use `Doka.EntityFrameworkCore.Graph.MySql`.
6. `Doka.Graph/Structure` does not use `Doka.Graph/Journeys`.
7. `Doka.Graph/Failures` does not use `Doka.Graph/Execution`.
8. A graph rule has one owner in `Doka.Graph` or the common EF layer; an
   adapter realizes it natively but does not define it again.
9. Graph never commits, rolls back or retries the transaction of the Host and
   never calls `SaveChanges` on its own.
10. Ordinary structural operations open no cost, validity, recurrence,
    journey or index state.

## Related documentation

- [D-001](decisions/D-001-mapping-metadata-ownership-and-lifetimes.md):
  mapping metadata and lifetimes.
- [D-005](decisions/D-005-contract-and-acceptance-case-traceability.md):
  responsible areas and shared rule owners.
- [D-016](decisions/D-016-structural-identity-and-graph-rules.md): structural
  identity and graph rules.
- [D-030](decisions/D-030-native-structural-reads-and-host-view-ownership.md)
  and [D-038](decisions/D-038-shared-native-session-lifetime.md): native reads,
  the Host view and the shared session.
- [D-037](decisions/D-037-common-failures-and-boundary-metadata.md): failures
  and rollback disposition.
- [D-042](decisions/D-042-explicit-host-save-coordination.md): coordinated
  Host saves.
- [D-057](decisions/D-057-shared-relational-provider-execution.md): the
  portable relational execution.
- [D-059](decisions/D-059-online-rebuild-capture-set.md): online rebuilding.
- [D-069](decisions/D-069-responsibility-decomposition-and-migration-qualification.md):
  internal responsibility owners.
- [Provider setup](guides/provider-setup.md) and the other
  [guides](README.md).
