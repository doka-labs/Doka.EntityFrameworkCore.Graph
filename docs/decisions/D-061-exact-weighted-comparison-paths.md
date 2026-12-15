---
id: D-061
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Exact weighted reference and qualified operation-local comparison paths"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-061 -- Preserve exact weighted rules across productive comparison paths

## Context and Problem Statement

V06 requires a qualified two-sided static pair candidate. V07-V10 require
integrated signed target relevance, worklist relaxation, losslessly
widening arithmetic and an indexed frontier alongside their references.
Arithmetic helpers and isolated queue tests do not meet these obligations:
the actual public native query must consume the selected mechanism.

All paths must preserve cost-then-hop ordering, original-edge witnesses,
target-relevant negative-cycle meaning, the same native source/view and
one shared work/retained/time budget. A candidate cannot silently replace
missing values, round intermediate sums, mutate predecessor history or
classify a negative cycle by an unproved queue-count threshold.

## Decision Drivers

- Keep missing/sign, numeric, admission and identity rules in their existing shared owners.
- Preserve independently executable references and an independent path/cycle oracle.
- Keep candidate selection local to the actual request; allocate no ordinary diagnostic collector.
- Prove relevant negative cycles and finite optimal witnesses, including zero weights and equal costs.
- Include complete source reads, label history, maps, queues, indexes, handles and cleanup in comparisons.
- Keep measurements diagnostic with no hardware-dependent timing, allocation or RAM gate.

## Considered Options

- Replace the reference globally with a single preferred candidate
- Retain exact references and compose qualified mechanisms on the actual operation
- Build separate candidate engines with independent numeric and native-reader rules

## Decision Outcome

Chosen option: "Retain exact references and compose qualified mechanisms on the actual operation",
because it satisfies the accepted comparison obligation while keeping one
authority for cost meaning and exposing each representation's real costs.
Internal immutable algorithm options travel through the effective query
binding. Normal selection retains the references. This record neither
changes the public cost types nor claims a universal performance winner.

### Consequences

- Good, because native providers consume the same algorithms, arithmetic and immutable label owners.
- Good, because direct comparisons can isolate arithmetic, queue and relevance choices without a global switch.
- Bad, because qualified alternate mechanisms and their failure boundaries require maintained tests and documentation.
- Bad, because compact records can be wider and indexed handles or repeated relevance searches can increase total cost.

### Confirmation

Core candidate tests compare signed outcomes, exact costs, hop minima and
original-edge continuity against independent simple-path and relevant-cycle
enumeration. Required cases include source/target equality, reverse
orientation, zero-cost cycles, equal-cost hop improvements, irrelevant
missing values/cycles, relevant negative cycles and compensated decimal
prefixes that require coefficient promotion. The two-sided candidate is
checked in both orientations with duplicate and indexed frontiers.

Adversarial ownership cases preserve original read and independent
cleanup exceptions, release states after budget exhaustion, and drain an
indexed owner even when its key comparer fails during dequeue. Optional
owner observations must finish valid with zero retained records and zero
active-owner backing capacity. No numeric resource peak is a performance
threshold.

Native fixtures select the mechanisms through actual public weighted
queries on the same Host read view and validate native exact values,
cost/hop winners, negative-cycle relevance, empty tracking and Host
transaction identity. Execution evidence is separate from fixture
presence. Current source inclusion alone does not assert that a specific
engine/version combination or the entire product has passed.

A local .NET 10 execution on 2026-11-02 completed 99,674 Core cases with
99,674 passes, including the weighted independent oracles, decimal
promotion and persistent-comparer ownership regressions. The joint native
run completed 116 cases with 116 passes; its `mariadb123` weighted case
executed twelve strategy selections and four public terminals per
selection. These results belong to those recorded binaries and targets.
They are not proof for a later rebuild or an unexecuted provider matrix.

## Pros and Cons of the Options

### Replace the reference globally with a single preferred candidate

- Good, because one selected execution path would remove internal strategy dispatch from normal execution.
- Bad, because a single workload cannot justify removing the agreed reference or adopting every candidate universally.

### Retain exact references and compose qualified mechanisms on the actual operation

- Good, because each candidate has a productive native consumer and shares exact semantic rule owners.
- Good, because independent selection permits matched comparisons with the same original data and view.
- Bad, because each meaningful combination needs proof and regression coverage instead of relying on one green helper test.

### Build separate candidate engines with independent numeric and native-reader rules

- Good, because independently built experiments could explore different internal structures without editing shared owners.
- Bad, because duplicated cost, equality, admission and failure semantics can drift and would require repeated corrections.

## More Information

### Two-sided lower bound and immutable joins

The nonnegative candidate orders both frontiers by the exact pair
`(cost, hops)`. Edge extension adds a nonnegative cost and one hop, so
lexicographic order is preserved by addition. Minimum open priorities
bound the not-yet-settled prefixes and suffixes. A stored meeting route is
an actual upper bound, even when one constituent label is still tentative.
When the sum of open minima is no better than that route, no unjoined
route can improve the chosen optimum. Exhausting one frontier also closes
its complete reachable side.

The meeting owner retains two fixed label aliases. It appends the proved
reverse suffix only after search termination, flips the traversal flag
and preserves each original edge identity. Exact subtraction obtains a
suffix edge's value from its two immutable accumulated costs. It does not
project an intermediate result or infer an edge from endpoint equality.
Signed costs and journeys do not inherit this nonnegative qualification.

### Worklists and a negative-cycle witness

The signed worklist is FIFO and suppresses duplicate queued anchors.
Every genuine lexicographic improvement requeues its node, including a
hop-only improvement. An active label retains its immutable parent chain
while map replacements release their own aliases.

The owner retains an explicit reservation ledger across partial queue/index
publication. Suppression removal precedes queue transfer. A failing Host
comparer therefore leaves existing ownership intact, and final cleanup
clears both stores and releases the ledger without invoking that comparer
again. Unrelated execution reservations are not inferred from queue size
or included in the owner's release.

If an extension reaches a node already on that chain with a strictly
lower accumulated cost, the intervening closed walk has negative cost.
The chain proves source reachability and the separately established
relevance answer proves that the walk can reach the target. This is
sufficient for no finite minimum, regardless of the number of queue
insertions.

Conversely, a repeated-node extension with positive closed-walk cost
cannot improve that node's already no-worse current label. A zero-cost
closed walk adds hops and cannot improve the secondary order. Without a
relevant negative cycle, accepted labels therefore have simple improving
paths in a finite graph. There are finitely many such paths, so a fair
worklist reaches its exact fixed point. No heuristic numeric queue limit
is used as a proof.

### Integrated relevance and source access

The completed reverse relation remains the reference. Integrated relevance
performs an exact structural search for an encountered node only when its
answer is first required. Success can stop at a target witness; false
requires complete exhaustion. The cache belongs to one operation and
does not outlive its qualified source/view. Cost validation follows this
answer, preserving irrelevant missing-value and negative-cycle behavior.

Integrated relevance uses the worklist because it has no precomputed
global relevance cardinality. To isolate V07, compare worklist plus
completed relevance with worklist plus integrated relevance. To isolate
V08, compare completed rounds with worklists under the same completed
relevance relation. Each nested structural search and its retained cache
consume the original execution budget. Source cursors return closed-reader
batches before that nested search; no overlapping native reader is allowed.
Repeated structural work for different encountered nodes remains a real
candidate cost, not a hidden free lookup.

### Representation and lifetime ownership

Compact arithmetic delegates native decoding, scale alignment and final
projection to the existing authoritative rules. Checked fixed-width
operations widen before overflow using the original operands. A final
range error remains visible even when another worse path would fit.

The indexed queue retains one heap entry, one position-dictionary entry
and one mutable handle per open node. Swaps change handle positions
without invoking Host key hashing. Updates acquire the new immutable
label alias before releasing the old one. Dequeue transfers the heap
alias to active expansion while retiring the position entry and handle.
Final cleanup can drain labels without hashing keys. Both that extra
handle cost and the duplicate reference's stale-entry cost are measured.

Map alias clearing and owner disposal are distinct. Completed rounds and
final disposal retire each map owner, including its observed backing
capacity, rather than only clearing its entries. Diagnostics allocate
their existing collector only on explicit request. Inline widths exclude
headers, referenced Host keys and potentially shared coefficient arrays;
runtime/allocation observations follow the isolated BDN contract. These limits
prevent owner slots from being presented as exact isolated process RAM.

### Maintenance and change scenario

A new numeric rule is changed in the arithmetic authority and consumed by
both references and candidates. A new cost admissibility rule remains in
the cost projection/validation owner. Adding an original edge-identity
component changes native projection and witness identity binding, not a
separate copy of each solver's equality semantics. The alternate
frontiers and relevance owners maintain only operation-local state;
they introduce no persistent graph copy or independent schema/rebuild
procedure. Native input and existing derived-adjacency maintenance still
belong to the total-footprint comparison.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- Matched native workloads support changing a qualified production selection policy.
- A new numeric profile or direction-dependent cost requires a new algebraic qualification.
- A future read source retains a live native reader across a returned batch.
- A new state key contains more than the canonical node and changes indexed-frontier identity.
- Native equality or traversal admission becomes request-origin dependent.
- Diagnostic evidence shows handle allocations, repeated relevance searches or compact width dominate total costs.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Recorded local Core and scoped native execution outcomes; no approval or default change is implied.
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

- [Weighted traversal and native arithmetic binding](../../src/Doka.Graph/Paths/GraphCostTraversal.cs).
- [Native cost terminal dispatch](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/GraphRelationalQueryExecutor.Costs.cs).
- [Worklist and witness proof](../../src/Doka.Graph/Paths/GraphWorklistCostSearch.cs).
- [Integrated relevance](../../src/Doka.Graph/Paths/GraphIntegratedCostRelevance.cs).
- [Two-sided weighted search](../../src/Doka.Graph/Paths/GraphBidirectionalCostSearch.cs).
- [Immutable weighted owner](../../src/Doka.Graph/Paths/GraphWeightedState.cs).
- [Indexed frontier](../../src/Doka.Graph/Paths/GraphIndexedFrontier.cs).
- [Independent oracle](../../tests/Doka.Graph.Tests/Paths/GraphCostOracleTests.cs).
- [Owner and failure probes](../../tests/Doka.Graph.Tests/Paths/GraphWeightedCandidateTests.cs).
- [Joint native provider consumers](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphWeightedCandidateNativeTests.cs).
- [Portable native provider consumers](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Traversal/ProviderWeightedCandidateTests.cs).
- [Comparison method and limits](../performance/weighted-searches.md).

Evidence basis: Repository contracts, explicit proofs and executable evidence only.

### Sources

- No external sources; repository evidence only.
