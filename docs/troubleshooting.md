# Troubleshooting

The sections cover the error codes whose cause lies in the configuration, the
environment or the operation, and the native errors with the same causes.
Codes that describe a single value or reference, such as `InvalidData` or
`RequiredReferenceMissing`, belong to the handling of the application; the
[API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/api/Doka.Graph.GraphErrorCode.html) describes every code and
the [error guide](guides/errors.md) explains the state a failed write leaves
behind. To follow a single call through traces and metrics, use the
[diagnostics guide](guides/diagnostics.md).

## The graph model is rejected

**Symptom.** Building the EF Core model, or the first graph call of a context,
fails with a `GraphMappingException` with the code [`ConfigurationInvalid`](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/api/Doka.Graph.GraphErrorCode.html#Doka_Graph_GraphErrorCode_ConfigurationInvalid).

**Cause.** The graph definition or its Host mapping is inconsistent, for
example a navigation that does not supply the complete endpoint identity, a
key type that differs between roles, or a convention that changed the model
after Graph qualified it.

**Fix.**

1. Read `Reason` and the message of the exception; they name the violated
   mapping rule.
2. Correct the `GraphAccess` definition or the EF Core mapping of the
   application.
3. Build the model again.

## A save fails because of its command services

**Symptom.** `SaveChanges`, `SaveChangesAsync` or a Graph write fails with an
`InvalidOperationException` whose message says that the Host-proof integration
requires its exact scoped wrappers and private native originals.

**Cause.** Another registration replaced or wrapped `ICommandBatchPreparer` or
`IBatchExecutor`, for example with `ReplaceService` or a library that
decorates them. Graph rejects this in every save that its proofs need, and in
every save of a context with an `IGraphSaveCommandsInterceptor`, because the
replaced service would skip the checks.

**Fix.**

1. Remove the replacement or decoration of these two services.
2. To check what a save sends, implement `IGraphSaveCommandsInterceptor`
   ([provider setup](guides/provider-setup.md#checking-what-a-save-sends)).

## An operation has no qualified route

**Symptom.** A call fails with the code [`OperationUnsupported`](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/api/Doka.Graph.GraphErrorCode.html#Doka_Graph_GraphErrorCode_OperationUnsupported), for
example when Graph rejects a SQLite connection with a message that the loaded
SQLite library must be version 3.46.1 or later, or an adjacency call on MySQL
9.6 or later with an unsafe cascade layout.

**Cause.** The requested combination of operation, options, mapping and
provider has no qualified execution path, the loaded native library is older
than the path requires, or the server runs with an option that the path cannot
use.

**Fix.**

1. Compare the call with the provider and feature combinations in
   [support and qualification](support-and-qualification.md#platform-matrix).
2. For SQLite, load a library of version 3.46.1 or later, for example the one
   that `Microsoft.EntityFrameworkCore.Sqlite` brings.
3. For MySQL 9.6 or later with multiple cascading paths to an edge, call
   `modelBuilder.UseMySqlGraphCascadeGuards()`, apply the EF migration and
   check trigger visibility. Alternatively, keep the original layout and
   start the server with `innodb_native_foreign_keys=ON`
   ([D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md#mysql-foreign-key-handling)).
4. Otherwise choose a supported combination, for example another provider or
   fewer optional layers in the same call.

## A prerequisite is missing

**Symptom.** An operation fails before it reads or writes with the code
[`ExecutionPrerequisiteMissing`](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/api/Doka.Graph.GraphErrorCode.html#Doka_Graph_GraphErrorCode_ExecutionPrerequisiteMissing).

**Cause.** A required Host transaction, isolation level, session, schema or
initialized proof is missing: each provider accepts specific isolation
levels, MySQL and MariaDB write under `RepeatableRead`, PostgreSQL, SQLite and
SQL Server under `Serializable`; or private proof storage was created by the
migrations but never initialized over existing data.

**Fix.**

1. Begin the Host transaction with the level that the
   [provider setup](guides/provider-setup.md#read-and-write-isolation) lists for
   the provider and the operation.
2. Apply the migrations of the application, so the declared indexes and
   private storage exist ([migrations](guides/migrations.md#schema-ownership)).
3. Initialize configured private proofs and rebuild derived storage through
   `Maintenance()` before the first graph write over existing data.
4. Repeat the operation.

## A graph value outlives its context or callback

**Symptom.** A call on a `GraphAccess`, `GraphScope`, query or borrowed
`GraphEffectSet` fails with a `GraphException` with the code
[`LifetimeExpired`](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/api/Doka.Graph.GraphErrorCode.html#Doka_Graph_GraphErrorCode_LifetimeExpired).

**Cause.** The value was used after the lifetime it is bound to ended: the
Host context was disposed or returned to its pool, or an effect set handed to
a callback was kept and read after the callback returned.

**Fix.**

1. Obtain graph access again from the current context with
   `context.Graph<TAccess>()` inside the unit of work that uses it.
2. Read a borrowed effect set completely inside its callback, or copy the
   results there with `ToListAsync`.

## A query stops at its budget

**Symptom.** An exact query fails with a `GraphBudgetExceededException` with
the code [`BudgetExceeded`](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/api/Doka.Graph.GraphErrorCode.html#Doka_Graph_GraphErrorCode_BudgetExceeded).

**Cause.** An effective limit for elapsed time, work or live state stopped the
search before completion. `EffectiveLimits` of the exception shows the limits
after the call options, Host defaults and Host caps were combined.

**Fix.**

1. Narrow the query, for example with traversal conditions or fewer anchors.
2. Or raise the limit of the call within the Host caps, or request an
   exploratory result, which reports what it found and whether it completed.

## A read fails on a read-only database

**Symptom.** A query fails with the native error of the database on a read-only
database, transaction or replica, or with SQLite `query_only`.

**Cause.** The route of the query creates a temporary workspace, which needs
writes and temporary-object privileges even when the result is read-only.

**Fix.**

1. Run the query on a connection that may create temporary objects; the
   [permission contract](guides/provider-setup.md#temporary-workspaces-and-permissions)
   names them per provider.
2. Or configure installed worktables in the migrations and grant their
   operations to the login.

## A populated SQLite upgrade fails with a foreign-key mismatch

**Symptom.** Applying an EF Core SQLite migration to a database with data fails
with a foreign-key mismatch, or retiring the cyclic private adjacency tables
fails at `DropForeignKeyOperation`.

**Cause.** The EF Core SQLite generator can copy a child table before its
parent key exists, and it cannot drop the foreign keys of the cyclic private
tables.

**Fix.**

1. For the upgrade, stage the Host keys first as the
   [migration guide](guides/migrations.md#current-provider-limits) describes.
2. For the retirement, use the optional SafeMigrations composition.

## A native conflict ends the transaction

**Symptom.** A write fails with a deadlock or serialization error of the
database.

**Cause.** Another writer changed protected rows at the same time; Graph does
not retry, because the Host owns the transaction and its tracked state.

**Fix.**

1. Read `GraphFailures.Inspect` for the state of the Host transaction, and roll
   it back unless it is already rolled back.
2. Restore or replace the tracked state and repeat the complete attempt, as the
   [retry contract](guides/provider-setup.md#retry-ownership) describes.

## SQL Server tests do not start

**Symptom.** SQL Server tests or samples fail to start their container on an
arm64 machine.

**Cause.** The SQL Server images have no arm64 variant; native SQL Server runs
need an x64 container host.

**Fix.**

1. Run the SQL Server targets on an x64 container host, or leave
   `DOKA_GRAPH_PROVIDER_TARGET` on the primary targets.
