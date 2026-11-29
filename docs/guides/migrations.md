# Schema migrations and optional SafeMigrations

The host owns schema evolution through ordinary EF Core migrations. Graph
contributes its requirements to the EF model; it does not apply host migrations,
commit the host transaction, or become a database provider. Use the provider's
normal EF design-time services when scaffolding migrations.

## Schema ownership

Graph derives the required access paths, keys and constraints from the mapped
roles. Existing suitable host indexes are reused. Graph-owned metadata records
which unchanged requirements it can retire; an application-owned index does not
become disposable merely because Graph can use it.

Optional private proofs, adjacency storage and installed workspaces participate
in the same host migration. Their absence from a default graph keeps those
tables out of its schema. The generated snapshot must preserve the actual model
and Graph manifest without treating the historical snapshot as a new mapping
declaration.

Review the generated migration before applying it to an existing database.
Schema creation does not backfill private version/incarnation proofs or publish
a usable adjacency generation. Coordinate the separately requested proof
initialization and maintenance/rebuild operations with the host lifecycle before
using those optional features over existing data. Removing a mapping also
requires reviewing the fate of its private data; a reversible schema migration
does not restore data that an application has deliberately discarded.

`EnsureCreated` is suitable for disposable databases. It is not a substitute for
a migration chain and its history in a database that the host evolves.

## Populated SQLite upgrades with the ordinary EF generator

The qualified ordinary EF Core SQLite 10.0.15 path prepares newly required
complete principal keys in a separate host migration before adding Graph
relationships. This requirement belongs to that generator; the qualified
SafeMigrations path below supports the direct populated upgrade. A single migration
can otherwise copy a dependent replacement table while its original principal
still lacks the new key. Reviewing the final model alone does not detect this
execution-order problem.

For a mapping using the complete `(GraphId, Id)` node and edge addresses:

1. Keep the existing host model and add only the corresponding host-owned
   alternate keys. Give them stable host names and scaffold that preparation.
2. Apply the preparation migration before applying a migration that references
   those keys. Verify existing rows and application-owned indexes are preserved.
3. Add the Graph mapping, retain the host key declarations, and scaffold and
   apply the Graph migration. Graph reuses the suitable host keys.
4. Explicitly initialize the selected private proofs and rebuild adjacency
   before relying on them over existing data.

For example, the host preparation for that particular identity shape declares:

```csharp
modelBuilder.Entity<Node>()
    .HasAlternateKey(node => new { node.GraphId, node.Id })
    .HasName("HostNodeGraphIdentity");

modelBuilder.Entity<Edge>()
    .HasAlternateKey(edge => new { edge.GraphId, edge.Id })
    .HasName("HostEdgeGraphIdentity");
```

Use the actual ordered principal coordinates of the application mapping; this
example is not a universal key declaration for every graph. These keys belong
to the host. Removing a Graph mapping does not transfer ownership of them to
Graph or authorize their removal. A later host migration may remove them only
after all dependent relationships have been removed safely.

The ordinary migration suite executes the complete staged upgrade on SQLite
file and memory databases. It checks existing rows, catalogs, migration history,
unchanged rescaffolding, public rebuild/reachability, and physical rejection of
cross-graph endpoints. It separately reproduces the original one-step failure.
**Ordinary EF and optional SafeMigrations have different retirement contracts:**
EF Core SQLite 10.0.15 rejects the optional adjacency schema's cyclic-table
retirement. The matching SafeMigrations 10.7.3 adapter has passed the positive
cyclic Down/retirement qualification. The suites separately check successful
supported lifecycles and the ordinary generator's exact rejection; an expected
rejection is not successful retirement evidence.

## Optional SafeMigrations composition

SafeMigrations is optional. Register its matching provider adapter through the
adapter's public entry point alongside Graph. Graph's shipping packages do not
reference SafeMigrations. The qualification project references the published
adapters only for tests and discovers their actual package-generated design-time
registrations. Neither integration is replaced by a test imitation.

On SQLite, the published 10.7.3 adapter has passed the direct populated upgrade
from the baseline without a separate parent-key preparation migration, followed
by Graph rebuild, Down and reapplication. All four file/memory and registration-
order combinations pass. This executes the existing public integration in
[GraphSafeMigrationLifecycleTests](../../tests/Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests/Integration/GraphSafeMigrationLifecycleTests.cs).
The separate private-cycle retirement tests also preserve host rows, complete
keys, catalogs and migration history. Use this qualified migration engine for
these lifecycle operations; Graph does not copy its SQL generator or weaken
database constraints. This does not repair the ordinary EF generator.

The qualification covers both runtime registration orders. Provider-specific
script support remains the provider's contract; SQLite's explicit rejection of
unsupported migration scripts is a negative success condition, not an invitation
to silently generate a different script or omit the check.

## Qualification boundaries

### Current provider limits

The complete-chain tests expose boundaries that an initial-schema test cannot.
Both ordinary-provider limitations below were reproduced with EF Core SQLite
10.0.15, including standalone two-entity models without any Graph assembly.
They remain external provider observations, distinct from the successful
SafeMigrations execution path:

- EF Core SQLite 10.0.15 can copy a replacement child table before publishing
  the replacement parent's newly added alternate key. The generated final
  Graph model and scoped key are valid, but a populated one-step upgrade can
  fail with a foreign-key mismatch. The provider's
  [rebuild implementation](https://github.com/dotnet/efcore/blob/v10.0.15/src/EFCore.Sqlite.Core/Migrations/SqliteMigrationsSqlGenerator.cs)
  emits the copy before its foreign-key mode change and parent rename. Do not
  remove graph-scope coordinates or disable integrity checks to hide this.
  The separate host preparation above is qualified for the populated upgrade.
- Ordinary EF Core SQLite 10.0.15 also rejects `DropForeignKeyOperation` when
  retiring the cyclic private adjacency tables that are absent from the target
  model. This blocks generated Down and forward retirement even after a
  successful staged upgrade and populated rebuild. Preparing host keys does
  not resolve this independent private-schema retirement boundary.

The ordinary SQLite generator boundary is tested as its precise unsupported
operation, including unchanged data, private rows, catalog and history. Other
exceptions do not satisfy that control. Ordinary migrations without the optional
adjacency cycle retain their own positive lifecycle checks.

### SafeMigrations 10.7.1

The retained optional qualification used SafeMigrations 10.7.1 with Doka 10.6.5.
That version's MySQL adapter preserves explicit InnoDB metadata, and its SQLite adapter
handles foreign keys on tables proved to retire in the same atomic structural
batch, including populated private cycles. No scoped FK, engine requirement or
host ownership is weakened in Graph to obtain that behavior.

The positive optional tests require successful Down, reapplication and forward
retirement over populated Graph adjacency, preservation of host data and keys,
catalog/history correspondence and both registration orders. The stronger
optional migration executor stays owned by SafeMigrations rather than being
copied into Graph or becoming a shipping dependency. The historical 10.7.0
failures remain in the [coverage ledger](../evidence/coverage.md); they do not describe the
recorded 10.7.1 results. Check that ledger for the exact executed combinations.

The complete primary-target run exposed a separate 10.7.1 MySQL limitation:
MySQL 8.4 and 9.7 flatten associative `AND` chains inside nested `CHECK`
expressions. The table is created correctly, but the adapter's expected native
display candidates omit that equivalent form and reject the postcondition.
Both registration orders and twelve positive integration cases reproduce it.
MariaDB 12.3, PostgreSQL 18 and both SQLite forms pass the optional default
suite. The MySQL cases retain their success assertions; no Graph constraint or
SafeMigrations guard is disabled to hide the comparison defect. This is not a
claim that 10.7.1 introduced the defect; that version-to-version comparison was
not executed. Partial MySQL DDL may already exist after the rejection.

### SafeMigrations 10.7.3 selection

The selected optional dependency baseline is SafeMigrations 10.7.3 with Doka
10.7.0, EF 10.0.15 and MySqlConnector 3.0.0. The same positive lifecycle, replay,
drift, engine, scope and registration-order assertions remain required. Updating
the package does not establish that the earlier CHECK-display boundary is
repaired: that conclusion requires the actual MySQL 8.4 and 9.7 executions.
Do not weaken a CHECK expression, suppress a package-range warning or accept
an arbitrary exception to make the updated baseline pass.

The new adapters remain test-only dependencies. A native result qualifies only
its selected engine, generated schema and operation scope; old successful
MariaDB/PostgreSQL/SQLite runs do not qualify changed adapter binaries. The
[coverage ledger](../evidence/coverage.md) owns the newly completed results separately
from the retained 10.7.1 history above.

### Complete-chain checks

The [ordinary migration suite](../../tests/Doka.EntityFrameworkCore.Graph.Migrations.Tests)
uses actual provider scaffolding, compiles the complete generated migrations,
metadata and latest snapshot with the fixed .NET 10 SDK compiler, and executes
them through `IMigrator`. It checks:

- Initial creation of the mapped host and optional Graph schema.
- Populated upgrades preserving application rows and application-owned indexes.
- Downgrade and reapplication with actual catalog and migration-history checks.
- Unchanged rescaffolding with empty `Up` and `Down` operations and no pending
  model changes.
- Forward retirement of a graph mapping while retaining application-owned schema.

The [optional integration suite](../../tests/Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests)
uses the same migration harness. It additionally checks real adapter discovery,
registration order, safe-operation replay independently of the history shortcut,
catalog drift rejection, and native script generation or explicit rejection.
Drift checks compare data, catalog and history before and after rejection.

The earlier [initial-operation test](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderIndexMigrationTests.cs)
remains useful for ordered native indexes and constraints. Generating operations
from an empty model and executing their SQL alone does not establish migration
history, snapshot-to-next-scaffold, or downgrade compatibility.

See [test execution](../../tests/README.md#migration-qualification) for target selection and
reproducible commands. A test's existence is not evidence that every provider
version has run successfully. Recorded execution and remaining platform limits
belong in the [coverage ledger](../evidence/coverage.md).
