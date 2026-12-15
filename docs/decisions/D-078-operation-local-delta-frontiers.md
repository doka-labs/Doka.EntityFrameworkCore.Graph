---
id: D-078
status: implemented
date: 2026-12-13
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Bound the origins of exact reachability deltas using operation-local admitted facts"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-078 -- Operation-local delta frontiers

## Context and Problem Statement

Closing a cycle can change very few pairs while unrelated components contribute
most of the transitive closure. Capturing a complete pair relation on both sides
also repeats work when the Host writes only payload data. Direct receipts alone
cannot prove the effect of node removal, changed admission or parallel edges.

## Decision Drivers

- Keep exact net changes under native identity, graph scope and the Host transaction.
- Preserve the positive path definition of cyclic self pairs from D-075.
- Avoid retaining a transitive view between operations.
- Preserve existing limits, observation accounting and selected-source diagnostics.

## Considered Options

- Capture complete pair relations
- Restrict origins using the symmetric difference of directed steps

## Decision Outcome

Chosen option: "Restrict origins using the symmetric difference of directed steps",
because every gained or lost positive path contains a first changed step.
The prefix preceding that step exists in both views. Reverse traversal of the
old relation from all changed tails therefore covers every possible origin of
a changed pair, even for mixed additions and removals.

### Consequences

- Good, because unchanged disconnected components need no transitive expansion.
- Good, because a surviving parallel edge preserves the directed endpoint pair.
- Bad, because both admitted one-hop populations still require capture and comparison.
- Bad, because dense changes can select the entire graph and add reverse traversal.

### Confirmation

Compare the default with both explicit reference strategies for mixed groups,
cycles, parallel edges, alternate paths, self edges and an isolated component.
Check both directions of the difference and compare with independent reachability.
Measure SQL shape, allocation and round trips separately from correctness.
Full native matrix qualification is pending.

## Pros and Cons of the Options

### Capture complete pair relations

- Good, because this covers zero-hop membership and selected-source predicates.
- Bad, because even a local mutation can force full closure twice.

### Restrict origins using the symmetric difference of directed steps

- Good, because each expansion uses a distinct frontier and excludes visited pairs.
- Bad, because the initial capture needs a predecessor lookup as well as a forward lookup.

## More Information

Each side expands from its own admitted first steps. A zero-length seed must
never absorb a positive return to the same node. The final query excludes
self pairs when requested. A terminated graph uses its entire initial view.
An explicit source filter, reflexive semantics, work counters or active
observations retain the reference path. An explicit comparison retains its
chosen strategy. All operations stay inside the original session. The comparison
includes both workspace owners and their native graph parameters.

For scalar captured steps, MariaDB can read the same temporary relation in
both terms of a recursive query. Check the effective session recursion limit
against the number of distinct origins before each reconstruction. A path can
extend only from an origin, and every new predecessor is itself an origin.
The existing two-state bound for selected closures is conservative for both
walks. A successful insert must still pass the warning check. Insufficient
depth, composite coordinates, installed roles and engines without the required
temporary table or diagnostic behavior retain iterative expansion.

For private scalar steps on MariaDB and MySQL, store the initial pair of
canonical principal coordinates in a temporary table. After the callback,
the protected current projection can supply the complete final relation.
The original ranges remain locked until the host transaction ends. Apply
a locking read inside the final derived table even with an older consistent
read view. Both projections use outer joins to retain missing endpoints.
Check both endpoints and the loop rule. On a suspect projection use the
ordered validation path. Walks retain the canonical principal spelling.
Only equality probes may use raw keys in the proven native comparison domain.

The initial copy needs a reverse index. With a complete forward lookup on
both sides MariaDB probes both directions before grouping changed origins.
The MySQL comparison reads the temporary relation once to avoid reopening
it. Both methods examine the complete admitted one-hop relations, including
changes outside the host change tracker. A host callback can change more
than the reported edge. A list of direct effects cannot replace either
side. The separate [journal proof](D-080-transactional-change-journal.md)
can qualify a more local comparison.

When both depth checks pass, compute the reverse frontier and the two
positive closures in one statement. PostgreSQL and SQLite also support this
form for qualified temporary relations with composite coordinates. Each
closure deduplicates whole pairs. A pair occurring once across their union
belongs to exactly one side. Retain its coordinates and change kind in one
result table. Both public views share its lifetime and apply their direction
filter before the ordinary self-pair and target predicates. Verify MariaDB
warnings before publishing either view. Separate reconstruction retains a
materialized frontier on the initial owner when needed. Installed tables,
explicit old-view reconstruction and published edge sets keep their complete layouts.

### Re-evaluation Triggers

- Revisit admission if new filters or budgets change the required diagnostic scope.
- Revisit snapshot storage if the Host supplies a complete transactional change feed
  covering all old and new admission changes.

### Decision History

- 2026-12-13: Decision recorded with status proposed.
- 2026-12-13: Status changed from proposed to accepted.
- 2026-12-13: Status changed from accepted to implemented.

### Ordering a validated frontier

When the primary key covers the frontier prefix, the MySQL adapter drives
the walk from each affected key through its edges and then to both canonical
principals. A forced index alone still permits a target population scan per
origin after the optimizer merges the derived relation. Pin the inner joins
as well as the frontier join. Missing principals are checked under lock
before this plan can use inner joins.

### Reusing protected facts

For eligible directed layouts on the portable providers, private rollback
images already contain the scoped initial facts. Project these facts and
the protected final state within the same transaction. Allocate scratch
space for rollback verification only when rollback is needed. PostgreSQL
and SQLite can use recursive expansion. SQL Server retains iterative
expansion. An unrestricted callback still requires complete comparison
unless the database proves every relevant change.

### SQLite borrowed pairs

SQLite can flatten the initial projection and enumerate both principal
populations before probing the edge. For borrowed snapshots, order the
joins from the scoped edges to the two indexed principals. Materialize
only the canonical endpoint pairs in two statement-local CTEs. The
reverse and forward walks start at their frontier and can use independent
automatic indexes on the pairs. This costs transient SQLite storage.
There are no additional Host tables, client copies or commands. The
original membership checks, grouped comparison and transaction remain
in force. The optimizer still chooses whether to build automatic indexes.

### Implementation References

- [Eligibility](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphMutationOldView.cs)
- [Reverse frontier](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetProducer.Origins.cs)
- [Recursive reconstruction](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetProducer.RecursiveSnapshot.cs)
- [Positive expansion](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetProducer.Expansion.cs)
- [Shared oracle](../../tests/Shared/GraphCyclicSelfPairDeltaScenario.cs)

### Sources

- No external sources; repository evidence only.
