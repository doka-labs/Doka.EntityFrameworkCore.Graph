---
id: D-057
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Shared relational execution and provider-native ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-057 -- Share relational rules while retaining native database evidence

## Context and Problem Statement

The common EF layer already owns typed graph mapping, public requests, constraint and
index planning, query composition and binding. The EF-free package owns graph semantics,
exact search and budget accounting. The first native adapter additionally contained
query dispatch, result production, feature preparation and mutation failure ordering.
Duplicating that orchestration for each provider would give the same rules several
independent owners. Replacing concrete MySQL objects with generic ADO types would also
carry native transport, collation and transaction assumptions into other engines.

## Decision Drivers

- One authoritative implementation of each shared rule and locally bounded changes.
- Native SQL comparison and ordering, including converted and component keys.
- Bounded input, result and search storage with explicit resource ownership.
- Host-owned transaction, save, context and commit lifetimes.
- Preserve the qualified MySQL/MariaDB paths while adding primary relational providers.
- SQL Server's secondary status must not constrain primary-provider semantics.

## Considered Options

- Duplicate a complete adapter, including orchestration, for every database
- Generalize native transport and evidence by substituting ADO base classes
- Share rule orchestration and expose narrowly owned native database operations

## Decision Outcome

Chosen option: "Share rule orchestration and expose narrowly owned native database operations", because shared graph rules need one owner while native guarantees require actual provider evidence.

The common EF package owns query dispatch and cleanup, typed expression
construction, bounded result production, feature semantics, mutation orchestration,
assignment rules and failure ordering in their respective vertical slices. Core search
algorithms remain authoritative. Native providers supply actual session, equality-domain,
SQL, schema, lock, generation and transaction observations. A successful generic command
or EF wrapper is not evidence of a native transaction or protected source.

MySQL/MariaDB keeps its native transport and provenance owners. Common Host-save
impact classification and adjacency transition ordering must have one shared
semantic owner consumed by both the native and portable coordinators. Keeping
native transport is not permission to maintain a second independent adjacency
policy. Local births and affected-row/incident changes must not run a complete
population validation or hidden rebuild; genuinely nonlocal participation and
lifecycle changes retain their declared wider scope. Complete population audit
belongs to explicit maintenance and rebuild/activation boundaries.

GraphHostAdjacencyTransition owns Host before-capture/withdrawal ordering,
verified after-publication phases and participation-impact classification.
GraphRelationalHostSaveWork and MySqlGraphAdjacencyHostSave consume it.
GraphAdjacencyMaintenance separately owns compact-reference allocation and
correlation rules, original reference/owner/orientation publication and complete
contribution acceptance, withdrawal intent and count acceptance, generation
allocation and participation, dependency-ordered retirement, nullable scope
fences and online phase admission. Both native and
portable stores implement its physical operation contracts; they do not retain
independent copies of those semantic sequences.

Withdrawal intent distinguishes a protected before-Host original from prepared
after-Host cleanup and a retiring generation. Native before withdrawal requires
the captured row, exact coverage and deletion/readback checks. Portable after-Host
cleanup can encounter rows already removed by qualified FK cascades; it does not
reinterpret this as permission to accept missing protected-before coverage.
Complete generations, partial targets and inactive retiring generations have
separate participation rules. A retiring generation cannot receive publications.
Physical SQL, collation, protected-source evidence, generated-value attribution,
native locks, row readback and rollback/resource ownership remain backend
responsibilities. Shared
maintenance runs inside the acquired write boundary and does not acquire a
Host transaction or infer native authority from a generic command result.

The portable local path retains a point journal, while instance/nonlocal impacts
can require complete images. Requested exact delta evaluation retains its own
initial/final relation cost. Constrained value-type adapters avoid interface boxing
and per-original command-list materialization; asynchronous IO itself can still
allocate. Correctness and source consolidation do not establish a lower total
CPU or memory footprint without a matched diagnostic comparison.

Shared extraction must have a real existing consumer and pass retained regressions. New adapters consume the
same shared rules through actual native sources and stores. Generated identity outputs
must be attributed to the actual inserted row; a connection-local last identity alone
is not sufficient attribution.

Temporal and cost readers initialize only when explicitly selected. Structural execution
must not activate journey state, recurrence conversion or feature storage. Result and
bulk relations remain database relations; client-side predicate evaluation or loading an
entire graph is not an alternative implementation of an unsupported SQL combination.

Each source owns its Host entity projection, native source conditions and projection
precedence before result composition. Portable entity output uses an explicit native
join anchor and applies every remaining canonical key comparison in the same SQL
branch before producing results. The anchor alone never identifies or admits a node.
This avoids depending on correlated APPLY/LATERAL extraction on SQLite and MariaDB.
Original source identity, Host navigation/global filters and hidden canonical ordering
remain separate; a Host entity key is not a replacement graph key. MySQL retains one
outer temporary result root around its supported correlated projection branches.

MySQL cannot reopen the same native temporary table several times in one statement.
A materialized CTE around that temporary table does not remove this native restriction.
The adapter must keep a single physical occurrence in each affected statement. Temporal
endpoint admission projects one native mask before decoding the two flags; pair-result
worksets retain the actual direct-edge flag; entity output keeps one outer result root
around the Host projection branches. Observed-relation agreement must preserve native
physical multiplicity through bounded matching joins and the actual observation ordinal.
It must not introduce unrestricted population cross products, per-row source queries or
compulsory installed tables. Original live root receipts remain required. MariaDB and
installed worktables retain their qualified routes. Qualification must include composition,
pages, temporal admission, exact deltas and cleanup. The shared result carrier has an
additional int field for the direct-edge flag. Node, edge and temporal-admission roles
also carry its width with value zero; no extra role or copy table is introduced.
The native merge runs only during the first expansion. The total footprint comparison
must include native aggregates, this field's width and maintenance, and the removed
original-edge rereads;
correctness does not establish a speed gain.

Consumed lookup tuples are qualified against native complete-key limits. Temporary
MySQL/MariaDB indexes belong to the original CREATE statement; PostgreSQL and SQLite
use transactional index creation. Explicitly installed worksets declare their lookup
indexes in migrations and validate their actual native catalog before publishing roots.
A qualified longer B-tree may cover a shorter left-prefix purpose; the final declared
inventory remains strict and does not retain redundant indexes merely to name every
purpose. Wide or unknown domains retain full values and native equality on the unindexed
reference path. Prefix truncation, compulsory compact IDs and implicit-commit DDL are
not substitutes. Model declaration profiles and observed native page/encoding/key limits
remain distinct; metadata alone does not prove actual installed storage.

Optional nonunique forward, reverse and default-order accelerators use that same native
eligibility authority. An impossible optional index must not prevent an otherwise valid
mapping from being created. Mandatory canonical uniqueness and protected source indexes
retain their complete requirements. Omitting an accelerator does not qualify a native
ordering or grouping operation that cannot preserve the full identity.

The existing pair-search frontier retains its indexed batch layout for qualified keys.
When complete private frontier identities cannot be indexed, operation-local Sequence
keys retain the full node values. An unindexable graph scope also uses the existing
globally unique operation identifier as its physical owner key; complete graph values
and native scope predicates remain. The existing exclusive operation owner admits each
candidate through complete native equality against Next and Visited before insertion.
This fallback adds a membership statement per candidate and, for a new candidate, an
insert plus the existing native warning proof. It creates no extra graph/node identity
or table. Model and actual native catalog validation require the chosen complete layout.
Native TEXT grouping and ordering require separate qualification beyond storage/equality.

PostgreSQL, SQLite and SQL Server pair reachability bind the existing relational
reachability solver to the same operation-owned frontier roles. Temporary and explicitly
installed Visited, Current and Next tables have productive consumers; installed schema
is not a declaration without a read path. Native equality, scoped ownership, captured
Host changes and bounded input batches remain authoritative. Early self and missing
reference answers do not create unused frontier storage. The existing bounded edge
cursor remains the reference for operations that require individual edge data.

Private relation effects retain the normal Int32 command path. Wide relations use native
Int64 counts over the exact owned predicate before and after command completion, rather
than trusting a narrowed affected-row result. A pre-existing count mismatch prevents
dispatch. After a native reader has actually returned, zero-field completion and the
final count share a bounded independent cleanup lifetime; bookkeeping is published before
forward cancellation is propagated. A dispatch cancellation does not prove completion.
The extra counts belong only to the wide path, and every caller retains its original
rollback and zero-effect rules. Both relation sets and pair frontiers consume this one
command and parameter owner.

Captured property-backed endpoint parameters inherit comparison from the actual native
source column. The captured value remains the BEFORE value; connection-default collation
must not silently decide whether two source endpoints represent a self edge.

Qualified MySQL guards allow their verified index with USE INDEX. In the native pair
reproduction, FORCE INDEX skipped range costing and selected a full index scan, acquiring
unrelated record locks; allowing that same index selected the complete intended ranges.
MariaDB retains its qualified FORCE INDEX path. Native predicates, captured parameters,
complete draining and catalog checks remain authoritative. This policy adds no command,
input conversion, temporary relation or session setting. Index choice still belongs to
the native optimizer and does not promise a universal lock footprint for arbitrary data.

The bounded physical page has a separate native-cost qualification boundary. On the
four-row MySQL covering-key profile, the optimizer considers the exact two-row range
but chooses a cheaper complete index scan. That scan retains an unrelated parent
record until Host completion. Excluding the index from ordering does not remove
the covering-access choice. Disproved hint combinations are not retained in the
product. [D-048](D-048-current-native-upper-bounds-for-physical-pages.md) requires
re-evaluation of this profile; its narrower MariaDB lock observations do not prove
the same MySQL behavior. Native current data, complete predicates and Host ownership
remain separate from an unproven lock-footprint improvement.

Native input capture follows the actual EF scalar shaper's ordinal map. If multiple logical
fields share a native ordinal, that scalar is captured once before repeating its stored
value. Repeating the SQL expression is incorrect for volatile functions. One-to-one layouts
retain the direct database copy path; other layouts use operation-owned native capture with
the same cancellation, creation-acknowledgment and cleanup authority as input staging.
Compiler caches retain only immutable layout facts, never the current request or context.

PostgreSQL timezone-free timestamp storage uses a native transport-kind codec for selected
Graph instant fields. Existing Host conversion runs before native write transport and after
native read transport. The transport changes DateTime.Kind without changing ticks; Graph
continues to interpret external inputs once through its configured time policy. Unrelated
Host clock fields, timezone-bearing timestamp mappings and duration codecs remain separate.

Required internal TIMESTAMP scratch fields retain one fixed, unused timestamp default;
every actual source value is explicitly copied. Native catalog string decoding has one
lexical owner shared with CHECK qualification. The installed producer check recognizes
MySQL's DEFAULT_GENERATED marker only with the independently matched fixed literal and
an empty generation expression. Expressions, automatic updates and unrelated producer
markers remain rejected. This internal storage rule does not change Host business defaults.

### Consequences

- Good, because policy and graph-semantic fixes remain local to one shared owner,
  while actual native transports and proof observations stay in their provider slice.
- Good, because unselected time/cost/journey features do not require their readers,
  converters, caches or optional persistent schema in ordinary structural operation.
- Good, because full native equality, protected Host views and actual original-output
  attribution are explicit and inspectable instead of inferred from ADO type names.
- Bad, because moving an existing shared owner can affect several real providers;
  extraction must retain their native, failure and public-consumer regression evidence.
- Bad, because SQL syntax portability does not prove session, lock, identity, isolation
  or recovery parity; capability prerequisites and fallback boundaries need native tests.
- Bad, because correctness-preserving full-key scans, qualification queries, temporary
  DDL, wide-count checks and retained-state bookkeeping can add actual IO/storage costs.
  A narrower codebase or passing test does not demonstrate a performance improvement.

### Confirmation

Completion requires fresh actual-solution compilation, retained MySQL/MariaDB regressions,
public consumer contracts on PostgreSQL and SQLite, exact native version evidence and
negative session, equality, rollback and cleanup cases. SQL Server qualification additionally
requires a supported native x64 environment; emulation is not native qualification.
This decision does not itself assert that those acceptance runs have passed.

Reproduce the following checks with .NET 10 and the existing provider fixtures:

1. Build `Doka.EntityFrameworkCore.Graph.slnx` in Release. Expect zero warnings/errors and no extra framework
   or provider dependency entering the EF-free Core. Run the common/Core contracts;
   expect structural-only requests not to read temporal sources or activate converters.
2. Run the provider contract assembly separately for `sqlite`, `sqlite-memory` and each
   retained PostgreSQL target selected through `DOKA_GRAPH_PROVIDER_TARGET`. Expect
   identical public semantics with actual native equality, Host projections, generated
   output attribution and temporary/installed pair worksets. The timestamp fixture
   additionally checks that selected Graph UTC instants preserve ticks through Host
   conversion while unrelated Host clock fields retain their own contract.
3. Run the MySQL/MariaDB native and public-consumer fixtures for each retained input.
   Exercise converted broad keys, single-root projections, temporal endpoint masks,
   direct-edge flags, installed catalogs and missing/altered native prerequisites.
   Expect exact original identities, no temporary-table reopen errors, no fabricated
   source proof and no silent whole-graph client evaluation or installed-table fallback.
4. Inject source/cancellation/cleanup failures, native stale/no-op/unknown outcomes and
   wide affected-row boundaries. Expect the original failure identity plus observed
   rollback disposition, independent bounded cleanup, no leaked operation ownership,
   no implicit Host commit and no assumed completion after dispatch cancellation.
5. Inspect actual native plans and concurrent lock controls for the recorded MySQL
   pair/covering-page profiles. Preserve the reproduced unrelated-record lock limit;
   a USE/FORCE hint or MariaDB result is not a universal MySQL progress guarantee.
6. Compare complete operation footprints: setup/qualification, reads/writes, persistent
   and temporary objects/indexes, native work, cleanup and retained process state.
   Keep EF-only commands separate from direct ADO, protocol bytes separate from wire
   bytes/round trips, and BDN managed-allocation observations separate from Graph ownership.
   No time, CPU, allocation or RAM value becomes a machine-dependent gate.

The shared-provider extraction trigger has occurred: productive PostgreSQL/SQLite
adapters and their public consumers exist. The required native confirmation therefore
cannot be deferred as a future trigger. The current ledger records completed scoped
Core/common/native/public runs, [known external transport failures](../../tests/README.md#known-external-transport-failures) and pending current
provider/profile checks. Those actual results and their remaining boundaries are in
[coverage](../evidence/coverage.md#step-7-current-qualification); they do not accept this proposal.

## Pros and Cons of the Options

### Duplicate a complete adapter, including orchestration, for every database

- Good, because each adapter can use its native connection, transaction, comparison and
  SQL behavior directly without a cross-provider orchestration seam.
- Good, because a native implementation change can be isolated when behavior truly
  differs and another provider should not inherit it.
- Bad, because query admission, mutation ordering, budget and failure semantics gain
  independent copies that can drift as each adapter evolves.
- Bad, because every shared contract correction requires coordinated changes and
  regression review in several implementations rather than one authoritative slice.

### Generalize native transport and evidence by substituting ADO base classes

- Good, because standard command/reader operations and parameter plumbing can share
  reusable mechanics without duplicating every call site.
- Good, because native provider consumers can reuse a bounded transport owner where
  the actual operation has the same semantics and qualification.
- Bad, because a DbConnection/DbTransaction type alone proves neither physical session
  identity nor native isolation, canonical equality, lock protection or schema facts.
- Bad, because treating syntax or successful generic execution as native proof can
  silently carry MySQL collation, temporary-table and failure assumptions elsewhere.

### Share rule orchestration and expose narrowly owned native database operations

- Good, because common graph semantics, request composition, budget ownership and
  mutation failure ordering remain defined once and consumed by actual adapters.
- Good, because each native slice retains its real session, SQL, schema, equality,
  transaction and generation proof rather than erasing those differences.
- Bad, because a shared rule change has several native consumers and requires retained
  cross-provider integration evidence, including negative and cleanup cases.
- Bad, because the seam needs explicit prerequisites and qualified fallback routes;
  a native optimizer/storage limit can still add IO or exclude a specific combination.

## More Information

[D-015](D-015-secondary-sql-server-investment.md) bounds secondary SQL Server
investment. [D-048](D-048-current-native-upper-bounds-for-physical-pages.md)
retains the actual MySQL covering-page lock limit. The
[provider delivery contract](../support-and-qualification.md#platform-matrix) and
[current qualification ledger](../evidence/coverage.md#step-7-current-qualification)
retain operation/target requirements and actual completed evidence separately.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- A shared policy correction requires parallel semantic edits in native adapters;
  recheck the ownership boundary before introducing another independent rule copy.
- A retained native provider changes session/isolation, equality, temporary storage,
  generated-output, timestamp transport or index behavior used by a qualified route;
  rerun the relevant native/public negative and boundary controls before extending it.
- A measured full workload shows qualification, unindexed full-key admission, direct
  flag storage, wide-count checks or hint-selected locks dominate the intended gain;
  compare a bounded alternative while retaining exact semantics and native evidence.
- A SQL Server input requires a separate graph algorithm/state/maintenance subsystem;
  apply D-015's bounded decision without reducing primary-provider contracts.
- A supposedly structural-only operation activates temporal preparation or creates
  optional storage; identify the consumer and restore the established feature boundary.

### Shared allocation-sensitive representation owners

Both native MySQL/MariaDB and common relational set writers consume
[GraphUniformBatchColumn](../../src/Doka.EntityFrameworkCore.Graph/Storage/GraphUniformBatchColumn.cs)
for eligible immutable per-column/current-chunk parameter reuse; custom codecs
retain their per-cell path as specified in
[D-003](D-003-bounded-input-and-command-batches.md#current-typed-set-parameter-representation).
All four provider reference adapters consume
[GraphConnectionConfigurationCache](../../src/Doka.EntityFrameworkCore.Graph/Storage/GraphConnectionConfigurationCache.cs)
for nonsecret configuration projection, separately from fresh native authority
as specified in [D-039](D-039-qualified-graph-reference-comparison.md#shared-configured-route-projection).
There is one owner for each rule, while provider command and session mechanisms
retain their actual native responsibilities. The
[scalability comparison](../performance/scalability.md) records selected current
native work and process costs, including remaining large-result allocations;
it supplies no allocation threshold or complete-suite claim.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Recorded the shared relational/native ownership candidate and its
  provider-specific projection, temporary-table, identity, workset, lock, input and
  timestamp transport boundaries. Existing implementation is not operator approval.
- 2026-11-03: Converted the record to the complete repository MADR profile,
  preserving technical outcomes, original recording date and proposed status;
  verified the linked primary sources on this date and retained scoped evidence.
- 2026-11-03: Review remediation makes common Host-save impact/transition ownership explicit and separates native mechanisms from duplicated adjacency policy. Local-save scaling and shared-consumer confirmation remain required; proposed status is not promoted by implementation.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Recorded shared configured-projection and typed uniform-column owners without merging native authority or codec semantics.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-03: Extended the proposed shared-rule seam to adjacency maintenance itself, not only Host phase ordering; native authority and before/after Host intent remain explicit. Qualification is recorded independently.

- 2026-11-05: Made compact-reference correlation, complete contribution proof,
  generation allocation and bounded cleanup policy explicit shared responsibilities.
  Provider operations retain actual SQL, equality, locking and readback evidence.
  This implementation amendment does not change the proposed approval status.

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

### Implementation References

- [Common adjacency maintenance protocol](../../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencyMaintenance.cs).
- [Common Host adjacency impact and transition lifecycle](../../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostAdjacencyTransition.cs).
- [Portable Host-save consumer](../../src/Doka.EntityFrameworkCore.Graph/Proofs/Relational/GraphRelationalHostSaveWork.cs) and [native MySQL Host-save consumer](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyHostSave.cs).

- [Shared query dispatch](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/GraphRelationalQueryExecutor.cs)
  and [shared mutation owner](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphRelationalMutationExecutor.cs)
  implement the common operation boundaries; Core remains the semantic solver owner.
- [Shared workspace command lifetime](../../src/Doka.EntityFrameworkCore.Graph/Storage/Relational/GraphRelationalWorkspaceCommand.cs)
  owns parameter/command completion and wide-count effects for its native consumers.
- [PostgreSQL query adapter](../../src/Doka.EntityFrameworkCore.Graph.Postgres/Queries/PostgresGraphQueryExecutor.cs),
  [SQLite query adapter](../../src/Doka.EntityFrameworkCore.Graph.Sqlite/Queries/SqliteGraphQueryExecutor.cs)
  and [MySQL native query owner](../../src/Doka.EntityFrameworkCore.Graph.MySql/Reachability/MySqlGraphQueryExecutor.cs)
  retain actual provider binding instead of a generic session proof.
- [Native pair worksets](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderPairWorksetTests.cs),
  [index/migration contracts](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderIndexMigrationTests.cs),
  [native payload projections](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderPayloadProjectionTests.cs)
  and [native failures](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderFailureTests.cs)
  exercise actual provider behavior, not only metadata construction.
- [Timestamp transport contracts](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderTimestampContractTests.cs)
  qualify Graph/Host codec separation on their applicable PostgreSQL inputs.
- [Single physical result-root controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphEntityProjectionSingleRootTests.cs),
  [native temporal endpoint masks](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalAdmissionMaskTests.cs)
  and [direct-edge flags](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphSetDirectFlagTests.cs)
  retain MySQL temporary-table constraints through actual public execution.
- [Qualification ledger](../evidence/coverage.md#step-7-current-qualification) distinguishes
  current completed runs, known failures and outstanding provider/profile acceptance.
  SQL Server native x64 qualification remains outstanding in the current environment.

### Sources

- [SQL Server Linux container platform requirements](https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-docker?view=sql-server-ver17) (primary source; retrieved 2026-11-03)
- [PostgreSQL 18 LOCK and snapshot ordering](https://www.postgresql.org/docs/18/sql-lock.html) (primary source; retrieved 2026-11-03)
- [MySQL 8.4 TEMPORARY table limitations](https://dev.mysql.com/doc/refman/8.4/en/temporary-table-problems.html) (primary source; retrieved 2026-11-03)
- [MySQL temporary-table CTE report and developer explanation](https://bugs.mysql.com/bug.php?id=112915) (primary source; retrieved 2026-11-03)
- [MySQL 8.4 index hints](https://dev.mysql.com/doc/refman/8.4/en/index-hints.html) (primary source; retrieved 2026-11-03)
- [MySQL 8.4 ordered-index preference with LIMIT](https://dev.mysql.com/doc/refman/8.4/en/limit-optimization.html) (primary source; retrieved 2026-11-03)
- [Npgsql date and time mapping](https://www.npgsql.org/doc/types/datetime.html) (primary source; retrieved 2026-11-03)
