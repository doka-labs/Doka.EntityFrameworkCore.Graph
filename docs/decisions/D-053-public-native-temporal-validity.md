---
id: D-053
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Public explicit temporal views, native availability reads and affected-owner mutation validation"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-053 -- Bind explicit temporal validity through shared Core authorities

## Context and Problem Statement

The Core already defines UTC interpretation, stored precision, half-open
availability, structured recurrence and calendar policies. Public graph
scopes, native result relations and mutations need to consume those rules
without introducing another time algebra or borrowing mutation authority
for ordinary reads.

A temporal view also has to remain the same description across population,
pair, path, weighted, set, page and mutation-delta operations. Otherwise a
page boundary or a before/after relation can refer to a different instant
from the operation that produced it. Availability changes must preserve
owner identity and respect independently owned contributions.

This record binds the existing contracts in
[D-018](D-018-utc-and-interval-validity.md),
[D-023](D-023-utc-recurrence-and-coverage.md) and
[D-025](D-025-calendar-clock-map-and-recurrence-execution.md) to the public
and native adapter boundaries. The journey consumer is described in
[D-054](D-054-public-native-journeys.md).

## Decision Drivers

- Preserve exact request instants while applying declared precision only to
  stored time fields.
- Keep graph identity, native comparison, source scope and read ownership
  consistent across every terminal and result composition.
- Activate only selected temporal roles; structural calls must not invoke
  feature readers, input converters or calendar preparation.
- Read owner children and rule-local exceptions in bounded native pages
  without a database command for every occurrence or owner.
- Keep occurrence counting, exception subtraction and calendar policy
  interpretation in their existing Core authorities.
- Validate complete affected owners inside the actual mutation boundary,
  including unchanged independent feature contributions.

## Considered Options

- Reimplement temporal evaluation independently in native SQL
- Bind shared Core preparation to bounded native feature projections
- Materialize Host entities and filter temporal results in process

## Decision Outcome

Chosen option: "Bind shared Core preparation to bounded native feature projections",
because native projection and relation ownership can remain provider concerns
while the existing Core owns temporal meaning.

`AsOf(DateTime)` interprets input once with `GraphTimePolicy.ToUtc`. The
normalized UTC request retains every input tick; it is not passed through
stored precision normalization. UTC input bypasses the interpretation
callback. Offset input supplies its definite UTC instant. Scope clones,
read requests, page bindings and both exact delta captures retain that same
value. `Structural()` explicitly clears it.

The native reader borrows the initialized structural read session. Bounded
owner pages identify actual native rows. Child windows, recurrence rules
and nested exceptions use complete native ownership and page ordinals.
Prepared availability is evaluated by the Core, and admitted native
identities are stored in an operation-owned relation for subsequent SQL
composition. This is an explicit semantic adapter, not a fallback that
compiles user predicates or filters a materialized Host result.

### Consequences

- Good, because one UTC/window/recurrence authority serves reads, journeys,
  maintenance and affected-owner mutation validation.
- Good, because exact temporal identity is part of the immutable request
  and page boundary rather than an ambient clock or repeated conversion.
- Bad, because complex native temporal admission requires preparation and
  operation storage in addition to structural source reads.
- Bad, because projected pages, prepared contributions, zone captures and
  native relations have explicit retained-state and cleanup obligations.

### Confirmation

The following checks are required. Source links and successful compilation alone
do not establish the outcomes.

- Run `GraphAvailabilitySourceTests`: require canonical finite/composite
  results, true bounds, distinct demand/global-tail evidence, cancellation
  identity and complete release after invalid producer coverage.
- Run `GraphAsOfTests` and `GraphAsOfIdentityTests` on the selected native
  acceptance profile. Require exact tick boundaries, one non-UTC input
  conversion, native comparison, original undirected orientation, distinct
  empty/unbounded availability, page-position view binding and exact delta.
- Run `GraphTemporalStructuralIsolationTests`: require structural results
  with no temporal child reads, converter calls or calendar activation.
- Run `GraphTemporalMutationTests` and the public routing consumers:
  require actual persistence, no-op behavior, complete affected-owner
  validation, rollback and retained Host transaction ownership.
- Include negative controls for foreign graph/rule ownership, malformed
  active recurrences, explicit cleared rows, invalid stored intervals and
  internally owned versus unowned SQL query roots.

For example, the native test classes can be selected with:

```sh
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet test \
  --project tests/Doka.EntityFrameworkCore.Graph.MySql.Tests \
  -c Release --no-restore -- \
  --filter-class "*GraphAsOf*" --filter-class "*GraphTemporalStructuralIsolationTests"
```

## Pros and Cons of the Options

### Reimplement temporal evaluation independently in native SQL

- Good, because a fully qualified native implementation could evaluate
  some simple intervals close to their stored rows.
- Bad, because recurrence counting, calendar inversion, explicit policies
  and true-bound proofs would acquire independent implementations and
  provider-specific consistency duties.

### Bind shared Core preparation to bounded native feature projections

- Good, because native ownership and SQL result composition remain intact
  while existing semantic tests apply to the shared temporal authorities.
- Bad, because bounded projection, preparation and operation relations
  introduce additional IO and retained-state costs that need measurement.

### Materialize Host entities and filter temporal results in process

- Good, because existing Host object accessors could supply data with
  little additional projection machinery.
- Bad, because materialization changes tracking/construction behavior and
  local filtering cannot preserve the promised native result composition,
  comparison and source-protection boundaries.

## More Information

**One explicit view.** Availability is a view over existing owners. A stored
but unavailable required node remains an existing reference and yields an
ordinary negative traversal result. Population terminals consume temporal
usability while ignoring traversal predicates. Traversal predicates still
govern anchors, intermediate nodes and usable edges. Self reachability
requires the node to be usable in the selected view. Stored structure is
available explicitly through `Structural()`.

Page fingerprints include the exact UTC ticks. Mutation bindings and delta
requests retain the selected instant through version/request clones; a
delta compares materialized initial and final relations at that one instant.
Selecting its view does not change the addressed structural mutation into a
temporal filter. Native recursive shortcuts require complete temporal
qualification; the ordinary qualified frontier route remains available.

**Presence and contribution ownership.** A present interval with two missing
bounds is unbounded. Explicit absence is empty availability, and a multiple
mapping with no contributions is empty. Neither state deletes its node or
edge. Finite windows are normalized and combined by `GraphWindowSet`.
Recurrences contribute independently; an exception belongs to its complete
rule identity and graph/owner scope, not to another rule or the final union.

The accepted gap, fold, boundary pairing, missing-day and generated-window
choices remain the rules in D-006 through D-011. D-012 counts valid logical
occurrences before clipping and exceptions, without refill. D-013 retains
the separate inclusive original-start limit and exclusive availability end.
The native adapter passes these structured inputs to the shared preparers.

An `OnClearSet` declaration is accompanied by a native comparison of every
declared assignment against the actual recurrence row. Only that actual
clear witness disables the contribution. A null or malformed active rule
does not mean absence. Cleared rules do not require exception decoding.
`OnClearDeleteRow` remains an explicit alternative with its own ownership.

**Read and proof ownership.** Feature reads use the genuine read session;
protected mutation/maintenance reads keep their separate authority. Pages
and parent-child ordinals are bound to their actual native query, not
guessed CLR equality. Occurrence expansion runs after native readers close.
No per-occurrence SQL or arbitrary time horizon supplies completeness.
Internally owned native result roots must retain their actual provenance
when composed with Host queries; arbitrary raw SQL remains unqualified.

Finite and composite availability cursors preserve true bounds, requested
demand, monotone proved prefixes and demand completion. Global-tail proof
is separate: filtered demand EOF does not imply that no later contribution
exists. All retained pages, copied windows, continuation heads and calendar
captures remain charged to the same execution until released.

**Mutation and Host-save validation.** Replace, extend and withdraw use the
existing native mutation frame, protection, private change, proof and
publication owners. A replacement can clear only declared controllable
contributions. Mathematical overlap does not authorize rewriting independent
Host-owned rows. A single-interval mapping rejects an unrepresentable split;
empty availability retains the owner and unrelated data.

Affected-owner validation reloads actual persisted state and includes all
relevant current windows, recurrences, exceptions, duration sections and FIFO
requirements. Explicit Host-save coordination invokes that same validation
after the Host save and before successful proof/adjacency/effect publication.
It does not make arbitrary uncoordinated Host writes part of a Graph boundary.
Finite coverage checks derive demand from the affected input rather than a
sample horizon. Maintenance remains a reporting consumer; local mutation
validation does not call its scan-all entry point.

### Re-evaluation Triggers

- A provider can demonstrate a complete native temporal translation with
  the same calendar, counting, ownership and proof contracts and a measured
  whole-operation footprint advantage.
- A native source or generated model cannot preserve actual owner/rule
  correspondence, clear-assignment comparison or result-root provenance.
- An independent case violates exact tick admission, view propagation,
  count-before-exceptions or demand/global-tail proof separation.
- A supported workload exposes excessive admission-table, prepared-payload
  or child-projection costs that justify changing the shared adapter shape.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-03: Updated implementation references to the existing shared relational owners;
  technical behavior, recording date and proposed status remain unchanged.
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
- 2026-11-29: Wrote the reproduction commands for the Microsoft Testing Platform;
  the decision is unchanged.
- 2026-12-15: Corrected the implementation references to the implemented state; the decision is unchanged.

### Implementation References

- [Scope view selection](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Structural.cs),
  [read request](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphReadRequest.cs) and
  [page bindings](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Sets.cs).
- [Delta selection](../../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphReachabilityDeltaRequest.cs) and
  [native captures](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphMutationDelta.cs).
- [Time policy](../../src/Doka.Graph/Validity/GraphTimePolicy.cs),
  [window sets](../../src/Doka.Graph/Validity/GraphWindowSet.cs),
  [finite source](../../src/Doka.Graph/Validity/GraphWindowSetAvailabilitySource.cs) and
  [composite source](../../src/Doka.Graph/Validity/GraphUnionAvailabilitySource.cs).
- [Bounded feature reads](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphFeatureReadSource.cs),
  [shared decoding](../../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/Features/GraphRelationalFeatureDecoding.cs),
  [availability preparation](../../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/Features/GraphRelationalAvailabilityPreparation.cs)
  and [native admission](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphTemporalAdmission.cs).
- [Temporal write plan](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphTemporalWritePlan.cs),
  [complete owner validation](../../src/Doka.EntityFrameworkCore.Graph.MySql/Maintenance/MySqlGraphConfiguredValueValidation.cs)
  and [Host-save coordinator](../../src/Doka.EntityFrameworkCore.Graph.MySql/Proofs/MySqlGraphHostSaveCoordinator.cs).
- [Core adapter tests](../../tests/Doka.Graph.Tests/Validity/GraphAvailabilitySourceTests.cs),
  [native view tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphAsOfTests.cs),
  [native identity tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphAsOfIdentityTests.cs)
  and [structural isolation](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalStructuralIsolationTests.cs).

These links identify source and test responsibilities; the CI and the release
candidates run the tests on every engine of the platform matrix. This record
does not establish a support result for another provider or engine profile.

### Sources

- No external sources; repository evidence only.
