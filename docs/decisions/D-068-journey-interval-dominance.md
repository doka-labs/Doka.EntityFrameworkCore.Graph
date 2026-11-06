---
id: D-068
status: proposed
date: 2026-11-06
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Qualified R2 simulation of complete rounded-affine departure families"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-068 -- Retire proved dominated journey intervals before enumerating their ticks

## Context and Problem Statement

A profile-backed three-node journey has constant two-minute links through an
intermediate node and a ten-minute direct alternative. With unrestricted waiting,
the earliest arrival is four minutes after readiness. The exact engine retained
departure intervals, but generated later arrivals one tick at a time before R2
discarded their concrete labels. Those one-hop arrivals outranked the winning
two-hop arrival, causing work proportional to billions of dominated departures.

The problem is deferred work generation, not database I/O or a missing deadline.
Restricting waiting, adding a timeout or assuming that one constant contribution
certifies the whole source would change the request or its proof contract.

## Decision Drivers

- Preserve unrestricted waiting, exact time/hop optima and all optional budgets.
- Reuse the existing R2 continuation-simulation authority.
- Preserve different first-departure clocks for fastest journeys.
- Retain source coverage, availability gaps and mathematical range obligations.
- Avoid allocating states, collections or source readers for the family proof.
- Verify progress with deterministic examination counts rather than CPU timing.

## Considered Options

- Apply the existing R2 predicate to a complete proved affine family.
- Continue generating every tick and discard only its concrete label.
- Add another temporal solver or infer global FIFO/translation from a local section.
- Restrict waiting, departure times or elapsed execution time.

## Decision Outcome

Chosen option: "Apply the existing R2 predicate to a complete proved affine family".
After a concrete endpoint passes ordinary admission, compare its continuation
simulation with both endpoints of that same departure interval. Only R2 is used
for both comparisons. A successful proof retires that interval work owner.

The proof also applies when the feasible consumed endpoint is subsequently
discarded by the state store: an equivalent or simulating retained prefix already
exists, and continuation simulation composes. An inadmissible endpoint supplies
no certificate. Other cursor pieces, duration sections, availability windows and
previously published overflow obligations remain untouched.

### Interval proof

For one contribution, arrival has the form
`A(d) = d + ceil((b + p * (d - origin)) / q)`, with positive `q`.
It is monotone because integer `d` can be included inside the ceiling.
For an ordinary visit, total waiting is `W(d) = Wparent + d - Aparent`;
for the virtual initial visit it is constant. Consequently `A(d) - W(d)`
is also monotone on this interval, possibly in the opposite direction.
First departure is either `d` or the parent's fixed first departure.

Each R2 arrival, wait-budget and first-departure inequality therefore holds
throughout the interval when it holds at both endpoints. Hop count is fixed.
Membership of arrivals in one continuously proved visit interval also follows
from its endpoints. Different reduction disjuncts must not be mixed to claim
this proof. All original R2 eligibility conditions remain in its single predicate.

### Consequences

- Good, because proved dominated ticks are never generated as new search labels.
- Good, because the proof adds only stack values and exact arithmetic comparisons.
- Good, because the conservative reference and the public API remain unchanged.
- Bad, because two dominance comparisons can add work when no family qualifies.
- Bad, because finite visit/total-wait limits, gaps and fastest clocks can prevent pruning.
- Bad, because general temporal searches can still require the conservative fallback;
  this does not promise constant work for every admitted temporal graph.

### Confirmation

The regression uses minute/hour-scale profile-backed durations without a source
translation certificate, including parallel families discarded by the state store.
A deterministic examination budget detects enumeration; no elapsed-time threshold
is used. Native integration exercises the original public service with no execution
limits, with and without the caller's optional arrival deadline.

Independent finite enumeration compares R2 and the unreduced reference for wait
budgets, visit limits, gaps, forbidden waiting, transfers, fastest clocks, positive
and negative affine slopes, fractional rounding and hop ties. Existing journey
source-transfer, range, cancellation and ownership cases remain required.

## More Information

This implements the qualified-reduction boundary of
[D-036](D-036-exact-journey-search-and-source-proofs.md). The no-wait continuation
certificate in [D-055](D-055-qualified-journey-continuation-pruning.md) remains
independent. No private planning file is needed to assess this record.

## Implementation References

- [Shared dominance proof](../../src/Doka.Graph/Journeys/GraphJourneyDominance.cs)
- [Journey search and deferred interval ownership](../../src/Doka.Graph/Journeys/GraphJourneySearch.cs)
- [Deterministic core and oracle controls](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyIntervalDominanceTests.cs)
- [Public native regression](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.Waiting.cs)
- [Unrestricted executable demonstration](../../samples/Doka.Graph.Routing.Consumer/RoutingDemo.cs)
