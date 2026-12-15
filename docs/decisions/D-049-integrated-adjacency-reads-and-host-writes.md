---
id: D-049
status: implemented
date: 2026-12-13
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "One maintained adjacency candidate consumed by native reads, local writes and explicit Host saves"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-049 -- Compose adjacency reads and atomic Host writes

## Context and Problem Statement

The maintained adjacency is a preferred candidate under the full-footprint comparison contract,
not an already measured default winner. Maintaining arcs without using them in reads incurs write
and storage costs without a read consumer. An adjacency-only model must also select relevant Host
saves; proof-role selection alone misses those changes. Direct access to authoritative Host edges
remains the reference layout. Both layouts must retain the same graph semantics and Host ownership.

## Decision Drivers

- One source for EF participation, native equality, edge orientation and original provenance.
- No adjacency IO, allocation or schema requirement for an unconfigured ordinary graph.
- No write-on-read, Host entity materialization or per-edge lookup round trips.
- Atomic original, owner, arc, compact-map and optional proof updates under the existing Host transaction.
- Complete accounting for read, write, lock, index, storage, initialization and rebuild costs.

## Considered Options

- Read authoritative originals directly and maintain no adjacency
- Share the existing read and writer foundations with an explicitly mapped maintained adjacency
- Rebuild the complete adjacency after every Host save

## Decision Outcome

Chosen option: "Share the existing read and writer foundations with an explicitly mapped maintained
adjacency", because this implements both sides of the accepted candidate without a second semantic
engine. A definition without adjacency keeps the direct reference path. This record proposes the
technical composition; it does not promote adjacency to a universally faster default.

Edge-reading operations lazily qualify one active generation in their existing coherent Host view.
One scoped header/generation join verifies activation, proof, generation, coverage, shape format,
digest and the full bounded document. Node-only operations do not acquire this additional read owner.
Missing or incompatible coverage rejects instead of returning an exact empty result.

The existing original candidate query gains a correlated adjacency `EXISTS` through the relevant
endpoint and full original witness. The same predicate is consumed by the path cursor and database
workset. Original incident checks, EF/source filters, bounded admission, payloads and provenance stay
with their existing owners. Compact references use actual full native identities and reuse suitable
narrow Host locators. Native recursive SQL that reads only originals does not qualify as an adjacency
read; configured adjacency uses the existing qualified database-workset route.

The model-wide save index also selects actual adjacency footprints. The explicit Host-save adapter
freezes the real EF write set and captures actual generated outputs. It captures and removes old
participating original contributions before EF DML, verifies persisted effects, then inserts actual
postimages into every retained compatible generation before advancing optional proofs. It shares
the local writer's row construction and native protections. No proof guard is fabricated for a pure
adjacency save. Unrelated, unselected EF saves retain their existing path.

Ordinary local changes use point and incident-range impact. Declared dependencies without a finer
impact key require reconciliation of their declared affected source domain; this is not a complete
rebuild for every save. Withdrawing a node while participating incident originals remain rejects
and rolls back. Structural instance changes require the stronger scope protections. Revision-only
changes do not become structural domain rescans.

Normal combined writers acquire proof domains, adjacency headers and original rows in that order.
Normal header locks are shared; maintenance has stronger boundaries. Intrinsic missing-owner
classification still requires its genuine earlier source observation, so this ordering is not a
claim that native deadlocks are impossible. Qualified native whole-Host aborts retain their actual
disposition and original exception. Other failures preserve existing savepoint/Host-abort rules.

New instance ownership and initialized adjacency are separate states. An explicit coordinated save
may persist a genuinely Added instance without minting coverage. It verifies actual insert/output
facts and the missing final-key scope under native protection. The caller explicitly rebuilds the
empty instance before writing its initial children. Existing or corrupt headers never become an
excuse to recreate coverage. This is not the private-proof initialization API or a replacement for
the separately planned public lifecycle mutation families.

### Consequences

- Good, because real reads consume the same derived relation maintained by local and Host writers.
- Good, because existing admission, identity, output, budget and rollback owners remain authoritative.
- Good, because ordinary reads acquire no writer protections and do not initialize derived state.
- Bad, because generation qualification adds fixed query cost and adjacency adds write/storage cost.
- Bad, because dependency-domain changes and lifecycle boundaries can require broader protection.
- Bad, because a newly created instance needs explicit rebuild before adjacency edge operations.
- Bad, because route eligibility and native transaction requirements still need per-provider qualification.

### Confirmation

Run the complete Release solution build and the native adjacency read, Host-save, maintenance,
pair-guard and compact-reference regressions. Include direct/reference controls, native aliases,
forward/reverse paths, simple/named edges, compact layouts, full-document rejection, generated
outputs, endpoint changes, node/dependency participation, retained generations, rollback, budget
cleanup and native concurrent aborts. Preserve independent fixture coverage oracles.

Run [the matched comparison](../performance/adjacency-layouts.md) through public
reads, local writes, explicit Host saves and rebuild. Record actual commands,
native counters, tables, indexes, explain plans and observed lock waits; measure
runtime/allocations with BDN. No timing/allocation thresholds gate correctness.
Executed counts and failures are the TRX results of the CI and release runs.

## Pros and Cons of the Options

### Read authoritative originals directly and maintain no adjacency

- Good, because no additional tables, generation qualification or derived write amplification is needed.
- Good, because it remains the smaller direct reference and can be preferable for a given workload.
- Bad, because its existing protected mutation path can lock a broad original/source range.

### Share the existing read and writer foundations with an explicitly mapped maintained adjacency

- Good, because indexed endpoint access and logical guards have real consumers.
- Good, because the Host keeps save, transaction, tracking and commit ownership.
- Bad, because the complete candidate must justify its fixed and variable footprint for each workload.

### Rebuild the complete adjacency after every Host save

- Good, because rebuilding can establish a complete relation at an explicit maintenance boundary.
- Bad, because whole-domain scans, rewrite costs and stronger locks burden ordinary local changes.
- Bad, because it conflates explicit maintenance activation with normal write reconciliation.

## More Information

This composition implements the existing candidates and boundaries from
[D-035](D-035-native-writer-read-basis-qualification.md),
[D-040](D-040-positive-native-compact-identities.md),
[D-042](D-042-explicit-host-save-coordination.md),
[D-044](D-044-native-protection-before-savepoint.md) and
[D-047](D-047-current-source-and-host-read-views.md).
It does not introduce a cache of database coverage across operations or a second traversal engine.

### Endpoint witness delete actions

Original witnesses normally cascade from their authoritative original. The MySQL guarded layout
below uses restrictive witnesses and explicit cleanup instead. Endpoint witnesses
cascade from their node on MariaDB, MySQL, PostgreSQL and SQLite. On the arc table both endpoint
witnesses reference the same node table, which SQL Server rejects as multiple cascade paths, so on
SQL Server the arc endpoint witnesses use NO ACTION. SQL Server applies all cascades of a delete
before it checks NO ACTION, so a Host cascade from a node through its edges still removes their arcs.
The compact node map keeps one cascading witness per node table on every provider. A uniform NO ACTION
or RESTRICT was rejected: a raw Host delete of a node whose edges cascade from it then fails on
MariaDB and PostgreSQL. The node deletion regressions keep this visible on every engine.

### MySQL foreign key handling

MySQL 9.6 moved foreign key checks and cascades from InnoDB to the SQL layer, and that is the
default. Measured on MySQL 9.7.4: when a parent row is deleted, a child table has two
`ON DELETE CASCADE` keys to that parent, and a grandchild table cascades from the child, only one of
the two child rows is removed. The other stays and references the deleted parent. This happens even
when the grandchild table is empty. Host edges with cascading source and target keys are such a
child, and adjacency owners are such a grandchild. The same statements remove both rows on
MySQL 8.4 and on MySQL 9.7.4 started with `innodb_native_foreign_keys=ON`.

With SQL-layer foreign keys, Graph checks the physical relationships before adjacency use.
One cascading path from a given parent to an original does not require the guarded layout.
Two or more paths from the same parent require the following explicit model configuration and an
EF migration, or a server using InnoDB foreign key handling. MySQL 9.7.4 logs that the latter
option is deprecated.

```csharp
modelBuilder.UseMySqlGraphCascadeGuards();
```

The setting covers all adjacency mappings on the model. The adapter replaces the cascading
original witness with a restrictive foreign key. A MySQL `BEFORE DELETE` trigger removes
matching witnesses when an edge is deleted. MySQL cascades skip edge triggers, so each cascading
parent relationship also gets a trigger that joins witnesses to originals using the complete
physical key and removes the matching rows while the parent still exists. Arcs still cascade
from their owners. No host relationship changes. A failed delete rolls back its trigger effects.
A higher-level cascade that skips both triggers can be blocked by the restrictive witness.

The guard uses unqualified identifiers containing only ASCII letters, digits and underscores.
Apply the migration with trigger privileges and keep the triggers visible to the runtime account.
Allow for additional indexed deletes and locks on every affected host delete, including raw SQL.
The guard migration emits ordinary provider SQL. Use standard EF migrations for this layout.
Graph verifies each trigger body, the ordered column pairs and the physical delete actions of
both the restrictive witness and its parent cascades at runtime. Missing triggers, legacy cascades
and additional cascading children of a protected original cause rejection. Keep all relationships
visible, including any external dependents. Graph cannot repair unrelated cascading host tables.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- Representative matched workloads show fixed qualification or derived write costs outweigh benefits.
- Native plans fail to use the declared endpoint/owner indexes on a qualified shape.
- A newly supported source/dependency cannot expose a bounded and genuine impact scope.
- A provider needs different generation, rollback or isolation behavior to preserve the same contract.
- MySQL fixes the SQL-layer cascade defect, or removes `innodb_native_foreign_keys`.

### Decision History

- 2026-11-01: Decision recorded with status proposed.
- 2026-11-01: Recording context: Technical composition recorded as proposed under the authorized comparison candidate.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
- 2026-11-29: The decision-maker accepted the decision.
- 2026-11-29: Status changed from proposed to accepted.
- 2026-11-29: Confirmed by the Release runs of this date with SDK 10.0.404 and
  runtime 10.0.15 on the committed code: all ten test projects in default
  selection with no failures; the explicit Load, Comparison, Study and
  ContainerStartup lanes (117 native and 350 portable cases) with no failures;
  the native suite in six engine processes on MariaDB 10.11, 11.4, 11.8 and 12.3
  and MySQL 8.4 and 9.7 with no failures; all six portable targets with no
  failures; a JetBrains inspection run with no findings; and a package audit
  with no known vulnerable packages. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.
- 2026-11-29: Updated the link to the benchmark guide, which moved to
  `benchmarks/README.md`; the decision is unchanged.
- 2026-11-30: Recorded the provider-specific endpoint witness delete actions after SQL Server
  rejected the cascading arc endpoint witnesses as multiple cascade paths; the composition is
  otherwise unchanged.
- 2026-12-01: Recorded the MySQL 9.6 foreign key requirement after the node deletion regression
  left an orphaned Host edge on MySQL 9.7.4 with SQL-layer foreign key handling; the composition is
  otherwise unchanged.
- 2026-12-13: Qualified single-path SQL-layer deletes and added guarded original witnesses
  for MySQL multi-path deletes. Preserve rejection for an unsafe physical layout.

### Implementation References

- [MySQL adjacency guard migration](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphCascadeGuards.cs).
- [MySQL physical qualification](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphRuntimeFacts.Cascades.cs).
- [MySQL default-server regressions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyNodeDeletionTests.SqlLayer.cs).

- [Read qualification and adjacency predicate](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyRead.cs).
- [Model-wide save selection](../../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostProofModelIndex.cs).
- [Native Host transition](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyHostSave.cs).
- [Shared adjacency writes](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyStore.cs).
- [Native Host save coordinator](../../src/Doka.EntityFrameworkCore.Graph.MySql/Proofs/MySqlGraphHostSaveCoordinator.cs).
- [Public workload comparison](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.cs).
- [Native read regressions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyIntegrationTests.cs).
- [Host-save regressions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Proofs/GraphAdjacencyHostSaveTests.cs).
- [Endpoint witness delete actions](../../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencyEndpointDeletion.cs).
- [MySQL foreign key handling](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphRuntimeFacts.cs).
- [Native node deletion regressions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyNodeDeletionTests.cs).
- [Provider node deletion regressions](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Adjacency/ProviderAdjacencyNodeDeletionTests.cs).

### Sources

- [Primary and foreign key constraints, cascading referential integrity](https://learn.microsoft.com/sql/relational-databases/tables/primary-and-foreign-key-constraints) (primary source; retrieved 2026-12-01)
- [MySQL 9.6.0 release notes, foreign keys in the SQL layer](https://dev.mysql.com/doc/relnotes/mysql/9.6/en/news-9-6-0.html) (primary source; retrieved 2026-12-01)
- [MySQL 9.7 FOREIGN KEY constraints, innodb_native_foreign_keys](https://dev.mysql.com/doc/refman/9.7/en/create-table-foreign-keys.html) (primary source; retrieved 2026-12-01)
