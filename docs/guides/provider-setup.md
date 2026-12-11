# Provider setup and transaction requirements

Register the matching Graph adapter on the Host's native EF provider builder.
All examples target .NET 10 and EF Core 10. The Host owns connection settings,
entity mapping, migrations, transaction lifetime and retry policy.

The joint MySQL/MariaDB adapter requires Doka 10.7.1 within its declared
`[10.7.1,10.8.0)` compatibility range and MySqlConnector 3.0.0 within
`[3.0.0,4.0.0)`. The shared EF dependency floor is 10.0.16; .NET 11 provider and
framework lines are excluded. These are package requirements. Doka 10.6.4
repairs accepted `byte[]` properties stored in fixed `BINARY(16)`; this reader
correction does not require a database schema rewrite. Regenerate existing
compiled EF models with `dotnet ef dbcontext optimize`: older generated models
embed the old mapping and cannot acquire the corrected reader solely through a
package update. See Doka's [fixed-binary mapping
guidance](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/blob/581047a524d25163818fd144146440ea4440a838/docs/provider-configuration.md#fixed-binary-byte-arrays).

MySqlConnector 3.0.0 fixes binary GUID escaping with `NO_BACKSLASH_ESCAPES`.
It also reads `VARBINARY(16)` as `byte[]` rather than `Guid` under `Binary16`
GUID formatting; fixed `BINARY(16)` and an explicitly requested `GetGuid` retain
separate typed contracts. Hosts with raw ADO.NET projections must account for
that documented distinction. The driver now emits only stable database
telemetry conventions. See its [version history](https://mysqlconnector.net/overview/version-history/#300).

## Registration

```csharp
// MariaDB and MySQL share the Doka adapter.
options.UseMySql(connectionString, serverVersion, provider => provider.UseGraphs());

// Select one native provider for a context.
options.UseNpgsql(connectionString, provider => provider.UseGraphs());
options.UseSqlite(connectionString, provider => provider.UseGraphs());
options.UseSqlServer(connectionString, provider => provider.UseGraphs());
```

These are separate configuration alternatives, not a sequence of registrations
on the same context. Graph roles reuse the existing EF mappings and converters.
Do not substitute a different collation for an opaque identity merely to reuse a
sample. For example, the SCIM sample preserves case and trailing spaces in IDs,
while its MariaDB display values use `utf8mb4_unicode_ci`.

A library that builds on Graph can ask whether the host registered it before
the model is built, without a connection or a service provider:

```csharp
if (GraphRegistration.IsGraphRegistered(optionsBuilder.Options))
{
    // Configure the graph mapping.
}
```

The answer covers only the registration through `UseGraphs()`. Model
finalization and graph access still validate the provider and the model.

On SQL Server, map a `varchar` or `char` column whose collation uses another
code page than the database collation with Unicode parameters:

```csharp
edges
    .Property(row => row.Id)
    .HasColumnType("varchar(64)")
    .IsUnicode(true)
    .UseCollation("Cyrillic_General_100_BIN2");
```

EF Core then sends `nvarchar` parameters, the column keeps its `varchar` type,
and Graph binds its own parameters from the same mapping. Without
`IsUnicode(true)`, SqlClient encodes the parameter in the code page of the
database collation, and EF Core stores a character that this code page lacks as
`?`.

## Read and write isolation

| Adapter | Multi-step graph read | Mutation, coordinated Host save and protected maintenance | Runtime failure and Host action |
| --- | --- | --- | --- |
| MariaDB / MySQL | Explicit active `RepeatableRead` or `Serializable` transaction. | Use explicit `RepeatableRead`. The mutation route rejects `Serializable`; a stronger-sounding enum is not a qualified substitute. | Missing/incompatible read view or unsupported mutation profile is a prerequisite failure. Preserve native deadlock/snapshot errors and inspect completed-boundary information before deciding whether the Host transaction can continue. |
| PostgreSQL | Explicit active `RepeatableRead` or `Serializable`; a driver `Snapshot` alias must actually report one of these native levels. | Explicit `Serializable`. | Native serialization failures can require retry of the entire Host transaction. Graph does not retry. |
| SQLite | Explicit active `Serializable`, with `PRAGMA read_uncommitted = 0`. | Explicit `Serializable`; writes also require `query_only = 0`. SQLite retains its single-writer constraint. | Busy/locked/snapshot conflicts are native outcomes; the Host decides whether and when to repeat a complete attempt. |
| SQL Server, secondary | Explicit active `Snapshot` or `Serializable`, verified against the current native session. Database RCSI alone is insufficient. | Explicit `Serializable`. | Native x64 qualification is still pending. Offline model/SQL checks do not qualify production transactions or retries. |

The read column applies to operations that need a consistent multi-command view.
A qualified single-command operation can use its native statement view without
an additional Graph-created transaction. For a workflow that mixes reads and
writes, start with the adapter's write level. `ReadCommitted` and an EF default
`SaveChanges` transaction do not satisfy the above multi-step contract.

### Protected inspection versus ordinary reads

`Maintenance().ValidateAsync(...)` and `PlanRebuildAsync(...)` inspect state
without repairing authoritative or derived rows, but the portable implementation
borrows the protected mutation store. They therefore require the adapter's
mutation-qualified Host transaction, including `Serializable` on PostgreSQL,
SQLite and SQL Server. Write-paused `RebuildAsync(...)` uses the same protected
boundary. A PostgreSQL `RepeatableRead` transaction that is valid for ordinary
multi-step graph reads is insufficient for these maintenance inspections.
See the [maintenance dispatcher](../../src/Doka.EntityFrameworkCore.Graph/Maintenance/Relational/GraphRelationalMutationExecutor.Maintenance.cs)
and its [qualified inspection basis](../../src/Doka.EntityFrameworkCore.Graph/Maintenance/Relational/GraphRelationalMaintenance.cs).

`InspectOnlineRebuildAsync(...)` is a different committed-state observer. Call it
outside the Host phase transaction; the portable observer also rejects an
ambient transaction. Online rebuild/recovery starts from that fresh observation,
then the Host runner opens and commits each phase using the adapter's required
write isolation. See the [portable online dispatcher](../../src/Doka.EntityFrameworkCore.Graph/Maintenance/Relational/GraphRelationalMutationExecutor.Online.cs)
and [native MySQL observation](../../src/Doka.EntityFrameworkCore.Graph.MySql/Maintenance/MySqlGraphAdjacencyRebuild.OnlineObservation.cs).
This distinction does not impose a mutation transaction on every read-only Graph
API; ordinary read admission and metadata-only capability inquiry retain their
own contracts.

Source owners: [MySQL read admission](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphReadScope.cs),
[MySQL write admission](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.cs),
[PostgreSQL read admission](../../src/Doka.EntityFrameworkCore.Graph.Postgres/Storage/PostgresGraphReadPlatform.cs),
[PostgreSQL writes](../../src/Doka.EntityFrameworkCore.Graph.Postgres/Mutations/PostgresGraphMutationDialect.cs),
[SQLite reads](../../src/Doka.EntityFrameworkCore.Graph.Sqlite/Storage/SqliteGraphReadPlatform.cs),
[SQLite writes](../../src/Doka.EntityFrameworkCore.Graph.Sqlite/Mutations/SqliteGraphMutationDialect.cs),
[SQL Server reads](../../src/Doka.EntityFrameworkCore.Graph.SqlServer/Storage/SqlServerGraphReadPlatform.cs)
and [SQL Server writes](../../src/Doka.EntityFrameworkCore.Graph.SqlServer/Mutations/SqlServerGraphMutationDialect.cs).

For example, a PostgreSQL unit that writes uses:

```csharp
await using var transaction = await context.Database.BeginTransactionAsync(
    IsolationLevel.Serializable, cancellationToken);

await graph.Mutations().AddEdgeAsync(sourceId, targetId, cancellationToken);
await transaction.CommitAsync(cancellationToken);
```

The MariaDB/MySQL form uses `IsolationLevel.RepeatableRead` instead. A read-only
PostgreSQL workflow may use `RepeatableRead`, but cannot later perform a Graph
mutation by changing only the writer invocation.

Graph does not change isolation, create a replacement Host transaction, commit,
retry or automatically call `SaveChanges`. Its failure metadata describes the
boundary actually completed, not a promise that every transaction survived. If
an attempt fails, also reconcile or discard tracked Host entities; database
rollback does not rewind the EF change tracker.

## Retry ownership

The Host retries an entire unit of work when its native error and application
policy permit it, including the reads and decisions that produced the writes.
Do not repeat only the final Graph call after a failed transaction. Recreate
request-scoped captures and tracked state as needed; external side effects must
have their own delivery/idempotency policy.

PostgreSQL identifies serialization failures with SQLSTATE `40001`; deadlocks
use `40P01`. Its documentation requires retrying the full transaction. Other
constraint errors must not be classified as transient solely because they arose
during a Graph operation. See [PostgreSQL serialization failure handling](https://www.postgresql.org/docs/18/mvcc-serialization-failure-handling.html)
(primary source; retrieved 2026-11-03).

SQLite distinguishes ordinary busy/locked results and extended snapshot errors.
Preserve the original provider exception so the Host can make that distinction;
see [SQLite result and error codes](https://sqlite.org/rescode.html)
(primary source; retrieved 2026-11-03). EF's ordinary transaction/savepoint
behavior does not supply Graph's retry policy; see
[EF Core transactions](https://learn.microsoft.com/en-us/ef/core/saving/transactions)
(primary source; retrieved 2026-11-03).

## Instance anchors and lock scope

Map an existing instance row whenever the Host already has a directory, tenant,
family or similar lifetime owner. Its `HasGraphKey` selects the full instance:

```csharp
modelBuilder.HasGraph<MembershipGraph>(graph =>
{
    graph.HasIdentity("directory.membership").IsDirected();
    graph.Instances<Directory>(source => source.HasGraphKey(row => row.Id));
    // Add the existing node and edge role mappings for this definition.
});
```

This excerpt shows the anchor role, not a complete graph definition. The
[complete SCIM mapping](../../samples/Doka.Graph.Scim.Consumer/ScimGraphContext.cs)
and [family mapping](../../samples/Doka.Graph.FamilyTree.Consumer/FamilyTreeContext.cs)
show all roles and ordinary EF relationships. The instance must exist and
participate when the operation needs its row as a lifecycle anchor.

Without a usable instance or configured adjacency scope anchor, protection can
be substantially broader than the addressed edge:

- MySQL/MariaDB's direct path can lock the complete graph scope with `FOR UPDATE`
  until the Host completes its transaction. Without a graph-key restriction this
  can cover the entire source table, including a shared Host table.
- PostgreSQL falls back to `LOCK TABLE ... IN EXCLUSIVE MODE` on the physical
  source tables when no usable anchor exists. Other writers to those tables can
  block until Host completion, even when they address another graph instance.
- SQLite serializes native writers; an instance row does not create concurrent
  independent SQLite writers.

See [PostgreSQL protection](../../src/Doka.EntityFrameworkCore.Graph.Postgres/Mutations/PostgresGraphMutationDialect.Protection.cs)
and [MySQL protection](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.cs).
A present anchor narrows the lifecycle admission mechanism; it does not promise
that every query, FK dependency or native index range locks only one row. Empty
or newly created scopes can still require bootstrap protection. Adjacency is an
explicit maintained-storage choice with its own read/write footprint, not a
free locking switch.

## Temporary workspaces and permissions

Migrations create or change mapped Host schema and explicitly configured private
proof, adjacency and installed-worktable schema. Normal graph execution does not
run Host migrations or silently install those durable objects.

Normal operations may nevertheless issue runtime DDL for native temporary
workspaces, including create, index and drop commands. Traversal worksets,
mutation staging, observed-source relations and composed result bases can need
these workspaces. The Host must grant the selected route's native temporary
object privileges and allow its required reads/writes. Installed worktables are
an explicitly configured alternative with migration and operation-ownership
requirements; they do not remove all route-specific permissions.

A read-only database, transaction, replica or SQLite `query_only` setting is not
a blanket supported environment for Graph reads: a route that materializes a
workspace needs its native writes even when the public result is read-only.
Graph preserves the original native error when the selected route cannot create
or use its workspace. An explicit capability inquiry describes the configured
operation combination; it is not a no-IO proof of the current login's privileges.

<a id="host-physical-mappings"></a>
The Host preserves physical tables, session routing, transaction state and
native comparison throughout the operation. It prevents same-name temporary
shadows of mapped objects. [D-046](../decisions/D-046-host-physical-mapping-stability.md)
records why the MariaDB 10.11 boundary does not add a SHOW privilege requirement.

## Operational boundaries

Use [query defaults and hard limits](../limitations.md) appropriate to the Host
workload; an optional unlimited budget is not a scalability claim. Keep
transactions short enough for the application's contention model. Normal cleanup
batches bound owned private rows, not every database scan or lock range. Use the
[online guide](online-rebuild.md) for separately committed rebuild phases, the
[diagnostic guide](diagnostics.md) for collection, and [Support and
qualification](../support-and-qualification.md#platform-matrix) for the tested
combinations.
