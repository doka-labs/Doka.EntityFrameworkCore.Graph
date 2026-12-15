---
id: D-054
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Public journey descriptions and native temporal facts under the existing exact Core journey engine"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-054 -- Bind public native journeys to the exact Core engine

## Context and Problem Statement

The Core journey engine already models exact integer-tick travel, temporal
availability, waiting resources, repeated visits, nonFIFO profiles and
stable timed witnesses. The public graph API needs to select those
semantics and supply native facts without adding a second search engine or
validating duration data before its actual admitted attempt.

Native source projection has additional responsibilities: complete scoped
identity, the borrowed Host read view, selected role values, actual target
node facts, bounded owner-child pages and resource ownership. These duties
must compose with the shared temporal view and source preparation from
[D-053](D-053-public-native-temporal-validity.md).

This record describes public/native integration of
[D-036](D-036-exact-journey-search-and-source-proofs.md). The detailed state,
reduction and source-proof contracts remain there and in the shared Core
authorities; this record does not replace them.

## Decision Drivers

- Preserve all four objectives and their exact/exploratory proof distinctions.
- Require explicit departure, availability and intermediate waiting choices.
- Keep request conversion separate from stored precision and profile arithmetic.
- Reuse original-edge identity, orientation, admission and execution ownership.
- Project target facts and owner children in bounded native relations.
- Preserve validation timing, missing duration and independent duration authority.
- Retain sufficient temporal state for constrained waiting, repeats and nonFIFO inputs.
- Keep elapsed-time, transition and retained-state budgets under one execution.

## Considered Options

- Implement a separate provider journey solver
- Project native facts into the existing Core journey protocol
- Materialize a complete Host graph before running the Core solver

## Decision Outcome

Chosen option: "Project native facts into the existing Core journey protocol",
because the native adapter can own data and identity while the Core remains
the authority for exact admission, objective ordering and proof.

`JourneysBetween` retains two required node keys, a named `GraphDurations`
selection, an explicit default edge availability rule and a `JourneyWaiting`
policy. Its immutable query requires `DepartAt` or `DepartNoEarlierThan`
before inspection or execution. It captures the common read description,
including any explicit `AsOf` view, without inventing another view model.

The native source supplies `GraphJourneyNodeFacts` and bounded original-edge
batches containing already projected target facts. Shared availability and
duration decoding feed the existing contribution protocols. The executor
dispatches `GraphJourneyTraversal`; it does not replace its agenda, lifted
states, arithmetic, dominance or reconstruction.

### Consequences

- Good, because public/native consumers share the exact engine and its
  independent semantic oracles instead of duplicating four solvers.
- Good, because bounded original-edge and target projection preserves the
  same native identity and execution boundary used by structural reads.
- Bad, because future temporal choices can require more retained states,
  prepared profiles and source proofs than a structural shortest-path call.
- Bad, because adapters must keep projected facts and preparation owners
  alive for every Core consumer that can still use them, then release all
  payload and session ownership on every completion path.

### Confirmation

The following checks define the required outcomes rather than assert completed
runs.

- Run the Core journey contract, independent oracle, witness, source-transfer
  and ownership tests. Require all objectives, repeats, zero duration,
  nonFIFO behavior, time-then-hop ties and truthful incomplete results.
- Run `GraphJourneyNativeTests` and `RoutingJourneyConsumerTests` on the
  selected native profile. Require real public API execution, actual mapped
  constants and affine sections, node availability, transfer/stay rules,
  explicit waiting and independent inclusive deadlines.
- Include missing/conflicting duration behind rejected admission, invalid
  relevant duration, unavailable required members, already-at-target and
  actual generated-model/source qualification controls.
- Require unchanged original cancellation objects/tokens where specified,
  aggregate primary/cleanup failures, closed readers, empty tracking state
  and continued ownership of an explicitly supplied Host transaction.
- Compare static and temporal views through public consumers; a support
  inspection must report the same complete request and conditional native
  prerequisites consumed at execution.

The native journey class can be selected with:

```sh
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet test \
  --project tests/Doka.EntityFrameworkCore.Graph.MySql.Tests \
  -c Release --no-restore -- --filter-class "*GraphJourneyNativeTests"
```

## Pros and Cons of the Options

### Implement a separate provider journey solver

- Good, because provider-local structures could be tailored to a narrowly
  qualified storage representation.
- Bad, because exact state, waiting, nonFIFO, tie and proof rules would
  acquire a second authority and a separate regression surface.

### Project native facts into the existing Core journey protocol

- Good, because semantic changes have one admission/search owner and the
  adapter remains focused on native projection, comparison and lifetime.
- Bad, because protocol ownership and honest demand/tail evidence require
  explicit integration work and can retain substantial prepared payloads.

### Materialize a complete Host graph before running the Core solver

- Good, because a detached complete snapshot could make repeated local
  source access straightforward for an explicitly separate snapshot API.
- Bad, because eager materialization adds Host construction/tracking and
  whole-graph transfer costs, changes failure timing and does not implement
  the existing borrowed native read contract.

## More Information

**Request and objective selection.** The exact terminals are `ExistsAsync`,
`FindAsync`, `EarliestArrivalAsync` and `FastestAsync`; each has an explicit
exploratory counterpart. Earliest arrival minimizes final arrival and then
edge count. Fastest minimizes final arrival minus the first actual departure
and then edge count. Existence does not require producing a witness, and an
admissible witness does not claim optimality for either numeric objective.

Departure and deadline input is interpreted once through the mapping time
policy, retaining exact request ticks. No terminal supplies an implicit
current time. `FirstDepartureNoLaterThan` and `ArrivalNoLaterThan` are
independently optional inclusive bounds. An explicit `AsOf` remains an
additional static view selection; it does not replace journey departure,
arrival or dynamic availability evaluation.

**Waiting and node admission.** Exact departure fixes the first actual
departure to readiness; no-earlier departure can select a later one. Initial
delay is separate from intermediate waiting. Intermediate visits apply
mapped minimum transfer and maximum stay together with the independently
optional inclusive per-visit and cumulative request limits. Returning to a
node is a new visit, not a reason to suppress those rules. Forbidden waiting
is an explicit choice, not an inferred zero value for omitted limits.

Core admission requires source availability for the applicable presence and
departure, edge availability at departure, and target availability at arrival.
The mapped per-edge availability rule overrides the request default when
present. `Throughout` additionally requires the whole traversal interval to
remain covered; arrival may equal that interval's excluded end. A zero-duration
edge still requires departure membership. Required node existence remains
separate from traversal and temporal admission.

The already-at-target result has no first actual departure, arrives at the
reference instant and has zero travel duration when the required node is
admissible. It does not consume an invented zero edge or missing duration.

**Duration authority and validation timing.** Selected shared/per-edge
constants and mapped constant/affine sections use the existing exact duration
arithmetic and profile preparation. Missing duration never becomes zero.
Raw projection keeps the selected scalar values without eagerly choosing
between conflicting authorities or rejecting a duration before the relevant
attempt. The Core owns that selection and validation timing after actual
examination credit and the applicable admission checks.

The native profile source prepares its retained raw sections when demanded,
then replaces raw storage with the immutable Core profile. Whole-profile
agreement, nonnegativity, coverage and explicitly requested FIFO checks use
the shared authorities. Mutation and coordinated Host-save validation have
a different boundary: they validate complete persisted affected owners before
successful publication, including unchanged independent contributions.

**Native facts and ownership.** Original edge candidates retain their mapped
identity, stored orientation and existing examination credit. Target-node
facts are projected for the bounded original page with native endpoint
correspondence; the adapter does not issue an additional node lookup for
every output edge. Windows, recurrence rows, rule-local exceptions and
duration sections use bounded multi-owner queries. Calendar expansion and
occurrence selection remain in the Core after readers close.

The feature adapter borrows the real structural read session and never opens
a maintenance mutation frame for a query. Raw decoder reuse does not transfer
write authority. Source preparation, search, reconstruction and cleanup use
one `GraphExecutionScope`; metadata projection cannot duplicate examination
credit or charge a fabricated traversal for every stored scalar row.

**Proofs and retained state.** Repeated visits and zero-duration edges remain
ordinary temporal inputs. NonFIFO and constrained waiting cannot be reduced
to one label per physical node without the Core's complete eligibility proof.
The native adapter supplies no arbitrary horizon, occurrence cap or separate
cycle-removal rule. Qualified Core reductions retain their existing proof
conditions and conservative behavior when a certificate is unavailable.

Temporal cursors distinguish true bounds, complete requested demand and
qualified global-tail proof. A filtered EOF cannot prove an absent later
departure. Independent demands may move backward, so an advanced forward
cursor does not certify a newly requested range. Exact terminals fail when
their proof cannot complete within effective budgets; exploratory terminals
keep a valid candidate separate from an incomplete proof.

The source retains availability payloads, duration profiles and zone captures
while Core facts can refer to them. Raw page storage is released once its
needed facts have been transferred. Continuations, labels, indexes and output
steps retain their actual shared budget ownership. Cancellation and cleanup
do not manufacture an ordinary NoRoute result or transfer commit ownership
away from the Host.

### Re-evaluation Triggers

- An independent timed oracle distinguishes states currently merged by a
  Core eligibility certificate or invalidates time-then-hop ordering.
- A native input/profile cannot preserve selected duration authority,
  target correspondence, admission timing or demand/global-tail evidence.
- An important workload shows that retained raw/decoded facts, repeated
  source demands or native projection IO need a measured shared redesign.
- Another native execution strategy has a complete semantic eligibility
  proof and a demonstrated whole-operation advantage without a second
  independently maintained journey solver.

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

- [Public scope entry](../../src/Doka.EntityFrameworkCore.Graph/Journeys/GraphScope.Journeys.cs),
  [query description](../../src/Doka.EntityFrameworkCore.Graph/Journeys/GraphJourneyQuery.cs),
  [waiting selection](../../src/Doka.EntityFrameworkCore.Graph/Journeys/JourneyWaiting.cs) and
  [read request](../../src/Doka.EntityFrameworkCore.Graph/Journeys/GraphJourneyReadRequest.cs).
- [Native executor](../../src/Doka.EntityFrameworkCore.Graph.MySql/Journeys/MySqlGraphQueryExecutor.Journeys.cs)
  and [native facts/profile adapter](../../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/Features/GraphRelationalJourneyReadSource.cs).
- [Core request](../../src/Doka.Graph/Journeys/GraphJourneyRequest.cs),
  [admission](../../src/Doka.Graph/Journeys/GraphJourneyAdmission.cs),
  [traversal](../../src/Doka.Graph/Journeys/GraphJourneyTraversal.cs) and
  [temporal proof](../../src/Doka.Graph/Journeys/GraphJourneyTemporalCoverage.cs).
- [Duration arithmetic](../../src/Doka.Graph/Durations/GraphDurationArithmetic.cs),
  [profile preparation](../../src/Doka.Graph/Durations/GraphDurationPreparation.cs) and
  [contribution source](../../src/Doka.Graph/Durations/GraphDurationProfileSource.cs).
- [Native journey tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Journeys/GraphJourneyNativeTests.cs),
  [public routing consumers](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.cs),
  [Core oracle](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyOracle.cs) and
  [Core ownership tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyOwnershipTests.cs).

These files establish the implementation boundaries; the CI and the release
candidates run the tests on every engine of the platform matrix. Individual provider/engine profiles retain their own actual
qualification; this record grants no additional provider capability.

### Sources

- No external sources; repository evidence only.
