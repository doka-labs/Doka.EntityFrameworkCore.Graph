---
id: D-055
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Exact no-wait continuation certificates over bounded incoming arrival families"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-055 -- Skip proved impossible journey departure ranges through exact continuation evidence

## Context and Problem Statement

The complete-state journey reference retains integer departure families but can
consume initial families one .NET tick at a time. A seconds-scale affine connection
and a calendar dead-end expose the consequence: many distinct valid prefixes open
native outgoing cursors although a whole arrival range cannot continue. Smaller
numeric fixtures exercise correctness without exposing this search work. Caching
native pages alone leaves the tick-proportional state enumeration in place.

The existing solver, exact interval inversion, duration admission, source evidence
and execution ownership must remain authoritative. The correction must preserve
all surviving ranges, first-departure distinctions, repeated nodes and exact proofs.

## Decision Drivers

- Use exact semantic evidence to remove work rather than coarsen time or cap the horizon.
- Preserve the conservative reference and independent correctness oracles.
- Keep native IO facts separate from Core search and interval rules.
- Do not validate an outgoing duration before an applicable departure consumes it.
- Charge and clean up actual work under the same optional execution budgets.
- Keep qualification narrow and report its limitations without a general scaling claim.

## Considered Options

- Retain tick enumeration and cache all native outgoing projections
- Add qualified necessary-continuation interval pruning to the shared Core solver
- Round departures or limit their search horizon

## Decision Outcome

Chosen option: "Add qualified necessary-continuation interval pruning to the shared Core solver",
because exact necessary conditions can eliminate the demonstrated impossible
ranges without changing the accepted temporal model or creating a second solver.

The private R5 reduction applies after an actual valid incoming endpoint is
submitted, before consuming its remaining family. It requires an intermediate
node distinct from the requested target, forbidden waiting and zero or absent
minimum transfer. Every admissible continuation must then depart at its arrival.
The arrival therefore belongs to the union of admitted outgoing-edge start
availability in the actual traversal direction and read view.

A positive minimum transfer under forbidden waiting uses the existing
`GraphJourneyAdmission.DepartureDomain` authority to prove that an intermediate
arrival has no departure. The same fixed rule excludes its remaining family;
arrival at the requested target still bypasses transfer requirements.

The helper streams actual outgoing facts and availability over the exact finite
arrival envelope of the remaining family. Complete outgoing EOF and truthful
coverage of each relevant demand permit absence and gap proofs. Existing exact
`GraphJourneyTickIntervals.Solve` inverts those windows through the incoming
duration function, including rounded affine functions and negative arrival slopes.
Endpoint selection respects the requested objective and original ordering.

Only the proved impossible prefix or suffix is trimmed. All later and disjoint
ranges remain in the original work owner. One certified inverse interval can be
retained by that owner to avoid probing its interior repeatedly. An unbounded
outgoing start domain proves that this necessary condition cannot prune the
remaining family. Unknown evidence preserves the existing exact path.

The helper does not open or validate outgoing durations or target arrivals.
Departure-only and throughout rules both require start membership; ignoring the
additional throughout conditions is a safe necessary-condition superset. Reaching
the actual requested target bypasses this optimization. Revisiting other nodes
retains ordinary visit rules and full state identity.

### Consequences

- Good, because the demonstrated dead ends and affine connection gaps avoid tick-proportional expansion.
- Good, because providers supply existing mapped facts and share one Core proof and inversion authority.
- Good, because precision, disjoint alternatives and applicable duration failures remain explicit.
- Bad, because probing continuation adds bounded reads and administration for a qualifying family.
- Bad, because an always-available continuation can provide no pruning benefit.
- Bad, because general temporal cycles can retain the exact reference's larger search space.
- Bad, because malformed evidence, cancellation and resource exhaustion still interrupt the real operation.

### Confirmation

Run the unchanged public seconds-scale affine and calendar gap/fold consumers
against MariaDB. Compare small-domain results against the conservative reference
for objectives, disjoint windows, opposite affine slopes, half-open boundaries,
target and revisit cases. Verify that missing or conflicting durations remain
observable at applicable departures. Verify incomplete and malformed coverage,
budgets, cancellation and cleanup. Deterministic source/state work observations
can establish the demonstrated reduction; CPU and elapsed-time thresholds are
not acceptance gates. Actual results are the TRX results of the CI and release
runs.

## Pros and Cons of the Options

### Retain tick enumeration and cache all native outgoing projections

- Good, because repeated native reads can be avoided after capture.
- Bad, because the demonstrated tick-proportional state work remains.
- Bad, because retaining a complete projection adds memory without proving fewer search states.

### Add qualified necessary-continuation interval pruning to the shared Core solver

- Good, because one proof skips exact impossible ranges and reuses existing arithmetic.
- Good, because the narrow guard leaves unqualified cases on the reference contract.
- Bad, because the additional evidence read has a real cost and cannot guarantee a general improvement.

### Round departures or limit their search horizon

- Good, because a fixed grid or horizon bounds some searches.
- Bad, because it changes the accepted exact tick semantics and can omit the only valid journey.
- Bad, because a truncated search cannot establish the requested exact absence or optimum.

## More Information

This refinement complements the solver and source-proof design in D-036 and the
public binding in D-054. It is a necessary-condition reduction, not a FIFO assertion,
node-only visited rule or general bound in terms of the number of time windows.

### Re-evaluation Triggers

- A new waiting or transfer rule changes the exact departure-at-arrival implication.
- A source supplies different availability coverage or ordering guarantees.
- A new reduction changes endpoint ordering or the retained original-family contract.
- Complete footprint evidence supports another qualified implementation with the same exact results.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Recording context: Necessary-continuation refinement recorded as proposed after a public native scaling finding.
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

- [Continuation proof helper](../../src/Doka.Graph/Journeys/GraphJourneyContinuation.cs).
- [Deterministic continuation regressions](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyContinuationTests.cs).
- [Shared journey search](../../src/Doka.Graph/Journeys/GraphJourneySearch.cs).
- [Exact interval inversion](../../src/Doka.Graph/Journeys/GraphJourneyTickIntervals.cs).
- [Public journey consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.cs).
- [Public calendar consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingTemporalConsumerTests.cs).

Evidence basis: Repository source and runtime evidence only.

### Sources

- No external sources; repository evidence only.
