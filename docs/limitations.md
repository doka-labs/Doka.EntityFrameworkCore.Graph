# Limitations

## Inventory by responsibility

### Doka.Graph

| Limitation | Effect | Details |
| --- | --- | --- |
| Self-loops are rejected by default | A self-loop fails with `InvalidData` unless the graph definition enables it | [D-016](decisions/D-016-structural-identity-and-graph-rules.md) |
| Exploration stops at its budget | An exhausted budget or cancellation is never reported as no route; an exploratory result states unknown versus proven completion | [D-005](decisions/D-005-contract-and-acceptance-case-traceability.md) |
| A signed minimum can be unbounded | A relevant negative cycle between source and target means no finite minimum; the result says so instead of returning a number | [D-005](decisions/D-005-contract-and-acceptance-case-traceability.md) |
| Exact results must fit their output type | A winning value that does not fit fails with `ResultNotRepresentable`; intermediate sums never saturate | [D-020](decisions/D-020-exact-cost-arithmetic.md) |
| Recurrence has typed forms only | There is no RFC 5545 text grammar; a partial expansion cannot prove that no later occurrence exists | [D-005](decisions/D-005-contract-and-acceptance-case-traceability.md) |
| One call has one completion | There is no public resume or search session | [D-002](decisions/D-002-shared-search-resource-accounting.md) |
| Trimming and native AOT are not qualified | Calendar capture is marked `RequiresDynamicCode` and `RequiresUnreferencedCode`; no route has a trimming or AOT qualification | [D-025](decisions/D-025-calendar-clock-map-and-recurrence-execution.md) |

### EF Core integration

| Limitation | Effect | Details |
| --- | --- | --- |
| Graph never saves tracked entities | No automatic `SaveChanges`, tracker synchronization, commit or retry; executed changes of the Host transaction are visible, tracked unsaved ones are not | [Provider setup](guides/provider-setup.md#retry-ownership) |
| Traversal predicate dependencies are not snapshotted | Values that a traversal predicate captures must stay stable from the terminal call until it completes; a later call sees their new values | [D-034](decisions/D-034-stable-traversal-predicate-dependencies.md) |
| Read and write isolation are fixed per provider | Only the isolation levels listed for the provider are accepted | [Provider setup](guides/provider-setup.md#read-and-write-isolation) |
| Some reads need temporary database objects | A read-only database, transaction, replica or SQLite `query_only` setting fails for routes that materialize a workspace | [Provider setup](guides/provider-setup.md#temporary-workspaces-and-permissions) |
| Durable private structures come from migrations | Graph never installs private proof, adjacency or worktable schema at run time | [Migrations](guides/migrations.md#schema-ownership) |
| An edge with Host-owned feature rows is not removed through `Mutations()` | Removing such an edge, detaching its node, clearing the edges of an instance or ending the instance fails with `MutationRejected` and the reason `HostLifecycleRequired`; edges have no `RemoveUsingHostAsync`, so the application removes the edge together with its rows in a Host save | [Coordinated Host save flow](architecture.md#coordinated-host-save-flow) |

### Providers

| Limitation | Effect | Details |
| --- | --- | --- |
| A scope without an instance anchor protects broadly | MySQL and MariaDB can protect the whole scoped source range, PostgreSQL can lock source tables exclusively, including Host tables, until the transaction ends | [Provider setup](guides/provider-setup.md#instance-anchors-and-lock-scope) |
| MySQL can keep a parent row protected | The covering-key cursor of MySQL can retain a foreign parent record until the Host completes | [D-048](decisions/D-048-current-native-upper-bounds-for-physical-pages.md) |
| MySQL and MariaDB writes use `RepeatableRead` | `Serializable` is rejected for writes | [Provider setup](guides/provider-setup.md#read-and-write-isolation) |
| Adjacency on MySQL 9.6 and later needs InnoDB foreign key handling | Without the server option `innodb_native_foreign_keys=ON`, adjacency reads, writes and maintenance fail with `OperationUnsupported`, because the default SQL-layer handling can leave rows of a cascading delete behind; MariaDB is not affected | [D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md#mysql-foreign-key-handling) |
| MySQL and MariaDB write only through a seekable physical primary key | A node or edge table whose physical primary key is `datetime`, `date`, `time`, `float`, `double`, `bit`, `year`, `enum` or `set` can be read, but native writes and private proofs over it fail with `OperationUnsupported` | [Support and qualification](support-and-qualification.md#platform-matrix) |
| SQLite needs version 3.46.1 or later | An older native SQLite is rejected | [Support and qualification](support-and-qualification.md#platform-matrix) |
| EF Core SQLite cannot retire the cyclic private adjacency tables | Ordinary generated migrations fail with `DropForeignKeyOperation`; the optional SafeMigrations composition performs the retirement | [Migrations](guides/migrations.md#current-provider-limits) |
| EF Core SQLite can copy a child table before its parent key exists | A populated one-step upgrade can fail with a foreign-key mismatch; stage the Host keys first | [Migrations](guides/migrations.md#current-provider-limits) |
| A supplied key does not go into a column that refuses it | A named node or edge whose key column is a SQL Server `IDENTITY` or a PostgreSQL `GENERATED ALWAYS` identity fails with `OperationUnsupported` before any row is written; a sequence default or a `BY DEFAULT` identity takes supplied and generated keys | [EF Core: Generated values](https://learn.microsoft.com/ef/core/modeling/generated-properties) |
| SQL Server needs Unicode parameters for a varchar column of another code page | SqlClient encodes a `varchar` parameter in the code page of the database collation, so EF Core stores a character that code page lacks as `?` unless the mapping sends Unicode parameters | [Provider setup](guides/provider-setup.md#registration) |
| SQL Server is secondary | Only the routes that D-015 qualifies are offered, and native runs are not part of the qualification yet | [D-015](decisions/D-015-secondary-sql-server-investment.md) |

### Application

| Limitation | Effect | Details |
| --- | --- | --- |
| The Host owns retries | After a native conflict the application repeats the complete attempt and restores or replaces its tracked state | [Provider setup](guides/provider-setup.md#retry-ownership) |
| The Host owns listeners | Graph publishes traces and metrics but collects and exports nothing | [Diagnostics](guides/diagnostics.md#lifetime-and-categories) |
| An unlimited budget is no scalability claim | The application sets query defaults and hard limits for its workload | [Provider setup](guides/provider-setup.md#operational-boundaries) |

## Maintenance contract

A limitation is added in the pull request that introduces it or finds it, and
changed or removed in the pull request that lifts it, together with its entry
in the changelog. A limitation that a supported platform imposes stays until
that platform changes.

## Primary sources

- [EF Core: Connection resiliency](https://learn.microsoft.com/ef/core/miscellaneous/connection-resiliency)
- [EF Core SQLite migrations SQL generator, 10.0.16](https://github.com/dotnet/efcore/blob/v10.0.16/src/EFCore.Sqlite.Core/Migrations/SqliteMigrationsSqlGenerator.cs)
- [RFC 5545](https://www.rfc-editor.org/rfc/rfc5545)
