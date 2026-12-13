# Structural search and journey comparison routes

## Runtime and allocation evidence

The [BDN measurement contract](../../benchmarks/README.md)
defines separate .NET 10 runtime/allocation workloads. Build/discovery, Dry
execution and repeated measurements are separate evidence gates; see the
current repair status. xUnit retains structural and
correctness controls. Historical tables retain their source scope; superseded
one-shot timing/GC samples do not justify a performance ranking or decision.

These routes implement the retained comparisons V05, V06, V11 and V15.
They do not establish a universal performance winner or change the public
configuration contract. The internal immutable choices belong to the actual
request and survive effective-budget resolution. Eligible static, unfiltered and unbounded pair reachability and shortest
path requests expand the smaller frontier. A first intersection while expanding
a complete radius reaches the lower bound given by the two disjoint closed
radii plus one edge. Arbitrary path discovery keeps its own ordering contract.
Journey sessions can reuse a bounded complete profile under the same read view.
There are no ambient algorithm switches, persistent query caches or exporter
requirements.

## Native discovery rounds: V05

The reference owns separate Visited, Current and Next populations. The candidate
stores each complete native node identity once. Its first discovery ordinal
belongs to exactly one completed-round range. Two parameterized ordinal bounds
identify the Current round; later admissions belong to the next range. Gaps
caused by duplicate inputs do not change membership. This avoids a mandatory
extra persisted round column. Round advancement does not copy or delete node
rows. The existing qualified sequence access serves the round range.

All identity comparison stays native, including component keys, converters,
collations, operation IDs and graph scope. Discovery ordinals are not identity.
The portable candidate uses bounded native input partitioning and anti-joins.
The MySQL/MariaDB candidate reuses the existing prepared full-key admission
proof row by row. Its membership round trips and warning checks are real costs,
not a batched-write performance claim.

Temporary execution creates one canonical node role instead of three. Installed
execution uses the already declared Visited role and Owner. Its preexisting
Current and Next tables and indexes remain in the installed schema, even when
this operation does not populate them. Count all those physical schema objects
in a storage comparison; do not call this a one-table installed schema.
Both layouts retain the same Host transaction and independent cleanup token.

The common native layout owner is
[GraphRelationalNodeWorkset](../../src/Doka.EntityFrameworkCore.Graph/Reachability/Relational/GraphRelationalNodeWorkset.cs).
The joint MySQL/MariaDB owner is
[MySqlGraphWorkset](../../src/Doka.EntityFrameworkCore.Graph.MySql/Worksets/MySqlGraphWorksetQuery.cs).
An additional canonical identity component changes the existing descriptor and
native input/equality binding. Both layouts consume those same owners; neither
adds another CLR identity definition.

## Static bidirectional pairs: V06

Exact eligible pair searches can expand a complete BFS layer from either end.
The smaller current frontier is expanded serially; no DbContext reader overlaps
another. Search balls retain the same canonical comparer, admission rules,
read view and execution scope. The opposite side reverses traversal direction.
A found connection is finalized only when its length cannot exceed the sum of
the completed discovery radii. An arbitrary first meeting is not the stopping
rule.

Boolean questions allocate no predecessor arena. Requested paths retain stable
predecessors on both sides and construct the final original-edge witness once.
The backward half reverses its traversal orientation while retaining the actual
stored edge identity and endpoints. Both maps, both frontiers, witness arenas,
active expansions, batches, cursors and output steps count as owned state.

The common authority is
[GraphBidirectionalSearch](../../src/Doka.Graph/Traversal/GraphBidirectionalSearch.cs).
Existing set, exploratory, signed-cost and journey contracts are not inferred
from this static hop proof. Weighted bidirectional execution has its own
qualification and exact cost/hop stopping proof. A new directed traversal
condition must remain correct in both source orientations before qualifying it
for two-sided expansion.

## Bounded early raw-address reading: V11

The candidate prepares the first bounded original-address page of not-yet-due
frontier sources. It does this before demanding the current source, in the same
native operation and read view. Native readers are closed before preparation
returns. Admission, duration/cost fields and concrete transition work remain in
ordinary demand. A future address is not an examined edge. A reduced remaining
work capacity discards an oversized speculative raw page and replays bounded
demand rather than charging its unused suffix.

The optional bound is per operation, at most 128 future sources. The comparison
uses two. Each source retains at most one existing bounded address page, not its
whole adjacency. Unused pages are released after an earlier target is found.
The cache expires with the native source. It makes no cross-call reuse or
parallel IO promise. Serial read-ahead can add unused work; it does not by
itself remove network round trips.

A bounded indexed owner list holds cache entries and their cursor ownership.
The qualified comparer is used only for lookup before mutation. Failure rollback
removes a known integer slot, and final cleanup never calls a Host equality or
hash function. This avoids a second cleanup ledger and makes changing or failing
comparers unable to hide an earlier native preparation error. The diagnostic
source-capacity gauge reports the actual list capacity. Raw-page gauges report
actual List backing slots, not requested maximum page reservations or database
engine buffers.

The shared owner is
[GraphEdgePrefetchCache](../../src/Doka.Graph/Traversal/GraphEdgePrefetchCache.cs).
Native cursors reuse their existing address/admission projection split; adding
another selected edge datum changes the common feature projection and ordinary
demand consumer, not a second speculative feature decoder. Structural and
weighted callers supply upcoming sources without changing solver order.

## Native journey reference and reductions: V15

The same native journey source can run the conservative exact-state engine or
its existing combination-qualified R1-R6 reductions. There is no second temporal
solver or node-only visited shortcut. Both objectives preserve the time optimum
and then minimum hops. Waiting bounds, non-FIFO profiles, zero durations and
repeated nodes retain their contracts.

[GraphRelationalQueryExecutor.Journeys](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/GraphRelationalQueryExecutor.Journeys.cs)
binds the internal choice to actual native execution. Optional diagnostics
publish their final native snapshot after the source releases its own cached
availability and duration rows. The earlier Core-cleanup snapshot is not the
final provider ownership boundary.

A change to a dominance rule belongs to the existing Core journey authority and
its independent temporal oracle. Native tests supply actual stored windows,
profiles, Host views and IO. They do not reimplement that rule in each adapter.

R2 now also proves complete rounded-affine departure families at their
endpoints, so already dominated labels need not be generated one tick at a time.
[D-068](../decisions/D-068-journey-interval-dominance.md) records the exact
proof. The interval dominance tests retain the unreduced comparison, independent
oracle and request-specific guards.

## Database work and measurement coverage

The portable comparison interceptor observes EF-executed commands. It does not
observe the direct ADO commands in `GraphRelationalWorkspaceCommand`, including
private role DDL, inserts, advance deletes and cleanup. Its `Commands` and
`SqlCharacters` report fields are therefore EF-visible subsets. Neither is a
total database round-trip or physical wire-byte measurement. Native catalog and
isolation qualification, parameter encoding, protocol headers, replies, engine
work files and buffer memory are separate costs.

Current tests complement that EF subset with a test-owned native probe on
the exact connection passed to the Host context. PostgreSQL uses a private
named data source and scoped MeterListener with exact pool-tag filtering;
SQLite attaches trace only to the owned native handle. No connection wrapper,
SQL/data retention, production instrumentation or global logger is introduced.
The positive controls separately exercise EF and direct ADO DDL/write/read/drop,
foreign-connection isolation, detachment and failure/recovery semantics.

The Boolean V06/V11 fixture profiles additionally switch the existing database
frontier dispatcher to Core pair traversal. Their complete-profile command or
memory differences therefore include that representation change. They cannot
be attributed solely to direction choice or read-ahead. A matched public path
comparison can keep Core traversal on both sides and isolate those axes; its
results must be reported separately from the Boolean backend comparison.

At the largest node-role population in that fixture, the reference stores six
rows across Visited/Current/Next and the candidate stores three canonical rows.
An installed Owner adds one row to each. The target is proved before it is
inserted into another frontier. Temporary reference/candidate layouts have
three/one role tables and three/one optional lookup indexes, plus their native
primary-key structures. SQLite's integer primary key can be the rowid; counting
it as a separate PostgreSQL-style index would misstate the physical inventory.

For the direct-key installed fixture, the declared workspace schema also keeps
three unused result-role tables alongside Owner and the three node roles.
Canonical pair execution does not remove their schema or indexes. Other graph
mappings can additionally declare observed-source roles. Source-derived active
row counts are not measured page, B-tree, temporary-disk or engine-buffer bytes.
Changing a node identity component still passes through the shared native
mapping and equality authority in both layouts.

## Observed native structural work

Current .NET 10 executions on SQLite 3.53.3 file/memory and PostgreSQL 18
passed all 36 small/wide structural comparison cases and all 24 journey
comparison cases. The complete current MariaDB 12.3 native assembly also
passed 12 structural candidate cases and 28 conservative/reduced journey
executions (14 profiles and both objectives); that assembly retains the two
[known external transport failures](../../tests/README.md#known-external-transport-failures). These selected portable cases passed inside larger provider runs
which still had unrelated capability/applicability failures. Their passing
status does not make those whole runs green. Earlier PostgreSQL 15-17 results
remain separately scoped; no new protocol-byte result is inferred for them.

The table reports whole requested Boolean operations, including native
qualification, direct ADO worksets and cleanup. SQLite columns count traced
statement starts; PostgreSQL columns count driver command executions. These
are different observation granularities, not comparable network round trips.
EF command counts are the smaller EF-interceptor subset on both providers.
`R/C` denotes retained reference versus the selected candidate.

| Profile | Workspace | Candidate | EF commands R/C | SQLite statement starts R/C | PostgreSQL command starts R/C | Peak logical records R/C |
| --- | --- | --- | --- | --- | --- | --- |
| small | temporary | discovery | 11 / 11 | 30 / 23 | 39 / 30 | 140 / 137 |
| small | temporary | bidirectional | 11 / 9 | 30 / 17 | 39 / 14 | 140 / 142 |
| small | temporary | prefetch | 11 / 9 | 30 / 17 | 39 / 14 | 140 / 140 |
| small | installed | discovery | 11 / 11 | 44 / 39 | 52 / 37 | 140 / 137 |
| small | installed | bidirectional | 11 / 9 | 44 / 17 | 52 / 14 | 140 / 142 |
| small | installed | prefetch | 11 / 9 | 44 / 17 | 52 / 14 | 140 / 140 |
| wide-deep | temporary | discovery | 273 / 273 | 354 / 306 | 363 / 313 | 581 / 421 |
| wide-deep | temporary | bidirectional | 273 / 71 | 354 / 79 | 363 / 76 | 581 / 476 |
| wide-deep | temporary | prefetch | 273 / 229 | 354 / 237 | 363 / 234 | 581 / 456 |
| wide-deep | installed | discovery | 273 / 273 | 368 / 322 | 376 / 320 | 581 / 421 |
| wide-deep | installed | bidirectional | 273 / 71 | 368 / 79 | 376 / 76 | 581 / 476 |
| wide-deep | installed | prefetch | 273 / 229 | 368 / 237 | 376 / 234 | 581 / 456 |

SQLite file and memory have the same statement/logical counts in these fixed
cases. Every selected reference/candidate ledger balances acquired/released
owners; the tests assert valid final ledgers and zero retained owners after
native disposal. PostgreSQL starts equal stops with zero failures for these
operations. SQLite has no completion signal: it cannot independently certify
successful statement completion from trace alone.

For example, the small temporary discovery reference reports SQLite category
counts DDL=3, DML=5, read=16, cleanup-DROP=3 and other=3; the canonical candidate
reports 1, 2, 16, 1 and 3 respectively. The installed reference/candidate uses
DML=16/11 and read=21/21, with no DDL/DROP during the measured operation.
DELETE cleanup remains DML, while CleanupDrop names only physical DROP. These
observed counts supersede an earlier source-only command-schedule estimate;
source object inventory remains useful but is not a substitute for tracing.

The Boolean V06/V11 backend change remains a confound described above. The
wide fixture has 183 nodes/originals and a 22-hop optimum; improved complete
Boolean-profile counts do not isolate bidirectional expansion or prefetch
from the changed workset representation. On the small case bidirectional
peak rises from 140 to 142 logical records despite fewer commands. This is
not a universal memory win.

## Bounded native journey observations

An executed .NET 10 six-target comparison covered SQLite file/memory and
PostgreSQL 15/16/17/18, both temporal optima and constant/waiting/affine/non-FIFO
fixtures: 48 journey cases passed. The same verification pass also passed 24
canonical-workset cancellation/budget cases. Core verification passed 99,674
checks, including 1,283 structural bidirectional and six prefetch ownership
cases. These counts establish those executed scopes; they do not establish a
SQL Server run or the whole provider matrix.

The journey table shows counts that were identical across those six targets.
`R/C` means conservative reference versus qualified R1-R6 reductions. EF command
counts exclude the direct ADO costs described above. The optimum column names
only the selected objective and hop tie, not an unspecified remaining witness
tie.

| Fixture/objective | Optimum | EF commands R/C | Peak logical records R/C | Generated labels R/C |
| --- | --- | --- | --- | --- |
| Constant / earliest | arrival +10 ticks, 1 hop | 27 / 40 | 176 / 201 | 1 / 1 |
| Constant / fastest | duration 10 ticks, 1 hop | 27 / 27 | 176 / 176 | 1 / 1 |
| Waiting / earliest | arrival +70 ticks, 2 hops | 727 / 55 | 1,813 / 210 | 1,396 / 94 |
| Waiting / fastest | duration 40 ticks, 2 hops | 11,507 / 601 | 27,423 / 1,543 | 9,511 / 908 |
| Affine / earliest | arrival +100 ticks, 2 hops | 47 / 79 | 221 / 286 | 3 / 3 |
| Affine / fastest | duration 100 ticks, 2 hops | 47 / 63 | 221 / 255 | 3 / 3 |
| Non-FIFO / earliest | arrival +60 ticks, 2 hops | 47 / 79 | 221 / 286 | 3 / 3 |
| Non-FIFO / fastest | duration 20 ticks, 2 hops | 47 / 63 | 221 / 255 | 3 / 3 |

Final owner balances were zero. The waiting fixtures benefit from reductions in
this sample. The constant-earliest and affine/non-FIFO cases require extra
candidate preparation and retain more logical records. This evidence supports
neither a universal speed nor a universal memory winner. The existing qualified
journey default is retained; the conservative route remains a comparison oracle.

The state reports include arena/map/agenda/projection/duration/availability
backing capacities and the optional collector's five arrays with 339 long cells
in this run, excluding object/array headers and snapshot objects. Native cache
rows remain live beyond Core search cleanup; final observation follows the
native source cleanup. Normal unobserved queries allocate no collector.
Source holders still have their declared optional-state fields; a null collector
is not a claim that every owner object has zero additional header width.

## Current native journey IO observations

The three current targets retain the eight literal journey outcomes and
logical peaks in the earlier table. Their ADO-inclusive native starts are
identical here despite different provider granularity. Both conservative and
reduced sources are measured through final native availability/duration-cache
disposal, rather than only through the earlier Core cleanup point.

| Fixture/objective | EF commands R/C | Native starts R/C | PostgreSQL protocol-buffer bytes written R/C | PostgreSQL protocol-buffer bytes read R/C |
| --- | --- | --- | --- | --- |
| constant / earliest | 27 / 40 | 62 / 83 | 26,266 / 39,548 | 81,829 / 85,128 |
| constant / fastest | 27 / 27 | 62 / 62 | 26,266 / 26,214 | 81,829 / 81,812 |
| waiting / earliest | 727 / 55 | 1,162 / 106 | 732,414 / 54,462 | 251,328 / 88,624 |
| waiting / fastest | 11,507 / 601 | 18,102 / 964 | 11,607,894 / 605,298 | 2,861,628 / 220,818 |
| affine / earliest | 47 / 79 | 96 / 148 | 44,900 / 75,396 | 87,178 / 95,434 |
| affine / fastest | 47 / 63 | 96 / 122 | 44,900 / 60,148 | 87,178 / 91,306 |
| nonfifo / earliest | 47 / 79 | 96 / 148 | 44,900 / 75,396 | 87,178 / 95,434 |
| nonfifo / fastest | 47 / 63 | 96 / 122 | 44,900 / 60,148 | 87,178 / 91,306 |

Waiting-fastest lowers this fixed PostgreSQL workload from 18,102 to 964
native executions and from 11,607,894 to 605,298 reported bytes written.
Constant-earliest instead increases executions from 62 to 83, bytes written
from 26,266 to 39,548 and peak logical records from 176 to 201. These are
bounded measured costs and losses, without a time, allocation or RAM gate.
Protocol-buffer bytes include native protocol work visible to the driver;
they are not SQL text length, TCP/TLS overhead, packet counts or physical
wire bytes. SQLite has no network-byte observation and reports null.
No provider performance ranking follows from these different granularities.

## Reproducible checks and measurement boundaries

- [Core bidirectional oracle](../../tests/Doka.Graph.Tests/Traversal/GraphBidirectionalSearchTests.cs)
  covers finite directed, undirected and mixed relations, unequal layer sizes,
  work limits and independent primary/cleanup failures.
- [Prefetch ownership](../../tests/Doka.Graph.Tests/Traversal/GraphEdgePrefetchTests.cs)
  covers deferred examination, source bounds, canonical lookup, cancellation and
  a comparer that becomes throwing during preparation.
- [Portable native structural comparison](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderStructuralComparisonTests.cs)
  checks both workspace lifetimes, literal paths and actual future-source reads.
- [Native canonical failure boundaries](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderDiscoveryFailureTests.cs)
  checks executed-reader cancellation, exact/exploratory budget stops and actual
  remaining workspace populations.
- [Joint MySQL/MariaDB comparison](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphReachabilityBackendTests.Comparisons.cs)
  exercises actual scalar and composite keys in both traversal directions.
- [Native observation controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderContract/ProviderNativeCommandProbeTests.cs)
  distinguish EF/direct-ADO coverage, exact native connection ownership, callback
  detachment and failed-command recovery; native counts contain no SQL payload.
- [Portable native journeys](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderJourneyComparisonTests.cs)
  and [joint MySQL/MariaDB journeys](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Journeys/GraphJourneyNativeTests.Comparisons.cs)
  compare both optima over actual constant, affine, non-FIFO, waiting, repeated-node
  and availability inputs with bounded conservative reference domains.

Test existence is not proof of a passed target. Qualification requires execution
against the current binaries and records the actual native target. Reports
separate commands/SQL volume, logical retained records, container capacities,
projection copies, witness history and diagnostic collector storage. Setup,
installed schema/indexes, temporary populations, cleanup, unused prefetch and
failure behavior remain part of the total assessment. Logical counters are not
process RSS, physical wire bytes, engine peak memory or a universal speed result.
The dedicated BDN structural/journey cases provide repeated runtime and
managed-allocation observations. Functional tests retain native/logical work
without process samplers. BDN managed allocations do not establish native
engine peak memory, process RSS or physical wire bytes. No performance gate
is introduced.
