# Responsibilities and shared rules

This document assigns ownership of graph behavior. The
[contracts](contracts.md) define that behavior; the
[engineering standards](engineering-standards.md) define implementation
and review discipline. These responsibilities do not require an object,
service, interface, runtime pipeline or allocation for every row.

## Internal responsibility boundaries

Package boundaries do not by themselves make a large implementation cohesive.
Source-size review identifies candidates for inspecting actual rule ownership,
shared state and effects. A closed grammar, sweep or resource-owning state
machine can remain one operation when splitting it would obscure its invariant;
moving mixed logic into a topic partial alone does not resolve that coupling.

The following owners separate preparation and rules from execution:

| Owner | Responsibility boundary |
| --- | --- |
| [Schema planner](../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexPlanner.cs) | Source identity, ordered access paths, relationships, auxiliary/proof requirements and adjacency requirements are composed in their original order. Requirement deduplication has one shared owner. |
| [Proof schema](../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphPrivateProofSchema.cs) | Declared layout, physical coordinate validation, key projection and origin interpretation are separate functions over the existing metadata and buffers. |
| [Adjacency model convention](../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencyModelConvention.cs) | Reference selection, role creation, operational columns and witness binding remain distinct from final model capture. |
| [Model compiler](../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelCompiler.cs) | Canonical family normalization, source/feature binding and finalized capture have separate owners. Model validation does not perform those transformations again. |
| [Compiled bindings](../src/Doka.EntityFrameworkCore.Graph/Design/GraphCompiledModelBindings.cs) | Definition records, source/storage records and expression decoding share the format contract while owning separate record grammars. |
| [Native protection](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.cs) | Synchronous address/admission rules and SQL construction are separate from IO sequencing, acquisition callbacks and failure cleanup. |
| [Writer sources](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriterSourceQuery.cs) | Query binding, page validation and scoped SQL rendering do not independently acquire or transfer the cursor's resources. |
| [Host save](../src/Doka.EntityFrameworkCore.Graph.MySql/Proofs/MySqlGraphHostSaveCoordinator.cs) | Domain/effect capture and publication inputs are explicit; the save owner retains the transaction, suspension and cleanup order. |
| [Journey departures](../src/Doka.Graph/Journeys/GraphJourneyDepartureCursor.cs) | Input modes, duration-piece admission, target inversion and occupancy rules retain the same search/retention contract without independent semantic copies. |

Helpers borrow existing buffers and state wherever their contract permits it.
An extraction must not introduce a per-row dispatch object, duplicate rule,
unnecessary materialization or avoidable asynchronous wrapper. IO coordinators
can retain longer control flow to own one suspension/cleanup boundary while
delegating synchronous preparation and validation. Topic partial nesting makes
these owners navigable; it does not change their runtime responsibility.

## Product boundaries

| Area | Responsibility | Consumers and handoff |
| --- | --- | --- |
| Typed access and binding | Select the definition, full graph instance, view, operation and options; build immutable deferred requests. | Terminal execution hands a complete request to operation coordination. Convenience methods consume the same rules and execution path. |
| Input adaptation and codecs | Decode the declared value format, preserve typed components, omitted/specified values and semantic binding. | Consume identity, time and page-position contracts. Decoding alone performs no graph data access. |
| Mapping and model qualification | Qualify graph roles against the finalized EF model: keys, source participation, endpoints, converter/comparer behavior, writable data, generation and operation prerequisites. Derive required index/constraint roles. | Share qualified descriptors with access, coordination, algorithms, provider translation, maintenance and capability inquiry. |
| Structural graph rules | Own full scoped identity, graph kind, edge identity/direction, simple or multigraph semantics, self-reference, participation and structural lifecycle behavior. | Queries, mutations, adjacency guards and maintenance consume these rules. Structure has no journey-state dependency. |
| Exact cost rules | Own declared numeric profiles, signed/nonnegative admission, exact addition/comparison, result representability and cost/hop order. | All cost solvers, cycle proofs, reference accumulators and compact alternatives consume one contract. Costs do not implicitly become durations. |
| Validity and time rules | Own input UTC interpretation, declared storage projection, interval algebra, availability sources and fixed-time admission. | Window mutations, AsOf predicates, profile coverage and journeys consume these rules. Validity does not depend on journey search. |
| Journey rules | Own duration sources/profiles, exact tick calculation, coverage, explicit FIFO assurance, departure/arrival, waiting and temporal objectives. | Journey solvers and atomic validity/profile changes consume the same rules. |
| Qualified algorithms | Execute the requested search, relation, optimization or delta with the required state, witnesses and completion proof. | Consume common rules, qualified reads and one effective budget. A different solver or state layout cannot redefine semantics. |
| Operation coordination | Bind the logical execution, host read view, budgets, protection, atomic effects, completion and resource ownership. | Delegate to rule owners, algorithms and native providers. Coordination does not reimplement interval arithmetic, optimality or SQL generation. |
| Native provider execution | Realize qualified comparisons, SQL, parameters, projections, constraints, locks/isolation, workspaces and model/migration metadata. | Return known technical facts under the host scope. Providers do not acquire outer commit/retry authority or invent replacement values. |
| Maintenance | Determine the requested validation scope, report findings, plan and explicitly rebuild configured derived state. | Reuse the same graph/time/cost rules, descriptors and protected writer paths. Recheck prerequisites when execution starts. |
| Result and failure mapping | Produce typed requested results, page positions, known failures and truthful recovery/completion information. | Preserve algorithm proof and native error facts. Do not infer optimality, a negative answer or outer commit from an incomplete operation. |
| Diagnostics | Describe the actual logical operation through data-minimal `ActivitySource` and `Meter` events. | Consume already known execution/provider facts. The host collects and exports; diagnostics issue no extra graph queries. |
| Host | Own the outer unit of work, `SaveChanges`, commit, retry, tracked-object coordination and external result/outbox/journal handling. | Respect the qualified graph scope and reported rollback disposition. A later graph call does not repair unknown external writes. |

The code is organized in vertical slices. Related types, validation and
processing live with their feature. Shared rules stay at their common
owner and have explicit consumers. A repository-wide `Services` or
`Interfaces` bucket does not replace those boundaries. EF, SQL and native
session mechanisms remain outside the semantic core.

## Shared rule ownership

| Rule | Authoritative owner | Required consumers |
| --- | --- | --- |
| Full graph, node and edge address | Structural identity | Binding, reference checks, neighbors/reachability/paths, mutations, deltas, lifecycle and maintenance. |
| Key equality and necessary ordering | Structural value contract, qualified by mapping/provider | Lookup, visited/dedup sets, pair guard, FK/unique enforcement and page-position comparison. Native collation/converter behavior is not replaced with an arbitrary CLR ordinal comparison. |
| Edge signature, direction and multiplicity | Structural rules | Single/bulk mutations, directed adjacency, traversal, uniqueness and rebuild. Business edge-kind data is not an additional hidden identity dimension. |
| Participation, removal and re-creation | Structural lifecycle and mutation rules | Node writer, Restrict/Detach, ClearEdges/End, host deletion, version/incarnation evidence and maintenance. |
| Omitted versus specified value | Mutation value contract | Add/Ensure, named/generated creation, data update/replace, source staging and native DML. Explicit null remains distinct from omission. |
| External time interpretation | Validity/time mapping | AsOf input, journey start/deadlines and matching mutation parameters. Computed UTC arrivals are not converted again. |
| Stored time projection | Validity storage contract, qualified by mapping/provider | Stored fields, parameters, idempotence and change evidence. MariaDB microsecond projection is not a universal rounding rule for journey request ticks. |
| Interval validity, union and difference | Validity | Window mutations, AsOf membership, traversal admission, duration coverage and maintenance. No usable windows does not delete structural edge identity. |
| Recurrence availability and local admission | Validity/recurrence; structural or journey admission as requested | Source union, exceptions, exact coverage and actual traversal-time admission. No undeclared conditions are added. |
| Exact sum and cost/hop ordering | Costs | Nonnegative/signed solvers, compact/reference accumulators, negative-cycle and optimality proofs, final result projection. |
| Duration coverage and tick calculation | Journeys | Profile qualification/mutation, joint end-state validation and all journey solvers. |
| Traversal versus output filtering | Structural query rules | Traversal admits intermediate nodes/edges during search. Result filtering/projection/order/paging act on the resulting identity relation. |
| Unique order and page-position values | Query/pagination contract, qualified by mapping | Both seek directions, boundary positions, codecs and native comparison. |
| Valid witness and honest completion | Query result contract plus selected optimization owner | Boolean, witness, weighted/journey optimum and exact/exploratory terminals. Stable predecessor history is retained while needed. |
| Effective limits and logical accounting | Execution | Preprocessing, both search directions, rounds, prefetch, reads, reconstruction and shared page/count work consume one scope. |
| Failure classification and precise reasons | Core failures, with mapping/query subtype owners | Graph-defined failures share GraphException.Code; subtype reasons and mapping DiagnosticCode remain distinct. Argument, lifetime, provider and cancellation errors retain their own CLR/native types where the contract requires them. |
| Version, incarnation and no-op preconditions | Mutation/lifecycle; qualified by mapping | All relevant controlled writers and their protection scopes. A no-op does not bypass a required precondition. |
| Atomic groups and net reachability effects | Mutation semantics and operation coordination | Single/bulk writers, host callbacks, derived-state maintenance, initial/final relation and delta consumption. |
| Workspaces, sessions and readers | Coordination for need/lifetime; provider for native protocol | Staging, algorithms and effect handoff; close conflicting readers before dependent host work without releasing needed state or protection early. |
| Schema, indexes and integrity | Mapping for semantic roles; provider for physical realization | Model finalization, design-time model, snapshot, migrations, writer and rebuild. Reuse suitable host indexes and preserve host ownership. |
| Failure and rollback disposition | Failure output contract and operation coordination | Preserve original and cleanup errors; report host-abort-required, already aborted or unknown state accurately. |

## From description to execution

```mermaid
flowchart TD
    A[Typed request and binding] --> O[Operation coordination at terminal]
    M[Qualified model roles] --> O
    O --> R[Shared semantic rules]
    O --> F[Qualified algorithm]
    F --> R
    F --> P[Native provider execution]
    O --> P
    P --> E[Results and known technical facts]
    E --> O
    O --> X[Typed output and diagnostics]
```

These arrows are logical responsibilities. A qualified native route does
not first materialize the full graph in C#. A shared rule may have a
qualified SQL realization or database constraint; that realization must
preserve the same meaning and has its own integration evidence. An
unguarded central pre-check alone is not a database integrity guarantee.

### Model and binding lifetimes

Mapping qualification works against the finalized model. Immutable model
meaning may be reused across contexts and graph instances; actual tenant,
source, request, reader and execution values have shorter owners. Graph
instance binding does not create a model-cache variant per instance.
Descriptors must not capture the first context, tenant or host entity.
The proposed detailed lifetime contract is
[D-001](decisions/D-001-mapping-metadata-ownership-and-lifetimes.md).

Query construction performs no graph IO. Capability inquiry consumes
known qualification information and the requested combination, without
an active server probe or a promise about future runtime state. Execution
rechecks current prerequisites using that same qualification basis.

### Shared native rental and lease

The implemented `GraphContextRental` is a readonly value holding the borrowed
context, complete EF context/rental ID and actual model. Binding delegates its
lifetime validation to that same value. A pooled object with the same model
can still be a different rental; object identity alone is insufficient.

`MySqlGraphSessionLease` is the sole owner of the existing context and physical
connection weak-table gates and one EF open reference. Those tables moved from
the former read owner; reads and untyped native consumers do not obtain
independent gate registries. `MySqlGraphReadScope` is a readonly adapter over
that owner, while `MySqlGraphSession` still owns read/runtime facts and workset
lifetime. There is no new context registry, AsyncLocal or operation queue.

The [provider setup contract](provider-quickstart.md#read-and-write-isolation)
defines read/write isolation, retry ownership and temporary-workspace privileges.
A compatible instance anchor narrows lifecycle admission; an absent anchor can
require graph-wide ranges or source-table locks until Host completion.

Normal reads require the original EF transaction wrapper, database, rental,
native connection and server thread. A native authority check can separately
accept a compatible wrapper for the same native transaction. Lease close
compensation uses the narrower original-rental/physical-session ownership
guard so it cannot decrement a replacement rental's open count. This does not
relax command/workset validation or establish a mutation rollback boundary.

Explicit close retains both gates until disposal. Lifecycle calls are
serialized: another close or disposal rejects immediately while explicit close
is starting or its EF Task is pending, including asynchronous callback reentry.
This avoids awaiting the close from its own interceptor. If disposal owns the
close first, repeated disposal is an idempotent no-op; only the original owner
releases gates after its awaited cleanup. A no-op reentry is not proof that the
original disposal has completed. The mechanism does not make DbContext work
thread-safe or permit overlapping commands on the same host work unit.

Proposed [D-038](decisions/D-038-shared-native-session-lifetime.md) records the
tested states, real NestedSet baseline and maintenance costs. Readonly adapters
avoid a second owning adapter object, but the session, lease, gate objects and
asynchronous work still exist. No measured layout, CPU advantage or zero total
heap increase is claimed. Native readers, bootstrap, mutations and coordinated
Host saves consume this same authority. The shared relational provider seam
retains separate native session and comparison evidence; see
[D-057](decisions/D-057-shared-relational-provider-execution.md) and the
[current provider qualification](delivery-providers.md).

### Read operation

1. A terminal binds the actual host view and one effective execution
   budget. Streaming execution starts on the first element demand;
   subsequent consumer pauses continue to consume elapsed time.
2. Required references and operation-specific roles are validated. A
   later `Take(0)`, empty output filter or `Any` does not bypass a required
   source/target reference check.
3. The qualified route reads only needed structure/cost/time fields.
   Traversal predicates restrict the search; output predicates do not
   retroactively remove permitted intermediate nodes.
4. The algorithm owns its proof and stable witnesses. Reconstruction,
   prefetch and page/count work do not reset host caps.
5. Owned resources are released at their declared boundary. Graph does
   not save tracked changes, replace the host view, commit or retry.

### Optional native cost and temporal features

Native feature reads borrow the actual initialized structural read session and
its full identity/comparison qualification. A bounded parent page supplies native
owner ordinals to child/rule/exception and target-node projections. There is no
query-time maintenance frame, per-owner query loop or complete graph feature copy.
Ordinary structural calls do not activate these projections or time converters.

Explicit AsOf selection is captured once per execution. The request instant keeps
.NET ticks; configured storage normalization applies to stored values. Structural
selection clears the temporal view. Admission, relational results, cost reads and
requested initial/final deltas consume the same selected instant. Recurrence and
rule-local exceptions use the Core expansion/proof authorities without refill or
an arbitrary future horizon.

Typed cost and journey facades dispatch the existing Core solvers. Native adapters
supply mapped facts and resource ownership rather than a second implementation of
exact arithmetic, profile inversion, wait rules or search optimality. Nonnegative
cost qualification checks the complete admitted domain before an early optimum;
signed relevance and actual journey departure admission retain their own contracts.

Availability and duration mutations compose the original native protection,
proof/version and rollback boundary. Validation considers the complete affected
owner, including unchanged independent contributions. Explicit coordinated Host
saves use the same validator; ordinary feature-only Host saves do not acquire an
implicit coordinator. Feature updates retain structural identity and topology.
Design details and confirmation scopes are recorded in proposed
[D-052](decisions/D-052-public-native-cost-execution.md),
[D-053](decisions/D-053-public-native-temporal-validity.md) and
[D-054](decisions/D-054-public-native-journeys.md).

The shared journey solver additionally qualifies a narrow necessary-continuation
reduction for no-wait intermediate arrivals. Exact outgoing start evidence can
exclude incoming ranges through the existing tick inversion. It does not round
requests, validate outgoing durations early or provide a general complexity bound.
See proposed [D-055](decisions/D-055-qualified-journey-continuation-pruning.md).
A separately qualified target-arrival floor is activated only after an initial
non-target alternative is actually read. Agenda-owned replacement preserves all
ordered time/hop keys and cleanup; direct-only queries retain their fused credit.
Proposed [D-056](decisions/D-056-qualified-journey-target-arrival-bound.md) records
the identity-prefix proof, temporary ownership and reference fallback.

### Shared relational identity and temporal write rules

The common EF layer owns canonical feature-owner validation, component
ordering, simple-edge key construction, and complete physical endpoint
correspondence. Native and portable execution consume
[the canonical owner rules](../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/Features/GraphRelationalFeatureIdentity.cs),
[the simple-edge factory](../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/GraphRelationalRowShapes.cs),
and [the physical identity and endpoint policy](../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/GraphRelationalKeyIdentity.cs).
Providers supply their actual qualified roots and table discovery. Native
inheritance/fragment discovery remains distinct from portable mapped-table
discovery; neither substitutes the other's facts. Identical source metadata
returns through the existing fast path before table enumeration.

[The temporal write owner](../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/Temporal/GraphTemporalWriteValues.cs)
also applies availability replacement/extension/withdrawal and exact
duration-profile comparison for both writers. Native row effects and their
protection remain in the adapter. Noncapturing selectors are cached rather
than created per call; they hold no model, context, or request. These seams
add no per-read-source cache or optional feature state to ordinary structural
reads. Sharing the rules does not establish a measured total performance
or memory improvement.

### Shared recurrence and .NET 10 zone adaptation

[GraphRecurrenceUnion](../src/Doka.Graph/Recurrences/GraphRecurrenceUnion.cs)
is the shared value owner for ordered source/lookahead union in finite and
true-bound recurrence output. The finite cursor retains clipped coverage and
bounded borrowed window batches; the availability cursor preserves true
endpoints and journey exhaustion. The
[finite exception adapter](../src/Doka.Graph/Recurrences/GraphFiniteRecurrenceCuts.cs)
validates ordered disjoint batches without materializing the complete stream;
the true-cut cursor owns arbitrary-order normalization. These output contracts
remain distinct while their shared recurrence rules have one implementation.

[CalendarZonePreparation](../src/Doka.Graph/Recurrences/CalendarZonePreparation.cs)
delegates raw capture to
[Net10CalendarZoneMetadata](../src/Doka.Graph/Recurrences/Net10CalendarZoneMetadata.cs).
Its nested snapshot writer and rule comparison are the explicit .NET 10
serialization adapter. Public adjustment-rule export rewrites Unix activation
boundaries and loses required raw timing details; it cannot replace this adapter
without reducing accepted behavior. Calendar consumers use the closed snapshot,
not private framework representation fields. Schema and exact-boundary rejection
tests guard the version-sensitive boundary.

### Failure publication ownership

Core owns the coarse Code catalog and immutable failure information;
specialized failures keep their precise reason. Execution retains the same
resolved options and real budget owner through all stages. A foreign or known
cleanup-origin budget failure is never converted into this execution's ordinary
exploratory stop.

Only the completed outer mutation boundary may establish rollback/Host
disposition and attach its copied cleanup list to the original primary. Inner
helpers collect facts without optimistic publication. `Inspect` neither closes
resources nor certifies freshness of an old exception annotation. Native single
operations, atomic groups and online maintenance consume this completed-boundary
publication. Online activation and recovery remain independent committed facts;
a completed phase rollback does not undo earlier Host commits. Read cleanup
retains its own resource lifetime and primary/cleanup composition. See the
[failure contract](contracts.md#common-failures-and-completed-boundary-information)
and proposed [D-037](decisions/D-037-common-failures-and-boundary-metadata.md).

### Journey execution and temporal ownership

The implemented EF-free journey engine extends the structural read protocol
with optional temporal facts. It borrows the same canonical graph, node and
original-edge identities; ordinary structural calls need not open temporal
sources. Request interpretation consumes GraphTimePolicy once. Availability,
raw duration validation, exact signed inversion and actual traversal admission
remain separate authorities with concrete consumers.

The state owner retains arrival and the first-departure/wait axes relevant to
the objective and constraints. The shared immutable arena and reference map
own versions, parent aliases and failed-publication compensation. A timed
witness keeps the original edge and orientation after source and search
owners close. Equal node identity alone does not merge temporal histories.

Existence/Any advance bounded work fairly. Optimization orders safe objective
and hop lower bounds, including unread sources and unresolved wide families.
The actual producer advances ordinary prerequisite work first; it does not
promise globally future-first source IO. R1-R4 reductions require their full
continuation or whole-definition translation proof. Raw recurrence templates
shift before clipping and retain original occurrence partners and phase.

Coverage belongs to the temporal cursor: demand identity and progress are
validated centrally, and terminal-gap exclusion requires complete coverage
plus a qualified global-tail certificate. A finite K bound stays finite;
operational clipping or an enumerator end cannot manufacture infinity or EOF.
All retained rows, work descriptions, tickets, parent aliases and output
steps consume the same real scope. Cleanup errors preserve their original
objects and cannot become successful exploratory budget stops.

Optional internal observation shares that scope. It records role balances,
active owner capacities, numeric widths, source/copy/scan work and sampled
predecessor ownership. Unrequested diagnostics and collectors remain null.
Signed encoding lengths are not physical heap bytes, and sampled history is
not an operation-wide maximum. Observation scans/copies have their own cost;
no observation field is added to each label. Residual metadata loops call the
original cancellation/time checkpoint without adding graph transitions.

The [executed core profiles](coverage.md#core-journey-qualification) and
proposed [D-036](decisions/D-036-exact-journey-search-and-source-proofs.md)
state their limits. Native journey source/view adapters and atomic feature writers
now consume these authorities. Complete provider qualification remains separate. The
[bounded comparison assessment](coverage.md#current-core-journey-comparison)
reconciles actual resource and maintenance costs for its declared core inputs.

A visit/transfer change belongs to GraphJourneyAdmission and its departure
and submit consumers. Future-equivalence changes additionally review the
state key and the one GraphJourneyDominance function. Affine inverse changes
belong to the shared GraphJourneyTickIntervals.Solve, including the R3 plateau
consumer. Coverage changes update the shared progress/global-tail contract
and affected producers before requalifying consumers. Weighted and journey
search share the arena/reference-map lifetime mechanics; availability and
duration share UTC/calendar selection. These are named semantic/proof owners,
not independently evolving copies of admission, recurrence or duration rules.
Independent test oracles deliberately keep separate raw arithmetic.

This coupling has maintenance cost: a changed guarantee needs its proof gates,
negative controls and owner/report sites rechecked together. The measured
NoWait antichain prunes nothing and pays for dominance indexes; optional
owner sampling also has O(S + L*D + L*M) work for used slots S, live payloads
L, parent depth D and current-map entries M. Those samples run only with a
collector. Neither fewer retained logical records nor null diagnostics proves
a physical heap or CPU advantage. The broader comparison program remains
separate from this completed bounded assessment.

### Mutation or explicit atomic group

1. Bind the request, input source and required host/protection context
   before the writes that depend on them.
2. Adapt typed values without losing presence or input correlation.
   Enumerate finite sources at most once per attempt and release them.
   Staging consumes the same normalization/conflict rules as direct input.
3. Check required dynamic preconditions under qualified protection and
   atomically maintain original edges, adjacency/guard and configured
   evidence. A successful no-op still satisfies its preconditions.
4. Validate a compound change at its declared atomic end state. A jointly
   valid window/profile extension is not rejected merely because of a
   temporary intermediate representation.
5. Compute reachability effects only when requested, from the actual
   group beginning and end. Direct action facts and net transitive pairs
   are different outputs. Capture an initial relation when old-view
   reconstruction is not qualified for the declared host callbacks.
6. The failure scope includes result consumption where contracted. Use
   qualified private savepoints, or report the full host abort needed.
   Preserve original failure, cleanup failure and unknown outcome.
7. The host retains commit/retry and tracker responsibility. Database
   rollback does not reverse arbitrary external side effects or mutate
   already tracked CLR objects back to their previous state.

Returning from Graph, releasing a savepoint and committing the outer
transaction are separate boundaries. Closing a reader before a host
consumer must not prematurely release the delta workset or required
protection. A consumer failure remains in the declared rollback scope.

### Adjacency maintenance and native protection owners

[GraphAdjacencyMaintenance](../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencyMaintenance.cs)
owns compact-reference allocation and correlation rules, original publication,
complete owner/orientation contributions, exact or cascaded withdrawal,
generation participation and allocation, dependency-ordered retirement, scope
fences and online phase admission. Native MySQL/MariaDB and portable relational
stores supply physical operations and their actual observations inside an
already acquired write boundary. They preserve native equality, provenance,
generated-value attribution, locking and row readback. Shared policy accepts
the evidence; a generic affected-row count does not replace tuple proof.
Protected before-Host withdrawal
and prepared after-Host cascade cleanup are distinct intents; retiring generations
cannot be repopulated. The outer Host transition below remains a separate owner.

The native write-protection operation coordinates admission, captured rows and
mutation effects. Its lifecycle evidence owns node absence/baseline/birth
certificates and their reservations; generation protection owns header and
retained/target/retiring generation observations and their reservations.
Neither evidence owner disposes the operation's protected rows or Host transaction.
[Native index qualification](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphNativeIndexQualification.cs)
consumes frame-owned catalog observations directly; lower-level reads and locators
no longer depend on the mutation coordinator to interpret an index.
[Native parameter snapshots](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphNativeParameter.cs)
own data capture, replay and payload encoding independently of command producer
observation. Their data conveys no source, row or operation authority.

[The native diagnostic forwarder](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCommandDiagnosticsForwarder.cs)
owns command callback sequencing, asynchronous settlement, suppressed-reader
cleanup and replacement rejection for both diagnostic routes. Narrow hooks bind
the actual command and validate its final dispatch; Host-proof observation keeps
its separate loan and fault authority. An observation starts with one closed
purpose envelope, rather than independent optional SQL and dependency fields.
[The source witness catalog](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.SourceWitnessCatalog.cs)
owns guarded source binding and frame-local physical-scope receipts. A receipt
for another source, frame or graph instance cannot authorize a read. Native
prefix qualification and guarded source access remain distinct capabilities.

In older proof comments, baseline means the originally captured version,
incarnation and participation; verified progress means a checked successor under
that baseline. Version and incarnation are separate mapped components.
A current native comparison does not replace the baseline. Write protection is
the operation owning the native mutation boundary. Historical workstream letters
are not additional public API concepts or interchangeable proof capabilities.

### Incremental coordinated Host saves

The common [GraphHostAdjacencyTransition](../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostAdjacencyTransition.cs)
owns Host impact classification and the before/after transition lifecycle. Both
[portable Host work](../src/Doka.EntityFrameworkCore.Graph/Proofs/Relational/GraphRelationalHostSaveWork.cs)
and [native MySQL Host work](../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyHostSave.cs)
consume it. All affected before-images are captured before withdrawal; actual
persisted Host outputs are verified before principal/dependent publication.
Native session, equality, source reads, locking, generated-output attribution
and SQL remain adapter responsibilities.

A normal node/edge birth is not address movement. A filter's mere existence is
not a nonlocal change: the policy examines written participation inputs. Local
point and incident changes maintain only their affected witnesses. Actual
instance/dependency impacts retain their declared wider capture and protection.
Complete population validation is explicit maintenance, not an unconditional
precondition on each local save. Exact reachability effects still evaluate the
requested initial/final relation; removing an unrelated adjacency audit does
not make a requested transitive delta constant-cost.

The source repair and its qualification are separate. The
[repair register](review-remediation.md) requires increasing-population native
work checks plus affected corruption, rollback, generated outputs, dependency
changes and complete/capturing/retiring generation coverage. A bounded result
batch does not prove bounded database scans, index ranges or locks.

### Maintenance and schema evolution

`Validate`, `PlanRebuild` and `Rebuild` are separate operations. Inspection
and planning do not mutate graph facts, but portable validation/preview borrow
the protected mutation store and require its mutation-qualified Host isolation.
PostgreSQL therefore requires Serializable even for these non-repairing
inspections; its ordinary graph-read RepeatableRead route is distinct. Online
committed-state inspection instead runs outside the phase transaction. See the
[provider inspection contract](provider-quickstart.md#protected-inspection-versus-ordinary-reads).
Execution rechecks the current
state, uses qualified protection and preserves pair-guard coverage.
Explicit online rebuild uses the shared capture/activation/recovery protocol
and the selected provider's native generation, protection and observation
owners. The Host supplies and commits each phase. Build bounds copied owners;
normal cleanup bounds deleted private physical rows. Native scans and lock
coverage can be larger, and concurrent writers maintain the captured target.
Durable revisions distinguish committed consecutive batches. Recovery inspects
the current ownership tuple and either aborts an inactive capture or continues
cleanup after proved activation; it does not replay activation. See the
[online guide](online-rebuild.md) and
[D-059](decisions/D-059-online-rebuild-capture-set.md).

Qualified population/rebuild can use one shared
[set-population SQL plan](../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencySetPopulation.cs),
consumed by native MySQL maintenance and the portable store. Its closed layout
requires one instance/node/edge source, non-null direct Int64 graph/node/edge
keys, directed multigraphs and native scoped primary keys, with no filters,
inheritance, converters, private proofs, compact references or optional feature
roles. It verifies authoritative/derived coverage in both directions before
publication. An effective examined-work limit retains its budget-aware reference
route. Other admitted mappings retain the complete reference population route.
This optimization changes native work for that declared layout; its mere
presence is not 100k-edge performance qualification or evidence for every SCIM
mapping. Local incremental Host-save behavior remains a separate contract.

Mapping and provider integration produce EF model/index metadata with
runtime/design-time/snapshot parity. The Host runs migrations for mapped and
explicitly configured durable structures. Normal operations can create, index
and drop native temporary workspaces for traversal, result composition, observed
relations or mutation staging. This runtime DDL requires the selected native
privileges and is distinct from automatic schema installation. A graph without
a configured derived structure does not acquire a mandatory durable maintenance
store solely to make an API uniform. See the
[provider permission and read-only contract](provider-quickstart.md#temporary-workspaces-and-permissions).

### Logical-operation diagnostics

The shared diagnostic owner surrounds actual terminal execution, native work
and required cleanup. Atomic children and page/count composition reuse that
outer owner. Streams include consumer pauses until EOF or disposal. No listener
means no per-operation observation or diagnostic timer; existing execution
budgets remain authoritative. Numeric-instrument listeners can select one fixed
execution ledger that aggregates actual Core work/ownership and is frozen after
cleanup; trace-only execution does not select that ledger. Fixed work, role,
capacity and numeric-magnitude categories retain no application data. Graph
publishes through `ActivitySource` and `Meter`; the Host owns listeners and export.
See the [diagnostic contract](diagnostics.md) and
[D-058](decisions/D-058-native-logical-operation-telemetry.md).

## Footprint boundaries

Ordinary structural operations do not normalize timestamps or allocate
window/profile/journey state. A Boolean question does not inherently need
a path witness or an optimization objective. Native narrow keys are used
directly where qualified; compact node identities remain an explicit
option for broad keys, with their complete lookup and lifecycle costs.

Common rules are maintained once. Different native execution routes may
specialize their representation, but neither provider code nor a faster
solver introduces an independent semantic engine. Measurements include
all original/derived rows and indexes, reads and writes, application
buffers, retained witness history, build/rebuild, protection and cleanup.
The [18 comparison families](decisions/D-004-maintainability-review-of-candidates.md)
retain their reference paths and independent correctness oracles.
