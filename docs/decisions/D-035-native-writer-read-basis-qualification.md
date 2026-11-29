---
id: D-035
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Native qualification of mapped current reads and transaction-lifetime protection before productive graph writers"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-035 -- Qualify the native writer read basis before productive mutation

## Context and Problem Statement

A graph mutation must establish current participation, complete scoped
identity and protection for every fact on which its atomic effect depends.
The caller can already own a RepeatableRead transaction with an old read
view. Ordinary EF reads can then evaluate an earlier committed state even
after another transaction has changed a participation value or dependency.
Acquiring a lock and refreshing that ordinary view are separate questions.

The proposed experiment starts a bounded locking SELECT at the actual mapped
DbSet through FromSqlRaw and composes ordinary EF filters and scalar
projections over it. This preserves the existing translation authority while
testing native visibility and protection. A composable query does not alone
qualify its current-read, lock, dependency or failure behavior.

The existing structural reader contract in
[D-030](D-030-native-structural-reads-and-host-view-ownership.md) borrows a
compatible host read view. It does not establish a mutation's current
admission basis. Likewise, an operation lease ending with one call does not
prove that conflicting writes remain blocked until the caller ends its
transaction. Those writer obligations need separate native evidence.

This record defines the native read-basis qualification protocol. Productive
writer facades and complete mutation integration have their own operation
records; this protocol does not supply an alternate global-filter pipeline. A
passing negative control records why a candidate is unsafe and does not turn
that candidate into a supported writer route.

## Decision Drivers

- Preserve the caller's existing context, connection, transaction and settings.
- Establish current participation and complete scoped canonical/physical identity.
- Keep source predicates, named/global filters and contextual values under EF ownership.
- Protect all relevant rows, dependencies and absence predicates through host completion.
- Distinguish server-aborted transactions from savepoint-compatible failures.
- Qualify actual engine, setting, isolation, optimizer and mapping combinations.
- Retain the complete atomic writer, storage, lifecycle and rebuild obligations.
- Derive eligibility from fixed outcomes and independent observers rather than SQL syntax alone.

## Considered Options

- Qualify mapped locking roots and complete dependency protection per native profile
- Lock physical keys or a graph barrier before ordinary RepeatableRead evaluation
- Use explicitly compatible host profiles or complete host/version evidence

## Decision Outcome

Chosen option: "Qualify mapped locking roots and complete dependency protection per native profile", because
it tests a real public EF composition seam while making current visibility,
transaction-lifetime protection and failure disposition explicit prerequisites
to any productive writer consumer.

The candidate is an identity-bounded physical SELECT with a share or update
lock, rooted at the actual typed or named DbSet. Ordinary EF composition
applies source predicates and applicable model filters. Parameters use the
root's mapped native types, converters and facets; identifiers come from
actual metadata and provider quoting. Narrow no-tracking projections carry
the values needed to prove participation and resolve the original identity.

Eligibility must cover every query block and changing dependency used by the
decision. Locking a node root does not qualify an independently introduced
Rules DbSet, navigation, principal join, absence condition or range. A flat
physical-table result cannot promote inheritance, table splitting, owned
types or views by analogy. An unqualified required shape remains an explicit
implementation obligation through a sound route.

The protocol consumes the caller's existing transaction. It must not commit,
restart, retry in another transaction, change isolation or snapshot settings,
or move product evaluation to a fresh observer. A fresh connection is only a
test oracle. Explicit OFF/ON settings in dedicated test sessions characterize
native branches; they are not a proposed library setting change.

### Consequences

- Good, because actual mapped roots keep EF responsible for filter selection,
  contextual parameters and normal translation rather than copied filter SQL.
- Good, because independent native controls distinguish server visibility
  from EF composition and ordinary snapshot evaluation.
- Good, because a failed or stale candidate remains visible with its exact
  mapping/profile boundary instead of being mistaken for productive support.
- Bad, because visibility and protection must be proved separately for each
  relevant dependency and source shape.
- Bad, because a native snapshot conflict can abort the caller's whole
  transaction; a private savepoint cannot promise to repair that outcome.
- Bad, because the executed negative profiles require a sound alternate
  current/dependency route before productive writer eligibility can be claimed.

### Confirmation

On 2026-10-29, the final six-project Release build completed with zero
warnings/errors. The native matrix passed 1,576/1,576, zero failed or skipped:
394 cases on each of MariaDB 10.11.19, 11.4.13, 11.8.9 and 12.3.3. The
recorded 314 source inputs stayed fixed during execution. This includes the
original 908 structural regressions and 668 writer qualification cases:
123 read-basis, 21 source-shape and 23 protection cases per engine.
EF Core 10.0.14, Doka 10.6.2 and MySqlConnector 2.6.2 supplied the actual path.

The earlier standalone writer-only MariaDB 12.3.3 run passed 167/167 before
the final covering-lock assertion correction. The recorded 394-case
12.3.3 result is its matrix partition, not a newly executed standalone default
run. Earlier EF 151-case and core 56,589-case runs remain retained baselines;
they were not rerun with this matrix.

The result belongs to the recorded qualification source snapshot. Subsequent
journey-core edits require separate build/test evidence and do not extend
this native matrix's observed source scope.

The effective default snapshot setting was OFF on 10.11.19/11.4.13 and ON on
11.8.9/12.3.3. The flat controls also run explicit OFF and ON test-session
profiles with both share/update lock clauses and mapped/native-derived
controls. Ordinary old RR reads keep the original payload; OFF locking
controls observe the separately committed update. Visited changed-row ON
controls raise native 1020/HY000, observe server InTransaction=false and
verify that the prior host sentinel write rolled back before cleanup.
RV-14 additionally proves rollback-to-savepoint fails with 1305/42000 while
the client transaction object remains present. The originating 1020 and
cleanup error stay separate. RV-15 contrasts statement-local 1062/23000:
rollback to its savepoint preserves prior host writes and the acquired row
lock remains until host completion.

Successful physical-row probes observe actual requesting/blocking native
locks and a pending noncovered update/delete, then prove competitor completion
after explicit host end. The key-only covering-index control instead permits
the payload update under both tested RC/RR profiles on all four patches.
Its actual covering plan and positive completion are asserted; a key lock
is not credited as complete payload protection.

The stale dependency and source-shape negatives are fixed expected outcomes.
All six split/owned/TEMPTABLE profiles per engine are unqualified as a writer
basis, despite passing their diagnostic tests. Selected physical, MERGE,
UNDEFINED and TPH OFF profiles separately check current values and physical
protection. TPT/TPC reject the raw-root API before native SQL. The matrix
below states the exact tested boundaries; no productive adjacency or writer
support follows from these results.

Reproduce the complete current matrix with:

```sh
DOKA_GRAPH_TEST_TARGET=all-mariadb dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release
```

A filtered rerun can select GraphWriterReadBasisTests,
GraphWriterSourceShapeTests and GraphWriterProtectionTests, but a filter or
source publication alone is not new executed evidence. Expect the fixed
current/stale/absence/native-error and retained-lock outcomes below, closed
readers, empty tracking, no host entity materialization and unchanged host
identity/settings except the explicitly observed native whole-transaction
abort. Repeat qualification after relevant EF/provider/connector, engine,
optimizer or mapping changes; architecture acceptance and productive writer
integration remain separate.

The later internal current-source producer was verified on 2026-10-30 in a
separate 445-input integration. All seven Release projects built with zero
warnings/errors; the complete native suite passed 2,357/2,357 across the same
four pinned MariaDB patches, with no failures/skips. This includes 244
current-source controls, 61 per engine. The standalone MariaDB 12.3.3
current-source run passed 61/61. Real NestedSet coexistence passed eight
cases in its isolated provider profile; optional Graph save proof remained
unselected. The separate common EF comparison integration passed 392/392;
those common sources are unchanged by this native producer.

The producer reuses one lazy mapped-root factory, native parameter mappings,
execution scope and session lease. It reads full mapped scalar rows with
normal EF participation/global filters and no Host entity materialization.
Successful runtime/table facts are shared only within its mutation scope;
fresh transaction activity and actual-database checks remain independent.
Typed/named roots, selected leaf TPH, converted/literal coordinates and
unsigned physical point/seek keys have actual controls. Independent nested
dependencies and the previously unqualified source shapes are not admitted
by analogy. A filtered scope scan is not an absence certificate.

The controls establish an actual old RR view before a separate transaction
disables, soft-deletes or physically deletes a row. Fresh independent absence
and unchanged ordinary old-view presence distinguish the current locking
result. Other controls verify retained noncovered update/delete locks through
Host completion, one reused cursor at the exact three-record boundary,
terminal snapshot/command failure and cancellation after the native reader
opens. Unpublished batches and cursor reservations are released; exact
originating exception objects and operation tokens remain observable.

Page limits bound client-owned records, not bytes, scanned rows or native lock
ranges. Five first-page observations per engine record the exact SQL, EXPLAIN
estimates and either actual waiter/holder evidence or competitor completion.
The MariaDB 12.3.3 observations allowed each tested later-row update before
Host end. They do not establish a universal lock-footprint or scale guarantee;
plain EXPLAIN does not measure examined rows. No timing/CPU threshold decides
whether this qualification passes.

These historical results qualified the internal producer and its integrated
regressions at that checkpoint. Productive original/adjacency writers, protected
absence, bootstrap/coverage, retained-generation Host transitions, failure
publication and Host-proof/save coordination now have source consumers and
separate qualification in the coverage ledger. The old probe results do not
replace current operation-level acceptance. Source-design review of this
proposed read-basis decision does not infer runtime qualification or user acceptance.

## Pros and Cons of the Options

### Qualify mapped locking roots and complete dependency protection per native profile

- Good, because actual DbSet roots preserve EF's filter pipeline and mapped
  parameter representation while allowing a bounded physical locking read.
- Good, because native/direct-derived references and fresh observers expose
  stale values, composition differences and transaction loss independently.
- Bad, because a root lock alone cannot certify nested relations, rejected
  rows, absence or every source mapping.
- Bad, because snapshot conflicts and optimizer behavior require actual
  profile-specific failure and protection qualification before writer use.

### Lock physical keys or a graph barrier before ordinary RepeatableRead evaluation

- Good, because a small physical lock step can coordinate participating
  writers while keeping subsequent predicates in an ordinary EF query.
- Good, because a transaction-held barrier can provide explicit cooperative
  writer serialization when every relevant writer participates.
- Bad, because the executed barrier control leaves an existing RR view stale;
  lock acquisition alone does not validate current participation.
- Bad, because a key-only lock followed by an ordinary lookup can separate
  identity protection from the values and dependencies actually evaluated.
- Bad, because cooperative barriers require coverage of all relevant writers
  and cannot be presented as a universal exclusive-lock solution.

### Use explicitly compatible host profiles or complete host/version evidence

- Good, because an explicitly established RC or Serializable profile can
  preserve ordinary EF predicate ownership under its qualified native rules.
- Good, because complete version/incarnation evidence could validate a
  visible predicate result without claiming that the old snapshot refreshed.
- Bad, because RC statement freshness alone does not stabilize a multi-step
  mutation's rows, ranges or absence conditions.
- Bad, because selected Serializable row/range controls do not establish
  arbitrary dependency protection or a complete version-evidence route; a
  node-local version cannot cover every insertion, deletion or ABA transition.
- Bad, because requiring another host profile as the sole route would leave
  the existing old-RR writer obligation unsatisfied.

## More Information

The qualification separates ordinary snapshot reads, direct physical locking
reads, independently executed native-derived controls, actual mapped locking
roots and key-only lock-then-read/semijoin controls. It uses two or three
distinct contexts/connections and literal expected values. The old view is
established with an ordinary mapped data read before the competing commit;
session-variable diagnostics alone must not accidentally establish it.

For a protection case, a successful narrow read must be followed by a real
competing update of a noncovered payload/participation column and by the
relevant delete/absence schedule. The fixture's native lock observer joins
the actual requesting and blocking transactions and locks by their thread
identities. A pending task and timeout alone do not prove a retained lock.
The host then explicitly completes its transaction and the waiting writer
must finish. An operation lease and transaction-held protection have
different lifetimes.

The diagnostic observer has a test-only prerequisite. The pinned MariaDB
transaction/lock cache permits refresh only strictly more than 100ms after
its last read. One fixture-owned semaphore per native server encloses a
125ms quiet delay and the complete joined diagnostic query, so concurrent
suite observers cannot continually postpone refresh. It does not serialize
host/writer data operations. A delay alone is never lock proof: the tests
require the actual wait edge or successful competitor completion. Watchdogs
only bound a stuck test, not performance or lock eligibility.

Requesting/blocking thread parameters use DbType.UInt64 with ulong values.
Transaction-ID projections use CAST(... AS CHAR) for stable observation;
transaction/lock joins remain numeric/native. Lock IDs are joined, not parsed;
nullable key text is allowed. Each observer read is awaited through completion
before context disposal, including writer failure paths.

Capture VERSION, effective isolation/autocommit/snapshot/optimizer settings,
context rental, physical connection/thread and transaction identities,
executed SQL, parameter types/facets, literal current-versus-snapshot values,
original native errors, server transaction state, committed sentinel outcome,
reader counts and tracking. A still-present client transaction object cannot
replace the server and external-observer evidence.

The following matrix records executed selected scenarios on all four pinned
MariaDB patches. Passing a negative control establishes its unsafe outcome,
not writer support. Explicit OFF source-shape controls do not qualify ON,
other isolation levels or arbitrary mappings by analogy.

| Probe | Executed profile and fixed outcome | Qualification boundary |
| --- | --- | --- |
| RV-01 | Default/OFF/ON ordinary RR keeps Version 1/"before" after a separate committed Version 2/"after". | Genuine old view; not every read is current after acquiring a later lock. |
| RV-02 | Direct exact-key share/update OFF reads the committed changed row. | Complete physical-row lifetime is separately exercised by RV-13; no general absence/range guarantee. |
| RV-03 | Direct changed-row ON locking yields 1020/HY000, inactive server transaction and prior sentinel rollback. | Actual visited-record conflict; deleted/unchanged/own/new cases have their own RV-06 outcomes. No retry or snapshot-setting change. |
| RV-04 | Mapped FromSqlRaw and independent native-derived share/update controls: OFF committed row, ON changed-row 1020. Executed mapped SQL retains ordinary filters and mapped parameters. | Flat physical composition is exercised; dependent query blocks and other shapes are separate gates. |
| RV-05 | Both Enabled, Deleted and TenantId participation directions: OFF current admission/rejection; ON visited changed rows 1020. Supported per-name IgnoreQueryFilters disables only the selected named filter. | No copied global-filter pipeline; no universal claim that an arbitrary rejected query visits the row. |
| RV-06 | Ordinary reads retain deleted/absent snapshot facts; locking reads see deletion as absent and OFF new rows as current. New-row ON locking1020; unchanged and host-own writes retain their distinct successful visibility. | No blanket rule that every old view conflicts or every absent row is protected against insertion/ABA. |
| RV-07 | Pure physical-key lock followed by ordinary EF still returns old payload. Mapped-key semijoin returns old payload OFF and 1020 ON. | Neither sequence refreshes the ordinary outer read; key-only projection is not full-row protection. |
| RV-08 | With physically unchanged node and only Rules changed, explicit/global/navigation predicates keep the old Rule admission in both directions. Test-only explicit native Rules-block locking gives OFF current admission or ON 1020. | Node-root lock alone is unqualified for independent dependency visibility/protection; native control does not authorize reproducing EF filters. |
| RV-09 | Reused typed/named locking queries use updated capture/context values only between completed calls; same SQL shape and actual Int64 values. Separate ordinary EF compiled delegate uses current tenant/arguments across two contexts. | Preserves accepted stable-during-call policy; compiled ordinary control is not compiled-locking or mid-call snapshot proof. |
| RV-10 | OFF typed/named principals return canonical Guid and physical long together in full graph scope; missing/hidden/nonparticipating controls exclude physical keys. Converted composite scope preserves actual char(36)/ascii/ascii_bin and mapped parameter facets. | Selected principal/FK and conversion profiles only; unrelated principal roots still need their own current/protection proof. |
| RV-11 | OFF TPH derived/base-OfType retains discriminator/filters/current payload and physical protection. Split and owned alias controls return stale detail participation/data. TPT/TPC roots and derived sets reject FromSqlRaw before SQL. | Split row lock still leaves its normal alias stale; separate owned detail is also unprotected. Four split/owned controls are unqualified; TPT/TPC require another sound route. |
| RV-12 | OFF physical/MERGE/UNDEFINED controls, default or derived_merge OFF, return current payload and retain base-row protection. TEMPTABLE returns old payload and its competing base update completes. Actual view algorithm is observed. | Two TEMPTABLE profiles are unqualified. Selected MERGE/UNDEFINED views do not qualify arbitrary view definitions or optimizer branches. |
| RV-13 | Actual full-row mapped share/update controls in RC/RR block noncovered update/delete until host end. Key-only covering plan permits the payload update in both isolations on all four patches. | Physical access/projection matters; a locator alone cannot be advertised as complete row protection. |
| RV-14 | ON old-view1020 rolls back the earlier host sentinel, clears server transaction state and loses the private savepoint; restoration1305 stays distinct from original1020. | Full host abort is reported truthfully; client object presence cannot restore it. |
| RV-15 | Duplicate1062 is savepoint-compatible: earlier host write survives, later write rolls back, physical lock still blocks competitor until host completion. | Statement-local rollback and whole-host abort are different dispositions; preserve originating/cleanup causes. |
| RV-16 | Explicit RC statements see committed node and nested Rule changes in both directions; a separate Rule insert commits despite a node lock and changes NOT EXISTS on the next statement. | RC freshness alone does not protect multi-step dependency absence. No hidden isolation upgrade. |
| RV-17 | Explicit Serializable ordinary nested EXISTS blocks a later Rule payload update; NOT EXISTS holds a tested range against a new Rule until host end. | Exact indexed fixtures and schedules only; no general claim for arbitrary nested predicates, all phantoms or deadlocks. |
| RV-18 | An unchanged barrier acquired after an old RR view leaves ordinary node data old. Shared competitor is compatible; exclusive competitor has an actual barrier wait through host end. | Operation lease, transaction-held coordination and snapshot visibility remain distinct. |

Four additional protection cases pin awaited observer lifetime after a native
waiter fault, independent observer-state failure after successful writer
completion, primary-plus-release/drain failures, and deduplication of the same
originating waiter failure. These are exercised test helper/error paths,
not a productive writer cleanup implementation.

The typed/named reuse controls keep captures and context values stable during
each awaited execution and update them only after completion, in accordance
with [D-034](D-034-stable-traversal-predicate-dependencies.md). No automatic
closure snapshot or hidden evaluator is introduced.

Current-row visibility is necessary but not sufficient for mutation eligibility.
Absent or rejected rows need explicit treatment, including insertion, deletion
and incarnation changes. A node that stays physically unchanged while only
its rule changes is essential: a node-row conflict must not mask a stale
independent dependency. Context/captured values retain the stable-during-call
obligation from [D-034](D-034-stable-traversal-predicate-dependencies.md).

No step may export or transplant ToQueryString/debug SQL, replace EF's SQL
generator, depend on internal EF AST types, copy model-global filter logic,
or compile untranslatable predicates into client admission callbacks.
Inspecting EF implementation as primary evidence does not authorize a
product dependency on its internal API.

Productive storage/writers remain pending: atomic original/adjacency/pair
ownership, heterogeneous typed originals, optional compact references,
guarded initialization, compatible local consumers, versions/ABA, groups/net
deltas and online capture/activation/recovery each need their own actual
implementation and verification. Qualification of these read probes does
not complete those contracts or the mutation-schema acceptance cases.

### Re-evaluation Triggers

- The four pinned engines produce a different current/absence/conflict or host outcome.
- A nested filter/navigation/principal introduces a dependency without complete visibility and protection proof.
- A view, inheritance/split/owned mapping or optimizer branch changes the accessed physical protection set.
- A retained-lock probe permits a conflicting update/delete before explicit host completion.
- A failure loses the original native error, misclassifies server transaction loss or hides a cleanup error.
- An EF/provider/connector change alters raw-root composition, mapped facets or the qualified filter pipeline.
- The first productive writer consumer is proposed; rerun the applicable complete matrix before claiming its eligibility.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recorded the final four-engine 1,576-case matrix, exact selected writer probe outcomes and explicit unqualified source/dependency profiles; productive writer obligations remain open.
- 2026-10-30: Recorded the internal current-source producer, its 244 four-engine controls and the 2,357-case integrated native/eight-case coexistence gate; productive mutation consumers remain pending.
- 2026-11-03: Clarified the historical probe stage versus current productive writers and linked the user-facing provider isolation/lock contract. Approval status remains proposed; implementation does not create approval.
- 2026-11-03: Runtime policies now consume one server-reported capability parse and genuine native error/transaction observations instead of exact qualification-image whitelists. Required isolation and native failure identity remain unchanged; final regression evidence is recorded in coverage.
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

### Implementation References

- [One server capability parser and feature baseline owner](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphServerCapabilities.cs); test-image qualification is distinct from runtime native capability.

- [Actual fixed fixture, mapped roots, parameters and native observations](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/WriterReadBasisFixture.cs).
- [Executed snapshot, locking, filter, dependency and capture controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphWriterReadBasisTests.cs).
- [Executed principal, conversion, inheritance, split/owned and view controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphWriterSourceShapeTests.cs).
- [Executed physical protection, host-abort and observer/failure controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphWriterProtectionTests.cs).
- [Internal current full-scalar source producer](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriterSourceQuery.cs) and [shared mapped-root construction](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphSourceQuery.cs).
- [Current-source visibility, lock, cursor, unsigned-key and interrupted-reader controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphWriteReadBasisTests.cs).
- [Existing pinned server and per-database fixture](../../tests/Shared/MySql/GraphDatabaseFixture.cs).
- [Existing native command/materialization observer](../../tests/Shared/MySql/NativeCommandProbe.cs).
- [Contract and evidence ledger](../evidence/coverage.md).
- [Server-owned diagnostic observation gate](../../tests/Shared/MySql/MariaDbGraphServer.cs).
- The original October 30 references above describe the pre-writer qualification stage. Productive single/bulk/group/Host writers now exist; their current integration and review-repair evidence is recorded in the [coverage ledger](../evidence/coverage.md). Test-only fixture APIs are not product capabilities, and the old probe result is not a substitute for current writer qualification.

### Sources

- [EF Core SQL queries: DbSet roots, parameters and composition](https://learn.microsoft.com/en-us/ef/core/querying/sql-queries) (primary source; retrieved 2026-10-29)
- [EF Core 10 FromSqlRaw public API](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.relationalqueryableextensions.fromsqlraw?view=efcore-10.0) (primary source; retrieved 2026-10-29)
- [Pinned EF query-filter application and context parameters](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Query/Internal/NavigationExpandingExpressionVisitor.cs) (primary source; retrieved 2026-10-29)
- [Pinned EF raw-root construction and non-TPH restriction](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Extensions/RelationalQueryableExtensions.cs) (primary source; retrieved 2026-10-29)
- [MariaDB snapshot isolation session setting and transaction-abort behavior](https://mariadb.com/docs/server/server-usage/storage-engines/innodb/innodb-system-variables#innodb_snapshot_isolation) (primary source; retrieved 2026-10-29)
- [MariaDB share locking and covering-index protection boundary](https://mariadb.com/docs/server/reference/sql-statements/data-manipulation/selecting-data/lock-in-share-mode) (primary source; retrieved 2026-10-29)
- [MariaDB savepoint and full transaction rollback contract](https://mariadb.com/docs/server/reference/sql-statements/transactions/savepoint) (primary source; retrieved 2026-10-29)
- [MariaDB explicit transaction isolation profiles](https://mariadb.com/docs/server/reference/sql-statements/administrative-sql-statements/set-commands/set-transaction) (primary source; retrieved 2026-10-29)
- [MariaDB view algorithms and underlying-lock lifetime](https://mariadb.com/docs/server/server-usage/views/view-algorithms) (primary source; retrieved 2026-10-29)
- [MariaDB derived-table merge optimization](https://mariadb.com/docs/server/ha-and-performance/optimization-and-tuning/query-optimizations/optimizations-for-derived-tables/derived-table-merge-optimization) (primary source; retrieved 2026-10-29)
- [MariaDB native transaction and lock-wait diagnostic columns](https://mariadb.com/docs/server/reference/system-tables/information-schema/information-schema-tables/information-schema-innodb-tables/information-schema-innodb_lock_waits-table) (primary source; retrieved 2026-10-29)
- [MariaDB 12.3.3 unsigned transaction and thread ID declarations](https://github.com/MariaDB/server/blob/mariadb-12.3.3/storage/innobase/handler/i_s.cc#L260) (primary source; retrieved 2026-10-29)
- [MariaDB 10.11.19 transaction/lock cache minimum-idle condition](https://github.com/MariaDB/server/blob/mariadb-10.11.19/storage/innobase/trx/trx0i_s.cc#L898) (primary source; retrieved 2026-10-29)
- [MariaDB 11.4.13 transaction/lock cache minimum-idle condition](https://github.com/MariaDB/server/blob/mariadb-11.4.13/storage/innobase/trx/trx0i_s.cc#L898) (primary source; retrieved 2026-10-29)
- [MariaDB 11.8.9 transaction/lock cache minimum-idle condition](https://github.com/MariaDB/server/blob/mariadb-11.8.9/storage/innobase/trx/trx0i_s.cc#L898) (primary source; retrieved 2026-10-29)
- [MariaDB 12.3.3 transaction/lock cache minimum-idle condition](https://github.com/MariaDB/server/blob/mariadb-12.3.3/storage/innobase/trx/trx0i_s.cc#L898) (primary source; retrieved 2026-10-29)
