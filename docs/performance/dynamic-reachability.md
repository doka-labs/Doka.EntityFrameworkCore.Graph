# Dynamic reachability experiment

## Runtime and allocation evidence

The [BDN measurement contract](../../benchmarks/README.md)
defines separate .NET 10 runtime/allocation workloads. Build/discovery, Dry
execution and repeated measurements are separate evidence gates; see the
current repair status. xUnit retains structural and
correctness controls. Historical tables retain their source scope; superseded
one-shot timing/GC samples do not justify a performance ranking or decision.

The V18 experiment investigates maintained reachability information. It
is separate from the maintained direct adjacency layout. The product
continues to use exact on-demand reachability by default. These study
implementations are not registered production strategies and do not add
public configuration knobs or mandatory database objects.

## Reproducible implementation

The dependency-free sources in
[DynamicReachability](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/tree/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Shared/Studies/DynamicReachability)
were compiled unchanged into both the pure and native study tests. They
were implemented from the papers; no reference-software source was copied.

| Strategy | Bound study parameters |
| --- | --- |
| On-demand | Exact BFS on the same original graph |
| Targeted exact closure | Source trees for selected sources `0,3` in seeded Core tests, `1,4` in native tests |
| SV | Two nonisolated supportive vertices; seed `1729`; extend an initially incomplete selection |
| SVA | Same support count; reselect after 64 original-edge updates |
| SVC | Representative for SCCs of size at least 4; refresh after 64 updates; preserve existing supports and validate representative membership on use |
| Tree maintenance | SI with reverse affected preorder, successful forward filling and `rho=0.25`, in both edge directions |

SV/SVA/SVC use exact support trees. Inconclusive answers use an exact BFS
fallback. SVC's approximate representative map is never an authority for
reachability. Targeted closure retains both source and sink trees and can
also use support implications outside its selected sources; both trees
are counted. Node removal is an explicit tree rebuild boundary.

These small parameters make selection, repair and reselection observable
in deterministic tests. They are study choices, not recommendations for
application workloads. The independent oracle uses Floyd-Warshall, not
the candidate's traversal function. Original identities distinguish
parallel edges; deleting one original does not delete its alternatives.

## Native integration boundary

[NativeDynamicReachabilityStudy](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Shared/ComparisonWorkloads/NativeDynamicReachabilityStudy.cs)
reads actual scalar graph identities and original edges through Doka EF
in the Host's explicit RepeatableRead transaction. Before every use it
checks the required mapped Host instance and loads and compares the complete
current-view input. Missing required graph identity is an admission error,
not a false or empty answer. Original-edge changes
are applied to the maintained trees; participation changes rebuild the
owned graph and index. A failed/canceled validation discards the old
index. No assumed transaction identity or context identity substitutes
for freshness evidence.

This is a deliberately expensive safe integration profile. The validation
requires three native reads (required instance admission plus complete
node/edge input) and complete node/edge transport per call,
including warm calls. The original dictionary, two incidence lists,
previous graph, validation arrays, temporary diff dictionary, support
trees, parent records, representative map, rebuild and repair buffers all
belong to its footprint. It cannot establish that a process-local index
is an efficient production replacement for native on-demand execution.

The scalar directed profile does not independently implement mapped-key
collations, arbitrary traversal conditions, temporal semantics or
composed output. Those operations retain the qualified native Graph
reference path. Native composition tests exercise WhereExists, output
filter/projection, both reachability directions, pages and pre-slice
counts as explicitly identified fallback consumers. This is not evidence
that support trees execute those compositions themselves.

The ordinary native process tests start the built .NET 10 experiment executable
as a genuine independent OS process. Fixture credentials travel only in
its environment; the child emits bounded status text. One case loses the
caller acknowledgement after an actual native commit; the result is
resolved by a new native read. Another kills the writer before commit
and checks the database after reconnect. This models process-level lost
acknowledgement, not a claimed injected MySqlConnector network fault.
No process owns or publishes a durable shared closure index in this
profile. Restart reconstructs from authoritative native input.

## Run the study

The study ended with [D-064](../decisions/D-064-dynamic-reachability-study-outcome.md);
its code left the tree, and this document and D-064 keep its results. The
complete study as last run is commit
[a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/tree/a6128b05c815597ca6c695a73baab67538e2fa6c). To run it again, check out that commit and follow
its version of this section: build the solution and the helper
`tests/Doka.EntityFrameworkCore.Graph.MySql.StudyWriter` in Release, run the
Core class `DynamicReachabilityStudyTests` and the native classes
`DynamicReachabilityNativeStudyTests`, `DynamicReachabilityProcessStudyTests`,
`DynamicReachabilityParallelStudyTests`, `DynamicReachabilityOnlineStudyTests`
and `DynamicReachabilityWorkloadTests` with
`DOKA_GRAPH_TEST_TARGET=mariadb123`, selecting the explicit `Lane=Study`
cases.

The tests emitted diagnostic ownership counts, actual validation rows, support
and fallback decisions, SI repairs/rebuilds and seeded topology reports.
The synchronous report retains logical ownership and exact outcomes.
Runtime/allocation measurement is performed by BDN without the independent
oracle in the measured operation. No timing, allocation, throughput or memory value is a pass/fail
gate. Exact answers and lifecycle outcomes are functional assertions.

## Native workload and recovery reports

`DynamicReachabilityWorkloadTests` binds 24 nodes and four distinct
edge layouts: a chain, diamonds with alternative paths, layers with
additional cross-layer edges, and a strongly connected region with
isolated nodes. Read-heavy, balanced and write-heavy mixes each run the
native public reference plus all five study strategies on the same
starting database. Every candidate owns an independent Host transaction;
actual Graph additions/deletions are observed before rollback. Cold
initialization, warm reads, changing sources, actual writes and final
rollback are included in their labeled intervals.

Reports include actual EF command/parameter counts, same-session native
`Bytes_received`/`Bytes_sent`, logical transported identity bytes,
information_schema data/index allocation estimates, graph/support/map
ownership, SI edge updates, rebuild/repair counts, complete logical graph/support/repair ownership. Native byte counters include their
status-probe response and exclude the final rollback message. The three
diagnostic ADO statements are recorded separately from EF interception.
Storage allocation estimates cover the fixture database, not a claimed
exact count of live payload bytes. SQL text and structural counts do not infer native held-row lock identity
or duration. BDN allocation output does not measure database-engine memory.

`DynamicReachabilityOnlineStudyTests` additionally reexecutes the exact
native test assembly as a second OS process, with the same graph and EF
mapping. The child commits the actual public online PrepareCapture or
Activate phase and exits before returning to its Host runner. A fresh
parent context inspects durable state and explicitly performs Abort or
Cleanup, then validates authoritative reachability and executes another
Graph mutation. Exit status alone never chooses activation or cleanup.
Credentials remain in the child's environment. These tests do not
replace the provider's separate online fault/cancellation/commit-proof
qualification.

Parallel-original tests use an actual native multigraph and delete
independently addressed original references. Tracked Host-save tests
cover inserts, endpoint changes, deletion, participation removal and actual
Host node/instance end followed by reintroduction. A missing instance
invalidates the old study index before returning its admission error.
Atomic-group tests compare exact native reachability deltas with complete
initial/final study relations. Restricted traversal uses the native
reference: filtering an unrestricted final reached set would retain
nodes whose only admissible path crossed a forbidden intermediate node.

## Qualification and adoption

The final full native run completed on 2026-11-03 (Europe/Berlin)
with all 77 study cases passing on MariaDB 12.3.3, Doka 10.6.2,
EF Core 10.0.14 and MySqlConnector 2.6.2. They comprise 35 current-view,
15 online/process-phase, twelve workload, ten independent-process and
five parallel-original cases. The twelve study Core cases also passed
in the complete 99,674-case Core run. This qualifies the bounded study
profile, not other engines or arbitrary application graphs.

The complete native run has 3,384 passing cases and two failed known
driver-related controls (Binary16 materialization and unprepared GUIDs
under NO_BACKSLASH_ESCAPES). Neither failure belongs to the study, but
the passing study subset does not turn that full run green. Earlier
mixed-run failures are not the current study outcome.

### Observed native costs

The 12 matched workload cases produce 72 diagnostic reports: six routes
per topology/mix. Each route executes 220 pair calls and 96 actual Graph
write calls in aggregate. Numbers below are totals across those matched
cases, not estimates from isolated support lookups.

| Route | EF commands | Parameters | Server bytes received | Server bytes sent | Support decisions | Residual searches |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Native public reference | 5,284 | 13,080 | 1,882,600 | 1,899,868 | Not applicable | Not applicable |
| Validated C# on-demand | 4,404 | 9,120 | 1,445,680 | 1,856,272 | 0 | 220 |
| Targeted closure | 4,404 | 9,120 | 1,445,680 | 1,856,272 | 202 | 18 |
| SV | 4,404 | 9,120 | 1,445,680 | 1,856,272 | 142 | 78 |
| SVA | 4,404 | 9,120 | 1,445,680 | 1,856,272 | 142 | 78 |
| SVC | 4,404 | 9,120 | 1,445,680 | 1,856,272 | 124 | 96 |

Each validated C# route reads 11,873 native admission/node/original rows
and 195,412 logical identity bytes. All five have identical native IO,
including the C# route with no maintained trees. Consequently these
native IO savings relative to the current public reference cannot be
attributed to supportive vertices or closure. They compare two complete
execution profiles on small scalar graphs. The complete input scan
still grows with graph size on every supported warm answer.

Targeted closure, SV and SVA retain four trees, 30-60 parent entries and
34-64 reached entries after these workloads. SVC retains two trees,
15-30 parents, 17-32 reached entries and either zero or sixteen SCC
representative entries. Every process-local route also owns an original
dictionary and two incidence lists, plus overlapping validation arrays
and diff/repair buffers. All routes execute the same 96 write calls;
ForUpdate SQL counts total 288 per route. These SQL counts are not a
native held-lock inventory. Native database allocation estimates were
49,152 data bytes plus 49,152 index bytes for every reported fixture;
no persistent or temporary study index tables were created.

### Pure algorithm evidence and conclusion

The independent Core oracle establishes exact results for the seeded
160-update stream, original-specific parallel deletion, node lifecycle
and the four named topology workloads. Each named workload asks 1,728
pair questions per strategy. Targeted closure answers 1,025-1,581 via
its support state; SV/SVA answer 1,054-1,573 and SVC answers 545-1,213.
The remainder uses exact residual search. Runtime/allocation tradeoffs require the isolated pure and native BDN cases;
these functional oracle intervals do not establish an allocation winner.

The short native workloads perform at most twelve edge updates per
fresh index, below the reselection interval of 64. Thus equal SV/SVA
native counts do not measure an advantage from periodic adjustment.
That adjustment is exercised by the longer seeded Core stream. No
native reselection-speed claim follows from the short workload results.

The study demonstrates exact C# feasibility and a working, safe
current-view integration profile with explicit native fallback. It does
not demonstrate that a maintained production index is preferable. The
current process-local integration buys freshness by rereading the full
input. Native transfer is O(n + m) per call; sorted complete identity
comparison and diff buffers add their own work. Support lookup savings
do not remove that native work or subsequent SI repair/rebuild costs. Retain the
on-demand product default. A later adoption decision needs a concrete
workload and either acceptance of this complete validation cost or a
separately qualified all-writer version/capture/publication contract.
See [D-064](../decisions/D-064-dynamic-reachability-study-outcome.md).

The decision template keeps four questions separate:

1. Do independent algorithm oracles establish exact answers under updates?
2. Does the actual native integration preserve current Host views,
   executed own changes, all relevant writers, rollback and recovery?
3. Which complete operations use support state, and which explicitly use
   the native reference fallback?
4. Do complete cold/warm workloads justify the additional graph copies,
   transport, validation, maintenance and ownership surface?

This integration profile requires a complete native node/edge read even
for a warm supported Boolean answer. A constant-time support lookup
therefore does not imply constant-time native execution or a product
advantage. Its concrete safe-freshness mechanism and measured costs
must appear alongside the pure algorithm results. None of SV, SVA, SVC
or targeted closure is automatically selected as a production index.

The concrete maintenance change scenario is adding another identity
component. The native input qualification and canonical graph identity
must change together; the paper-derived support rules and tree
maintenance remain shared. A future durable integration would additionally
need a proven all-writer version/capture contract and publication/recovery
ownership. Full input validation avoids inventing that guarantee, while
exposing its transport and maintenance costs.

## Primary sources

- [Hanauer, Henzinger and Schulz: Faster Fully Dynamic Transitive Closure in Practice, SEA 2020](https://drops.dagstuhl.de/storage/00lipics/lipics-vol160-sea2020/LIPIcs.SEA.2020.14/LIPIcs.SEA.2020.14.pdf),
  section 3.2. Support selection, current support implications and an
  exact residual search are separate responsibilities. Retrieved 2026-11-02.
- [Hanauer, Henzinger and Schulz: Fully Dynamic Single-Source Reachability in Practice, authors' v3](https://arxiv.org/pdf/1905.01216),
  section 3.2. Tree-edge identity, affected-subtree repair and the
  rebuild threshold define the selected SI procedure. Retrieved 2026-11-02.
