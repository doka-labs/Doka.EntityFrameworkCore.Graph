---
id: D-023
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "UTC recurrence selection, bounded contributions and exact coverage"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-023 -- Expand UTC recurrence with exact indices and bounded coverage

## Context and Problem Statement

UTC-periodic availability is part of the accepted structured recurrence
contract. Count selects valid logical occurrences before start bounds,
availability clipping or rule-owned exceptions. Removed contributions do
not replenish Count. A query may need an earlier window whose end extends
into its requested range.

The raw interval contract permits genuine unbounded endpoints. A finite
shifted endpoint outside DateTime's range is different from infinity.
Likewise, proving availability in a requested range is different from
proving that an unbounded rule has ended. A production implementation
cannot scan from occurrence zero for every late query with a tiny period.

This decision implements the UTC source and common contribution boundary.
Calendar generation, journeys and native adapters remain distinct consumers.

## Decision Drivers

- Preserve Count, original-start and hard-end semantics independently.
- Support nullable source bounds without finite-only rejection.
- Keep exact arithmetic through large indices and boundary shifts.
- Produce bounded owned output with an honest coverage watermark.
- Read exceptions for the requested coverage without per-occurrence IO.
- Avoid calendar preparation in UTC and structural operations.
- Give UTC and calendar contributions one owner for shared rules.

## Considered Options

- Exact indexed source with bounded common contribution processing
- Enumerate every occurrence from the first window
- Eagerly materialize all occurrences through a fixed horizon

## Decision Outcome

Chosen option: "Exact indexed source with bounded common contribution processing", because
absolute indices and proved set identities avoid unnecessary history
without changing the selected prefix or imposing a hidden horizon.

The prepared descriptor owns immutable normalized rule data. It captures
no host context, connection or instance binding. The operation owns its
exception source, execution scope, cursors, pending segments and batches.
Existing UTC interpretation and precision rules remain authoritative.

### Consequences

- Good, because late queries can jump directly to overlapping occurrences
  while preserving their absolute Count positions.
- Good, because nested, overlapping and touching prefixes can use exact
  connected set identities instead of repeated identical output.
- Good, because a finite coverage result does not pretend to terminate
  the mathematical recurrence.
- Bad, because negative floor division, true infinities and out-of-axis
  finite endpoints require explicit representation and boundary tests.
- Bad, because pending fragments and exception batches need real ownership
  until their output and coverage have been transferred.
- Bad, because native exception readers must prove completeness and sorted,
  bounded handoff separately from the in-memory source.

### Confirmation

Independent small tick sets and explicitly listed windows check Count,
both bounds, clipping, exceptions, union/contact and long lookback. Include
fully removed first occurrences, no refill and original-start checks that
are not reapplied to exception fragments.

Boundary checks include negative floor division, long-maximum Count and
period, tiny periods with late queries, all nullable source bounds,
a first window ending at DateTime.MinValue, the MaxValue query point,
finite shifted bounds outside the axis and large fully excluded runs.
Deterministic controlled sources check async exception reads, capacity
before construction, pending output, watermark progress, cancellation,
clock faults and preservation of primary plus cleanup failures.

On 2026-10-29 the independent shared Release run with SDK 10.0.403 and
runtime 10.0.14 passed 31,481 cases with no failures, skips or reported
build warnings. The UTC component accounts for 1,356: 1,002 source cases,
335 contribution cases and 19 ownership cases. The command was
`dotnet test Doka.Graph.slnx --configuration Release`.

Review added late queries with finite absolute Count, nullable exception
ends at MaxValue, positive retained-capacity failures and stored-bound
floor/strict forwarding. A test-first probe also reproduced two failures
where the final noncontributing read consumed time or cancellation before
ordinary EOF. A checkpoint immediately before completion proof corrected
both while preserving the unfinished watermark and complete cleanup.

These core checks do not complete calendar rows, journey optimality,
atomic mutations or provider qualification. No hardware-dependent
performance threshold is a test gate.

## Pros and Cons of the Options

### Exact indexed source with bounded common contribution processing

- Good, because exact overlap arithmetic avoids a traversal of irrelevant
  historical indices.
- Good, because common clipping and exception rules have one consumer
  pipeline for UTC and later calendar generators.
- Bad, because each skip or analytic union needs its own correctness
  argument, rather than an undocumented heuristic.

### Enumerate every occurrence from the first window

- Good, because a small finite list is a useful independent oracle.
- Bad, because tiny periods and distant coverage can require an enormous
  number of irrelevant iterations even when one output fragment suffices.
- Bad, because an infinite nested source need not finish that enumeration.

### Eagerly materialize all occurrences through a fixed horizon

- Good, because a separately requested, finite exported list can be useful
  once its coverage and memory cost are explicit.
- Bad, because a mandatory fixed horizon is not the accepted unbounded
  rule contract and cannot prove later absence or optimality.
- Bad, because complete materialization adds rows and copies before a
  consumer has requested them.

## More Information

#### Exact selection

For source S,E) and positive period P, position n >= 0 is
[S+nP,E+nP). Genuine infinite bounds remain infinite. Every UTC position
is positive before later clipping, including a formally positive window
that contains no representable DateTime tick.

The largest selected index K is the minimum of Count-1, when present,
and floor((L-S)/P), when S is finite and the inclusive last-original-start
bound L is present. Absent limits remain symbolic. K below zero means
no selected contribution. A negative-infinite original start passes any
finite last-start bound. This is a restriction of the original Count
prefix, never a refill.

For finite requested [A,B), reduce B by a present exclusive hard end to B*.
When S and E are finite, overlapping indices are:

```text
first = max(0, floor((A-E)/P) + 1)
last  = min(K, floor((B*-S-1)/P))
```

Division is mathematical floor, including negative numerators. Int128
retains the exact products of supported long indices and positive
TimeSpan ticks. Symbolic unlimited indices are never multiplied.

#### Exact set identities

A nonempty fully unbounded prefix contributes the full axis. A prefix
with negative-infinite start and finite end is nested: its union ends at
E+KP for finite K, or is unbounded for unlimited K. A positive-infinite
end makes the first window dominate all later windows.

For finite endpoints and P <= E-S, contact or overlap makes the selected
prefix connected: [S,E+KP), or [S,+infinity) for unlimited K. Otherwise,
only the directly calculated disjoint overlapping indices are needed.
Subtracting the same rule-owned exception set distributes over union.

A fully excluded disjoint run can jump to the first possible end after
the cut. Such a skip preserves the absolute source index and Count; it
must prove that every skipped interval lies inside the cut.

#### Finite operational axis

Let M be DateTime.MaxValue.Ticks. Internal requested coverage is [A,B)
with 0 <= A <= B <= M+1. M+1 is a finite excluded boundary, not positive
infinity. The MaxValue point is [M,M+1), with no overflowing AddTicks.

Raw nullable source bounds remain unchanged. Shifted finite values stay
finite in extended arithmetic until clipping. They are not rewritten as
null endpoints. An unbounded public coverage request can cover [0,M+1);
completion proves availability on the representable DateTime axis, not
termination of the rule's mathematical index sequence.

#### Ownership and coverage

The source supplies selected ordered extended segments. A common pipeline
applies hard end, requested coverage, sorted rule-owned exceptions and
canonical output. Prepared metadata and operation-bound exception readers
have separate lifetimes. A static immutable window-set source is a real
core implementation; native reader guarantees need separate qualification.

Bounded batches consume the shared projection owner. Actual segment,
pending-fragment, exception and output records acquire capacity before
construction. Cursors clean up every owner and preserve original failures.
Occurrence iteration does not invent graph-transition work units; the
journey consumer owns actual edge/direction/state examinations.

The watermark means every contribution below it has been processed and
all surviving fragments returned. It cannot pass a pending unreturned
fragment. It can advance through proved empty gaps. Null batch means
requested coverage is complete and needs no new EOF allocation. Budget,
cancellation or IO failure is not ordinary completion.

### Re-evaluation Triggers

- A new generator cannot preserve selection order or coverage through
  the common contribution boundary.
- A native exception source cannot prove bounded complete same-view reads.
- Whole-footprint diagnostics expose avoidable pending copies or IO.
- A new public time axis requires a representation beyond DateTime ticks.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recording context: after focused
  recurrence, infinity and exact index review.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: Shared finite/true-bound source union and lookahead in GraphRecurrenceUnion; retained distinct finite exception streaming and true-cut normalization contracts. Full current Core confirmation is recorded separately in coverage; approval status is unchanged here.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the [decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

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

The [raw rule](../../src/Doka.Graph/Recurrences/GraphRecurrence.cs) and
[bounds](../../src/Doka.Graph/Recurrences/GraphRecurrenceBounds.cs) feed
[preparation](../../src/Doka.Graph/Recurrences/GraphRecurrencePreparation.cs)
and [indexed selection](../../src/Doka.Graph/Recurrences/UtcPeriodCursor.cs).
The [finite output cursor](../../src/Doka.Graph/Recurrences/GraphRecurrenceCursor.cs)
and [true-bound output cursor](../../src/Doka.Graph/Recurrences/GraphRecurrenceAvailabilityCursor.cs)
consume one [ordered union owner](../../src/Doka.Graph/Recurrences/GraphRecurrenceUnion.cs).
The [finite exception adapter](../../src/Doka.Graph/Recurrences/GraphFiniteRecurrenceCuts.cs)
retains bounded ordered batches without materializing the exception stream. The output adapters retain the
[common contribution rules](../../src/Doka.Graph/Recurrences/GraphRecurrenceContribution.cs),
[bounded batches](../../src/Doka.Graph/Recurrences/GraphWindowBatch.cs) and
[exception source](../../src/Doka.Graph/Recurrences/GraphWindowSetExceptionSource.cs).
The shared [finite axis range](../../src/Doka.Graph/Validity/GraphTickRange.cs)
has one physical owner in Validity after its unchanged promotion for
duration consumers; its namespace and semantics are unchanged.

Executed evidence is in the
[source tests](../../tests/Doka.Graph.Tests/Recurrences/UtcPeriodCursorTests.cs),
[contribution tests](../../tests/Doka.Graph.Tests/Recurrences/GraphRecurrenceContributionTests.cs)
and [ownership tests](../../tests/Doka.Graph.Tests/Recurrences/GraphRecurrenceOwnershipTests.cs).
The accepted Count and
bound contracts remain in
[D-012](D-012-recurrence-occurrence-counting.md) and
[D-013](D-013-recurrence-end-bounds.md). UTC/interval rules are in
[D-018](D-018-utc-and-interval-validity.md), and shared read ownership in
[D-021](D-021-structural-traversal-and-read-ownership.md).

Evidence basis: Repository contract and mathematical derivation only.

### Sources

- No external sources; repository evidence only.
