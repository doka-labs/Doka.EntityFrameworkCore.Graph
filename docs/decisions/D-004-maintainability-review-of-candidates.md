---
id: D-004
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Manual maintainability and total footprint assessment of the commissioned graph comparisons"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-004 -- Assess maintainability and overall footprint of comparison candidates

## Context and Problem Statement

Several reference procedures and targeted comparison procedures have already
been commissioned for Graph. Their implementation, functional qualification,
and diagnostic evaluation remain outstanding. This ADR specifies their shared
evaluation. It selects no production winner and changes no already accepted
function or comparison obligation.

Maintainability means clear responsibilities, shared rules maintained once,
and traceable, locally bounded effects of changes. The number of variants,
cases, branches, or parsers alone does not measure this. A variant may require
several clearly separated responsibilities and still be maintainable. A
shorter procedure can define shared semantics multiple times or hide recovery
obligations.

The library should incur little additional CPU, allocation, and retained memory
in normal graph operation. Evaluation also includes database data, index
maintenance, roundtrips, data transfer, locks, and error cleanup. One small
index or a fast isolated pair query does not establish a small overall
footprint. Results from an algorithmic prototype do not establish relational
host integration.

## Decision Drivers

- Completely preserve all commissioned reference and comparison procedures.
- Shared semantics in one responsible location, with named actual consumers
  and qualified native implementations.
- Concrete change scenarios rather than case counts or blanket judgments.
- Visible ownership of persistent and temporary state, including concurrency,
  rollback, cleanup, and recovery.
- Reproducible diagnostic comparisons with inputs, conditions, and workload
  profiles bound in advance, without automatic performance gates.
- MariaDB with Doka as the primary relational integration reference; MySQL and
  MariaDB remain one provider domain. SQL Server does not constrain other routes.
- Separate statements about correctness, integration feasibility, observed
  benefit, and a later production selection.

## Considered Options

- Manual candidate rubric with a concrete change case and overall accounting
- Free-form individual evaluation without a shared rubric
- Automatic overall score for maintainability and resource consumption

## Decision Outcome

Chosen option: "Manual candidate rubric with a concrete change case and overall accounting",
because it makes state ownership, shared rules, and actual consequences of
changes comparable without reducing different responsibilities to one number.
Diagnostic measurements supplement this evaluation; they replace neither
domain qualification nor a reasoned product decision.

The following inventory is the comparison contract to elaborate, rather than
a report of executed comparisons. A preferred candidate is not yet a production
default. Already binding additional production routes remain such and are
not downgraded to nonbinding research prototypes. All candidates consume the
shared identity, set-operation, time, cost, budget, and host contracts that
apply to their operation.

### Consequences

- Good, because each candidate reveals which rules are centrally maintained,
  which consumers use them, and which adjustments an actual rule change triggers.
- Good, because complete application/database costs and negative findings
  remain visible alongside possible advantages.
- Good, because the same manual rubric applies to specialized native routes
  without new runtime abstractions or public research switches.
- Bad, because the change scenario, state accounting, and evidence boundaries
  must be deliberately maintained for every candidate and renewed when
  contracts change.
- Bad, because a reasoned selection requires several separate findings and
  cannot be reduced to a universal rank.

### Confirmation

The later elaboration is manually checked against the following concrete
artifacts. This ADR claims no algorithms, database experiments, or measurements
already executed.

1. An inventory check maps V01 through V18 to every preserved reference and
   comparison procedure. Each concrete candidate has a completed brief
   evaluation under the rubric. The separate list of additional production
   routes is also reconciled.
2. A responsibility check traces the respective change case from the
   responsible rule component through all consumers to native safeguards
   and the appropriate functional evidence. Actually different native
   implementations are identified.
3. Independently calculated expectations verify results and state sequences,
   including error, cancellation, rollback, and concurrency cases. Agreement
   between two candidates alone is no correctness proof.
4. Before measurement begins, an experiment sheet names inputs, seeds,
   parameters, provider/mapping binding, environment, repetitions, and
   measurement boundaries. The report contains complete state and cost
   accounting, including divergent, unfavorable, and nonintegrable cases.
5. A later selection decision limits every claim to its proven combinations.
   Unqualified areas retain their reference or a qualified fallback. No
   automatic CPU, runtime, allocation, or memory threshold decides the run.

This check requires neither a new tool nor a scoring framework, CI change,
or implementation within this ADR.

## Pros and Cons of the Options

### Manual candidate rubric with a concrete change case and overall accounting

- Good, because evaluation considers concrete responsibilities, consumers,
  change locations, and recovery obligations rather than proxy values.
- Good, because a native specialization with its own technical reason and
  central domain semantics can explicitly be maintainable.
- Good, because diagnostic measurements and functional evidence remain
  separate and unexpected disadvantages become visible.
- Bad, because evaluation requires expert inspection, and a shared rubric
  does not automatically make that judgment objective.

### Free-form individual evaluation without a shared rubric

- Good, because special candidate characteristics can be described without
  a shared presentation scheme.
- Good, because a small isolated investigation needs little evaluation structure.
- Bad, because missing information on state ownership, rule changes, or error
  cleanup remains difficult to detect across many comparison assignments.
- Bad, because advantages can easily depend on different measurement
  boundaries, leaving shared overall accounting incomplete.

### Automatic overall score for maintainability and resource consumption

- Good, because a consistent scheme makes results easy to sort and can make
  missing numeric inputs apparent.
- Bad, because weightings among recovery risk, coupling, memory, and database
  work depend on context, and an overall value conceals those conditions.
- Bad, because case, branch, or parser counts provide no reliable evaluation
  of responsibilities and jointly maintained rules.
- Bad, because hardware- or utilization-dependent pass/fail thresholds would
  violate the agreed diagnostic nature of measurements.
- Bad, because additional scoring tools introduce their own maintenance area
  without replacing the domain comparison required here.

## More Information

#### Brief manual evaluation for each concrete candidate

An evaluation is written for each concretely bound variant, rather than only
once per table row. It remains brief but answers every field. Identical
findings may reference a shared section of the same report; distinct obligations
remain identifiable.

| Field | Required concrete information |
| --- | --- |
| Responsibility and consumers | Which bounded task does the candidate perform? Which actual operation classes consume it? Which task remains with the Graph core, temporal validity, Journey, EF composition, provider, or host? |
| Shared rules | Which central rule definition and shared executable logic are consumed? Who are the consumers? What implements only the native SQL/constraint/storage form? A shared name alone does not establish a jointly maintained implementation. |
| One realistic change | Work through the inventory case concretely: which rule changes, and which authoritative location, consumers, native implementations, data/migration forms, and evidence would be affected? Distinguish justified changes in multiple locations from duplicated domain logic. No actual contract change is required for the comparison. |
| Coupling and duplication | Which implementations of the same meaning could diverge? Which dependency or feedback causes nonlocal changes? How does the specialized route consume the shared contract without introducing a parallel Graph core? |
| State and ownership | Name persistent tables/indexes/metadata, process-wide descriptors, operation-local search states, readers, provider buffers, pool leases, and copies separately; record owner, scope, lifetime, validity evidence, and release. Derive no full copies or general pooling requirement from the rubric. |
| Concurrency and recovery | Name responsibility for atomic maintenance, all relevant writers, lock boundaries, view, capture/activation, rebuilding, cleanup, cancellation, rollback, uncertain commit, and context/process restart. Mark unnecessary obligations as inapplicable with a reason. |
| Evidence surface | Name independent reference, positive/negative cases, native integrity, concurrent sequences, and failure points. Report compilation, algorithm testing, database/EF integration, and diagnostic measurement separately. |
| Overall footprint and judgment | Report observed application/database costs under the measurement fields, additional maintenance obligations, and concrete applicability boundaries; leave unknown costs open. No case count as a maintainability judgment, weighted overall grade, or invented advantages. |

The domain rule has one responsible shared definition. A native unique
safeguard and shared input validation may both be necessary; this is not
automatically duplication. Independently reinvented equality, time, or cost
meaning, however, would be a second domain semantics. Separate technical
grammars or execution forms justify separate components. A class or runtime
instance per table field is not required.

#### Shared binding of all comparisons

The local A/B/C letters of the original individual decisions are not global.
The following inventory therefore names procedures and meanings. Inventory
IDs serve documentation only.

All applicable candidates use identical inputs bound once, complete
graph/store/type identities, declared node participation, isolated nodes,
graph type, set or multiedge semantics, and permitted self-relationships.
Traversal conditions determine the search space; result conditions determine
output. Reference times, cost profiles, and journey options are bound only
for the relevant operations. No specialized route changes their meaning or
pulls data into application memory without qualification.

The host read view, prior changes made by the same host, shared budgets,
output ordering, domain results, and error boundaries remain identical. A
budget applies to the entire operation, including its preparatory work.
Database isolation is qualified; there is no automatic SaveChanges, independent
commit, or implicit retry. A normal structural graph operation requires no
time or journey states solely for comparability.

#### Complete comparison inventory

The "Change case" column describes a manual review case. It changes no accepted
contract. The measurement fields supplement the shared overall accounting
defined afterward; they are not thresholds.

| ID and subject | Preserved reference and comparison candidate(s) | Shared invariants and responsibility | Concrete change case with affected consumers | Additional profile to bind and measurement fields |
| --- | --- | --- | --- | --- |
| V01 Direct edge storage | Reference: authoritative mapped host edges with native endpoint indexes. Preferred comparison candidate: additional maintained directed adjacency data. Production default open. | Originals remain authoritative; adjacency implements endpoint access and the guard, rather than a second domain relationship. Mutation, reading, and rebuilding use the same scoped identity/direction rules. | An endpoint gains another typed identity component: trace the central mapping role, original accesses, arc projection, guard, host joins, and associated migration/evidence. | Narrow/wide keys, in/out degree, original-read share, host joins, change rates; original/adjacency rows, all indexes, write amplification, construction, atomic maintenance, and rebuilding. |
| V02 Uniqueness of undirected simple edges | For adjacency: complete directed pair guard. For the comparison baseline: canonically ordered whole endpoint tuples on the original or canonical native comparison values preserving host ordering. | Original and guard atomic; no missing write safeguard during rebuilding. Complete native tuple equality, including converter/collation; centrally consume graph type and self-edge rule. | A key converter changes its native equality representation: verify pairing, mapping qualification, unique constraint, and rebuild; no independent equality definition in the writer. | Reversed creations under concurrency, composite keys, and self-edges; protection indexes, generated values, locks, guard rows, rollback/rebuild costs. |
| V03 Node references | Native complete keys as the reference. Provide and compare an explicitly selectable compact internal mapping for wide keys; directly reuse suitable narrow host anchors. | Preserve public key types, graph/type boundaries, and participation. No duplicate graph algorithms to maintain. Mapping is a storage reference, rather than second authoritative participation; no writing lookup during normal reads. | Another resource type uses the same numeric host key: verify separation in shared full identity and mapping, guard, frontier, output/host joins, and position binding. | Key widths and edges per node; entire mapping including indexes, input/output resolution without N+1, guard maintenance, assignment, ABA/incarnation protection, and rebuilding. |
| V04 Original-edge references | Suitable existing physical original reference as the normal reference. Specifically compare compact mapping for wide edge references; no universal new number per edge. | Original identity and metadata remain authoritative; both arcs of an undirected non-self edge reference the same original. Multiedges remain individually addressable. | Edge identity becomes composite: trace original resolution, arc binding, deletion of a selected multiedge, path evidence, and rebuilding. | Width and repetition count per edge reference separately from V03; account for mapping rows/indexes, host joins, output, and maintenance against only one or two arc reference(s). |
| V05 Layout of structural database working sets | Separate visited and narrow current/next frontier sets as the normal reference. Compare shared canonical data with the first discovery round. | Preserve identity deduplication, round boundaries, responsibility/budget counting, and relationally usable output; required expansion/auxiliary sets count too. No claim of one physical table. | A shared state element is required for another output role: trace definition, insertion/deduplication, round change, index access, and output. | Wide/deep frontiers, cycles, multiple discovery; row widths, round index, auxiliary relations, write/delete work, temporary database data, and cleanup in both storage routes. |
| V06 Direction of static pair queries | Preserve one-sided search; implement and compare suitable bidirectional variants. No general transfer to sets, signed costs, or journeys. | Identical search space, reference time, view, and shared budget. Both sides and path evidence count; the first meeting alone proves no cost/hop optimum. No required parallelism on the same DbContext. | A directed traversal condition is added: verify shared request binding, correctly reversed expansion, meeting/termination proof, and path reconstruction. | Asymmetric in/out degree, short/long and unreachable pairs, hop/qualified cost queries; both frontiers, preparatory work, direction selection, roundtrips, and evidence. |
| V07 Target relevance of signed pairs | Complete unweighted reflexive backward set R_t before restricted signed forward search as the normal reference. Specifically compare integrated target relevance. | Only negative cycles reachable from the source and leading to the target prevent a finite minimum. Same view/budgets and cost/hop ordering; no forced additional complete forward preprocessing. | A search-space condition excludes an intermediate node: backward relevance and solver consume the same condition; verify cycle evidence and output. | Different sizes of R_t and source space, relevant/irrelevant cycles; backward work, stored relevance, repeated checks, and remaining solver work. |
| V08 Signed cost solver | Preserve round-based Bellman-Ford with a logically completed prior-round basis; specifically implement and compare Bellman-Ford-Moore/worklist variants. | Exact cost minimum, minimum edge count on cost ties, and relevant negative-cycle proof. No nonnegative finalization, or overwriting still-required prior-round/path evidence. | The shared relaxation rule handles another exact tie case: verify central comparison, round/queue reinsertion, cycle proof, and stable predecessors. | Long improvement sequences, zero/negative cycles, and hop improvements; round/queue state, repeated work, prior-round basis, witness history, and cancellation. |
| V09 Exact cost sums | Preserve BigInteger-based integer sums or coefficient/scale arithmetic; implement and compare compact checked forms with lossless expansion. | Preserve public long/decimal profiles and exact ordering; no Float, Epsilon, silent rounding, or truncation. Explicitly report an unrepresentable final result. | Shared cost comparison must handle another valid scale case: trace normalization, addition, comparison, promotion, and public result validation. | Short/long sums, mixed scales, boundary values, early/late expansion; value width, promotions, copies, allocations, frontier/evidence width. Name the concrete compact form in advance. |
| V10 Prioritized search frontier | Preserve reenqueuing with immutable priority snapshots and discarding superseded entries; compare targeted updates with at most one frontier record per open search state. | Same state equality and exact priority/hop ordering. A search state is not universally a node. References and predecessors remain valid after updates or slot reuse. | Shared priority gains a permissible tie-breaking component: trace comparator, stale check, targeted update, handles, and termination logic. | Few/many improvements, hop-only improvement, completion/reopening under the solver contract; superseded records, handles/positions, capacity, pool retention, and overall state. |
| V11 Edge reading and prefetching | Preserve demand-driven narrow bounded projections; implement and compare bounded operation-local prefetching for sources not yet due. | Loading is no examined transition and does not change search order. Same view/budgets, required original data, and type boundaries; no cross-call cache promise. | A solver requires another edge datum: verify the shared narrow projection requirement, database reading, buffer layout, and both consumers. | Degree skew up to a very large source, hit density, unused prefetch; rows read/consumed, transfer, roundtrips, buffers/readers/leases, and cancellation cleanup. |
| V12 Input staging for set creation | Preserve complete private typed database staging before host-edge writes; implement and compare a direct route for small inputs captured completely and successfully. | Atomic set-operation contract; conflicts/duplicates across input batches too; finite sources, exactly appropriate enumeration and release. The small direct route starts no host writes before successful source end. | A shared conflict rule for equal simple pairs changes: trace normalization, complete set validation, direct application, and staging evaluation. | Sync/async/projection source, input width and volume, errors/cancellation at source end; capture, application buffers, staging/indexes, total writes/rollback/cleanup. Direct streaming application is no newly commissioned candidate. |
| V13 Generated edge identifiers | Preserve per-row capture of complete identities actually stored; implement and compare batched procedures with proven unique attribution. | Preserve mapped generation and host schema. Equal payloads can be distinct multiedges. No assumed result order or gapless auto-ID sequence. Qualify internal maintenance and explicit public correlation separately. | Another component becomes database-generated: verify complete readback projection, attribution proof, adjacency maintenance, returned data, and error attribution. | Generator combination, identical payloads, triggers where included in the qualified mapping, partially failed batch; readback, correlation data, transfer, roundtrips, and rollback. |
| V14 Initial state for reachability deltas | Preserve the selected R0 pair relation captured exactly in advance; retain old view projections and change information locally to the operation and reconstruct the initial view. | Entire group start, full filter/traversal/time/host dependencies, shared view, and exact net delta. No permanent history; do not restrict existing callbacks for optimizability. | A permitted host callback changes an attribute relevant to an output filter: trace dependency capture, old projection, R0/R1 evaluation, evidence, or exact reference fallback. | Small/large affected relation, alternative paths, multiple group writes, and callback changes; R0 pairs versus old projections/log, reconstruction, database/application copies, rollback, and scope cleanup. |
| V15 Journey state reduction | Preserve complete continuation-relevant state with proven equivalence handling; compare additional proven dominance rules for complete request/profile combinations. | Preserve both temporal optima including hop ties, repetitions, zero durations, waiting/no waiting, stay/total-wait budgets, and general nonnegative profiles. Earlier arrival is no general dominance proof. | A combination with a tight stay budget is qualified: trace shared continuation admissibility, state projection, dominance proof, and stable path evidence. | FIFO/non-FIFO, constant/linear profiles, repetition sources, and time windows; retained/discarded states, dominance checks, evidence history, and frontier/read work. |
| V16 Existence filters over reachable sets | Preserve a set-oriented pair relation with required provenance; compare shared backward evaluation of a target set without unnecessary target provenance for suitable existence queries. | Complete scope/type identity, target conditions, self-pair rule, and relational output. Provenance-dependent conditions retain provenance or the reference route. No individual query per user, or new permanent index. | A filter becomes dependent on the concrete origin: trace shared qualification, required provenance, and reference fallback; no impermissible union. | Small/large/overlapping target sets, shared ancestors, cyclic matches; pair rows/provenances versus union state, deduplication, filter joins, roundtrips, and output. |
| V17 Page and requested exact count | Preserve direct relational evaluation; specifically implement and compare a shared operation-local result basis; normally reuse suitable existing working sets. | One result-filtered identity set; count before Offset/Seek/Take, transport correctly even for an empty page. Same parameters, host view, and shared budget. No count without request, or cross-page Graph snapshot. | An output/host projection changes cardinality: verify shared set definition, identity deduplication, count transport, and both page boundaries. | Offset/both seek directions, positive match count with an empty page, counting only; actual search repetition/sharing, materialization width/indexes, sorting, host joins, readers, and cleanup. Multiple CTE references prove no particular physical evaluation. |
| V18 Dynamic reachability study | Indexed direct edges with exact on-demand evaluation; targeted exact materialization including SCIM group closure under named type/projection assumptions; SV, SVA, and SVC each with a representative bound parameter case and an SI or SES maintenance procedure documented beforehand. Preserve all directions. | Authoritative direct edges and exact answers; safe invalidation/fallbacks. Prove algorithmic C# feasibility and relational MariaDB/Doka/EF integration separately. Predetermine neither a production index nor public research parameters. | Another authorized process changes a relationship and a filter-relevant attribute: trace writer capture, validity evidence, atomic maintenance/invalidation, and exact fallback for all candidates. | Boolean pairs and complete sets in both directions, filters/projections/pages/deltas, mutation groups, construction/activation/rebuild, restart/multiprocess/concurrency; all support/closure/graph copies, fallback share, and actual edge writes including transaction costs. |

V02 is the integrity axis of V01, rather than permission for unprotected
comparison data. Canonicalization compares whole tuples; for example,
`(1, 9)` and `(2, 3)` must not be combined componentwise into new endpoints
`(1, 3)` and `(2, 9)`. Hashes, string concatenation, or prefix indexes alone
prove no native uniqueness. V03 is a promised explicit mapping option,
rather than merely an experiment that can later be discarded.

Candidates may use shared mechanics but remain identifiable as comparison
axes. A result for V03 proves nothing about V04; a result for direct adjacency
in V01 replaces neither targeted transitive materialization nor SV/SVA/SVC
in V18. Complete cross-product measurement of all axes is not required.
The concrete combinations compared and their justified coverage are bound in
advance; no candidate thereby disappears from its individual assignment.

#### Binding production routes and fixed boundaries

These provisions differ in meaning from a comparison's still-open production
selection. They are considered in the maintainability report and qualified
with their respective prerequisites.

| Route or provision | Preserved contract and evaluation obligation |
| --- | --- |
| Native recursion and explicit database working sets | Prefer native recursion when it fulfills the complete operation/options contract; provide explicit database working sets as a production route for qualified combinations. Verify shared semantics, budget enforcement, cancellation, and relational composition at both boundaries. No merely nonbinding replacement prototype. |
| Native temporary and installed work tables | Prefer native session-bound temporary storage; preserve installed work tables as an explicitly configured additional production route. Name connection/transaction ownership, operation separation, indexes, concurrency, rollback, and complete cleanup for each route. |
| Adjacency rebuilding | Write pause as the normal reference; explicitly requested online route for qualified host/provider combinations. Capture, activation, and pair guard must create no protection gap. The online route remains an additional route requiring full qualification. |
| Version and incarnation evidence | Prefer suitable host evidence; supplement missing parts with explicitly configured private Graph metadata per role/protection scope. Prove atomic maintenance by all relevant writers, lifecycle, and safe invalidation. No mandatory global revision or unconditional second token property per edge. |
| Host read basis | Suitable single command without a blanket additional transaction; multistage procedures under compatible qualified native host isolation. No silent new snapshot manager or optimistic rechecking system as a consequence of comparison. |
| Mutation rollback | Prefer qualified private savepoints for suitable multicommand logical mutations/groups; otherwise explicitly report required complete host abort, abort already performed, or unknown state. No savepoint obligation per row, or independent commit/retry. |
| Path evidence | Stable predecessor references per required search state as the normal reference; reconstruct the requested path. Include history in accounting. Complete partial-path copies or later reconstruction are no additionally commissioned universal comparison family; if a candidate justifiably uses such forms internally, their costs and evidence obligations are included. |
| Page positions and delta lifetime | A versioned UTF-8 JSON value codec for a closed typed position model and scope-bound delta handoff remain accepted. This rubric newly commissions neither a binary codec nor a persistent Graph delta handle. |
| Reachability default | Exact on-demand evaluation remains the normal product default. Study V18 requires no prior failure of the reference and does not automatically change the default. |

#### Conditions before diagnostic measurements

Before the first measurement run, each concrete comparison receives an
experiment sheet with the following bindings. Numbers for dataset sizes and
research parameters are experiment inputs, rather than new public product
defaults.

- **Contract:** Operation class and exact options, graph type, key/reference
  shapes and widths, converter/comparison binding, edge identity, generator,
  filter/projection shape, ordering, time/cost profiles, and expected result.
  Inapplicable characteristics are named.
- **Variants:** Concrete baseline and challenger, active optimizations,
  required additional routes, and qualification boundaries. For each of
  SV/SVA/SVC, record concrete parameters, selection rule/seed, SI or SES with
  required maintenance parameters, and exact residual search in advance.
  No complete parameter grid from the paper is required; all three families
  remain mandatory.
- **Inputs:** Named fixtures with stored or deterministically reproducible
  nodes/edges, complete mutation sequence, generator version, concrete seeds,
  and expected results. Profiles and values are selected in advance; do not
  tailor selection to the winner.
- **Topology:** Chains, diamonds, wide layered graphs, sparse and dense
  strongly connected components, isolated nodes, and separate contexts.
  Include relevant directions, self-edges, and parallel logical edges under
  graph configuration. For V18 include actual deletions, remaining alternative
  paths, component merging/splitting, and node removal.
- **Usage:** Recurring and changing sources/targets, reachable and unreachable
  pairs, short/long paths, skewed in/out degrees, narrow/wide keys, read/write
  ratios, and growth sequences. For relevant routes, plan construction,
  invalidation, rebuilding, cancellation, rollback, concurrent writers, and
  restart. Pair queries do not replace set/output/delta profiles.
- **Integration:** Concrete engine/provider/EF/runtime/build version,
  schema/indexes, host isolation, connection/context/transaction lifetime,
  local or remote database, hardware, and known concurrent load. MariaDB with
  Doka is primary; report further qualified combinations separately.
- **Cold/warm:** Name startup costs for process/model/descriptor, connection,
  and provider separately from database buffer/plan/file-cache conditions.
  Controlled state, intentionally reused state, and unknown state remain
  distinguishable. "Cold" claims no unproven complete cache flush. Warm
  profiles name the warmup sequence.
- **Multiprocess:** Where state spans calls, use separate contexts and
  processes with their actual writer/invalidation protocol. Distinguish
  process restart, external writes not yet visible or committed, rollback,
  uncertain commit, and stale index state. Purely process-local maintenance
  is no multiprocess evidence.
- **Procedure:** Record measurement boundaries, preparation, sequence,
  repetitions, observation tools, cancellation handling, and raw-data
  attribution in advance. Make environmental fluctuations visible; do not
  treat measurement variation as a functional error or automatic performance gate.

Correctness tests verify deterministic domain expectations and qualified
native guarantees. Diagnostic CPU, latency, throughput, allocation, and memory
values have no automatic pass/fail thresholds, either in CI or ordinary local
test runs. This does not affect deterministic tests of agreed domain budgets
and resource release.

#### Overall accounting and later findings

The report separates initialization/construction, normal queries, actual
host-edge mutations, additional maintenance, invalidation, rebuilding, and
cleanup. It then shows their overall costs for the bound usage sequence.
Shared work is counted once in the total; candidate-specific required work
must not disappear from the measurement boundary. Free baseline preparation,
outsourced index maintenance, or an undisclosed full-graph copy would be
impermissible comparison boundaries.

| Area | Fields to report |
| --- | --- |
| Application | CPU/wall-clock time and its measurement boundary, latency distribution, throughput, initialization, allocations/GC, permanently retained and peak simultaneously retained memory, pool/capacity retention, copies, provider/reader buffers, evidence history, and unused prefetch. Mark unmeasurable parts as unknown. |
| Database and transport | Authoritative and derived rows, key/row widths, all indexes, persistent and temporary data, work/sorting effort where observable, statements/roundtrips, rows/bytes transferred, actual writes, locks/waits, and rollback/cleanup work. |
| Additional state | Mappings, relevance sets, frontier/visited sets, closure/support information and fallback share, capture/change information, and simultaneous old/new data during rebuilding. Include ownership and lifetime alongside cost information. |
| Maintenance and qualification | Manual rubric result, count and nature of actually separate responsibilities without automatic scoring, native specifics, independent evidence, error/recovery routes, unsupported combinations with concrete causes, and qualified fallbacks. |

The primary source for V18 describes SV, SVA, and SVC with dynamically maintained
forward/backward reachability, SI/SES as maintenance procedures, and exact
residual search. Its experiments use C++ and exclude actual graph-data-structure
insertion/deletion costs from timing. Our broader overall-cost boundary and
separate relational evidence are our own product requirements; paper results
are not adopted as Doka/EF/SQL results.

Each report states the following separately per candidate:

- **Functional:** Verified combinations, independent expectation, deviations,
  and outstanding evidence.
- **Integration:** Pure algorithmic feasibility, direct relational support,
  qualified fallback, or concrete missing integration feasibility.
- **Diagnostics:** Observed benefit, no benefit, disadvantages, or no reliable
  conclusion under the documented measurement conditions.
- **Product decision:** Still open or separately selected with justification,
  applicability scope, and reevaluation triggers.

A complete report retains negative and load-dependent results. A candidate
must not be absent because it was slower, more memory-intensive, or not
relationally integrable. A promised additional production route does not lapse
solely because of an unfavorable microbenchmark. Changing a product default
or withdrawing a promise requires its own explicit decision.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- A new operation or mapping changes a candidate's shared semantics,
  consumers, or validity boundaries.
- An actual rule change requires unexpected adjustments in multiple independent
  implementations of the same domain rule.
- A qualified provider/host combination loses its integrity, view, cleanup,
  or recovery evidence.
- New reproducible workload findings show different overall costs, shift
  effort between application and database, or contradict a selection assumption.
- An additional comparison candidate is explicitly commissioned or the scope
  of an existing assignment is explicitly changed.

A trigger reopens the affected evaluation and, where applicable, a new selection
decision. It does not automatically switch a running graph to another storage
layout or procedure.

### Decision History

- 2026-10-28: Decision recorded with status proposed.

- 2026-10-29: Record incorporated into the standalone repository corpus; sources and contract/case identifiers preserved. Incorporation grants no new acceptance or implementation confirmation.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.
- 2026-11-29: Updated the link to the benchmark guide, which moved to
  `benchmarks/README.md`; the decision is unchanged.

### Implementation References

- [Comparison inventory](#complete-comparison-inventory) retains the eighteen required reference/candidate/study families.
- [Adjacency/layout rubric application](../performance/adjacency-layouts.md), [identity costs](../performance/identity-layouts.md), [structural candidates](../performance/structural-search-candidates.md), [weighted candidates](../performance/weighted-searches.md), [mutation representations](../performance/mutation-representations.md) and [dynamic study](../performance/dynamic-reachability.md) record real owners, change scenarios, native work and limitations.
- This is a decision about a concrete review/evidence method. It requires no product class, public configuration, new dependency, benchmark framework or automatic performance threshold.
- The measurement reports above state the binaries and inputs they measured; older results are not relabeled as qualification of changed binaries.

### Sources

- [Hanauer, Henzinger and Schulz: Faster Fully Dynamic Transitive Closure in Practice, SEA 2020, particularly sections 3.2 and 4](https://drops.dagstuhl.de/storage/00lipics/lipics-vol160-sea2020/LIPIcs.SEA.2020.14/LIPIcs.SEA.2020.14.pdf) (primary source; retrieved 2026-10-28).
