---
id: D-063
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Qualified native bulk input, generated-original readback and old-view delta comparisons"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-063 -- Compare complete native mutation representations

## Context and Problem Statement

V12-V14 require executable reference/candidate paths under the same complete
mutation contract. Their storage representations may differ; source disposal,
native identity, original claims, Host ownership and rollback remain shared
rules. A faster output transport cannot infer input order or consecutive
generated identities. An old-view optimization cannot reevaluate the initial
source selection against attributes changed by a Host callback.

Existing input owners already buffer at most 128 finite rows and spill larger
or projected inputs to native storage. This is productive direct capture,
not merely an allocation-free description of unconditional staging.

## Decision Drivers

- Preserve real reference paths and complete finite-source failure semantics.
- Keep native comparison/converter domains and every generated key component.
- Share creation/admission rules between native representations.
- Bound application-owned capture/readback state and account for copies.
- Reconstruct exact R0 without a permanent history or a new semantic engine.
- Keep unqualified derived/proof combinations on their existing exact path.
- Report native work, memory ownership and maintenance costs without gates.

## Considered Options

- Qualified bounded native representations with exact reference fallback
- Require native staging, rowwise readback and initial pairs for every case
- Assume generated output order and reevaluate old predicates after mutation

## Decision Outcome

Chosen option: "Qualified bounded native representations with exact reference fallback",
because the comparison can change storage and IO while keeping one owner for
creation, identity, claims, reachability and the complete failure boundary.
The implementation choices below are the accepted qualified reference/candidate
selection policy; a later default change requires its own evidence and decision.
The bounded native combinations have executed qualification described below;
this record does not declare a new universal production winner.

### Consequences

- Good, because fully successful small capture avoids a native input table for
  ordinary execution. Requested correlated output preserves its native stage
  and comparison domain.
- Good, because complete generated originals can be read together with explicit
  ordinal/locator attribution while native insertion receipts remain exact.
- Good, because old admitted origins and oriented one-hop facts can reconstruct
  R0 without retaining its potentially much larger transitive pair relation
  across the Host callback.
- Bad, because input snapshots, locator receipts, fact copies, worksets and
  overlapping readback buffers remain real accounted state.
- Bad, because bundled readback currently qualifies only local independent
  multiedges without adjacency, selected Host/private proofs, version
  preconditions or direct-group publication dependencies.
- Bad, because old-fact reconstruction can cost more than selected R0 capture
  when the requested source population or resulting closure is small.
- Bad, because reconstruction currently requires the full unfiltered admitted
  source population; filtered origins retain the exact initial-pair reference.

### Confirmation

Run the actual native `ProviderMutationComparisonTests`,
`ProviderGeneratedBatchComparisonTests` and MySQL
`GraphMutationComparisonTests` against current .NET 10 binaries. Their checks
include plain/typed input, sync/async/projected sources, actual input-table
presence, repeated payload/correlation values, compound generated identities,
17 rows crossing a 16-row readback boundary, nonunit AUTO_INCREMENT settings,
late failure, source disposal failure, alternative paths, parallel originals,
node detachment and changed Host-subquery source selection.

Executed .NET 10 mutation qualification passes 26 mutation-comparison and six
correlation-domain cases on each of four MariaDB and two MySQL native targets.
The complete primary portable run passes 1710 tests with zero failures or
non-executed cases across SQLite file/memory and PostgreSQL 15-18. It includes
168 mutation-comparison, 48 generated-batch, 12 native correlation-domain cases,
one SQL Server offline correlation capability case and 18 shared prepared-Host-save
cases. They retain exact typed references and net deltas, original failure
identity, complete scope rollback and Host transaction ownership. Earlier
portable capability/discovery failures are historical. The complete MariaDB
12.3 native run retains its [two known transport failures](../../tests/README.md#known-external-transport-failures).

The separate public-API consumer assembly passes 630 cases across all six
MySQL/MariaDB targets, including maintenance/recovery and graph-kind contracts
without friend access. Genuine NestedSet coexistence passes 24 cases across the
same targets. SQL Server native execution was unavailable; its precision-38
exact decimal-correlation boundary remains unchanged.

Whole-operation native observations support bounded ordinary direct capture
and qualified bundled readback. The small V14 workload instead costs more
commands with reconstruction, so initial-pair capture remains the reference
and default. [Comparison interpretation](../performance/mutation-representations.md)
records actual work counts, ownership and measurement limits. Diagnostic
measurements have no timing/allocation/memory pass/fail thresholds. Additional
engine/provider combinations outside this primary matrix require their own evidence.

## Pros and Cons of the Options

### Qualified bounded native representations with exact reference fallback

- Good, because representation changes consume shared native identity and
  semantic rules instead of reimplementing them in separate public APIs.
- Good, because the complete rowwise/staged/R0 reference remains callable for
  comparison and for combinations outside the candidate proof.
- Bad, because capability qualification and ownership boundaries require
  meaningful native failure and integration tests.

### Require native staging, rowwise readback and initial pairs for every case

- Good, because their IO and lifetime are already explicit and independently
  useful reference procedures.
- Bad, because compulsory input DDL/write/readback and retained transitive pairs
  impose costs even when a qualified bounded representation can avoid them.

### Assume generated output order and reevaluate old predicates after mutation

- Good, because omitting correlation and old-selection capture saves state.
- Bad, because neither result order nor consecutive generated identifiers is a
  native identity proof, and changed Host data would corrupt the group beginning.

## More Information

V12 uses call-local immutable internal strategy selection. The direct path
completes and disposes its finite source before authoritative writes. Projection
capture preserves actual EF shaper ordinals and remains native-staged. A small
correlation relation retains its native scalar column and actual recorded
ordinals; parameter-only UNION rows change collation and numeric expression
domains and are not a qualified substitute. Correlation is not unique identity.
The correlation stage is published before authoritative inputs are read so
nonunit native generated ordinals cannot change attribution after application.

Exact decimal caller correlation uses private decimal(57,28) on MySQL/MariaDB,
preserving 29 integral and 28 fractional CLR digits independently of Host property
facets. PostgreSQL uses unconstrained numeric to retain each input's actual scale;
forcing 28 trailing decimal places changes the wire representation of integral
extremes. SQLite retains its exact TEXT transport. SQL Server cannot represent that entire
domain in one decimal column (maximum precision 38); requested decimal
correlation explicitly reports ExactNativeCorrelationDomainRequired before
writes. Ordinary execution, other correlations and Host decimal mappings retain
their existing support. SQL Server remains secondary under D-015.

V13 bundles complete original readback, not insertion transport. Each insertion
still obtains its actual native physical locator. A bounded native query matches
complete locators and projects their explicit input ordinals. Every receipt must
have exactly one returned original. Duplicate/missing attribution fails rather
than zipping input and output. Existing structure/claim checks run before
publication. Qualified reference fallback preserves broader proof/adjacency
contracts instead of promising unverified batching there.

V14 captures selected admitted origins before effects and separately captures
admitted oriented one-hop facts under the same initial structural/AsOf view.
After effects it reconstructs selected R0 through the existing native pair
worksets. This qualifies only the full unfiltered origin population with no
fixed anchors or additional per-request traversal/data predicates. Capturing
all one-hop facts for a filtered origin set could validate a disconnected
malformed branch that its reference never visits. Such requests use the exact
initial-pair reference, including Host-subquery origin predicates. This does
not restrict their supported semantics or callbacks. R1 still uses the actual
final sources. Both exact relations feed the
same net-difference builder. All fact copies and their creation/cleanup costs
belong in the comparison. This is a conservative complete old-fact projection;
it does not claim a changed-rows-only mutation log.

The bounded generated-input owner reserves its complete row array and native
scalar snapshots before capture. Direct-stage arrays are aliases whose scalar
owner remains the stage. Normalization and typed input wrappers are created
per row inside the awaited native unit. Partial capture never publishes a
prefix; all captured references and reservations are released on every exit.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- A native profile cannot establish exact batch locator/ordinal attribution.
- A requested generated producer changes additional logical key components.
- Bundling is extended to selected proofs, adjacency or direct-group callbacks.
- A new initial selector depends on mutable Host data or volatile SQL behavior.
- Whole-operation measurements favor a different eligible representation.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Native domain checks require output staging; PostgreSQL preserves actual numeric input scale.

- 2026-11-03: Bounded mutation qualification passes across six MySQL/MariaDB and six SQLite/PostgreSQL primary targets; proposal status and default selections are unchanged.
- 2026-11-03: Normalized Sources to the repository MADR profile, preserving
  the author-recorded retrieval dates, source commentary and proposed status.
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
- 2026-11-29: Updated the link to the benchmark guide, which moved to
  `benchmarks/README.md`; the decision is unchanged.

### Implementation References

- [Mutation comparison options](../../src/Doka.Graph/Execution/GraphAlgorithmOptions.Mutations.cs).
- [Common bounded input owner](../../src/Doka.EntityFrameworkCore.Graph/Storage/Relational/Mutations/GraphRelationalDbMutationInputStage.cs).
- [Common generated batch](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphRelationalMutationExecutor.GeneratedBatch.cs).
- [Native MySQL generated batch](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphEdgeWriter.GeneratedBatch.cs).
- [Old-fact reconstruction](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetProducer.Snapshot.cs).
- [Native comparison checks](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphMutationComparisonTests.cs).
- [Comparison interpretation](../performance/mutation-representations.md).

### Sources

- [MySQL 8.4: AUTO_INCREMENT increment and offset](https://dev.mysql.com/doc/refman/8.4/en/replication-options-source.html) (primary source; retrieved 2026-11-02)
- [MariaDB: AUTO_INCREMENT](https://mariadb.com/docs/server/reference/data-types/auto_increment) (primary source; retrieved 2026-11-02)
- [MariaDB: DECIMAL capacity and coercion](https://mariadb.com/docs/server/reference/data-types/numeric-data-types/decimal) (primary source; retrieved 2026-11-02)
- [MySQL 8.4: DECIMAL capacity](https://dev.mysql.com/doc/refman/8.4/en/precision-math-decimal-characteristics.html) (primary source; retrieved 2026-11-02)
- [PostgreSQL 18: numeric precision and scale](https://www.postgresql.org/docs/18/datatype-numeric.html) (primary source; retrieved 2026-11-02)
- [SQL Server: decimal maximum precision](https://learn.microsoft.com/en-us/sql/t-sql/data-types/decimal-and-numeric-transact-sql?view=sql-server-ver17) (primary source; retrieved 2026-11-02)
- [Npgsql 10.0.3: native decimal decoding](https://github.com/npgsql/npgsql/blob/v10.0.3/src/Npgsql/Internal/Converters/Primitive/PgNumeric.cs) (primary source; retrieved 2026-11-02)
