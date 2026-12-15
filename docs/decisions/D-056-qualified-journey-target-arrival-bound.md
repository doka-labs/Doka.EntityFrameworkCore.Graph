---
id: D-056
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Qualified target-arrival lower bounds and exact journey agenda ordering"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-056 -- Use qualified target-arrival bounds in exact journey search

## Context and Problem Statement

An always-available cycle can defeat necessary immediate-continuation pruning.
The public source-revisit case has a direct target edge available at second 20
and alternative cyclic prefixes. The search must prove earliest arrival and
minimum hops without examining each 100-nanosecond initial departure before
second 20. An available incumbent alone does not prove optimality.

The existing source facts and exact availability machinery can establish a
stronger lower bound. Applying it must preserve actual agenda order, hop ties,
range obligations, duration admission and the conservative reference.

## Decision Drivers

- Preserve exact instants and the complete requested optimum.
- Use a necessary condition from the actual target inputs and shared read view.
- Reuse existing availability proofs and exact arithmetic.
- Preserve lexicographic arrival-then-hop ordering in every queued work item.
- Keep actual incumbent/witness values distinct from optimistic work bounds.
- Avoid draining all future recurrences merely to prove an earliest prefix.

## Considered Options

- Keep tick enumeration for every cyclic initial family
- Apply a qualified target-arrival floor to all ordered journey work
- Return the first available incumbent or cap the departure search

## Decision Outcome

Chosen option: "Apply a qualified target-arrival floor to all ordered journey work",
because all valid nonzero journeys satisfy a necessary bound on their last
edge's departure. Nonnegative traversal durations imply final arrival is at
least that last departure, which is at or after readiness.

The private R6 reduction qualifies earliest-arrival queries with an at-or-after
start. Required reference and already-at-target handling precede the search.
Activation is lazy: initial discovery must expose an eligible actual alternative
through a non-target node. Direct-only queries retain their existing fused work
credit and avoid the target preflight. The bound is considered once per call.
Incoming arcs are read in the opposite traversal direction under the same actual
binding/view. Their start-availability union supplies a conservative target
arrival floor. The demand starts at readiness and ends at the explicit inclusive
arrival deadline, or the actual representable DateTime domain when none is given.
This is not an invented search horizon.

The existing availability proof helper uses a known zero-duration identity
projection to retain the availability axis. This is mathematical bound arithmetic;
it does not supply zero as an unknown edge duration or open an incoming duration
source. Actual durations keep their ordinary validation at applicable departures.

Every actual incoming source must be accounted for before raising the floor above
readiness. Unbounded or unproved information retains the readiness floor; an
unknown result never establishes absence. Complete incoming adjacency together
with complete negative availability coverage establishes that no nonempty journey
can arrive in the requested domain. Preserve that certificate as the analytical
bound one tick beyond the inclusive arrival limit, including DateTime.MaxValue.
This bound is never constructed as a DateTime. Search then finishes with NoRoute
and releases pending owners without expanding unrelated departure intervals.
Prefix evidence can
finish an individual source once its earliest candidate lies strictly inside
its handed-off coverage prefix. Undisclosed future windows cannot lower that
candidate. This prefix comparison applies only to R6's identity axis, not a
R5 affine departure axis. No global-tail certificate is inferred.

When a positive floor is activated, ordinary and boundary heaps are rebuilt
from their existing work under the agenda's ownership. Replacement heaps borrow
entries while the original heaps remain authoritative. Temporary copies and
capacity overlap are accounted before publication; failure preserves the old
owners for ordinary cleanup. Successful publication transfers tickets without
disposing work or adding predecessor references.

Every subsequent actual queued work priority is floored before insertion and
requeue, including direct interval insertion and active interval recomputation. Hop counts
remain unchanged. Clamping only the raw heap minimum is invalid: raw priorities
(0,3) and (1,1) can reverse order when both primary values become the same floor.
Actual incumbent priorities and timed witnesses retain their original values.
Unmodified range obligations remain conservative lower bounds.

### Consequences

- Good, because the demonstrated cyclic optimum proof can finish without tick-proportional enumeration.
- Good, because all work families use one ordering adjustment and shared availability authorities.
- Good, because unknown evidence preserves the exact reference rather than fabricating absence.
- Bad, because incoming evidence and heap replacement add real reads, administration and temporary storage.
- Bad, because a readiness floor can add no useful pruning for a particular graph.
- Bad, because unqualified temporal/state-dependent cases can retain a larger exact search space.
- Bad, because conservative range obligations and actual budgets can still prevent a complete optimum proof.

### Confirmation

Run the unchanged public cycle and source-revisit consumers. Verify
seconds-scale cycles with and without an explicit deadline under deterministic
work budgets, small exact-reference parity, arrival/hop ties, reverse and
undirected input, unbounded fallback and periodic earliest-prefix completion.
Verify that actual missing durations, cancellation, coverage failures and
cleanup retain their meaning. Run the complete Core and affected native/public
suites. Actual results are the TRX results of the CI and release runs; no CPU or
elapsed-time threshold is a gate.

## Pros and Cons of the Options

### Keep tick enumeration for every cyclic initial family

- Good, because it preserves the existing complete reference procedure.
- Bad, because the demonstrated seconds-scale case produces excessive search and native IO.

### Apply a qualified target-arrival floor to all ordered journey work

- Good, because one proved lower bound can eliminate the demonstrated unnecessary prefix work.
- Good, because all incoming facts remain provider-neutral Core inputs.
- Bad, because source evidence and complete priority handling add explicit proof and maintenance obligations.

### Return the first available incumbent or cap the departure search

- Good, because some calls terminate with less work.
- Bad, because a candidate does not establish the requested earliest arrival and minimum hops.
- Bad, because a hidden cap changes the accepted exact query contract.

## More Information

R6 complements the complete-state engine in D-036, public binding in D-054 and
necessary-continuation refinement in D-055. It does not assert FIFO or a universal
complexity bound. The reference and independently qualified reductions remain
available for correctness and footprint comparisons.

### Re-evaluation Triggers

- Negative traversal durations become part of a different explicit semantic model.
- The source coverage or traversal-direction contract changes.
- A new work family introduces another ordered priority insertion or update.
- Exact footprint evidence justifies a different source-evidence strategy.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Recording context: Target-arrival refinement recorded as proposed after a cyclic public-consumer scaling finding.
- 2026-11-02: Preserve complete negative incoming coverage after a native calendar-skip consumer exposed
  unnecessary tick expansion. Partial coverage still cannot establish absence.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Shared journey search](../../src/Doka.Graph/Journeys/GraphJourneySearch.cs).
- [Availability evidence helper](../../src/Doka.Graph/Journeys/GraphJourneyContinuation.cs).
- [Continuation and bound regressions](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyContinuationTests.cs).
- [Public cycle consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.cs).
- [Native calendar consumers](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Consumers/ProviderCalendarConsumerTests.cs).

Evidence basis: Repository source and runtime evidence only.

### Sources

- No external sources; repository evidence only.
