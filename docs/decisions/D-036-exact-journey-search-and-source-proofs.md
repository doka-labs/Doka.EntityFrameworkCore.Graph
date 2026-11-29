---
id: D-036
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "One exact journey engine, qualified state reductions, temporal source proofs and shared resource ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-036 -- Exact journey search and source proofs

## Context and Problem Statement

Journey queries combine original graph identity with departure-dependent
constant or affine durations, node and edge availability, repeated windows,
waiting restrictions and optional absolute deadlines. The result may need to
prove existence, return an admissible timed witness, minimize arrival time or
minimize elapsed duration from the first actual departure. The two temporal
optima use original-edge count as their secondary criterion.

An earlier arrival at a node is insufficient to characterize every legal
continuation. A later arrival may meet a no-wait opening, preserve more of a
total waiting allowance or have a later first departure that improves the
fastest objective. Revisits and zero-time cycles require explicit treatment.
Compact interval and recurrence inputs also do not imply a small number of
reachable temporal states.

The decision is how to provide one complete semantic authority while retaining
useful reductions for combinations that actually satisfy their proofs. It
must also distinguish demand coverage from source-global knowledge: a source
that filters out a later true window cannot use its local enumerator end to
prove that no such window exists.

## Decision Drivers

- Preserve canonical graph/node/original-edge identity and the qualified view.
- Include integer interior departures, nonFIFO profiles and legal revisits.
- Preserve initial-delay, intermediate-wait, deadline and hop-tie semantics.
- Use exact arithmetic and classified range failures without hidden horizons.
- Share duration, recurrence, source-coverage and witness authorities.
- Apply reductions only when the complete request and source prove eligibility.
- Account for every real owner under one execution budget and cleanup contract.
- Compare independent expected facts as well as conservative and reduced runs.
- Keep native integration and broader comparison evidence explicit and pending.

## Considered Options

- One exact lifted engine with qualified reductions
- Separate specialized temporal engines
- Node-only labels under restricted model contracts

## Decision Outcome

Chosen option: "One exact lifted engine with qualified reductions", because
it supplies a complete reference for the admitted combinations and lets each
reduction reuse the same admission, source, arithmetic and witness rules.

Use concrete arrival states and bounded deferred generation. Existence and
Any use a fair schedule of the same work descriptions. EarliestArrival and
Fastest use an agenda ordered by proved lexicographic lower bounds. The
conservative comparison disables reductions within this same engine; an
independent tiny exhaustive oracle supplies separate expected results. The
current producer uses bounded ordinary-first advancement while preserving all
pending proof bounds; it promises no globally future-first source I/O order.

Keep the temporal source protocol optional. Structural reads continue to use
their existing source contract. Journey execution borrows the same complete
canonical identities and view, then consumes bounded temporal facts. Provider
adapters supply qualified facts and perform native reads; graph and temporal
semantics remain in the shared core.

### Consequences

- Good, because interior departures, resource-dependent state differences and
  revisits retain a complete common reference instead of relying on a model
  assumption that a particular request may violate.
- Good, because reductions and both scheduling modes share concrete admission,
  recurrence provenance, stable witnesses and resource-failure handling.
- Good, because source coverage and wide-range obligations remain visible to
  negative and optimality proofs, including work not yet materialized.
- Bad, because the finite lifted state space can be very large relative to a
  compact input; finiteness gives neither a polynomial bound nor a practical
  footprint guarantee for every unbounded-budget query.
- Bad, because exact deferred lower bounds, witness lifetimes and reduction
  preconditions require more proof and adversarial tests than a node-only loop.
- Bad, because the native consumer and complete comparison program still
  require their own implementation and evidence before broader qualification.

### Confirmation

The current bounded core and comparison tests are installed in the product
repository. All solution projects built in Release with zero warnings and
errors; the complete Core and common EF suites passed without exclusions.
Independent journey correctness, source contracts, range, ownership,
ordinary/wide scheduling, the source-minimum/return control and the complete
bounded cost/maintenance comparison have executed evidence. The shared
observation foundation and temporal producers are qualified for their tested
accounting and failure controls. Default diagnostics and collectors stay null;
residual-row scans record real work and checkpoint the original clock/token.

The earlier native regression matrix and foreign-budget propagation control
passed on MariaDB 10.11, 11.4, 11.8 and 12.3. Production libraries and
configuration are unchanged; only core tests/fixtures were added or enriched
for the later comparison run. This preserves the recorded native evidence,
not a fresh matrix execution. Its structural/read-lifetime and writer-probe
profiles qualify neither native journeys nor productive writers.

From the repository root, reproduce the build and full core suite:

```text
dotnet build Doka.Graph.slnx --configuration Release --no-restore
dotnet test tests/Doka.Graph.Tests/Doka.Graph.Tests.csproj --configuration Release --no-build
```

For subsequent source changes, repeat these checks against matching source
and configuration inputs. Zero build warnings/errors and applicable passing
tests without skipped required combinations remain necessary. The following
proof dimensions are explicit confirmation requirements:

- Independent finite-tick enumeration agrees on existence, objective pair and
  every returned witness. Include an interior singleton departure, negative
  and zero arrival slopes, and a later candidate that improves a hop tie.
- No-wait revisits, source returns, local/total wait tradeoffs and zero-time
  cycles preserve the full state semantics. Initial delay never consumes
  intermediate waiting or contributes to Fastest elapsed duration.
- Partial point coverage cannot prove node usability. Wrong demand identity,
  regressing prefix/completion/global proof and premature null are rejected.
  The true windows [0,K) and [K,K+10), queried over [M,K), complete the demand
  while withholding global-tail proof for the omitted second window.
- Reference and each eligible reduction agree with independent expected facts.
  Required negative controls disable reductions for finite wait caps, closure
  gaps, conflicting first-departure/wait/hop tradeoffs and hidden temporal
  sources. The constant two-edge flexible-start case consumes the complete
  translation certificate without enumerating the first-start tick axis.
- Raw template shifts, overlap conflicts, original recurrence partners and
  Count semantics survive clipping, exceptions and nonchronological demands.
  No contribution cutoff or array end fabricates source-global exhaustion.
- Wide arrival/duration obligations remain classified until true exclusions or
  valid optimum lower bounds resolve them. Equal-bound nonfailure work is
  considered before an otherwise competitive range failure.
- Exact work/retention boundaries, stale tickets, parent retention, comparer
  failure, cancellation and source/cleanup faults release every real owner.
  A nested cleanup budget failure retains its original exception and cannot
  become an exploratory success merely because its execution owner matches.

The bounded current-core comparison executes nineteen test cases and emits
sixty-three operation/owner records. Forty-two observed ledgers are valid and
end with balanced roles, zero retained ownership, closed source cursors and
withdrawn active capacities; twenty-one controls use a null collector.
Independent outcomes and original-edge witnesses accompany terminal cases.
The forced-history case instead measures a valid nonoptimal owner protocol,
not terminal search or source IO. Gain, neutral and loss cases, immutable
input declarations, transient overlap, copies/preparation, numeric widths,
source demands, observer work and concrete maintenance changes are reconciled
below. This satisfies the current bounded cost/maintenance obligation without
claiming a universal resource winner.

The reporting control preserves a real empty BeforeCleanup sample, including
its used/free slot history, instead of serializing it as absent. The regression
failed before the targeted report projection correction and passed afterward;
only four empty-boundary records changed. Costs, outcomes and actual source
calls remained identical. Null still means no sampled boundary, not zero
observed live payloads.

Reproduce the comparison and source-transfer controls after the build:

```sh
dotnet test --project tests/Doka.Graph.Tests --configuration Release --no-build -- \
  --filter-class "*GraphJourneyFootprintTests" --filter-class "*GraphJourneyComparisonTests"
dotnet test --project tests/Doka.Graph.Tests --configuration Release --no-build -- \
  --filter-class "*GraphJourneySourceTransferTests"
```

Native journey integration is qualified by the native journey and public routing
consumer tests. They cover the actual EF facade and temporal source, host view
and reader lifetimes, generated-model parity and supported engine combinations.
Existing native structural evidence is not a journey qualification result.

The broader 18-family comparison program extends beyond the completed bounded
core packet, including additional journey input families and native/database
comparisons. The current cases do not complete that broader footprint and
maintainability comparison. That work must retain source rereads,
generated/examined/admitted/discarded states, peak retained logical records,
queues, maps, predecessor history and output ownership; it must not replace
these with CPU or latency pass thresholds.

## Pros and Cons of the Options

### One exact lifted engine with qualified reductions

- Good, because all admitted temporal combinations have the same complete
  transition and proof authority, with reductions justified by their actual
  future-equivalence or simulation conditions.
- Good, because one witness and cleanup implementation serves conservative,
  reduced, fair and optimizing execution.
- Bad, because very large feasible departure families can still create many
  concrete states, and unseen temporal sections may keep weak lower bounds.
- Bad, because testing every reduction's positive and negative preconditions
  remains necessary even though the semantic kernel is shared.

### Separate specialized temporal engines

- Good, because an explicitly qualified FIFO, event-arc or constant-interval
  model can use a representation and search specialized to its own structure.
- Good, because independently measured specialized engines may offer a better
  footprint for some important input families.
- Bad, because dispatch must prove every model assumption and still cover the
  combined affine, recurrence, no-wait and waiting-resource contract.
- Bad, because separate admission, range, witness and source-completeness paths
  can diverge; adding a general fallback would restore much of the selected
  engine while retaining those additional maintenance obligations.

### Node-only labels under restricted model contracts

- Good, because static nonnegative models without continuation-relevant time or
  resource distinctions can use compact labels and familiar shortest-path
  machinery with suitably proved objective and tie rules.
- Good, because a restricted earliest-arrival FIFO model can admit stronger
  node-level dominance than the complete journey contract.
- Bad, because node identity alone loses arrival, first-departure or waiting
  distinctions required by the admitted no-wait and capped-wait cases.
- Bad, because an earliest prefix need not supply the best secondary hop
  result, and a later or higher-wait prefix can have a different continuation.
  This option cannot serve as the complete-contract backend; it is credible
  only behind separately proved restrictions.

## More Information

**State, request and objective authority.** Let M be DateTime.MaxValue.Ticks
and K=M+1. Departures are integer UTC ticks in [0,M]. GraphTimePolicy interprets
request t0, latest first departure D and latest arrival A once, using its
existing defaults; callers are not required to pre-normalize ordinary Local
or Unspecified values. Stored arithmetic uses exact UTC ticks.

An already-started state retains canonical node v, arrival a, first actual
departure f when Fastest needs it, and total intermediate waiting W when that
resource affects continuation. A proof may omit an irrelevant axis. Hop
count belongs to the label and stable witness, not the equality key. Equal
future-equivalent states retain a no-worse hop witness; a tentative first
discovery is not itself an optimality proof.

The virtual initial condition is distinct from a revisit of the source. An
initial departure s is t0 or s>=t0, subject to inclusive D. It checks source
usability at s, sets f=s and W=0, and applies no initial transfer or waiting
charge. A later source visit follows ordinary visit rules and preserves f/W.
A zero-edge self witness checks real membership and node usability at t0 and
the arrival bound, has no departure, and has zero elapsed time/wait/hops.

For an ordinary visit, w=s-a must meet wait mode, minimum transfer, local and
request per-visit maxima, and any total limit on W+w. The node must cover the
entire stay including its endpoints. Edge availability admits departure s;
Throughout additionally covers [s,b), allowing arrival at an excluded edge
end but never departure there. Destination usability and inclusive A remain
independent checks.

EarliestArrival minimizes (arrival, originalEdgeCount). Fastest minimizes
(arrival-f, originalEdgeCount), excluding delay before f. Remaining schedule
ties have no canonical winner promise. An exploratory result can retain a
complete valid incumbent without asserting a completed optimum or NoRoute.

**One exact integer transition authority.** In one raw affine section, let c
already include the original phase adjustment, p be signed and q>0:

```text
raw(s) = (c+p*s)/q
d(s)   = ceil((c+p*s)/q), with c+p*s >= 0 required first
b(s)   = s+d(s) = ceil((c+(p+q)*s)/q)
```

For an original numerator C+p*(s-origin), c=C-p*origin. Preserve that actual
origin in the source facts even when algebra uses c. A finite target window
[L,U) has the exact inverse:

```text
q*(L-1)+1 <= c+(p+q)*s <= q*(U-1)
```

An inequality alpha*s<=beta yields an upper bound floor(beta/alpha) for
positive alpha, a lower bound using mathematical signed ceiling for negative
alpha, or a constant all/empty decision for zero alpha. Intersect these bounds
with the true source/function domains, stay constraints and real deadlines.
This retains integer interior starts and decreasing or constant-arrival
sections. Wide preparation uses exact integer arithmetic; duration evaluation
uses the existing common authority and one ceiling. Negative raw duration
cannot be hidden by rounding it to zero.

True infinite bounds omit their corresponding inequality. A generated finite
K or value beyond K remains finite. Apply independently known request and true
availability exclusions before projection, then retain otherwise relevant
unrepresentable continuations as exact range obligations before operational
clipping. They are not fabricated DateTime states. Existence/Any can complete
with another valid representable witness; a negative result cannot hide a
remaining relevant obligation. An optimum additionally requires every
unresolved objective/hop lower pair to be no better than its incumbent.

An otherwise relevant wide arrival/duration family with target availability
not qualified as truly unbounded receives negative-only target qualification.
When dedicated work is selected, its helper requests the legal native tail
[M,K), validates progress through the shared coverage authority and requires
complete demand plus qualified global-tail proof after source cleanup.
Restrict the boundary inverse to delivered true target domains, preserving
gaps, exact function phase and finite versus infinite bounds. Only a proved
empty intersection excludes that family. Missing global proof or omitted
future contributions preserve the original unfiltered range obligation;
actual source and cleanup errors still propagate.

A completed ordinary target read can already provide the required negative
certificate. It retains its real Requested range ending at E<=K, including
E<K. Every delivered row must have received its actual domain analysis and
the cursor and its administration must have closed successfully. The global
certificate covers undisclosed contributions at or after E; wide arrivals are
at or after K>=E. Reusing those delivered true domains therefore needs neither
another dedicated tail read nor a fabricated [M,K) request. It never widens
Known, authorizes occupancy/dominance outside Known, creates a positive wide
witness or extends duration validation beyond the proved prefix. Executed
range and scheduling regressions qualify these bounded mechanisms. Their
actual transient, numeric and source costs also enter the bounded comparison
below; none supplies a positive unrepresentable witness.

**Scheduling and proof of termination.** For an ordinary real transition the
lifted objective increment is (b-a,1), which is nonnegative even for nonFIFO
profiles. The virtual first transition has earliest increment (b-t0,1) or
fastest increment (d(s),1). This supports lexicographic label setting on the
complete lifted graph; it does not prove node-only label setting for the
original time-dependent graph.

Optimizing execution orders materialized states, edge-discovery continuations,
temporal-source continuations and remaining integer-departure intervals by
safe lower bounds. Unread sources remain in the proof. A first generated
target is not automatically optimal. An exact minimum target can complete
only after the remaining bounds cannot improve its objective/hop pair.

The current ordinary-first producer keeps three independent lower pairs:
N for remaining native candidates, W for unresolved wide qualification and
F for future unprepared pieces. Its key is min(N,W,F), with original hop
components. One turn advances one bounded source batch or one independent
charged target-domain frame, including a rejected frame. Preparing a piece
does not immediately drain later domains. A smaller F can remain a proof
obligation while bounded ordinary prerequisite work advances; this policy
does not promise actual global F-first I/O.

Remaining N is refined from all residual cached rows, whose order is not
promised, intersected with the actual native slice. Incomplete coverage also
contributes its unread-prefix floor. The metadata-derived pair is combined
by maximum with the already-paid whole-piece lower pair, since both bound
the same remaining native candidates. The result is then combined by minimum
with independent F and W. Flexible initial Fastest keeps its zero or declared
whole-edge constant generic floor for unseen data; a sampled profile cannot
justify a stronger future bound. Reusing delivered metadata adds no uncharged
independent inverse or cloned examination credit.

Existence/Any use fair round-robin advancement of ordinary bounded work
records. Ordinary positive work runs before negative-only wide jobs while it
can still succeed. Optimizing scheduling considers both categories and lets
ordinary work win equal complete pairs. This changes scheduling rather than
admission or identity. All schedulers checkpoint the shared operation.

Negative-only jobs use an optional boundary queue allocated on first need.
A detached GraphJourneyWideWork owns an immutable family: its departure range,
raw duration domain/function/origin phase, Throughout bound and any required
additional hop. It binds the same execution and retains its original parent
through an alias, independently of later ordinary piece fields. Description
and ticket are separately counted. Its unused/spent analytic credit transfers
once; each later independent domain acquires its own examination. The target
helper is allocated only when that job is actually selected. Ticket requeue
moves the same owner; failed publication compensates the detached description
and parent lifetime.

This split can avoid unnecessary tail I/O, while detached descriptions,
tickets, parent retention and optional queue storage can increase another
workload's footprint. It establishes no universal CPU or heap winner.

There are finitely many complete state keys for a finite qualified graph and
representable times. Equal full keys close zero-time cycles by a no-worse hop
label; positive-time revisits remain distinct. This introduces neither a
fixed hop limit nor an artificial calendar horizon. Native container/witness
range exhaustion remains an explicit failure, never an invented missing edge.

**Residual metadata work and its observation.** The remaining
native bound scans r residual cached rows in O(r) row visits per invocation,
including rows that may be in an unfavorable order. Repeated suffix scans can
therefore require O(r^2) aggregate row visits; exact BigInteger comparisons
also have representation-dependent cost. No per-row result cache is added by
this calculation, but that observation is not an allocation-free claim.

The implementation records every visited residual row when a collector is
present and calls the existing GraphExecutionScope cancellation/time
checkpoint inside the loop, including when observation is disabled. Executed
controls interrupt a real long scan through that same operation scope. A
metadata visit adds no graph transition or independently charged domain
inversion; its mechanical work remains separate from the traversal-examination
counter. These checks preserve responsiveness without removing the suffix
rescan cost. The bounded comparison reports actual scanned rows alongside
larger loss and neutral cases; it does not establish asymptotic optimality.

**Qualified reductions.** These are project continuation proofs, not direct
transfers of a paper's algorithm to a broader model. A pruned expansion does
not release a predecessor still needed by another witness.

- R1, same-arrival Pareto dominance: at the same v and a, keep x over y only
  when x has no more hops, no greater W when total waiting matters, and no
  earlier f when Fastest matters. All relevant dimensions must favor x;
  conflicting W/f/hop tradeoffs remain separate. The same future departures
  then preserve feasibility and the requested objective.
- R2, earlier-arrival simulation: require a(x)<=a(y), allowed waiting, no
  finite request per-visit cap or local maximum, and one continuous node
  window containing both arrivals. Require no worse hops/f and, when a total
  cap exists, W(x)+a(y)-a(x)<=W(y). Copying y's actual departures proves the
  rule without a FIFO assumption. NoWait, closure gaps or failed resource
  inequalities defeat this proof.
- R3, exact arrival plateaus: collapse a complete equal-arrival departure
  plateau only when f is already fixed and W does not distinguish future
  admission, with the other full state fields equal. For p+q=0 the admitted
  interval is a plateau; other rounded plateaus require exact inverse bounds.
  A flexible first Fastest departure changes f, and a total waiting resource
  generally changes W, so neither is silently collapsed.
- R4, complete-relation translation: require a source-derived certificate
  covering every relevant node/edge source in the qualified view. Availability
  is absent or truly unbounded, durations are departure-independent constants,
  structural conditions are stable and remaining stay/wait constraints are
  relative. Observed rows or one physical source do not establish this fact.
  Shifting a journey with f>=t0 earlier by f-t0 preserves every intermediate
  wait, total W, duration and hop count, while satisfying the same upper D/A.
  Thus a qualifying first-start slice at t0 suffices even with NoWait or
  finite relative caps. Qualified suffix dominance additionally requires an
  earlier arrival, no worse W, and a no-worse elapsed/hop pair for Fastest;
  Earliest uses strictly earlier arrival or an equal-arrival hop comparison.

**Original recurrence provenance and duration ownership.** Existing UTC and
calendar occurrence selection owns Count, clock gaps/folds, selected partners
and original bounds. Availability can union connected windows. Repeated
duration retains the original selected occurrence/partner, true template
domain and function origin before union, exceptions or query clipping.

Own the raw template sections and translate their true domain and phase before
operational preparation. A prototype ending at UTC tick zero can be empty in
an ordinary absolute profile yet become nonempty after a period shift. Its
raw input cannot be reconstructed from that empty prepared profile. Calendar
templates use each selected original UTC partner start and the declared
finite anchor; a clipped fragment start cannot replace that origin.

Validate generated raw overlap equality, nonnegativity and coverage through
the common duration authorities. Different raw functions that happen to share
one ceiling are not equal. Constant duration and contribution sources are
exclusive authorities when an applicable traversal actually selects them;
raw projection alone does not force duration work before the actual attempt.

Finite DateTime ticks do not by themselves bound an unlimited sequence of
raw occurrences with a negative-infinite prototype lower bound. The producer
must prove a finite relevant index interval, provide an analytic identical
constant closure, or report a proved source failure. It cannot invent a
maximum occurrence count or false EOF.

**Demand progress and global-tail proof.** Each cursor preserves its requested
range, a monotone proved prefix, completion and any already established global
certificate. Null output requires complete demand coverage. Partial metadata
may already carry source-global proof, but terminal-gap inference requires
both completion and a qualified global-tail certificate, interpreted with the
returned true bounds. Duration validation remains limited to the proved
prefix even when a returned raw domain extends further.

For [0,K) and [K,K+10), demand [M,K) returns the first true window. Filtering
the second window and reaching an array end does not certify the global tail.
The same applies to an empty demand and to duration contributions. A fully
handed true tail, or an empty source, can supply a qualified certificate.
Fastest demands can move backward in absolute time, so independent demands
reopen sources or use an actually covered retained cache; a shared advanced
forward cursor or observed min/max timestamps cannot prove missing coverage.

**Shared storage and resources.** Reuse the common immutable label-slot arena
and reference-map publication owner for weighted and journey consumers.
Those owners manage reserved construction, immutable versions, parent
references, iterative release and failed-publication compensation. Journey
keeps its time payload, full-state/dominance policy and mixed agenda; weighted
search keeps its numeric payload and round/heap policy.

Reserve before materializing each actual label, candidate, separate index
entry, ticket, source/provenance row, helper and newly owned output step.
Retain overlapping representations and stale versions until actually released.
Use borrowed arena/profile views synchronously; never retain them across
mutation, growth, await or disposal. One lazy interval describes future work;
it does not represent already admitted states without their individual
accounting.

An actual state/edge/direction examination is charged before semantic work.
One precharged analytic attempt may transfer its credit once to its first
concrete continuation; later departures, newly analyzed sections or another
visit require their own attempts. Cached edge metadata cannot replay credit.
No fictitious per-tick work is charged for a span excluded analytically.
Logical retained-record budgets and peaks are not byte/RAM guarantees.

Observation is internal and explicit. An ordinary journey call leaves both
GraphJourneyDiagnostics and the collector null; no fallback diagnostic object
is created. An explicitly supplied diagnostic object can retain its existing
scalar counters without a collector. With a collector, search, preparation
and temporal sources share the same operation scope and fixed role/work
storage. Observation introduces no second budget or clock authority.

Role annotations accompany the existing successful reservations and releases
with their actual counts and order. Label payloads are counted once; parent
or incumbent alias holders have their own roles without adding another
payload record. Reports distinguish acquired, current, released and maximum
counts by role, and the role decomposition at the actual greatest simultaneous
logical peak. Independent per-role maxima need not coincide and cannot be
summed as that global peak.

Producer observations include actual outer and nested source opens, read
attempts, returned rows and EOFs; projection copies; raw duration validation
and agreement; UTC occurrence selection and analytic skipping; calendar
positions, clock candidates and selected partners; cut copying and merging;
and actual zone partitions. Journey observations cover prepared sections,
availability scans, interval inversions, dominance, agenda work, reconstruction
and cleanup attempts. Outer handoffs, nested reads and projection copying
remain distinct events. Sort-input counts describe rows submitted to sorting,
not an invented count of runtime comparison calls.

Capacity gauges follow actual active-owner backing slots, growth and
withdrawal. A cleared reusable container can retain capacity; ending an
owner's gauge does not assert that the garbage collector freed its array.
Numeric observations describe existing arithmetic and signed encoding widths.
These widths are not unique CLR backing bytes or physical heap measurements.
Guarded BigInteger conversions used only for observation can allocate; the
unobserved path skips those reporting-only conversions.

At published, pre-output and pre-cleanup boundaries, synchronous scalar scans
sample live, current, initial, pending and noncurrent payload ownership,
references, slots and parent depth. Noncurrent predecessor history is a subset
of live payloads, not additional payload ownership. The largest sampled subset
is not an exact operation-wide maximum. The scans do not reinvoke key
comparers or acquire extra payload aliases, and their visited slots, map
entries and parent links are observation overhead. With S used slots, L live
payloads, parent depth D and M current-map entries, one sample can require
O(S + L*D + L*M) work; repeated samples add that cost. Data-only snapshots do
not retain graph values, keys, sources or contexts. A real empty live-payload
sample retains its boundary and slot history; only an unsampled default is
absent from the report.

The collector uses fixed arrays/scalars and a synchronization gate; explicit
snapshot capture copies its data. Peak-role copying, snapshot copies and
ownership scans have their own reported work. Nominal observation storage
includes the scope's collector reference, a byte-backed role on existing
journey work descriptions, the agenda's optional diagnostic reference and
capacity-withdrawal flag, and withdrawal flags on existing temporal owners.
Explicit diagnostics hold their snapshots and ownership samples. No
observation field is added to each label or arena slot. These declared fields
do not establish CLR layout, heap size, an allocation-free operation or a
CPU/heap advantage. Invalid observation reports remain distinguishable from
query outcomes and do not replace the real budget counter.

One GraphExecutionScope owns elapsed time, cancellation and logical budgets
through source preparation, search and reconstruction. Readers close before
handoff. Cleanup remains effective after cancellation and preserves primary
plus cleanup errors. Only an eligible budget failure from the same execution
can become an exploratory stop; known cleanup origin remains attached to the
original exception even when a source relays it as a later read error.

**Bounded complete-cost observations and maintenance.** The bounded data retain
gains, neutral results and losses for the declared literal inputs. On the
layered DAG, combined reductions lower attempts from 1,956 to 504 and logical
peak from 1,359 to 617. The NoWait antichain instead keeps 250 attempts, makes
15,500 dominance comparisons, prunes nothing and raises peak from 1,007 to
1,259. Calendar partners keep the same schedule and raise peak from 19 to 21.
These are actual logical work/ownership contrasts, not CPU or heap measurements,
and they do not establish one minimum-resource choice.

The forced-history component retains 193 payloads, including 48 noncurrent
parents, while 144 output steps overlap; its peak rises from 577 to 865.
Those parents are a subset of live payloads. This valid nonoptimal owner
protocol is not terminal search or source IO. The certified-cycle contrast
also has unequal proof scope: the reference remains incomplete after twelve
attempts while the certified reduction proves NoRoute after two. Read,
read-plus-cleanup and cancellation controls preserve original objects/tokens
and real owner release; a transition stop remains truthfully incomplete.

Immutable declarations and query-owned preparation are separate. The UTC case
binds sixty-four occurrences, three raw sections and sixty-six cuts before
execution. Availability and duration each read the shared cut source, returning
and copying 132 cut rows, with 194 duration-row copies for one traversal.
There is no implicit cross-producer cache. The wide-raw peak overlaps 128
projection rows and 128 copied duration rows. Origin/coefficient signed widths
reach thirteen bytes and inverse intermediates nine bytes. Fixture construction
time, unique BigInteger backing allocations and physical heap are unmeasured;
capacity slack, copies, arithmetic and logical ownership remain separate units.

Observation has substantial costs of its own. The optional collector has five
arrays with 292 long cells, or 2,336 raw array-payload bytes, before its object,
references and scalars; explicit capture copies 110 entries. The observed DAG
reference records 6,381,064 arena-slot scans, 36,727,843 parent-link scans and
525,732,901 map-entry scans. These are optional observer work, not base
algorithm time or a CPU saving. A null collector performs no owner-subset
scans. Collector-null comparisons still supply scalar diagnostics and a test
recorder; isolated R1-R3 versus null-All also differ in reduction mode. They
are not allocation-free default experiments. Recorder lists, wrappers,
captures, serialization and demand-summary scratch are separately disclosed
measurement overhead, not algorithm savings.

Three concrete changes demonstrate the maintenance boundary:

- Visit/transfer changes belong to GraphJourneyAdmission.DepartureDomain and
  Evaluate, consumed by DepartureCursor and Search. The source-minimum tests
  cover initial exemption and real return with None and All. A changed future
  equivalence also requires review of the state key, the one
  GraphJourneyDominance.Dominates function and R2/R3/R4 proof conditions.
- Raw phase, equality or rounding changes belong to GraphDurationArithmetic
  and its contribution producer. The shared GraphJourneyTickIntervals.Solve
  inverse is re-derived once for departure, boundary and R3 plateau consumers.
  Independent oracle arithmetic remains separate test evidence; production
  admission is not copied into four engines.
- Coverage changes belong to GraphJourneyTemporalCoverage.ValidateProgress
  and HasCompleteGlobalTailProof, then the affected producer and departure/
  target-tail consumers. UTC/calendar selectors serve both availability and
  duration; journey search does not parse another recurrence implementation.

Weighted and journey payloads share arena/reference-map lifetimes, typed batches
share reservation/copy/clear/compensation, and one scope/cleanup authority owns
failure eligibility. This is named coupling: changed guarantees require their
proof gates, negative controls and owner/report sites to stay coherent. No
new framework or duplicate semantic engine is needed. The bounded observations
support retaining qualified combined reductions with the conservative reference
and isolated test controls, including the measured losses. They justify no
automatic shape classifier, public strategy flag, universal CPU/heap claim or
performance threshold. Broader input families, native/database execution and
the full eighteen-family program retain separate comparison duties.

**Literature transfer limits.** Jain and Sahni's 2022 interval model assigns a
constant travel duration to each closed departure interval. Its min-hop
foremost prefix counterexamples motivate retaining sufficient labels. Its
cycle-removal reasoning assumes the waiting behavior of that model. The paper
does not prove our affine, forbidden/capped-wait or total-wait-resource
combination, and its closed intervals are not our half-open window contract.

Bentert et al. use explicit discrete time-arcs with local minimum/maximum
waiting and permit zero transmission time. Their complexity depends on that
explicit time-arc representation. It does not establish a comparable bound
for compact recurrence/affine inputs with the full resource contract here.

Dean's study assumes FIFO arrival functions and covers discrete and continuous
representations. It supports considering specialized FIFO algorithms, not
applying their node-level dominance to the complete nonFIFO and constrained
journey model. The exact state, signed inversion and reductions above require
their own project proofs and independent tests.

### Re-evaluation Triggers

- An independent counterexample violates a state equivalence, agenda lower
  bound, reduction precondition or minimum-hop witness claim.
- A source cannot preserve demand identity, monotone proof or truthful global
  tail evidence, including after a seek, exception or calendar partner split.
- A new temporal admission condition distinguishes histories currently merged
  by the full state or a declared whole-relation translation certificate.
- A proposed specialized model has a complete eligibility proof and measured
  total-footprint advantage without duplicating semantic authorities.
- The native consumer exposes an unsupported read-view, converter, generated
  model or recurrence execution boundary during native journey qualification.
- Cross-family comparisons reveal unacceptable source rereads, state/proof retention or
  maintenance cost for an important declared input family.

### Decision History

- 2026-10-30: Decision recorded with status proposed.
- 2026-10-30: Updated the bounded scheduling and executed-profile evidence;
  observation and comparison follow-through was still pending at that revision.
- 2026-10-30: Recorded integrated producer/journey observation qualification;
  the expanded comparison had not yet executed at that revision.
- 2026-10-30: Added executed bounded complete-cost results, corrected empty
  owner reporting and concrete maintenance interpretation, retaining broader
  program and native integration limits.
- 2026-11-03: Reverified the existing primary sources and recorded actual retrieval dates;
  preserved the technical decision and original recording/approval history.
  Original paper retrievals on 2026-10-30 remain historical evidence; the author-hosted
  Dean PDF was relocated and retrieved again on 2026-11-03.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
- 2026-11-29: The decision-maker accepted the decision.
- 2026-11-29: Status changed from proposed to accepted.
- 2026-11-29: Confirmed by the family proofs F01 through F30 of the coverage
  ledger and the Release runs of this date with SDK 10.0.404 and runtime
  10.0.15: all ten test projects in default selection, every explicit lane
  including packaging and benchmark smoke, the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7, and all six portable targets, each
  with no failures. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Wrote the reproduction commands for the Microsoft Testing Platform;
  the decision is unchanged.
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Public semantic contracts](../limitations.md) and
  [acceptance-case traceability](D-005-contract-and-acceptance-case-traceability.md).
- [Shared search resource accounting](D-002-shared-search-resource-accounting.md),
  [exact duration profiles](D-024-exact-duration-profiles.md) and
  [calendar recurrence execution](D-025-calendar-clock-map-and-recurrence-execution.md).
- [Request interpretation](../../src/Doka.Graph/Journeys/GraphJourneyRequest.cs) and
  [optional temporal source](../../src/Doka.Graph/Journeys/IGraphJourneyReadSource.cs).
- [Concrete admission](../../src/Doka.Graph/Journeys/GraphJourneyAdmission.cs),
  [departure generation](../../src/Doka.Graph/Journeys/GraphJourneyDepartureCursor.cs) and
  [integer inversion](../../src/Doka.Graph/Journeys/GraphJourneyTickIntervals.cs).
- [Traversal](../../src/Doka.Graph/Journeys/GraphJourneyTraversal.cs),
  [search](../../src/Doka.Graph/Journeys/GraphJourneySearch.cs),
  [agenda](../../src/Doka.Graph/Journeys/GraphJourneyAgenda.cs) and
  [qualified dominance](../../src/Doka.Graph/Journeys/GraphJourneyDominance.cs).
- [Shared boundary arithmetic](../../src/Doka.Graph/Journeys/GraphJourneyBoundaryAnalysis.cs),
  [detached wide work](../../src/Doka.Graph/Journeys/GraphJourneyWideWork.cs) and
  [target-tail owner](../../src/Doka.Graph/Journeys/GraphJourneyTargetTail.cs).
- [Coverage authority](../../src/Doka.Graph/Journeys/GraphJourneyTemporalCoverage.cs) and
  [literal contract controls](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyContractTests.cs).
- [Raw recurring template](../../src/Doka.Graph/Durations/GraphRecurringDurationTemplate.cs),
  [template preparation](../../src/Doka.Graph/Durations/GraphDurationTemplatePreparation.cs) and
  [contribution cursor](../../src/Doka.Graph/Durations/GraphDurationContributionCursor.cs).
- [UTC occurrence selection](../../src/Doka.Graph/Recurrences/UtcPeriodOccurrenceCursor.cs),
  [calendar selection](../../src/Doka.Graph/Recurrences/CalendarOccurrenceCursor.cs) and
  [original occurrence](../../src/Doka.Graph/Recurrences/GraphRecurrenceOccurrence.cs).
- [Shared label arena](../../src/Doka.Graph/Execution/GraphSearchLabelArena.cs),
  [reference map](../../src/Doka.Graph/Execution/GraphLabelReferenceMap.cs) and
  [cleanup authority](../../src/Doka.Graph/Traversal/GraphReadCleanup.cs).
- [Observation foundation](../../src/Doka.Graph/Execution/GraphExecutionObservations.cs) and
  [foundation observation tests](../../tests/Doka.Graph.Tests/Execution/GraphExecutionObservationsTests.cs).
- [Independent finite oracle](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyOracle.cs) and
  [independent witness oracle](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyWitnessOracle.cs).
- [Journey ownership tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyOwnershipTests.cs),
  [range tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyRangeTests.cs) and
  [comparison tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyComparisonTests.cs).
- [Ordinary/future/residual scheduling tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneySearchTests.cs).
- [Journey observation tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyObservationTests.cs),
  [duration source observation tests](../../tests/Doka.Graph.Tests/Durations/GraphDurationSourceObservationTests.cs) and
  [recurrence observation tests](../../tests/Doka.Graph.Tests/Recurrences/GraphRecurrenceObservationTests.cs).
- [Bounded footprint tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyFootprintTests.cs),
  [literal inputs and source recorder](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyFootprintFixtures.cs) and
  [initial-source/return control](../../tests/Doka.Graph.Tests/Journeys/GraphJourneySourceTransferTests.cs).

These files identify the actual implementation and test owners. The bounded
core and existing native regression profiles described above have executed.
Producer/journey observations and the bounded current-core cost/maintenance
comparison have executed and source-checked evidence. Native journeys,
productive writers, further provider/input profiles and the complete broader
comparison program require their separate confirmation. This record remains
proposed; implementation and verification do not manufacture approval.

### Sources

- [Jain and Sahni (2022), Foremost Walks and Paths in Interval Temporal Graphs](https://doi.org/10.3390/a15100361) (primary source; retrieved 2026-10-30)
  Sections 1-4.
- [Bentert et al. (2020), optimal temporal walks](https://link.springer.com/article/10.1007/s41109-020-00311-0) (primary source; retrieved 2026-10-30)
  Definitions 1-3 and Algorithm.
- [Dean, Shortest Paths in FIFO Time-Dependent Networks](https://people.computing.clemson.edu/~bcdean/tdsp.pdf) (primary source; retrieved 2026-11-03)
  Sections 1-3.
