---
id: D-022
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Exact nonnegative and signed static path search"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-022 -- Qualify cost inputs and preserve exact static path proofs

## Context and Problem Statement

The accepted cost contract has native long and decimal profiles, ordinary
nonnegative weights including zero, and explicitly selected signed costs.
The optimum minimizes exact total cost and then the number of edges.
Signed queries distinguish no route from no finite minimum. Intermediate
sums can exceed the public result range without invalidating a route.

[D-020](D-020-exact-cost-arithmetic.md) owns exact arithmetic.
[D-021](D-021-structural-traversal-and-read-ownership.md) separates structural
read ownership and stable results. Neither component alone proves a cost
optimum or recognizes a target-relevant negative cycle. This proposal
defines the concrete static reference search, preserving the earlier
reference/comparison choices without selecting an unmeasured optimization.

## Decision Drivers

- Prove the optimum before projecting it to a public cost value.
- Keep missing weights visible and qualify nonnegativity before early success.
- Distinguish relevant negative cycles from cycles unable to affect the target.
- Keep unweighted records free of cost fields and signed preprocessing.
- Preserve witnesses across improved labels without full prefix copies.
- Share one budget through qualification, relevance, search and output.
- Keep native IO and identity guarantees in the qualified source.

## Considered Options

- Qualified Dijkstra and completed-round Bellman-Ford references
- One signed solver for every cost query
- Early Dijkstra with only encountered-edge validation

## Decision Outcome

Chosen option: "Qualified Dijkstra and completed-round Bellman-Ford references", because
each explicitly selected profile gets a sound reference while normal
nonnegative queries avoid a mandatory signed relevance prepass.

A typed cost source projects original edge facts and the effective native
weight together, including presence. It cannot inner-join away an edge
whose weight is absent. Qualification uses the search's binding and read
view. A complete bounded validation route or a qualified integrity/writer
proof must establish nonnegativity for the affected set before an early
Dijkstra result. Checking only encountered edges is insufficient. Negative
data fails the selected nonnegative contract; it does not silently select
Bellman-Ford instead.

### Consequences

- Good, because early completion cannot conceal missing or negative data
  on an alternative.
- Good, because exact lexicographic labels preserve cost and hop preferences.
- Good, because signed relevance excludes cycles that cannot affect the
  target while preserving those that can.
- Bad, because a source without suitable integrity proof needs actual
  qualification work before an early nonnegative result.
- Bad, because completed rounds and immutable witness versions need
  explicit retention, measurement and cleanup.
- Bad, because a nonrepresentable optimum cannot be replaced with a
  more expensive representable route.

### Confirmation

Use an independent small-graph oracle that enumerates simple paths and
simple directed cycles. Independent source reachability and target
co-reachability determine cycle relevance. Without a relevant negative
cycle, compare simple paths plus the empty self route by exact cost and
hops; only then check public representability. Do not reuse relaxation
code in the oracle.

Required counterexamples include stale queue versions, decimal0.3 versus
0.1 plus0.2 with a hop tie, large compensated prefixes, a nonrepresentable
winner, missing alternative weights, hidden negatives, irrelevant then
connected negative cycles, negative self queries, negative undirected
edges, zero cycles and reversed parallel identities.

Controlled sources verify complete same-view qualification, no per-edge
cost IO, bounded reader lifetimes and shared budgets. Interrupt relevance,
rounds and reconstruction separately. Verify honest exploratory proof
status, stable witnesses, cancellation and combined cleanup failures.
Re-run structural ownership tests after extracting shared batch mechanics.

On 2026-10-29 the independent Release run with SDK 10.0.403 and runtime
10.0.14 passed 31,481 total cases without failures, skips or reported build
warnings. Weighted search accounts for 17,943 cases: 17,874 independent
oracle cases, 16 Dijkstra cases, 19 Bellman-Ford cases and 34 ownership
cases. The command was
`dotnet test Doka.Graph.slnx --configuration Release`.

The review added live historical-parent retention, actual retained-budget
exhaustion, nonthrowing provisional-projection forwarding and a negative
cycle in R_t that is unreachable from the source. Initially failing
regressions reproduced missing map-publication compensation and lost
qualification-cleanup provenance; both passed after their corrections.
One reconstruction test initially armed its fault after a valid candidate
already existed. Its corrected fixture observes output reservation before
candidate completion and preserves the candidate/proof/cleanup assertions.

This is core source/algorithm evidence. No native provider or measured
performance superiority is claimed; arithmetic optimization comparisons
remain separate.

## Pros and Cons of the Options

### Qualified Dijkstra and completed-round Bellman-Ford references

- Good, because the ordinary profile uses its stronger validated
  assumptions and signed queries get an explicit negative-cycle proof.
- Good, because each reference has an independent oracle and retains
  the agreed alternatives for later qualified comparisons.
- Bad, because two real solver state machines need common numeric and
  ownership rules with separate algorithm-specific proofs.

### One signed solver for every cost query

- Good, because one relaxation discipline can accept both weight domains
  once all input and witness rules are enforced.
- Bad, because normal nonnegative calls acquire rounds and signed
  relevance work the accepted choice does not require.
- Bad, because it omits the agreed nonnegative reference rather than
  comparing complete execution footprints.

### Early Dijkstra with only encountered-edge validation

- Good, because an early target can avoid further reads when the
  nonnegative invariant has already been proved independently.
- Bad, because encountered-only validation supplies no such invariant:
  a negative edge can remain hidden behind an apparently final target.
- Bad, because a missing-weight inner join can erase a better alternative.

## More Information

#### Narrow projections and shared batch ownership

Structural rows remain structural. Cost rows add presence and the native
typed weight. Two concrete batches consume one small array/administration
owner. Scalar append reserves before constructing a complete row, commits
synchronously or compensates on failure. No per-row delegate, extra owner
allocation or preconstructed unreserved projection is needed. Consumers
see committed rows only. Disposal clears payloads and pending reservations.

#### Nonnegative reference

Dijkstra uses immutable label versions and a frontier that can hold
multiple versions per node. Priority is exact cost, then hops. Only a
still-current popped version is expanded. Removing stale entries does not
invent an edge examination. A valid target pop proves the optimum after
qualification. Zero cycles cannot improve the hop minimum. Self queries
can return an empty route after required reference and cost qualification.

#### Signed relevance and rounds

Complete an unweighted reverse search from the target under the same
direction, admission and read view. R_t includes the target and all admitted
nodes that can reach it. No weight join participates. A source outside a
completed R_t has no route; an interrupted prepass proves no such negative.

Search forward inside R_t. Costs of unreachable target ancestors are not
required merely because they appeared in the prepass. With n nodes in R_t,
the initial source label is zero cost and zero hops. Each completed round
reads only the completed prior round and compares retained labels with
one-edge extensions. In-place propagation is a different algorithm.

A complete fixed point can finish early. Otherwise, after at most n-1
rounds, an additional round checks strict cost improvement. Such improvement
proves a source-reachable, target-relevant negative cycle and no finite
minimum. Hop improvement alone is not that proof. Signed self queries must
therefore examine relevant return cycles before declaring zero optimal.
A negative undirected original can form a cycle through its two allowed
orientations.

#### Witnesses, projection and exploration

A weighted label owns canonical node, exact cost, hops, original edge,
orientation and stable predecessor index. Current maps, queue entries and
successors reference concrete versions. Old slots are reusable only after
all references disappear. Iterative release avoids recursive cleanup along
deep paths. Independent index/frontier entries are counted separately from
the shared label payload.

One execution scope covers qualification, reverse relevance, every round,
projections, retained labels, reconstruction and output. Actual edge,
direction and state examinations acquire work before they begin, including
rejected and repeated attempts. All cleanup owners are attempted; original
work and cleanup failures remain distinguishable.

Only a proved finite winner is projected through D-020's exact conversion.
A provisional unrepresentable value is not a premature winner failure and
can remain unexposed as a candidate. An exposed candidate already owns a
complete admissible path prepared within the same budget. After a stop,
no new unaccounted reconstruction creates one. Missing candidate or result
on incomplete exploration means unknown. A proved no-finite-minimum result
needs no fabricated finite cost.

### Re-evaluation Triggers

- A qualified integrity/writer proof can replace complete validation with
  equivalent same-view coverage.
- Completed comparisons justify bidirectional search, integrated relevance,
  worklists, compact arithmetic or updated frontiers for named inputs.
- Whole-footprint measurements expose avoidable witness retention or stride.
- A native route cannot preserve exact order, presence or requested budgets.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recording context: after focused
  architecture review of the accepted static-cost reference contract.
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

The [cost source](../../src/Doka.Graph/Costs/IGraphCostReadSource.cs) owns
same-view qualification and its cleanup provenance.
[Dijkstra](../../src/Doka.Graph/Paths/DijkstraSearch.cs) and
[Bellman-Ford](../../src/Doka.Graph/Paths/BellmanFordSearch.cs) consume
[exact arithmetic policies](../../src/Doka.Graph/Costs/IGraphCostArithmetic.cs),
[target relevance](../../src/Doka.Graph/Paths/GraphTargetRelevance.cs) and
[stable weighted state](../../src/Doka.Graph/Paths/GraphWeightedState.cs).
[The terminal coordinator](../../src/Doka.Graph/Paths/GraphCostTraversal.cs)
owns proved results and exploratory output.

[Projection batches](../../src/Doka.Graph/Traversal/GraphProjectionBatch.cs)
and [arc rules](../../src/Doka.Graph/Traversal/GraphArc.cs) have actual
structural and weighted consumers. The latter owns work acquisition,
original endpoint/rule validation, orientation and scalar admission once.

Executed evidence is in the
[independent oracle](../../tests/Doka.Graph.Tests/Paths/GraphCostOracleTests.cs),
[Dijkstra tests](../../tests/Doka.Graph.Tests/Paths/DijkstraSearchTests.cs),
[Bellman-Ford tests](../../tests/Doka.Graph.Tests/Paths/BellmanFordSearchTests.cs)
and [ownership tests](../../tests/Doka.Graph.Tests/Costs/GraphCostReadOwnershipTests.cs).
Their controlled cost source does not qualify native joins or readers.
Exact arithmetic is linked in
[D-020](D-020-exact-cost-arithmetic.md), structural ownership in
[D-021](D-021-structural-traversal-and-read-ownership.md), comparisons in
[D-004](D-004-maintainability-review-of-candidates.md), and accepted cost
and independent oracle cases in
[D-005](D-005-contract-and-acceptance-case-traceability.md).

Evidence basis: Repository contract and architecture reasoning only.

### Sources

- No external sources; repository evidence only.
