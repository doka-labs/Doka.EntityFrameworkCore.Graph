---
id: D-068
status: implemented
date: 2026-12-13
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Qualified R2 interval simulation and R7 delay proofs for fastest journeys"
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

- Apply the existing R2 predicate to a complete proved affine family
- Continue generating every tick and discard only its concrete label
- Add another temporal solver or infer global FIFO/translation from a local section
- Restrict waiting, departure times or elapsed execution time

## Decision Outcome

Chosen option: "Apply the existing R2 predicate to a complete proved affine family",
because the existing simulation authority can retire work before enumeration
without weakening unrestricted waiting, exact time/hop objectives or source proofs.
After a concrete endpoint passes ordinary admission, compare its continuation
simulation with both endpoints of that same departure interval. Only R2 is used
for both comparisons. A successful proof retires that interval work owner.

The proof also applies when the feasible consumed endpoint is subsequently
discarded by the state store: an equivalent or simulating retained prefix already
exists, and continuation simulation composes. An inadmissible endpoint supplies
no certificate. Other cursor pieces, duration sections, availability windows and
previously published overflow obligations remain untouched.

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

Repeatable confirmation runs the Core journey-interval dominance tests and the
public native routing consumer tests identified under Implementation References.
The Core controls must agree with the finite unreduced oracle and stay within
their deterministic examination budgets. The public controls must retain the
four-minute earliest arrival with unrestricted waiting, with and without the
optional arrival deadline. Boundary cases must preserve fastest first-departure
clocks, negative/fractional slopes, gaps, wait budgets and hop ties. These are
required checks, not a claim that this documentation maintenance reran them.
Current executed qualification is the TRX results of the CI and release runs.

## Pros and Cons of the Options

### Apply the existing R2 predicate to a complete proved affine family

- Good, because one shared simulation rule can reject the complete dominated
  family before allocating its later labels.
- Good, because exact endpoint arithmetic preserves the already declared source,
  waiting and objective contracts.
- Bad, because every eligible interval needs the additional endpoint proof and
  must fall back when the complete family cannot be certified.

### Continue generating every tick and discard only its concrete label

- Good, because the existing concrete-label admission and R2 checks remain sufficient
  without a new interval certificate.
- Bad, because long dominated departure intervals can require billions of label
  generations before the same optimum becomes the next eligible result.

### Add another temporal solver or infer global FIFO/translation from a local section

- Good, because a separately qualified specialized solver could exploit stronger
  profile guarantees for workloads that actually provide them.
- Bad, because another solver duplicates continuation and ownership responsibilities;
  a local section alone does not prove global FIFO, translation or complete coverage.

### Restrict waiting, departure times or elapsed execution time

- Good, because a narrower explicitly chosen request can reduce the candidate work.
- Bad, because imposing that restriction as the repair changes the promised
  unrestricted-waiting behavior or replaces exact completion with a time cutoff.

## More Information

This implements the qualified-reduction boundary of
[D-036](D-036-exact-journey-search-and-source-proofs.md). The no-wait continuation
certificate in [D-055](D-055-qualified-journey-continuation-pruning.md) remains
independent. No private planning file is needed to assess this record.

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

### Latest-start proof for fastest journeys (R7)

R2 keeps distinct first departures when elapsed time matters. This can repeat
the same expansion for every admissible first tick, even on a chain whose
availability windows only open. R7 first tries the latest allowed departure
with the same exact search. It requires a flexible start, unrestricted waiting,
a finite latest departure after readiness and no later than a finite arrival
deadline, and an exact nonexploratory request without execution budgets.
The existing whole-relation translation proof takes precedence when enabled.

The starting node and every discovered edge and destination must have no
availability restriction, an empty set or a single window remaining open
through the inclusive deadline. An exclusive end at the deadline fails this
test. Every discovered edge must have a constant nonnegative duration with
no profile source. The check precedes departure filtering, so it includes
alternatives unavailable at the chosen start.

Let the restricted winner depart at L and take D ticks. Any earlier journey
that improves D or ties D with fewer hops can delay every instant by L minus
its first departure. Waiting and hop count stay unchanged. Its arrival is
at most L + D, so each shifted prefix stays within the deadline. The ordinary
best-first search must cover each improving prefix or a dominating replacement.
In particular, the first edge that could invalidate the shift must be discovered
before the restricted winner is certified. This contradicts either a certified
winner or a successful delay check.

An unqualified alternative or a missing restricted witness discards the entire
attempt, releases its resources and runs the original departure domain. An
earlier start may still meet the deadline. This can cost an extra search.
Cancellation and cleanup failures propagate. The delay proof never reports
absence and never consumes a limited request's budget speculatively.

### Re-evaluation Triggers

- An oracle counterexample makes the endpoint certificate disagree with a concrete
  departure in the same claimed family.
- A new duration or availability representation changes monotonicity, integer
  rounding, continuous visit coverage or mathematical overflow obligations.
- A changed journey objective, wait budget or first-departure contract requires
  a different simulation inequality.
- Diagnostic workload evidence shows that endpoint checks cost more overall work
  than they avoid for a relevant qualified request; compare the complete footprint
  without introducing a CPU or wall-clock pass/fail threshold.

### Decision History

- 2026-11-06: Decision recorded with status proposed.
- 2026-11-08: Completed the mandatory option comparison, confirmation, triggers,
  history and source sections while preserving the existing interval proof,
  implementation references and proposed status. No formal acceptance is inferred
  from the existing implementation, review or commit authorization.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

- 2026-12-13: Documented the independently qualified R7 delay proof and its
  fallback. The original R2 certificate and its acceptance remain unchanged.

### Implementation References

- [Qualified journey search and source-proof contract](D-036-exact-journey-search-and-source-proofs.md).
- [Independent no-wait continuation certificate](D-055-qualified-journey-continuation-pruning.md).
- [Shared dominance proof](../../src/Doka.Graph/Journeys/GraphJourneyDominance.cs).
- [Latest-start qualification](../../src/Doka.Graph/Journeys/GraphJourneyDelay.cs).
- [Delay, deadline and competing route controls](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyDelayTests.cs).
- [Journey search and deferred interval ownership](../../src/Doka.Graph/Journeys/GraphJourneySearch.cs).
- [Deterministic core and oracle controls](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyIntervalDominanceTests.cs).
- [Public native regression](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.Waiting.cs).
- [Unrestricted executable demonstration](../../samples/Doka.Graph.Routing.Consumer/RoutingDemo.cs).

### Sources

- No external sources; repository evidence only.
