# Troubleshooting

The sections cover failures whose cause lies in the configuration, the
environment or the operation. The [error guide](guides/errors.md) lists every
error code and explains how to read the state a failed write leaves behind; to
follow a single call through traces and metrics, use the
[diagnostics guide](guides/diagnostics.md).

## A transaction is rejected

**Symptom.** A graph operation fails before it reads or writes, because the
current transaction has an isolation level the provider does not accept.

**Cause.** Each provider accepts specific isolation levels: MySQL and MariaDB
write under `RepeatableRead`, PostgreSQL, SQLite and SQL Server under
`Serializable`; reads accept the levels the provider setup lists.

**Fix.**

1. Begin the Host transaction with the level that the
   [provider setup](guides/provider-setup.md#read-and-write-isolation) lists for
   the provider and the operation.
2. Repeat the operation in that transaction.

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

## A prerequisite is missing

**Symptom.** An operation fails with `ExecutionPrerequisiteMissing`.

**Cause.** A required Host, session, schema or initialized proof does not exist,
for example private proof storage that the migrations created but that was
never initialized over existing data.

**Fix.**

1. Apply the migrations of the application, so the declared indexes and
   private storage exist ([migrations](guides/migrations.md#schema-ownership)).
2. Initialize configured private proofs and rebuild derived storage through
   `Maintenance()` before the first graph write over existing data.

## The SQLite library is too old

**Symptom.** Graph rejects a SQLite connection with a message that the loaded
SQLite library must be version 3.46.1 or later.

**Cause.** The native SQLite library that the process loads is older than the
version Graph requires.

**Fix.**

1. Load a SQLite library of version 3.46.1 or later, for example the one that
   `Microsoft.EntityFrameworkCore.Sqlite` brings.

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

## A query stops at its budget

**Symptom.** An exact query fails with `BudgetExceeded`.

**Cause.** An effective limit for elapsed time, work or live state stopped the
search before completion. `EffectiveLimits` of the exception shows the limits
after the call options, Host defaults and Host caps were combined.

**Fix.**

1. Narrow the query, for example with traversal conditions or fewer anchors.
2. Or raise the limit of the call within the Host caps, or request an
   exploratory result, which reports what it found and whether it completed.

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
