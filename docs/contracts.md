# Graph contracts

The accepted contract is the implementation target, not a statement that
all features are already available. The [binding delivery matrix](delivery-matrix.md)
maps the full scope to current code, gaps and acceptance; its
[complete crosswalk](delivery-contracts.md) retains every original group
and interaction. The [coverage ledger](coverage.md) records bounded
execution histories separately. This document provides
navigation and explains the relationship between the authoritative rules.

The integrated adjacency/read/local-write/Host-save candidate is described in
[D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md), with its
[matched diagnostic comparison](performance/adjacency-layouts.md). It preserves
the existing semantic contract and direct reference path; it does not establish
a universally faster default or complete the remaining public families.

## Authoritative contract corpus

[D-005](decisions/D-005-contract-and-acceptance-case-traceability.md)
contains the complete text of the 127 accepted contract groups V001-V127,
their owners, independent expectations and specified acceptance cases.
Technical refinements remain proposed until explicitly accepted by the
decision-maker; implementation authorization is separate. The
[decision audit](decisions/decision-audit.md) records the corrected provenance.
Neither implementation nor design acceptance counts a specified test as passed.

The following records contain the later accepted calendar, framework,
SQL Server and traversal-dependency contracts. They are additional obligations,
not replacements for the original groups:

| Record | Authoritative subject |
| --- | --- |
| [D-006](decisions/D-006-calendar-nonexistent-local-times.md) | Explicit skip, actual-gap shift, first-valid-time or error strategy for nonexistent local times. |
| [D-007](decisions/D-007-calendar-window-boundary-composition.md) | Local start/end boundaries or local start plus fixed elapsed availability duration. |
| [D-008](decisions/D-008-unusable-generated-calendar-windows.md) | Explicit omission or failure for empty/reversed generated windows. |
| [D-009](decisions/D-009-calendar-ambiguous-local-times.md) | Earlier/later/both UTC candidates or error for folds. |
| [D-010](decisions/D-010-calendar-ambiguous-boundary-pairing.md) | Explicit outer-window or corresponding-candidate pairing when both boundaries are ambiguous. |
| [D-011](decisions/D-011-calendar-missing-target-days.md) | Explicit skip, last valid day or error without pattern drift. |
| [D-012](decisions/D-012-recurrence-occurrence-counting.md) | Count valid logical occurrences before exceptions, clipping and union; no refill. |
| [D-013](decisions/D-013-recurrence-end-bounds.md) | Independently optional inclusive last original window start and exclusive hard availability end. |
| [D-014](decisions/D-014-framework-and-ef-core-baseline.md) | One initial .NET 10 and EF Core 10 support line; EF-free core. |
| [D-015](decisions/D-015-secondary-sql-server-investment.md) | Bounded secondary SQL Server investment without limiting primary providers. |
| [D-016](decisions/D-016-structural-identity-and-graph-rules.md) | Structural graph identity, direction, self-reference, simple/multigraph and coexistence rationale. |
| [D-017](decisions/D-017-project-and-testing-baseline.md) | Concrete initial SDK, package and approved test baseline. |
| [D-034](decisions/D-034-stable-traversal-predicate-dependencies.md) | Caller-stable traversal predicate dependencies for each call; fresh values between completed executions without an automatic snapshot. |

[D-001](decisions/D-001-mapping-metadata-ownership-and-lifetimes.md),
[D-002](decisions/D-002-shared-search-resource-accounting.md),
[D-003](decisions/D-003-bounded-input-and-command-batches.md),
[D-004](decisions/D-004-maintainability-review-of-candidates.md) and the
technical portions of D-005 remain proposed. Their embedded original accepted
source contracts remain binding. The decision audit records the retraction of
the invalid acceptance and distinguishes user approvals from executed tests.

## Feature boundaries

| Contract area | Required behavior and boundary |
| --- | --- |
| Structure | Explicit directed, undirected or mixed definition; stable graph kind during normal operation. Reverse traversal is not another stored edge. Reflexive reachability and output anchor selection are separate. Self-loops are rejected by default and explicitly enabled per graph. Simple signatures have set semantics; an explicit multigraph gives each parallel edge an independent identity and data. |
| Full identity and participation | Definition/store scope, graph instance, resource-kind components and complete mapped keys are preserved wherever required. Isolated nodes exist independently of edges. A mapped host population or explicit participation defines node existence; an unrelated surviving host row or matching local ID does not. Own ID wrappers and mandatory graph registries are not required. |
| Typed EF integration | A separate typed GraphAccess entry selects a definition; instance binding selects scope. Roles reuse existing mapped/shadow/field/composite values, converters and native comparison. Automatic applicable index/constraint metadata participates in ordinary EF migrations and reuses suitable host paths. |
| Structural reads | Explicit direct-neighbor, reachability, witness and fewest-edge families. Missing required references are errors; existing disconnected/excluded targets yield ordinary negative outcomes. Traversal conditions constrain intermediate nodes/edges; output filters do not. Typed references are the default; host entities/projections are explicit and no-tracking. |
| Exact costs | Typed long or decimal; nonnegative including zero by default, signed explicitly. Exact internal sums and cost/hop order, no epsilon or intermediate saturation. A relevant source-to-target negative cycle means no finite minimum. Only final winning-value representability determines numeric range failure. |
| Validity | Optional UTC DateTime/TimeSpan axis, ordinary UTC input without caller precision preparation, optional per-mapping conversion and declared stored precision. MariaDB DATETIME(6) floors stored values after UTC normalization. Request/calculated journey ticks remain a different precision boundary. Half-open unbounded intervals; reject invalid own input, merge overlap/touch, explicitly replace/extend/withdraw. A windowless edge keeps identity/data. Temporal mappings require structural or explicit AsOf selection. |
| Recurrence | Typed UTC periodic and calendar forms plus source-local exceptions/limits. No implicit RFC5545 text grammar. Calendar strategy choices are explicit; count/bounds and union have the order defined by D-006-D-013. Partial expansion cannot prove that no future occurrence exists. |
| Journeys | Explicit earliest arrival and fastest actual travel duration, time optimum then fewest edges; start-only or throughout availability; exact or no-earlier departure; independent inclusive first-departure/arrival bounds. Waiting is explicit with independently optional per-visit and total budgets. Nonnegative constant/per-edge/piecewise constant/affine durations, exact ticks and one upward rounding per traversal. General non-FIFO profiles and repeated nodes/edges are allowed. A node-only visited rule or arbitrary hop cutoff is not a complete solver. |
| Query output and paging | Deferred relational filters/joins/projections; unique configured default order with necessary tie components. Offset and both seek directions; exact total count only when requested, before page slicing even for an empty page. Live calls respect explicitly compatible host read views. Closed typed UTF-8 JSON positions preserve exact values/binding without CLR activation. |
| Exact and exploratory results | Exact is the default. Explicit exploration reports valid findings and unknown versus proven completion/optimality. One call yields one completion result; there is no public resume or search-session contract. Budget exhaustion/cancellation do not become ordinary no-route answers. |
| Mutations and lifecycle | Shared typed single/bulk rules, omitted versus explicit null, idempotent presence operations, explicit updates/structural replacement and named/generated multiedges. Finite sync/async/projection inputs use bounded preparation and one sequential enumeration. Preconditions apply to no-ops; version/incarnation evidence prevents ABA. Restrict/Detach and ClearEdges/End are distinct and do not implicitly delete host resources. |
| Atomic host work | Executed database/host-unit-of-work changes are visible; tracked unsaved changes are not mixed in. No automatic SaveChanges, tracker synchronization, commit or retry. Explicit atomic groups can request an exact beginning/end reachability net delta and scope-bound consumption. Preserve original/cleanup failures and truthful rollback disposition. |
| Budgets and diagnostics | Host defaults and mandatory caps, independent optional elapsed/work/live-state limits and one shared logical scope across subalgorithms/page/count. Elapsed execution includes consumer pauses. ActivitySource/Meter have bounded non-payload categories; collection/export remain host-owned. |
| Maintenance and optional physical routes | Separate inspection, optional plan and explicit rebuild. Authoritative edges remain the truth. Native recursion is qualified against the complete contract; productive DB worksets, configured installed worktables, compact-node mapping, private missing proof roles and qualified online rebuild are real optional features with full lifecycle/recovery guarantees. |
| Provider qualification | MariaDB is primary, MySQL shares exactly one Doka adapter; PostgreSQL and SQLite preserve common semantics. SQL Server follows D-015. Package version compatibility alone establishes no engine/operation/mapping support. Capability inquiry and execution consume one qualification basis. |

The [responsibility map](architecture.md) assigns these rules to their
owners and consumers. Native SQL, constraints and optimized algorithms
must realize the same declared contract, with matching qualification
evidence. They are not independent definitions of graph behavior.

## Host transactions, permissions and locking

Read and write isolation are adapter-specific. MariaDB/MySQL multi-step reads
accept `RepeatableRead` or `Serializable`, while its qualified write route uses
`RepeatableRead` and rejects `Serializable`. PostgreSQL reads accept a native
repeatable/serializable view and writes require `Serializable`. SQLite uses
`Serializable` with dirty reads disabled; SQL Server reads accept `Snapshot` or
`Serializable` and writes require `Serializable`, with native qualification still
pending under the secondary policy.

Portable `Maintenance().ValidateAsync` and `PlanRebuildAsync` are non-repairing
inspections over a qualified protected mutation store. They require the write
isolation above, including PostgreSQL `Serializable`, as does write-paused
`RebuildAsync`. Ordinary graph reads can use their separate compatible read
view. `InspectOnlineRebuildAsync` instead observes committed state outside the
Host phase transaction; portable observation also excludes an ambient
transaction. Each actual online phase uses a Host-owned write transaction.
See the [inspection distinction](provider-quickstart.md#protected-inspection-versus-ordinary-reads).

Graph borrows the existing Host transaction. It does not change its isolation,
commit, restart, retry or implicitly save tracked entities. The Host owns a
complete-attempt retry after a qualifying native conflict, including restoration
or replacement of its tracked state. See the exact
[provider requirements](provider-quickstart.md#read-and-write-isolation).

Runtime temporary-table/index DDL is part of some normal execution routes;
Host migrations remain responsible for durable mapped/private structures.
Read-only transaction or replica eligibility depends on the actual route and
its workspace requirements. Without a usable instance/scope anchor, MySQL can
protect the complete scoped source range and PostgreSQL can lock source tables
exclusively, including Host tables, until the transaction ends. The
[anchor and lock contract](provider-quickstart.md#instance-anchors-and-lock-scope)
states these costs and the existing explicit instance mapping alternative.

## Common failures and completed-boundary information

`Doka.Graph.GraphException` derives from `InvalidOperationException` and owns
the single `GraphErrorCode Code` classification. Mapping and query failures
derive from this same base. Precise `Role`, `Budget`, `CostReason`,
`DurationReason`, `JourneyReason` and common-layer `Reason` values remain on
their relevant exception types. `GraphMappingException.DiagnosticCode` keeps
the existing `GX-*` diagnostic strings separately from the inherited enum Code.

| Code | Contract boundary |
| --- | --- |
| ConfigurationInvalid | Invalid graph definition or host mapping. |
| RequiredReferenceMissing | A required qualified graph, node or edge is absent. |
| OperationUnsupported | The requested operation/options have no qualified route. |
| ExecutionPrerequisiteMissing | A required runtime host, session, schema or proof prerequisite is missing. |
| BudgetExceeded | An effective exact-search limit prevents completion. |
| LifetimeExpired | A scope-bound value outlives its declared lifetime. |
| InvalidPosition | An invalid page-position format, value, version or binding. |
| InvalidVersionProof | An invalid imported version/proof format, role or binding. |
| InvalidData | A structural, cost, duration or other declared value contract is violated. |
| ResultNotRepresentable | An established exact result cannot fit its declared output type. |
| MutationRejected | A qualified mutation rejection with a separate precise reason. |

The catalog does not replace each operation's actual qualification or error
producer. Formal argument/lifetime errors may retain their CLR
exceptions. Structural kind and forbidden-self failures have independent
validation order and messages even though both use InvalidData. NoRoute,
unbounded signed minima and qualified exploratory results remain values.
Native and cancellation errors are not routinely wrapped as GraphException.

Scope-created `GraphBudgetExceededException.EffectiveLimits` retains the actual
immutable resolved `GraphQueryOptions`, including absent dimensions, after
call/default resolution and host caps. It is not a new retry allowance. The
internal execution identity and cleanup-origin rule determine whether
exploration may stop on that failure; inspecting or attaching metadata does
not change either. Public construction accepts explicit validated limits without performing
resolution or establishing ownership of a real failed execution.

`GraphFailures.Inspect(error)` reads optional immutable `GraphFailureInfo` on
that original exception only. Its disposition is one of
NoRollbackNeededHostUsable, ScopeRolledBackHostUsable, HostRollbackRequired,
HostAlreadyRolledBack or Unknown; cleanup failures are a copied ordered list
of the original objects. It performs no IO, rollback or inner/aggregate search.
Missing metadata promises no safe continuation. Old metadata on a reused or
rethrown exception is not current transaction evidence.

Attachment is internal and belongs only after an outer operation finishes all
required rollback and cleanup. Native single mutations, atomic groups,
coordinated Host saves and online maintenance publish these completed facts.
Read cleanup keeps its aggregation policy: independent primary and cleanup
errors can be an AggregateException containing both objects. Mutation boundaries
preserve the original primary/token/stack and attach additional cleanup facts;
zero effects alone do not establish usable Host state. Online failure facts
separately describe committed activation and required recovery, including an
unknown state that grants no safe destructive action.
Proposed [D-037](decisions/D-037-common-failures-and-boundary-metadata.md)
records this foundation; the [online guide](online-rebuild.md) describes its
maintenance consumer.

## Implemented EF-free journey boundary

The core now executes Existence, Any, EarliestArrival and Fastest journey
requests, with exact and explicit exploratory completion. One lifted-state
engine preserves arrival, relevant first departure and total waiting, original
edge orientation, hop ties and stable predecessor history. Conservative and
qualified R1-R6 runs share admission and exact signed tick inversion; an
independent finite oracle and witness checker supply separate expectations.

Temporal reads remain optional extensions of the structural source. Bounded
edge, availability and duration batches preserve original identities and raw
recurrence phase. Demand completion is distinct from qualified global-tail
proof; filtered EOF cannot certify an omitted future window. Preparation,
source reads, search, reconstruction and cleanup use one execution scope.
Internal optional observations report actual owners, active capacities,
source work and numeric magnitudes without turning signed encoding bytes into
a heap measurement. Ordinary calls create no fallback diagnostics collector.

The [core journey evidence](coverage.md#core-journey-qualification) covers the
executed EF-free profiles. The proposed
[D-036](decisions/D-036-exact-journey-search-and-source-proofs.md) records the
engine choice, proof boundaries and alternatives. Its proposal status is
unchanged by implementation. Public EF journey facades bind actual native
duration, availability and recurrence readers to this shared engine. Atomic
duration/profile writers use the same protected mutation and Host-save rules.
The [public API inventory](delivery-api.md#temporal-validity-and-journeys),
[provider qualification](delivery-providers.md) and
[journey comparisons](performance/structural-search-candidates.md) distinguish
implemented consumers from their executed input/provider scopes.

## Stable traversal predicate dependencies

The caller must keep every dependency affecting traversal admissibility
stable from terminal invocation until the call completes. This includes
captured values and mutable referenced objects, contextual getters and
native functions used by `WhereTraversalNodes`, `WhereTraversalEdges` and
the node/edge-data traversal predicates. For the same relevant input, the
admission decision must remain stable across internal commands, batches and
awaits. The host database read view remains a separate required contract.

Graph retains the expression without automatically snapshotting captured
state. An immutable query description or read-only predicate list does not
deep-freeze its closure. After a call has completed, the caller may update
those values; a later independent execution, including reuse of the same
query description, uses then-current values. Graph adds no hidden expression
evaluator, snapshot manager or general volatility detector. Ordinary EF
translation and parameter evaluation remain authoritative.

This accepted choice is recorded in
[D-034](decisions/D-034-stable-traversal-predicate-dependencies.md). It resolves
the conditional snapshot policy for these dependencies in D-001 without
turning immutable-description ownership into a deep-copy promise. Core
`Func<T, bool>` output predicates remain output-only and do not prune
intermediate traversal nodes or edges. The native captured-value control
executes the same query description twice with different stable values and
observes fresh parameters and results. It passed once on each of the four
pinned MariaDB versions; it does not test or promise mid-call snapshots.

## Native structural continuation boundary

The exercised native traversal profiles use the complete mapped physical
edge key for continuation, and `Current.Sequence` followed by that key for
frontier continuation. The last native position has counted retained
ownership until advance/cleanup. Predeclared edge-only Address roots apply
the native range before composing with the ordinary filtered EF source;
they do not export its predicates as SQL text. A source with an arbitrary
unqualified codec retains stable OFFSET continuation under the same read view.

This internal traversal position does not implement the separate public
result-page or seek-token contract above. Native continuation tests establish
their tested order, completeness, bounded batches and ownership behavior.
The MariaDB 12.3.3 EXPLAIN diagnostics show some full-position ranges and
some residual filtering/extra lookups; estimates do not measure runtime rows
or establish a universal performance improvement. Native whole-footprint
comparisons remain separate obligations. The exact current test profile and results are
recorded in the [coverage ledger](coverage.md), without completing all 127
accepted groups, native calendar/journey integrations or other-provider support.

The latest executed continuation profile includes exact retained-state
boundaries at direct caps 8/9, frontier caps 17/18 and one-record address
replacement. Denied replacement preserves the existing native bound and
cleanup releases its ownership. Native view tests now interleave a committed
writer with the same running temporary/installed search; public exploration
tests preserve cancellation or the original READ ONLY failure instead of
returning partial success. These are defined tested profiles, not all possible
interleavings. The database-change control uses the driver's ChangeDatabase
API; arbitrary raw USE or disabled schema tracking remains unqualified.

## Comparison and study obligations

The complete [D-004 inventory](decisions/D-004-maintainability-review-of-candidates.md)
contains 18 comparison families. Each comparison binds its inputs before
measurement, uses an independent correctness oracle and reports the whole
application/database footprint and a concrete maintenance change scenario.
A preferred candidate is not an already demonstrated production winner.

The current bounded core journey comparison has an
[executed complete-cost and maintenance assessment](coverage.md#current-core-journey-comparison).
It preserves measured gains, neutral cases and losses, separately reports
observer/source/preparation costs, and checks concrete semantic/proof change
owners. This bounded contribution does not complete all broader V15 input
families or the full 18-family program.

The dynamic reachability study includes targeted exact materialization
and each of SV, SVA and SVC with bound representative parameters and a
declared SI or SES maintenance procedure. In-memory algorithm feasibility
and actual MariaDB/Doka/EF integration are separate results. Both pair
directions, full forward/reverse sets, filtering/projection/page/count,
atomic mutation groups/deltas, recovery and other authorized writers are
part of the study. A failed integration is recorded as a study finding;
it does not disappear from the contract. The normal product default
remains exact on-demand evaluation until qualified evidence supports an
explicitly selected alternative.

## Evidence and scope

Documented contracts, compiler checks, offline models, executed semantic
tests, native integrity/concurrency qualification and diagnostic
measurements are different evidence. Their current status belongs in the
[coverage ledger](coverage.md). No CPU, latency, throughput, allocation or
RAM threshold tied to the machine/load is a test success criterion.

CI, workflow automation, release and publication remain a later scope.
The initial implementation does not introduce a Python verification
framework, a separate snapshot manager or a permanent graph-delta store.
