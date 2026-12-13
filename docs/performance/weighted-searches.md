# Exact weighted reference and comparison paths

## Runtime and allocation evidence

The [BDN measurement contract](../../benchmarks/README.md)
defines separate .NET 10 runtime/allocation workloads. Build/discovery, Dry
execution and repeated measurements are separate evidence gates; see the
current repair status. xUnit retains structural and
correctness controls. Historical tables retain their source scope; superseded
one-shot timing/GC samples do not justify a performance ranking or decision.

The public weighted contract remains exact native `long` or `decimal`
cost, followed by the minimum edge count. Internal comparison choices
travel on the actual operation. They are not process-global switches,
or public cost plugins. Unrestricted signed EF searches use a FIFO worklist
with reverse relevance. Explicit reference comparisons retain complete rounds.
For eligible nonnegative columns a same-view existence query checks for invalid
values even on unvisited edges. Suspect data requires ordered validation before
search so that an early hit cannot suppress a cost error.

## Shared ownership

`GraphCostRules` owns missing/sign validation. `IGraphCostArithmetic`
owns import, exact addition/subtraction/comparison and final projection.
`GraphWeightedState` owns immutable label versions, the current-node map
and queued aliases. The shared label arena retains predecessor versions;
updating a priority never edits a path that already refers to an older
version. Every native provider dispatches through the same weighted
traversal. Native readers own identity, admission and their bounded rows.

The comparison selector is intentionally internal. The native fixtures
invoke the public cost methods with an explicit operation-local selector,
so they exercise the real database reader and result path. Core oracles
separately enumerate simple paths and relevant simple cycles from raw
original-edge facts. Neither a successful native query nor agreement
between two related solvers replaces that independent oracle.

## V06: two-sided nonnegative pair search

The candidate runs forward and reverse Dijkstra under the same source,
view and budget. Both queues order the exact pair `(cost, hops)`.
Each accepted edge adds a nonnegative cost and one hop. The sum of the
minimum open priorities is therefore a lower bound for every route that
has not yet crossed the two frontiers. Search closes when that bound is
no better than the best complete meeting route. A zero-cost edge still
increases hops, so it does not invalidate the secondary optimum.

Meeting points retain two immutable label aliases. After proof, the
reverse suffix is appended to the forward witness with its original edge
identity and reversed traversal flag. Exact subtraction recovers each
suffix edge cost; it does not project or round an intermediate total.
The reverse state, meeting aliases and both queues share the same
retained-state budget and cleanup boundary.

This path applies to static nonnegative pairs. It does not establish
bidirectional support for signed cycles, result sets or temporal journeys.
The complete native nonnegative-cost qualification still runs before
early success, including a zero-edge self result.

## V07: relevance integrated with signed search

The reference completes reverse reachability from the target before
signed relaxation. The candidate instead proves structural reachability
to the target when an encountered node first requires an answer. A
successful structural search may stop early; a negative answer requires
completed exhaustion. These exact Boolean answers are cached only in
the current operation and use the same source/view/admission/budget.

Cost validation follows relevance. Consequently a missing cost or negative
cycle on a branch that cannot reach the target cannot turn into a
spurious signed failure. There is no compulsory complete forward or
reverse prepass. The tradeoff is potentially repeated structural work
for distinct encountered nodes. Cached negative answers require the
existing stable-read-view contract; they are not reusable across calls.

## V08: completed rounds and FIFO worklists

The reference reads a completed input map while producing the next
Bellman-Ford round. The candidate queues changed nodes in FIFO order and
suppresses duplicate queued anchors. It requeues both strict cost
improvements and equal-cost hop improvements. Current labels are always
immutable arena versions, including a label held by an active expansion.

Negative-cycle detection is a witness proof, not an enqueue threshold.
Before accepting an extension, the candidate follows the immutable parent
chain. If the same canonical node already occurs with a strictly larger
accumulated cost, the extension closes an actual negative walk. Its
source reachability follows from the witness; target relevance was
separately proved before cost relaxation. With no such cycle, only
strict lexicographic improvements are retained and the fair worklist
reaches a fixed point. Zero-cost cycles cannot improve the hop count.

The worklist can use the completed reverse relation or integrated exact
relevance, allowing those two comparison axes to be exercised separately.
Both queue anchors and their suppression entries are counted. Cleanup
retains a primary read failure and any independent disposal failure.
An explicit reservation ledger also covers partial publication. Dequeue
removes the suppression entry before transferring the queue record, so a
throwing Host comparer leaves ownership intact. Failed publication is
cleaned without another Host comparer call; the original failure remains
visible and unrelated execution reservations remain untouched.

## V09: exact and compact arithmetic in complete searches

The reference stores `BigInteger` integer or coefficient/scale values.
The compact candidate starts with checked `Int128` coefficients and
promotes before overflow, preserving the exact original operands.
Decimal alignment, equality and final native projection remain shared
rules. An out-of-range prefix can compensate later; only the selected
finite winner must fit the public result type.

A mixed-scale path containing `decimal.MaxValue`, a scale-28 fraction
and `-decimal.MaxValue` exercises promotion in an actual search. Final
range failures remain failures; the solver does not choose a worse path
just because its total is easier to represent. Ordinary feasible native
`long` paths need not overflow an `Int128` accumulator. Standalone
arithmetic boundary tests and actual decimal-search promotion therefore
provide distinct evidence.

Compact states contain fixed-width and widened fields plus a tag.
Fewer large coefficients do not imply narrower labels. Optional
diagnostics report the actual inline value, label and priority sizes
alongside allocations and owned backing capacity.

## V10: duplicate records and indexed update

The reference retains immutable duplicate priority records and retires
stale versions when popped. The candidate retains at most one heap entry
per open canonical node. A position dictionary and one mutable handle
locate that entry. Heap swaps update handles without rehashing Host keys.
The queue entry, dictionary entry and handle are three separately counted
records. This representation trades stale entries for map/handle work and
allocation; it is not inherently a smaller choice.

Replacing an entry acquires the new immutable label alias before retiring
the old one. Dequeue retires the position entry and handle while the
queue alias remains held by the active expansion. Failure cleanup drains
labels without hashing keys, so a failed native comparer cannot prevent
the remaining aliases from being retired.

## V11 interaction and diagnostic limits

When explicitly enabled, weighted searches offer future queued anchors
to the existing bounded prefetch reader. Only raw native candidate
addresses may be loaded before demand. Cost validation, admission and
transition charging remain at actual consumption. No iterator or
prefetch collector is allocated by this hook when the source disables it.

The comparison fixtures report source opens/reads/projections, actual
native command count where observed, exact owner-record peaks, arena/map/
frontier backing capacities and cleanup to zero. Runtime and managed
allocation comparisons use the dedicated BDN weighted cases. Inline widths
exclude object headers, arena administration, referenced Host keys and
possibly shared `BigInteger` backing arrays. These numbers are not an
isolated process-RAM measurement or an estimate of native optimizer work.

All weighted candidates remain operation-local: they introduce no durable
graph copy, schema, index or independent rebuild obligation. Their native
input and existing adjacency/Host maintenance costs still belong to the
complete operation comparison. No CPU, wallclock, throughput, allocation
or RAM threshold is a build, local-test or CI gate.

## Recorded local observations

The 2026-11-03 .NET 10 evidence snapshot contains 99,674 passing Core
cases, including 32,768 signed candidate oracle cases, 5,832 two-sided
weighted oracle cases, 1,458 indexed nonnegative oracle cases and 34
weighted boundary/ownership cases. Native weighted and structural
candidate cases passed on MariaDB 10.11/11.4/11.8/12.3, MySQL 8.4/9.7,
SQLite memory/file profiles and PostgreSQL 15/16/17/18. These are results for those executed artifacts and
inputs; they do not declare every provider or the whole solution green.

On the 22-node/40-edge Core nonnegative input, all four arithmetic/frontier
selections performed 21 cost-source opens, 51 reads, 40 projected rows
and 80 transition examinations including full cost qualification. Exact
and compact duplicate-frontier selections peaked at 87 owned records;
indexed selections peaked at 108. Indexed storage reduced arena capacity
from 64 to 32 while introducing position/handle storage. Exact inline
value/label/priority sizes were 16/40/24 bytes; compact sizes were
48/72/56. The corresponding native generic instantiations reported
16/48/24 and 48/80/56. Compact coefficients therefore do not imply
narrower labels. All owner and active-capacity ledgers finished at zero.

Each native weighted row below covers four public terminals: nonnegative
long, nonnegative decimal, signed finite and relevant negative-cycle
queries. The record peak belongs only to the observed integer terminal.
Joint MySQL/MariaDB weighted fixtures use four nodes/six edges; portable profiles use six nodes/six
edges. These are separate fixtures, so cross-engine counts are not a
controlled provider ranking. All twelve strategy selections passed on
each listed profile, including compact combinations omitted from this
table. Every indexed selection asserted an actual replacement.

| Profile | Selection | EF bundle commands | Native starts | Integer record peak | PG bytes written/read |
| --- | --- | --- | --- | --- | --- |
| mariadb1011 | Reference | 81 | not emitted | 144 | - |
| mariadb1011 | Worklist | 73 | not emitted | 144 | - |
| mariadb1011 | IntegratedRelevance | 76 | not emitted | 144 | - |
| mariadb1011 | IndexedFrontier | 81 | not emitted | 149 | - |
| mariadb1011 | Bidirectional | 81 | not emitted | 152 | - |
| mariadb1011 | IndexedFrontier, Bidirectional | 81 | not emitted | 161 | - |
| mariadb114 | Reference | 81 | not emitted | 144 | - |
| mariadb114 | Worklist | 73 | not emitted | 144 | - |
| mariadb114 | IntegratedRelevance | 76 | not emitted | 144 | - |
| mariadb114 | IndexedFrontier | 81 | not emitted | 149 | - |
| mariadb114 | Bidirectional | 81 | not emitted | 152 | - |
| mariadb114 | IndexedFrontier, Bidirectional | 81 | not emitted | 161 | - |
| mariadb118 | Reference | 81 | not emitted | 144 | - |
| mariadb118 | Worklist | 73 | not emitted | 144 | - |
| mariadb118 | IntegratedRelevance | 76 | not emitted | 144 | - |
| mariadb118 | IndexedFrontier | 81 | not emitted | 149 | - |
| mariadb118 | Bidirectional | 81 | not emitted | 152 | - |
| mariadb118 | IndexedFrontier, Bidirectional | 81 | not emitted | 161 | - |
| mariadb123 | Reference | 81 | not emitted | 144 | - |
| mariadb123 | Worklist | 73 | not emitted | 144 | - |
| mariadb123 | IntegratedRelevance | 76 | not emitted | 144 | - |
| mariadb123 | IndexedFrontier | 81 | not emitted | 149 | - |
| mariadb123 | Bidirectional | 81 | not emitted | 152 | - |
| mariadb123 | IndexedFrontier, Bidirectional | 81 | not emitted | 161 | - |
| mysql84 | Reference | 81 | not emitted | 144 | - |
| mysql84 | Worklist | 73 | not emitted | 144 | - |
| mysql84 | IntegratedRelevance | 76 | not emitted | 144 | - |
| mysql84 | IndexedFrontier | 81 | not emitted | 149 | - |
| mysql84 | Bidirectional | 81 | not emitted | 152 | - |
| mysql84 | IndexedFrontier, Bidirectional | 81 | not emitted | 161 | - |
| mysql97 | Reference | 81 | not emitted | 144 | - |
| mysql97 | Worklist | 73 | not emitted | 144 | - |
| mysql97 | IntegratedRelevance | 76 | not emitted | 144 | - |
| mysql97 | IndexedFrontier | 81 | not emitted | 149 | - |
| mysql97 | Bidirectional | 81 | not emitted | 152 | - |
| mysql97 | IndexedFrontier, Bidirectional | 81 | not emitted | 161 | - |
| postgres15 | Reference | 77 | 145 | 144 | 83750/319262 |
| postgres15 | Worklist | 69 | 135 | 144 | 74951/316423 |
| postgres15 | IntegratedRelevance | 72 | 138 | 144 | 78091/317424 |
| postgres15 | IndexedFrontier | 77 | 145 | 149 | 83707/319245 |
| postgres15 | Bidirectional | 77 | 145 | 152 | 83919/319641 |
| postgres15 | IndexedFrontier, Bidirectional | 77 | 145 | 161 | 83919/319641 |
| postgres16 | Reference | 77 | 145 | 144 | 83750/319262 |
| postgres16 | Worklist | 69 | 135 | 144 | 74951/316423 |
| postgres16 | IntegratedRelevance | 72 | 138 | 144 | 78091/317424 |
| postgres16 | IndexedFrontier | 77 | 145 | 149 | 83707/319245 |
| postgres16 | Bidirectional | 77 | 145 | 152 | 83919/319641 |
| postgres16 | IndexedFrontier, Bidirectional | 77 | 145 | 161 | 83919/319641 |
| postgres17 | Reference | 77 | 145 | 144 | 83750/319262 |
| postgres17 | Worklist | 69 | 135 | 144 | 74951/316423 |
| postgres17 | IntegratedRelevance | 72 | 138 | 144 | 78091/317424 |
| postgres17 | IndexedFrontier | 77 | 145 | 149 | 83707/319245 |
| postgres17 | Bidirectional | 77 | 145 | 152 | 83919/319641 |
| postgres17 | IndexedFrontier, Bidirectional | 77 | 145 | 161 | 83919/319641 |
| postgres18 | Reference | 77 | 145 | 144 | 83750/319262 |
| postgres18 | Worklist | 69 | 135 | 144 | 74951/316423 |
| postgres18 | IntegratedRelevance | 72 | 138 | 144 | 78091/317424 |
| postgres18 | IndexedFrontier | 77 | 145 | 149 | 83707/319245 |
| postgres18 | Bidirectional | 77 | 145 | 152 | 83919/319641 |
| postgres18 | IndexedFrontier, Bidirectional | 77 | 145 | 161 | 83919/319641 |
| sqlite | Reference | 77 | 153 | 144 | - |
| sqlite | Worklist | 69 | 143 | 144 | - |
| sqlite | IntegratedRelevance | 72 | 146 | 144 | - |
| sqlite | IndexedFrontier | 77 | 153 | 149 | - |
| sqlite | Bidirectional | 77 | 153 | 152 | - |
| sqlite | IndexedFrontier, Bidirectional | 77 | 153 | 161 | - |
| sqlite-memory | Reference | 77 | 153 | 144 | - |
| sqlite-memory | Worklist | 69 | 143 | 144 | - |
| sqlite-memory | IntegratedRelevance | 72 | 146 | 144 | - |
| sqlite-memory | IndexedFrontier | 77 | 153 | 149 | - |
| sqlite-memory | Bidirectional | 77 | 153 | 152 | - |
| sqlite-memory | IndexedFrontier, Bidirectional | 77 | 153 | 161 | - |

EF interceptor counts omit direct ADO operations. SQLite starts come
from the actual native connection trace and classify statements;
PostgreSQL starts/stops and protocol bytes come from a fixture-isolated
Npgsql data source, including direct ADO. PostgreSQL rows above had equal
starts/stops and zero observed failures. The joint MySQL/MariaDB weighted fixture emits
only EF counts; no complete native command or protocol count is inferred
for that fixture. These observations do not measure physical pages, optimizer work,
locks or database-engine memory.

Isolating signed relevance compares Worklist with IntegratedRelevance:
the latter also runs the worklist and added three EF-observed commands
on these inputs. Comparing either with Reference changes the signed
solver as well. Two-sided weighted search retained the same observed
bundle command count here while raising integer record ownership from
144 to 152. The indexed variant raised it to 149, or 161 together with
two-sided search. This input provides no universal selection rule.

Structural V06/V11 controls separately execute full pair operations,
including positive/negative answers, exact hop witnesses, native
identities, temporary/installed ownership and cleanup. The following
wide/deep rows report reference/candidate values. Joint MySQL/MariaDB profiles have 259 nodes,
262 originals and a 66-hop main pair; portable profiles have 183 nodes,
183 originals and a 22-hop pair. Joint-provider rows select the main reachable
pair; each fixture also checks unreachable and short pairs. Different
fixtures must not be compared as equal engine workloads.

| Profile | Candidate | Workspace | EF commands R/C | Native starts R/C | Record peak R/C | Acquisitions R/C |
| --- | --- | --- | --- | --- | --- | --- |
| mariadb1011 | bidirectional | installed | 825/205 | -/- | 647/586 | 36356/18470 |
| mariadb1011 | bidirectional | temporary | 816/205 | -/- | 646/586 | 36355/18470 |
| mariadb1011 | prefetch | installed | 825/401 | -/- | 647/523 | 36356/43950 |
| mariadb1011 | prefetch | temporary | 816/401 | -/- | 646/523 | 36355/43950 |
| mariadb114 | bidirectional | installed | 825/205 | -/- | 647/586 | 36356/18470 |
| mariadb114 | bidirectional | temporary | 816/205 | -/- | 646/586 | 36355/18470 |
| mariadb114 | prefetch | installed | 825/401 | -/- | 647/523 | 36356/43950 |
| mariadb114 | prefetch | temporary | 816/401 | -/- | 646/523 | 36355/43950 |
| mariadb118 | bidirectional | installed | 825/205 | -/- | 647/586 | 36356/18470 |
| mariadb118 | bidirectional | temporary | 816/205 | -/- | 646/586 | 36355/18470 |
| mariadb118 | prefetch | installed | 825/401 | -/- | 647/523 | 36356/43950 |
| mariadb118 | prefetch | temporary | 816/401 | -/- | 646/523 | 36355/43950 |
| mariadb123 | bidirectional | installed | 825/205 | -/- | 647/586 | 36356/18470 |
| mariadb123 | bidirectional | temporary | 816/205 | -/- | 646/586 | 36355/18470 |
| mariadb123 | prefetch | installed | 825/401 | -/- | 647/523 | 36356/43950 |
| mariadb123 | prefetch | temporary | 816/401 | -/- | 646/523 | 36355/43950 |
| mysql84 | bidirectional | installed | 825/205 | -/- | 647/586 | 36356/18470 |
| mysql84 | bidirectional | temporary | 816/205 | -/- | 646/586 | 36355/18470 |
| mysql84 | prefetch | installed | 825/401 | -/- | 647/523 | 36356/43950 |
| mysql84 | prefetch | temporary | 816/401 | -/- | 646/523 | 36355/43950 |
| mysql97 | bidirectional | installed | 825/205 | -/- | 647/586 | 36356/18470 |
| mysql97 | bidirectional | temporary | 816/205 | -/- | 646/586 | 36355/18470 |
| mysql97 | prefetch | installed | 825/401 | -/- | 647/523 | 36356/43950 |
| mysql97 | prefetch | temporary | 816/401 | -/- | 646/523 | 36355/43950 |
| postgres15 | bidirectional | installed | 273/71 | 376/76 | 581/476 | 32916/6634 |
| postgres15 | bidirectional | temporary | 273/71 | 363/76 | 581/476 | 32916/6634 |
| postgres15 | prefetch | installed | 273/229 | 376/234 | 581/456 | 32916/27490 |
| postgres15 | prefetch | temporary | 273/229 | 363/234 | 581/456 | 32916/27490 |
| postgres16 | bidirectional | installed | 273/71 | 376/76 | 581/476 | 32916/6634 |
| postgres16 | bidirectional | temporary | 273/71 | 363/76 | 581/476 | 32916/6634 |
| postgres16 | prefetch | installed | 273/229 | 376/234 | 581/456 | 32916/27490 |
| postgres16 | prefetch | temporary | 273/229 | 363/234 | 581/456 | 32916/27490 |
| postgres17 | bidirectional | installed | 273/71 | 376/76 | 581/476 | 32916/6634 |
| postgres17 | bidirectional | temporary | 273/71 | 363/76 | 581/476 | 32916/6634 |
| postgres17 | prefetch | installed | 273/229 | 376/234 | 581/456 | 32916/27490 |
| postgres17 | prefetch | temporary | 273/229 | 363/234 | 581/456 | 32916/27490 |
| postgres18 | bidirectional | installed | 273/71 | 376/76 | 581/476 | 32916/6634 |
| postgres18 | bidirectional | temporary | 273/71 | 363/76 | 581/476 | 32916/6634 |
| postgres18 | prefetch | installed | 273/229 | 376/234 | 581/456 | 32916/27490 |
| postgres18 | prefetch | temporary | 273/229 | 363/234 | 581/456 | 32916/27490 |
| sqlite | bidirectional | installed | 273/71 | 368/79 | 581/476 | 32916/6634 |
| sqlite | bidirectional | temporary | 273/71 | 354/79 | 581/476 | 32916/6634 |
| sqlite | prefetch | installed | 273/229 | 368/237 | 581/456 | 32916/27490 |
| sqlite | prefetch | temporary | 273/229 | 354/237 | 581/456 | 32916/27490 |
| sqlite-memory | bidirectional | installed | 273/71 | 368/79 | 581/476 | 32916/6634 |
| sqlite-memory | bidirectional | temporary | 273/71 | 354/79 | 581/476 | 32916/6634 |
| sqlite-memory | prefetch | installed | 273/229 | 368/237 | 581/456 | 32916/27490 |
| sqlite-memory | prefetch | temporary | 273/229 | 354/237 | 581/456 | 32916/27490 |

Every reported acquisition count equals its release count. On the
MariaDB main pair, prefetch reduced commands and peak retained records
but increased cumulative acquisitions from about 36,356 to 43,950.
This is additional ownership churn, not a free reduction. Small two-sided
controls can increase peak records while reducing commands. PostgreSQL
wide/deep native protocol observations were:

| Profile | Candidate | Workspace | Bytes written R/C | Bytes read R/C |
| --- | --- | --- | --- | --- |
| postgres15 | bidirectional | installed | 167716/60144 | 60800/31293 |
| postgres15 | bidirectional | temporary | 169554/60144 | 58312/31293 |
| postgres15 | prefetch | installed | 167716/94376 | 60800/44137 |
| postgres15 | prefetch | temporary | 169554/94376 | 58312/44137 |
| postgres16 | bidirectional | installed | 167716/60144 | 60800/31293 |
| postgres16 | bidirectional | temporary | 169554/60144 | 58312/31293 |
| postgres16 | prefetch | installed | 167716/94376 | 60800/44137 |
| postgres16 | prefetch | temporary | 169554/94376 | 58312/44137 |
| postgres17 | bidirectional | installed | 167716/60144 | 60800/31293 |
| postgres17 | bidirectional | temporary | 169554/60144 | 58312/31293 |
| postgres17 | prefetch | installed | 167716/94376 | 60800/44137 |
| postgres17 | prefetch | temporary | 169554/94376 | 58312/44137 |
| postgres18 | bidirectional | installed | 167716/60144 | 60800/31293 |
| postgres18 | bidirectional | temporary | 169554/60144 | 58312/31293 |
| postgres18 | prefetch | installed | 167716/94376 | 60800/44137 |
| postgres18 | prefetch | temporary | 169554/94376 | 58312/44137 |

The functional fixture retains logical capacities and exact owner balances.
BDN owns runtime/allocation measurement; its managed allocation output is not
database memory or a process peak. No hardware-sensitive gate is introduced.

## Maintenance, qualification and retained defaults

| Change scenario | Authoritative owner and comparison consequence |
| --- | --- |
| Add direction-dependent costs | Requalify shared reverse-weight dispatch and witness reconstruction; V06 does not duplicate cost semantics in providers. Both state arenas/frontiers and suffix work count. |
| Change admission or read views | The shared source contract remains authoritative. V07's exact relevance cache is request-local; changed admission must not reuse answers from another view. |
| Change cost/hop ordering | Shared weighted comparison changes once. V08 retains immutable ancestry, queue suppression and partial-publication cleanup; a raw enqueue threshold is not a negative-cycle proof. |
| Add numeric profiles | Shared decoding, scale and final projection plus the arithmetic binding own the rules. V09 compares larger inline payloads, promotion and backing storage, not arithmetic alone. |
| Expand state beyond node identity | V10's indexed key must be requalified; node-only handles do not silently become journey-state handles. Entry, dictionary and handle ownership remain separate. |
| Add native identity components | V11's shared candidate-address projection/cache must preserve complete coordinates. Unused reads, prefetch buffers, admission at consumption and cleanup all count. |

The candidates introduce operation-local search state, not durable graph
copies or separate rebuild obligations. Authoritative tables, configured
adjacency and installed workspace schema/index costs remain part of a
complete application workload. Static nonnegative pair qualification
bounds V06; signed relevance/cycle rules remain explicit. V11 loads raw
candidate rows early and performs admission, cost validation and
transition charging only on consumption. Disabled prefetch adds no
collector. Exact references remain the normal selection; unsupported or
unqualified combinations do not acquire a guessed optimization.

Executable evidence and reproduction inputs are maintained in:

- [Independent weighted oracles](../../tests/Doka.Graph.Tests/Paths/GraphCostOracleTests.cs).
- [Weighted ownership and representation controls](../../tests/Doka.Graph.Tests/Paths/GraphWeightedCandidateTests.cs).
- [Joint-provider weighted consumers](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphWeightedCandidateNativeTests.cs).
- [Portable weighted consumers](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderWeightedCandidateTests.cs).
- [Portable structural/native command comparisons](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderStructuralComparisonTests.cs).

Fixture presence is not evidence that an unexecuted engine/version passed.
