---
id: D-005
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Traceable acceptance cases for the complete accepted graph contract and technical refinements"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-005 -- Trace graph contracts to independent acceptance cases

## Context and Problem Statement

The binding graph scope contains 127 already accepted contract rows.
It ranges from the graph concept, host mapping, and structural queries
through costs, temporal validity, and journeys to atomic mutations,
deltas, maintenance, and qualified execution paths. A thematic test list
would make neither every commitment nor the interactions or the various
reference/optimization paths verifiable.

This ADR proposes the concrete acceptance mapping. V001 through V127
reproduce the existing decisions in full as the contract basis; this
neither accepts them anew nor weakens them. The GA cases operationalize
these contracts. GX cases test specific interactions and identify
additional proposed integration details. GC cases preserve the narrow
compiler contract. The assigned functional acceptance checks remain
pending until their respective executed evidence is available. The
[coverage overview](../evidence/coverage.md) tracks the status of each case;
the presence of individual core components does not confirm the entire
graph contract.

## Decision Drivers

- Connect every accepted commitment to a concrete distinguishing case.
- Test shared rules in their responsible domain and secure their consumers through targeted integration.
- Use exact independent expectations rather than agreement between two candidates alone.
- Separate positive, negative, and relevant boundary cases, each with one Arrange, Act, and Assert.
- Preserve a lean graph core, exact semantics, host authority, and honest completion/error reporting.
- Qualify all production reference, additional, and optimization paths, including their limits.
- Separate deterministic behavioral acceptance from hardware- and load-dependent measurements.

## Considered Options

- Contract-linked cases with independent oracles and selected interactions
- Aggregate end-to-end scenarios grouped only by feature
- Exhaustive Cartesian combinations of every provider and option

## Decision Outcome

Chosen option: "Contract-linked cases with independent oracles and selected interactions", because
every commitment receives locally maintainable, falsifiable evidence and
the dangerous interfaces remain specifically visible. Complete contract
coverage is not replaced by a blanket provider/option combination or a
successful compiler run.

### Consequences

- Good, because a semantic error can be isolated separately from a candidate, mapping, or provider error.
- Good, because wide and narrow identities, original/derived data, and the required evidence and resources remain visible in the same acceptance check.
- Bad, because fixtures, exact oracles, and qualification boundaries must be maintained as separate test components.
- Bad, because a finite set of cases does not replace a universal correctness proof for all graphs, SQL plans, or calendars.

### Confirmation

The documentary review must demonstrate 127 unique contract groups,
each with at least one concrete positive and one counter/boundary case,
unique case identifiers, a responsible area, a qualified combination,
and explicit Arrange/Act/Assert values. Every original contract row
must be traceable to its group and the associated cases.

Subsequent functional confirmation runs the relevant cases against the
shared rule components and every provider/execution path qualified for
production for them. Candidate comparisons always include the independent
oracle. A case passes only when the concrete executed run is evidenced
with its binding, versions, route, and result.

The GA/GX acceptance checks below define the cases; the coverage ledger links
each group to its current family proof. Historical compiler and offline model
observations remain limited to their named subject. This creates neither
CI/workflow requirements nor a new test or benchmark framework, nor CPU,
runtime, allocation, or RAM thresholds as success criteria.

## Pros and Cons of the Options

### Contract-linked cases with independent oracles and selected interactions

- Good, because each rule receives a named owner, an explicit expectation, and targeted consumer cases.
- Good, because variants can use the same domain oracles while their native mechanisms are qualified independently.
- Bad, because new domain options and production routes require deliberate additions to their acceptance matrix.

### Aggregate end-to-end scenarios grouped only by feature

- Good, because a few scenarios clearly illustrate the interactions from the application's perspective.
- Bad, because a scenario with many independent actions can hide individual contract gaps and incorrect reasons for a correct result.
- Bad, because missing detailed mapping makes a rule change difficult to isolate locally.

### Exhaustive Cartesian combinations of every provider and option

- Good, because every finitely listed combination would be addressed systematically.
- Bad, because incompatible and domain-independent dimensions would receive the same attention as interactions critical to the proof.
- Bad, because neither all graphs nor all time values would be covered, and the required independent domain oracles would still be necessary.

## More Information

#### 1. Identifiers, status, and exactly one AAA sequence

V001 through V127 are stable contract groups. GA-001P is the group's
positive case, GA-001N its separate counter/boundary case. N does not
necessarily mean an exception: a regular negative search outcome,
no change, or the limit of a promised property is also a countercase.
GX identifiers add concrete interactions; GC identifiers denote pure
compiler checks.

Each table row is exactly one logical test with one Arrange, Act, and
Assert. Prepared data and failure/barrier setup belong to Arrange; the
named operation belongs to Act. The row must not switch between these
phases multiple times within one test. Multiple necessary commands in
an atomic mutation or a controlled concurrency/recovery sequence form
one contiguous Act sequence. Multiple independent queries are separate
tests.

A row with multiple explicitly qualified routes or provider parameters
is a case template: each concrete parameter assignment is a separate
test with exactly one AAA sequence. Its run identifier is
`Fallkennung/Provider/Route/Mappingvariante`. A comparison evaluates these
separate runs; it is not another Act within a test. Where alternative
defective inputs are named, they are likewise executed as separate
parameter assignments. No variant is confirmed by another's success.

All numbers are fixture values or concrete evidence mechanisms.
They establish no library defaults or blanket provider limits.
A budget test observes deterministic counting units or a controlled
clock, not CPU speed or actual machine load.

#### 2. Shared minimal fixtures and option profiles

| Name | Explicitly configured test data and options |
| --- | --- |
| F0 | G is an explicitly directed set graph. A,B,C,D,I exist in the complete bound scope. No edges except those named in each case. I is isolated. Each row starts with its own fresh host state. Other nodes named in Arrange, such as X,Y,T, exist in the same full scope unless explicitly designated missing, foreign, or nonparticipating. No time/cost mapping unless the case declares one. |
| Identities | Letters are abstract full typed fixture identities. Concrete key forms are chosen per case, not globally fixed to string/Guid/long. G2 is a different full scope, even with identical local values. AB means directed A->B, A--B an undirected original edge. |
| Relative time | U=2026-01-01T00:00:00Z. Without an explicit unit, integer relative time values are microseconds from U, thus 10 .NET ticks each. Explicitly named ticks are 100ns. This keeps stored window boundaries representable under DATETIME(6). Profiles/durations with fractional ticks are separate computation fixtures and are not reinterpreted as window boundaries. |
| J0 | Unless explicitly stated otherwise, every journey fixture declares: t0=U, start exactly at t0, waiting allowed, StartOnly, Foremost objective, no waiting budgets, no first-departure deadline, explicit latest arrival U+100 relative units. Every named duration/window source is fully configured. Unbounded cases without a deadline are separately marked O-JC. This selection is fixture configuration only. |
| S | Structural view; no time/cost reads required. Reflexivity, output of other nodes, and direction are explicitly distinguished. |
| T | Temporally mapped view with explicit AsOf or pure interval mutation. Start included, end excluded. |
| Wlong/Wdecimal | Explicit typed cost mapping; nonnegative or signed is named. Availability and journey profiles are not implicitly activated. |
| J | J0 plus the named deviations. Duration source, availability, and local conditions are qualified together. |
| M/H/A | Mutation, host integration, or storage/maintenance fixture, respectively. Host scope, transaction, protection, and rollback on failure are configured and observed. |
| P/Q | Pagination or operational budgets, respectively. Requested result filters, ordering, and Count are part of the query. Controlled counters/clock and the ownership ledger are test observations, not a new public instrumentation feature. |

A case description with unbounded edges does not override the other
J0 conditions. A case description explicitly stating no deadline
overrides the J0 deadline and requires the designated self-contained proof.
Physically unrepresentable test data must not be silently precleaned;
the normalization case tests precisely this boundary.

#### 3. Independent exact oracles and their domains

| Oracle | Construction and scope of the claim |
| --- | --- |
| O-S | For the deliberately small finite fixtures with at most 8 nodes and 12 original edges, directly list the full directed edge multiset; expand undirected edges into both permitted traversal directions and preserve original identity. Enumerate all simple node paths up to n-1 edges, including the empty self path separately. Determine direct neighbors directly from the direct edge multiset under the requested self-output rule; this also applies to self-loops and n=1. Derive the reflexive pair relation, unique node sets, and minimum hops from the paths. Structural cycles do not change reachability; parallel edges remain distinguishable as originals. The oracle is not a production solver. |
| O-C | Calculate costs outside the candidate using BigInteger or exact decimal coefficients and powers of ten. Examine all simple directed cycles for source reachability and target co-reachability. A relevant cycle with a negative sum yields no finite minimum. Otherwise compare all simple paths, including the empty self path: exact costs first, then hops. Zero/positive cycles do not improve this lexicographic ordering. Check representability of the public winning result only afterward. No reuse of the Bellman-Ford/worklist code and no floating-point epsilon. |
| O-I | Treat intervals as exact tick boundaries with separate unbounded markers. Derive x,y), sorted union, and difference directly from set membership. UTC interpretation is separate from storage; floor to 10 ticks only after UTC. Strict checks remainder !=0. Calculate AsOf membership directly against the effective boundaries; a native parameter mapping must preserve exactly this predicate. No BETWEEN with two included boundaries. |
| O-J | For fixtures with an explicitly finite arrival deadline, exhaustively iterate the discrete possible .NET departure ticks. Evaluate raw durations of affine segments using exact rational arithmetic and round up to whole ticks exactly once per edge. The full state contains the node, current time, whether departure has already occurred, first actual departure, current visit arrival/stay waiting time, total waiting consumption, and all declared local eligibility data. Independently generate the resulting finite expanded state relation and enumerate simple full-state paths. Repetition of the same full state can be removed for the hop minimum; repetition of the same node alone cannot. Foremost compares arrival/hops, Fastest arrival minus first departure/hops; handle the zero-edge case separately. Zero for a duration means numeric value 0; a missing nullable value is not an implicit zero duration. Initial delay is not intermediate waiting. No arbitrary hop cutoff. |
| O-JC | For individually named fixtures without a finite arrival deadline, use a self-contained proof: a single edge with constant duration and an allowed start, or an edgeless self proof. Finite enumeration does not prove an arbitrarily unbounded journey optimum. New nontrivial unbounded cases require their own sound proof before acceptance. |
| O-H | List exact expected before/after relations of host originals, derivations, and proofs. Test commit/rollback and protection duration using the native host transaction and explicit barriers/failure injections. No sleep/timing races. Already committed online preliminary phases and external callback effects are not claimed to disappear through graph rollback. |
| O-M | Inspect the fully configured EF model and normalized DDL against explicit roles, components, converters, generation, and FK/unique/index requirements. Observe actual role/command accesses for the executed test. Compilability, model validity, and native DB qualification are different forms of evidence. |
| O-P | First construct the exact filtered result list, deduplicated by full identity, using the qualified native comparison ordering. Extend the primary ordering with the necessary uniqueness components. Determine offset/seek/backward slices and Count directly on this list. Decode closed typed codec values losslessly; no CLR type activation. |
| O-B | Controlled logical clock, explicit transition log, and ledger of the graph data actually retained. A transition attempt is one edge plus direction from a concrete search state; a repeated attempt counts again, prefetch alone does not. Every independently retained state, auxiliary, frontier, projection, or native work record counts; aliases/views without their own copy do not count twice. Actual copies and stale snapshots count while retained. Logical record reservations not yet redeemed already occupy the limit. Unoccupied array/pool capacity and wide payload bytes remain diagnostic, not a fourth public budget dimension. |
| O-COMP | Run only the C# compiler with declared signatures, language settings, and references. Check expected type rejection; infer no SQL, graph execution, or model validation from it. |

Oracle components may share fixture building and value construction.
The candidate's decisive algorithm or native predicate must not also
calculate the expectation. Equality between two candidates alone does
not constitute a pass. For wide keys, the oracles also use full qualified
identities; reduced equality must not reproduce the error in the
expected value.

#### 4. Responsibility and rule coverage

Case owners are domain responsibilities; they do not prescribe technical
catch-all folders such as Services or Interfaces. Vertical slices can
represent the collaboration below. Shared rules are defined once by
the owner and consumed by consumers.

| Responsible area | Concrete acceptance anchoring |
| --- | --- |
| API and binding | V083,V104,V107; GX-ONLINE-BIND,GC type checks |
| Input adaptation and codecs | V013,V068,V074,V110,V118; GX-INPUT-BORROW,GX-CODEC-DUP |
| Mapping and model qualification | V002,V014,V083,V086,V087,V117,V126; GX-MODEL-CANON,GX-PRIVATE-CONFLICT |
| Graph foundations | V016-V018,V033-V044,V084-V089; GX-MIXED,GX-NOOP-PRE |
| Cost rules | V005,V019,V095,V099,V105,V123,V125; GX-COST-NEGATIVE |
| Temporal foundations and validity | V010,V020,V046,V049,V050,V060,V070,V072,V074-V078,V094,V106,V114,V118 |
| Journey rules | V011,V015,V022,V024,V028,V030,V054,V066,V067,V075,V091,V092,V112,V115,V119,V121,V124 |
| Qualified domain algorithms | V004,V029,V051,V053,V055,V059,V071,V073,V081,V082,V090,V100,V101,V105,V123 |
| Operation coordination | V001,V003,V006-V008,V031,V079,V080,V096,V103,V108,V109,V120,V127 |
| Provider-specific execution | V002,V003,V009,V014,V026,V027,V045,V062,V070,V082; GX-PROVIDER-ONEPACKAGE |
| Maintenance | V062,V098; GX-PRIVATE-INIT,GX-MAINT-CYCLE,GX-ONLINE-SUCCESS |
| Output and error mapping | V007,V024,V025,V056,V057,V093,V095,V109,V111,V116; GX-ERR-NATIVE |
| Diagnostics | V064; GA-064P,GA-064N |
| Host | V001,V012,V043,V063,V065,V080,V089,V096,V103,V109,V127; GX-CALLBACK-FAIL |

| Shared rule group | Central rule check and concrete consumers |
| --- | --- |
| Context and full reference | V069,V083-V088; queries, mutation, and lifecycle: GX-SELF-CONTEXT,GX-ONLINE-BIND |
| Key equality and ordering | V026,V027,V052,V086,V087,V126; guard/paging/codec: GX-PAGE-TIE,GX-CODEC-BIND |
| Edge identity and direction | V034-V038,V045,V058; GX-BIDIRECT,GX-MIXED,GX-MULTIDATA |
| Participation and recreation | V012,V042,V043,V084,V085,V089; GX-DETACH-FAIL |
| Presence and explicit update | V039,V040,V110; GX-NULL-PRESENCE,GX-BATCH-SEMANTIC,GX-BATCH-CONFLICT |
| External time interpretation | V072,V074,V114,V118; GX-UTC-NOW |
| UTC storage projection | V014,V070,V106; GX-ASOF-EXACT,GX-INTERVAL-COLLAPSE |
| Interval validation/sets | V010,V046,V060,V076,V078,V094; GX-CONTINUOUS-GAP |
| Availability sources/local conditions | V049,V050,V102; GX-RECURRENCE-BOUNDS |
| Exact costs and costs/hops | V005,V095,V099,V123,V125; GX-DECIMAL-EXACT,GX-COST-FINALTIE |
| Duration profiles, ticks, and time objective | V030,V054,V066,V067,V075,V091,V115; GX-TICK-ONCE,GX-FASTEST-TIE |
| Search space versus result filters | V048,V111; GX-OUTPUT-FILTER |
| Ordering, seek, and position | V013,V025,V052; GX-SEEK-FWD,GX-SEEK-REV,GX-PAGE-TIE |
| Proof and honest completion | V007,V017-V019,V024,V056,V057,V059; GX-JOURNEY-FINALTIE |
| Effective operational budgets | V006,V031,V120; GX-WORK-DIRECTION,GX-RETAIN-ALL,GX-BUDGET-SHARED |
| Version, incarnation, and no-op | V012,V042; GX-NOOP-PRE,GX-CONTROLLED-WRITER |
| Atomic groups and net reachability | V093,V101,V108,V109; GX-CALLBACK-FAIL |
| Work sets, session, and reader | V003,V032,V068,V109; GX-READER-SOURCE,GX-STREAM-EARLY,GX-INSTALLED-SCOPE |
| Schema, indexes, and integrity | V002,V014,V045,V117; GX-TEMP-CLEANUP |
| Maintenance, preview, and rebuild | V062,V098; GX-ONLINE-SUCCESS,GX-MAINT-CYCLE |
| Domain errors and rollback state | V103,V116; GX-ERR-NATIVE,GX-ERR-CLEANUP,GX-ONLINE-UNKNOWN |
| Diagnostics and outer commit | V064,V096; GX-CALLBACK-FAIL,GX-ONLINE-NOCOMMIT |

#### 5. Provider, route, and interaction selection

MariaDB is the primary integration target. MySQL and MariaDB use the
same MySql provider package on Doka; native differences are qualified
per server binding. PostgreSQL and SQLite receive their appropriate
qualified primary provider paths. SQL Server is secondary: a combination
missing there is reported there and does not limit any other provider
binding.

| Evidence group | Binding selection |
| --- | --- |
| Shared pure rules | Test identity, intervals, costs, profiles, options, and result states independently of the SQL path. Do not duplicate their semantics per provider. |
| Provider foundation | For each actually supported binding, test full references, FK/unique/index roles, native comparisons, time precision, transaction/isolation, work storage, reader/cleanup behavior, and error boundaries. Name the server/driver/EF version and mapping variant in the run evidence. |
| Production additional/optimization route | For each selected route, execute all GA/GX cases applicable to its capability set against independent oracles. Commissioning a comparison does not yet authorize production use. Excluded combinations require capability/prerequisite cases. |
| Critical interactions | Specifically couple direction/set/multigraph/guard; wide composite keys/collation/paging; UTC/precision/interval/profile; waiting/FIFO/repetition/budgets; signed costs/target relevance/exact arithmetic; streaming/reader/savepoint; mutation/delta/incarnation; online capture/activation/recovery. |
| No full product of all options | Secure independent dimensions through central rule tests plus provider integration. Add a new interaction whenever a different invariant proof, native prerequisite, or resource ownership arises. Lack of support must be tested explicitly, never silently accepted. |

The route pairings are fully included: original layout and adjacency
candidate (V004); direct/compact node and edge references (V026,V027);
separate/shared work-state layouts (V029); one-sided/bidirectional pair
search (V051); backward preliminary pass/integrated target relevance
(V053); on-demand reading/bounded prefetch (V055); conservative/proven
dominance-reduced journey states (V028); snapshot frontier/targeted
update (V073); pair relation/shared Exists backward evaluation (V071);
direct page/Count evaluation/shared operation-local basis (V081); native
recursion/DB work sets (V082); native temporary/installed work storage
(V003); DB staging/small captured direct path (V090); row-based/packed
ID capture (V009); secured R0 pairs/initial-view reconstruction (V101);
round-based Bellman-Ford/worklist (V105); BigInteger exact reference/
compact lossless extension (V123); write-pause/online rebuild (V062).
All comparisons account for maintenance, required metadata, indexes,
binding, evidence, input/output buffers, DB work, and cleanup.
A faster subphase without complete accounting does not automatically
win production selection.

The additional dynamic reachability study from D-004 V18 remains
commissioned in full: indexed originals/on-demand, targeted exact
materialization including a suitable SCIM group projection, and
SV,SVA,SVC with SI or SES maintenance bindings documented in advance
and exact residual search. GX-STUDY cases test these families without
a production or public parameter commitment. Before a study run,
concrete valid research parameters and selection rules are fixed in
the experiment sheet; this ADR invents no new paper parameters.

#### 6. Complete contract and acceptance case matrix

Each contract basis below comes from an already accepted decision.
The wording is embedded to make it independently verifiable. The
concrete cases and their technical qualification are the subject of
this proposed ADR.

#### V001 -- Visibility of changes to queries

Contract basis: A: agreed database/host transaction state, including its own changes already executed there. No implicit saving and no mixing in host changes that are merely pending. B would be an additional explicit preview capability.

Responsible: Host/coordination. Combination: H; own transaction. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-001P | DB contains A->B; the same host transaction has already executed B->C; tracked-only C->D has not yet been saved. | Query Reachable(A) in this host unit of work. | B and C included, D excluded; SaveChanges counter remains 0. |
| GA-001N | DB contains A->B; host only marks B->C as pending in the ChangeTracker. | Query CanReach(A,C). | Regular false, without SaveChanges and without mixing in the pending edge. |

#### V002 -- Automatic index and migration mapping

Contract basis: The graph mapping automatically provides the provider-optimized EF indexes required for configured integrity rules and promised access paths, reuses suitable existing paths, and maps changes through normal EF migrations.

Responsible: Mapping/provider. Combination: H; all configured schema paths. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-002P | Host index on (GraphId,SourceId,TargetId) is qualified for the required path; graph roles are complete. | Finalize the model and generate a normal EF migration diff. | Reuse the existing suitable index; create only missing integrity/backward paths; second identical model diff is empty. |
| GA-002N | Host has a deliberately named different index and a table unrelated to the graph. | Add graph mapping and generate a migration diff. | Neither delete nor reinterpret host objects; missing required graph indexes appear; actual conflicts are reported before DDL. |

#### V003 -- Storage of explicit DB work sets

Contract basis: C: prefer native session tables for suitable qualified combinations and offer installed regular work tables as an explicitly configured additional production path with a complete host transaction and cleanup contract.

Responsible: Coordination/provider. Combination: H; temporary and installed explicitly. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-003P | AB,BC,CA; set query for other nodes reachable from A; same bound session/compatible host transaction; storage route parameterized separately. | Execute Reachable(A) through the qualified native temporary path or explicitly installed path. | Exactly {B,C}; operation-owned work rows gone after scope end; no commit/session switch. |
| GA-003N | Installed work storage is not configured; native temporary path is unqualified for this combination. | Request the same work-set query. | Distinguishable missing execution prerequisite; no unrequested permanent table and no silently different connection. |

#### V004 -- Comparison of the basic layout of direct edges

Contract basis: Compare B as the preferred candidate with A, including maintenance effort, host integration, and total footprint. The production default is decided only from the results.

Responsible: Domain algorithms/provider. Combination: S; basic layout A and preferred candidate B. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-004P | F0 with AB,BC,AC; mutation unit removes AC and sets CA; layout parameterized separately. | Execute the mutation unit on the respective fully maintained layout. | Originals {AB,BC,CA}; reflexive relation {A,B,C}x{A,B,C} plus(D,D),(I,I); original/derivation/index maintenance and cleanup accounted for, no winner claimed. |
| GA-004N | B has a missing derivation row for B->C; configured guard check is available. | Execute the maintenance check of the configured adjacency derivation. | Report missing contribution B->C as an inconsistency; do not claim a valid derivation or evidenced negative reachability from it. |

#### V005 -- Numeric types and arithmetic rules

Contract basis: B: typed long/decimal cost mappings, exact internal addition/comparisons, wider sums as needed, and an unambiguous error when the winning result is not exactly representable. No silent rounding, special-value sentinels, or Double conversions.

Responsible: Cost rules/algorithms. Combination: W-long and W-decimal. Independent expectation: O-C.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-005P | AB long.MaxValue, BC1, AC long.MaxValue; long profile. | Query the minimum-cost path from A to C. | Direct AC with representable long.MaxValue wins without intermediate overflow on the losing AB-BC path. |
| GA-005N | Only target path AB long.MaxValue, BC1. | Request the cost minimum from A to C. | Distinguishable nonrepresentability error; no wraparound, infinity sentinel, Double, or rounded winner. |

#### V006 -- Consumer pauses in the search time budget

Contract basis: B: elapsed time from actual execution start, including consumer pauses while execution remains open. Query construction remains excluded; no immediate release of dormant resources or guaranteed return time.

Responsible: Budget/coordination. Combination: Q; controlled clock and stream. Independent expectation: O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-006P | Query is constructed at clock reading 0; execution starts at 100; time budget 10; consumer pauses after first element until 111. | Request next element. | Construction consumes 0; ongoing execution exceeds budget including the pause and stops honestly; cleanup remains possible. |
| GA-006N | The same query was constructed only at 100 and enumerated for the first time at 1000; 900 clock units precede execution. | Trigger first element request at 1000. | No time budget error solely because of the pause after construction; no promise of a hard return deadline. |

#### V007 -- Additional public partial-state API

Contract basis: B: exact queries by default; exploratory partial results explicitly selectable. Clearly distinguish valid matches or path candidates and proven or unknown completeness/optimality. Early limits yield no unproven success responses for exact queries; errors and cancellation remain separate.

Responsible: Algorithms/output. Combination: Q; exact/exploratory. Independent expectation: O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-007P | A->B->C; controlled work stop after examining A->B; C not yet proven. | Query exploratory reachability set. | B is a valid match, completeness unknown; no invented optimum; exactly one completion object. |
| GA-007N | Identical data and limit, exact call. | Query exact reachability set. | Budget error instead of completed set {B}; cancellation and DB errors remain their own errors. |

#### V008 -- Resumability of exploratory searches

Contract basis: A: independent calls without a public resume contract; qualified cache/index use remains possible. Explicit in-process search sessions are not included. The accepted partial-state capability and one response per call remain preserved.

Responsible: API/coordination. Combination: Q; two autonomous calls. Independent expectation: O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-008P | First exploratory call on A->B->C stops with {B}; data is then extended with A->D. | Begin a second independent call from A. | New call starts according to current host state and its own budget; no supplied search continuation state required. |
| GA-008N | An exported page position value or old result object is used as an alleged search checkpoint. | Attempt to resume a search frontier through the public API. | No corresponding public contract; page position is not an algorithmic resume token. |

#### V009 -- Retrieval and assignment of generated edge identifiers in set creation

Contract basis: B: develop and retain row-based capture of actually stored complete identities as the reference; implement, compare, and qualify batched methods for suitable provider/mapping/output combinations with provably unique assignment. Do not reinterpret generation or the host schema for optimization; qualify internal maintenance needs and explicit public correlation separately.

Responsible: Mutation/provider. Combination: M; generated parallel edges; row-based/packed. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-009P | Request ordinals 0:A->B,1:A->C,2:B->C; host generator produces stored IDs 41,57,63; readback order is 63,41,57. | Execute atomic creation with explicit correlation. | Assignment 0->41,1->57,2->63 from proven correlation; both qualified methods preserve complete references. |
| GA-009N | A batched host path returns IDs without provable assignment; execution order is not guaranteed. | Qualify this return/provider path. | Path is not reported as correlatable; row-based reference remains; no assignment by accidental RETURNING position. |

#### V010 -- Invalid and empty validity intervals

Contract basis: Option A: detect and reject reversed and already empty inputs before precision reduction; require nonempty validity after normalization. Normalization collapse has a recognizable separate error reason. No automatic extension, deletion, or reinterpretation as a no-op. Ordinary UTC values continue to be normalized automatically; explicitly unbounded boundaries remain permitted. User concerns about unnecessary rejections and functional integration evidence remain explicitly recorded.

Responsible: Temporal foundations/mapping. Combination: T; DATETIME(6). Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-010P | Input [U+10ticks,U+20ticks). | Set availability. | Nonempty normalized interval exactly [U+10ticks,U+20ticks) accepted. |
| GA-010N | Input [U+20ticks,U+10ticks). | Set availability. | Reject reversed interval with machine-readable reason; no extension, deletion, or no-op. |

#### V011 -- Limits on intermediate waiting times

Contract basis: Option D: offer a uniform maximum waiting time per stay and a total intermediate-waiting budget independently as optional settings per temporal query. When limits are set, check both inclusively; no numeric default when omitted. No relaxation of the waiting prohibition. First start, planning horizon, node-specific rules, duration precision, and algorithms remain separate.

Responsible: Journey rules. Combination: J; waiting allowed; deadline 100. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-011P | A->B d=10 and B->C only from t=20,d=10; start exactly 0; maximum stay waiting time 10 and total waiting budget 10. | Request journey from A to C. | Arrival 30, first departure 0, intermediate waiting 10; both inclusive limits satisfied. |
| GA-011N | A->B d=10; B->C from 20,d=10; C->D from 40,d=10; per stay 10, total budget 19; start 0. | Request journey from A to D. | No admissible path: required total waiting time 20; individual budgets are not a sufficient substitute. |

#### V012 -- Storage of version and incarnation proofs

Contract basis: B: prefer suitable existing host proofs and offer explicitly configured private graph metadata per role and protection scope for missing proof components. Demonstrate atomic maintenance by all relevant writers, the data/lifecycle contract, and nonreuse or safe invalidation; no mandatory global revision or token property per edge.

Responsible: Mapping/mutation. Combination: H; host proof and private supplement. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-012P | Node A with Label=x, host version 7, private incarnation i1; all writers integrated. | Set Label to y with precondition(i1,7). | A/y with version advanced in a qualified manner and unchanged incarnation i1; no duplicate private version component. |
| GA-012N | Node A is removed and recreated under the same key with incarnation i2; caller holds (i1,7). | Attempt old conditional mutation. | Version/incarnation conflict; fresh incarnation is not affected and is not legitimized by a coincidentally identical version number. |

#### V013 -- Value codec for exported seek page positions

Contract basis: A: use an explicitly versioned UTF-8 JSON codec for a closed typed position value model; scalar values lossless, structure/size and semantic binding strictly qualified. Preserve owned export values, live/host view, and host responsibility for HTTP cursors; no general CLR serialization.

Responsible: Codecs/output. Combination: P; composite seek key. Independent expectation: O-P.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-013P | Position binds definition, store, instance, ordering; position values contain Guid,long.MaxValue,decimal1.25 and a nullable sort component. | Export and import with the same qualified binding. | Lossless typed UTF-8 JSON roundtrip; exported bytes remain independently usable after scope end. |
| GA-013N | Typed position format with unknown version identifier; otherwise valid binding. | Import position. | Position format error without defaults or CLR type activation; do not interpret unknown version using current schema. |

#### V014 -- MariaDB default precision for absolute points in time

Contract basis: DATETIME(6), microsecond resolution: Option C. Handling of finer values follows separately.

Responsible: Time mapping/provider. Combination: T; MariaDB. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-014P | Declared absolute graph time value requires new default mapping. | Generate EF model and migration for MariaDB. | Column type datetime(6), no lower implicit precision; metadata and DDL agree. |
| GA-014N | An existing host value has a different storage mapping whose precision does not support the requested graph contract. | Qualify this mapping/operation combination. | No silent claim of microsecond precision; only proven compatible adaptation or a distinguishable mapping limit. |

#### V015 -- First start time of temporal paths

Contract basis: Option C: explicitly offer exactly t0 (first departure = t0) and from t0 (first departure >= t0). Initial delay is not treated as intermediate waiting. No implicit start shift, clock update, or numeric upper limit. Objectives, time precision, and further limits remain separate.

Responsible: Journey rules. Combination: J; window[10,40),d10. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-015P | A->B is available from 10, fixed duration 10; readiness t0=0; start variant from t0. | Request journey from A to B. | First departure 10, arrival 20, initial delay 10 and intermediate waiting time 0. |
| GA-015N | Same edge, start variant exactly t0=0. | Request journey from A to B. | No admissible path; no silent shift of first departure to 10. |

#### V016 -- Relationships and reachability

Contract basis: Direct edges/neighbors, incoming/outgoing direction, pairwise reachability, and forward/backward reachable node sets.

Responsible: Graph foundations. Combination: S; directed chain. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-016P | E={A->B,B->C}; I is isolated. | Query direct neighbors of A. | Exactly {B}, no transitive or invented reverse edge. |
| GA-016N | E={A->B}; C exists but is disconnected. | Query CanReach(A,C). | Regular false; no invented reverse edge and no reference error for existing C. |

#### V017 -- Path witness

Contract basis: Be able to explicitly query a valid connecting path.

Responsible: Graph foundations/output. Combination: S; path witness. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-017P | E={A->B,B->C}; query explicitly requests a path. | Request path from A to C. | Finite edge sequence A->B->C with valid direction and complete references; no automatic promise of all paths. |
| GA-017N | E={A->B}; target C exists. | Request path from A to C. | Regular NoRoute outcome without a fabricated empty A-C path. |

#### V018 -- Shortest unweighted path

Contract basis: Be able to explicitly query a path with minimum edge count.

Responsible: Domain algorithms. Combination: S; unweighted hop minimum. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-018P | E={A->B,B->C,A->C}; no cost/time mapping. | Request shortest unweighted path from A to C. | A->C with one edge; costs or clock time are not needed. |
| GA-018N | E={A->B,B->C,C->A}; D exists and is disconnected. | Request shortest path from A to D. | NoRoute with a completed cycle-safe proof; no infinite revisiting. |

#### V019 -- Weighted paths

Contract basis: Be able to query a path with minimum total costs according to an explicit weight contract. Concrete value and cost rules follow separately.

Responsible: Cost rules/algorithms. Combination: W; 2 paths. Independent expectation: O-C.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-019P | A->C costs 8; A->B and B->C each cost 2. | Request weighted minimum path from A to C. | A->B->C with exact total costs 4 despite greater edge count. |
| GA-019N | Same graph without declared cost source. | Request weighted minimum. | Recognizable missing cost capability; do not silently search unweighted. |

#### V020 -- Interval validity

Contract basis: Edges may exist in domain terms only from time/date X to Y. The decided boundaries are [X,Y); both boundaries may explicitly be unbounded. Further mapping rules follow separately.

Responsible: Temporal validity. Combination: T; interval. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-020P | AB available [U+10ticks,U+20ticks). | Query as-of neighbors at U+10ticks. | B included; start U+10ticks is included. |
| GA-020N | AB available [U+10ticks,U+20ticks). | Query as-of neighbors at U+20ticks. | B not included; end boundary U+20ticks is excluded. |

#### V021 -- As-of queries

Contract basis: Be able to answer reachability/path questions using relationships effective at a specified point in time.

Responsible: Temporal validity/algorithms. Combination: T; fixed as-of times. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-021P | A->B [0,20), B->C [10,30); as-of time 10. | Request CanReach(A,C) at 10. | True, although no traversal duration profile is configured. |
| GA-021N | Same graph; as-of time 20. | Request CanReach(A,C) at 20. | False because of A->B; query does not replace the as-of time with now. |

#### V022 -- Temporally traversable paths

Contract basis: Account for the passage of time and usability along the path, including questions about earliest arrival and minimum duration. Concrete waiting/traversal and objective contracts follow separately.

Responsible: Journey rules/algorithms. Combination: J; different objectives. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-022P | A->B->D with d10+d10 from 0; direct AD only from 30,d5; start from 0, deadline 50. | Request earliest arrival from A to D. | Arrival 20 via B; later direct path is not a Foremost optimum. |
| GA-022N | A->B d20 usable only with start 0; B->D available only until 10. | Request journey from A to D. | NoRoute despite structural reachability; as-of relation does not replace temporal traversal checking. |

#### V023 -- Explicit methods

Contract basis: Explicitly select query kinds according to application requirements; no implicit switch of all queries to the strongest semantics. Concrete signatures follow.

Responsible: API/graph foundations. Combination: S/T/J separately. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-023P | Time mapping exists; structural edge has future windows and an expensive duration source. | Explicitly request Structural neighbors. | Structural edge visible; neither window nor duration reads for this mode. |
| GA-023N | Same definition without a selected structural or as-of view. | Begin a time-related general graph query. | Recognizable missing view selection; no implicit now and no automatic journey. |

#### V024 -- Ties in temporal single-path queries

Contract basis: Option B: first minimize the primary temporal objective value, then edge count among those results. Remaining ties have no stable selection guarantee. Finite valid witness, no promise of all paths. Demonstrate effort and state reduction for the concrete search; edge count is not an automatic transfer metric.

Responsible: Journey rules/algorithms. Combination: J; lexicographic objectives. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-024P | A->D d20; A->B->D d10+d10; start 0, both arrive at 20. | Request Foremost journey. | Direct edge wins by minimum edge count 1 at equal primary value 20. |
| GA-024N | Third path reaches D at 19 with 3 edges; direct edge still arrives at 20. | Request Foremost journey. | Three-edge path wins because of better arrival; hop count does not displace the primary objective. |

#### V025 -- Shared offset/seek page selection

Contract basis: B: graph offers explicit offset/seek page operations and suitable sort positions, including forward/backward navigation. Qualify ordering, boundary, and position together; protocol cursors remain with the host. Preserve existing set semantics, Count, and consistency.

Responsible: Pagination/output. Combination: P; ordering by key. Independent expectation: O-P.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-025P | Node keys 1,2,3,4,5; page size 2; qualified ascending ordering. | Query offset page with offset 2. | Exactly {3,4}, in declared output order. |
| GA-025N | Position was generated for descending instead of ascending ordering. | Execute the ascending seek query with this position. | Position/binding error; no accidental continuation under a different ordering. |

#### V026 -- Physical original-edge reference in adjacency data

Contract basis: Use A as the normal reference path: directly use a suitable existing original reference. Specifically include B in the comparison for wide edge references, including maintenance and total footprint; no blanket new number per edge.

Responsible: Mapping/provider. Combination: A; direct versus compact edge reference. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-026P | AB has wide host PK (TenantGuid,SourceGuid,EdgeGuid); direct and compact routes are separate parameter configurations. | Read edge through the respective adjacency route. | Full public host reference unchanged; no new mandatory number for narrow host identifier. |
| GA-026N | Two different wide edge PKs are mapped to the same internal identifier. | Check mapping/creation. | Reject collision/inconsistency; no incorrect original resolution or alias merging. |

#### V027 -- Physical node references in adjacency data

Contract basis: B: provide compact internal identifiers for wide keys as an explicit choice and compare with A; continue to use suitable narrow host identifiers directly. Preserve public keys and graph boundaries.

Responsible: Mapping/provider. Combination: A; wide node keys. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-027P | AB with wide node keys (TenantGuid,Kind,NodeGuid) was created beforehand; direct and explicit compact routes parameterized separately. | Read public node references of the relation. | Identical full typed references and relation for each route; narrow host identifiers remain directly usable. |
| GA-027N | Same local key exists in G and G2; compact mapping ignores scope. | Qualify this data/mapping combination. | No context merging; internal assignment must preserve scope or is rejected. |

#### V028 -- State reduction in time-dependent journey searches

Contract basis: B: develop and retain a conservative complete state reference containing all continuation-relevant information with proven equivalence handling; implement, compare, and qualify additional proven dominance rules for suitable complete query/profile combinations. Preserve admissibility, both time objectives, edge count, budgets, repetitions, and stable witnesses; production selection based on total footprint and maintenance effort.

Responsible: Journey algorithms. Combination: J; conservative and proven dominance. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-028P | Two paths to B arrive at 0 and 9; B->D starts only at 10; maximum waiting time 2; later state remains necessary. | Execute journey with both state variants. | State at 9 is retained; D is reached through it; earlier arrival is not a dominance proof here. |
| GA-028N | Internal admissible B states s1=(Arrival10,firstDeparture0,totalWait0,Hops1),s2=(Arrival10,firstDeparture5,totalWait5,Hops2), both current visit arrival 10; remaining edge BD from 15,d0; total waiting budget 5; Fastest. | Qualify dominance decision and continuation of this explicit state fixture. | s1 must not be discarded solely because s2 has a later first departure: s1 reaches D15 with total waiting 5,duration 15; s2 would need total waiting 10 and is inadmissible. |

#### V029 -- State layout of structural DB work sets

Contract basis: A: separate visited and narrow current/next frontier sets as the normal reference path; specifically compare B with shared data and first discovery round, including required auxiliary sets, indexes, maintenance effort, and total footprint.

Responsible: Domain algorithms/provider. Combination: S; two DB work layouts. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-029P | Diamond A->B,A->C,B->D,C->D,D->A; separate Visited/Frontier and shared data+discovery round qualified. | Determine reachable set with both layouts. | {B,C,D} once per identity; round/auxiliary indexes and cleanup preserve cycle-safe completion. |
| GA-029N | Diamond AB,AC,BD,CD,DA in shared data/discovery-round layout; D is reached from two frontier entries. | Determine other nodes reachable from A. | Finite completion {B,C,D} with four reflexively visited identities; completed A does not become a new frontier again. |

#### V030 -- Forms of time-dependent duration profiles

Contract basis: Option B: support finitely described profiles with constant and explicitly affine segments. No automatic interpolation or approximation. Direct constant mappings remain preserved. Type/precision, boundary/gap, periodicity, and FIFO contracts are defined separately. A finite description does not impose a numeric query upper limit.

Responsible: Journey rules. Combination: J; profile[0,20). Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-030P | AB has affine raw duration d(t)=10+t/2 in relative microsecond units for t in[0,20); t measures departure since U. | Request journey exactly at U+2Microseconds. | Effective duration 11 microseconds=110ticks; arrival U+13Microseconds; no invented interpolation outside the declared segment. |
| GA-030N | Profile provides only sample points (0,10),(20,20), but no selected affine or constant segment semantics. | Qualify profile mapping. | No automatic interpolation; reject incomplete duration source. |

#### V031 -- Kinds of operational search budgets

Contract basis: C: execution time, cumulative search work based on examined transition candidates, and simultaneously retained graph-owned search states as independently optional budgets. No hard process RAM limit or new domain search space; qualified enforcement required per execution path.

Responsible: Budget/coordination. Combination: Q; three independent dimensions. Independent expectation: O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-031P | Controlled search has time consumption 3, two transition attempts, and simultaneously 3 independent graph records; only work limit 2 is set. | Execute the finite search. | Limit 2 permits exactly two attempts; omitted time/state limits receive no numeric values. |
| GA-031N | Two attempts yield three retained records; only state limit 2 is set. | Attempt to acquire third record. | Budget stop before additional acquisition; less work does not replace a state limit and does not report a process RAM guarantee. |

#### V032 -- Input sources for edge creation as a set

Contract basis: B: typed request sets and additionally qualified database projections under the same atomic mutation contract.

Responsible: Mutation/provider. Combination: M; local and DB projection. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-032P | Requests A->B,B->C exist once as a typed list and once as a qualified DB projection of the same host view. | Execute the same atomic set creation in separate fresh test states. | Identical final host data, Receipt, and requested deltas; no separate operation per input as a different contract. |
| GA-032N | A DB projection reads with an open reader over the same connection on which graph would need to write; no preparation qualified. | Execute this source/write combination. | Recognizable prerequisite/reader limit or qualified staging preparation; no hidden second connection/transaction. |

#### V033 -- Self-reachability

Contract basis: Reflexive reachability as an unambiguously defined base relation. A query for other reachable nodes omits the start node; its inclusion is selected explicitly.

Responsible: Core/queries. Combination: S; directed set graph. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-033P | F0 without edges; A exists. | Query reflexive reachability from A to A. | True even without a self-loop; no edge is created. |
| GA-033N | F0 with A->B->A. | Query other nodes reachable from A without the inclusion option. | Exactly {B}; A remains excluded despite the cycle. |

#### V034 -- Self-loops

Contract basis: Support as a separate graph capability, reject by default, and allow explicit permission per graph.

Responsible: Core/mutations and model validation. Combination: S/M; self-loops explicitly allowed. Independent expectation: O-S/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-034P | F0; self-loops explicitly allowed for G. | Set A->A. | One self-loop exists; result created; other nodes unchanged. |
| GA-034N | F0; no permission for self-loops. | Set A->A. | Graph rejection with distinguishable reason; no original/derivation row. Reflexive reachability remains true. |

#### V035 -- Parallel edges

Contract basis: By default, one edge per complete logical signature. Identical repeated addition changes nothing and reports the existing state. Offer true parallel edges as an explicitly selected multigraph contract.

Responsible: Core/mutations. Combination: M; set graph. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-035P | F0 with edge A->B and data Label=x. | Set the same full signature again without data. | Present/unchanged; exactly one original edge and unchanged data. |
| GA-035N | F0 with multigraph mapping; e1:A->B and e2:A->B. | Specifically remove e1. | Only e1 is removed; e2 and its data remain; no subtraction of a mere count. |

#### V036 -- Coexistence

Contract basis: Allow directed and undirected connections between the same nodes as independent edges in a mixed graph.

Responsible: Core/identity and mutations. Combination: M; mixed set graph. Independent expectation: O-S/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-036P | A,B; directed A->B and undirected A--B have been created. | Remove only undirected A--B. | Directed A->B remains, B can no longer reach A afterward; coexistence was conflict-free. |
| GA-036N | A,B; directed A->B exists, undirected A--B is absent. | Set directed B->A. | Second directed signature is created; this replaces neither existing A->B nor an undirected connection. |

#### V037 -- Edge identity

Contract basis: Identify a simple edge by full signature; a parallel edge by its own complete identifier. No additional mandatory ID for all edges; existing host PKs and authoritative edge entities remain usable.

Responsible: Core/identity. Combination: M; simple and parallel edges as separate cases. Independent expectation: O-M/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-037P | Simple graph with host PK of the relationship and complete signature G,A,B,Directed. | Read edge through its mapped simple reference. | Unique host edge without additional mandatory ID; PK/signature are not duplicated. |
| GA-037N | Multigraph with e1:A->B and e2:A->B. | Request a targeted mutation without the required complete parallel-edge identifier. | Type/model/call boundary distinguishably rejects the incomplete reference; no random edge is selected. |

#### V038 -- Edge data

Contract basis: Optional typed data and explicit mapping; no mandatory property bag or second data copy. By default, data affects neither identity nor topology.

Responsible: Core/edge data and mapping. Combination: M; mapped typed Label value. Independent expectation: O-S/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-038P | F0 with A->B and Label=x. | Change only Label to y. | Identity, endpoints, and reachability relation remain the same; authoritative mapped data is y; no second data copy. |
| GA-038N | Simple graph with A->B, Label=x. | Set A->B as a supposedly new edge solely with Label=y. | Conflict due to differing explicit creation values; no second signature based on metadata. |

#### V039 -- Presence and repetition

Contract basis: Adding without data leaves existing data untouched. Explicitly supplied creation values are checked when the edge exists; differences are a conflict.

Responsible: Mutations/presence contract. Combination: M; nullable value and omission separately. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-039P | A->B with Label=x; request contains no Label value. | Set A->B again. | Present; Label=x remains. |
| GA-039N | A->B with nullable Label=x; request explicitly supplies Label=null. | Set A->B again. | Creation-value conflict; null counts as supplied and is treated neither as omission nor as an implicit update. |

#### V040 -- Structural changes

Contract basis: Change metadata explicitly; endpoints and direction through atomic relationship replacement. No implicit graph context switch.

Responsible: Mutations/relationship replacement. Combination: M; atomic structural change. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-040P | A->B with data x; A,C exist. | Atomically replace A->B with A->C. | Only A->C with agreed data exists; no intermediate state visible as a completed operation. |
| GA-040N | A->B exists; target context G2 or missing C is inadmissible. | Request relationship replacement. | Distinguishable rejection; A->B and derivations remain fully preserved; no implicit context switch. |

#### V041 -- Mutations

Contract basis: Idempotent set/remove operations with distinguishable results; distinguish targeted parallel-edge operation from removal of all matching edges.

Responsible: Mutations/operation reporting. Combination: M; simple removal. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-041P | A,B without an edge. | Remove A->B. | Regular result already absent; no exception and no incidental mutation. |
| GA-041N | Multigraph e1,e2:A->B; explicit operation to remove all matching edges. | Remove all matching A->B. | Exactly e1 and e2 removed, result distinguishable from targeted single-edge removal; no other edges affected. |

#### V042 -- Preconditions

Contract basis: Offer version-bound targeted updates/deletes; distinguish old work from new incarnations. Internal consistency remains binding regardless of caller preconditions.

Responsible: Mutations/preconditions and host proofs. Combination: M; version and incarnation. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-042P | Edge e has version 7 and incarnation i1. | Update e with precondition version 7/i1. | Update exactly once, new version; all original/derivation rules apply. |
| GA-042N | e was deleted and recreated under the same identifier as i2/version 7. | Remove with old proof version 7/i1. | Precondition rejection; new incarnation i2 remains; identical version number is insufficient. |

#### V043 -- Node removal

Contract basis: Generically Restrict by default, Detach explicitly and atomically. Distinguish host data and explicit participation; coordinate host deletion separately. No implicit deletion of other participants or replacement edges.

Responsible: Participation/node removal. Combination: M; explicit participation, Restrict default. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-043P | G registers A and B; A->B exists; host entities exist. | Remove A from G with explicit Detach. | Participation A and incident edge removed, B and host entities preserved; atomic. |
| GA-043N | G registers A,B and A->B; no Detach selection. | Remove participation A. | Restrict rejection; A, B, and edge unchanged; no replacement edge or host deletion. |

#### V044 -- Write path

Contract basis: Controlled mutation contract integrable with the host, with required derivation/change maintenance; set-oriented implementation remains possible.

Responsible: Host integration/controlled write path. Combination: M; set-oriented host adapter. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-044P | F0; qualified host adapter sets AB and BC within its unit of work. | Execute the integrated set request. | Originals, guards, and required proofs correspond to {AB,BC}; exactly one atomic completion. |
| GA-044N | G requires graph derivations; a host write path is integrated without maintaining them. | Qualify this write path as a supported graph mutation path. | Qualification is refused; no documented production bypass that silently lets derivations become stale. |

#### V045 -- Uniqueness of undirected simple edges

Contract basis: C for the preferred adjacency candidate: use complete directed adjacency as the uniqueness guard, maintain original and guard atomically, and preserve uninterrupted write protection during rebuild. A/B remain protection paths for the comparison baseline.

Responsible: Storage/adjacency guard and rebuild. Combination: M/A; preferred complete adjacency candidate. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-045P | Undirected set graph; two transactions set A--B and B--A; controlled barrier before guard insert. | Complete both concurrent operations. | Exactly one original edge and exactly both directed guard contributions; second operation reports existing state or qualified conflict, never duplicate originals. |
| GA-045N | Original AB plus guard; rebuild paused at switchover point; concurrent BA. | Continue rebuild and concurrent mutation in a coordinated manner. | No unprotected phase: BA cannot commit a duplicate; failure rolls back original and guard consistently. |

#### V046 -- Unbounded validity

Contract basis: Both boundaries may explicitly be unbounded; an existing start boundary is included, an existing end boundary excluded. Option B.

Responsible: Temporal validity/intervals. Combination: T; unbounded boundaries. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-046P | AB with (-infinity,U+20ticks),BC with [U+10ticks,+infinity). | Query AsOf U+10ticks from A. | B and C reachable; unbounded boundaries remain without finite sentinels. |
| GA-046N | AB with (-infinity,U+20ticks). | Query AsOf U+20ticks from A. | B not reachable through this edge; end U+20ticks is excluded. |

#### V047 -- Responsibility boundaries

Contract basis: Separate graph core, temporal validity, and time-dependent paths with shared graph data and one-way dependencies. Normal operation requires only its own data and states; temporal/journey functions are activated specifically. Preserve shared identity, interval, and host transaction rules.

Responsible: Architecture/core and temporal areas. Combination: S; structural call only. Independent expectation: O-M/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-047P | Temporally extended mapping with AB; adapter observation identifies roles read/search states created. | Read structural neighbors of A. | Exactly B; only structurally required roles/states, no activation of profile, window, calendar, or journey states. |
| GA-047N | Core mapping without temporal roles. | Execute journey query. | Targeted capability/mapping rejection; no implicit invention of temporal data and no requirement to equip the core with time columns. |

#### V048 -- Filter role for search space and output

Contract basis: B: explicitly declare node/edge conditions for traversal; ordinary result filters select only the output. Existing context, completeness, and server composition contracts remain preserved.

Responsible: Queries/traversal and output. Combination: S; AB,BC, node B hidden. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-048P | F0 with AB,BC; result filter excludes B, traversal unrestricted. | Query output nodes reachable from A. | Exactly C; B may be traversed and is merely omitted from output. |
| GA-048N | F0 with AB,BC; traversal condition prohibits B. | Query nodes reachable from A. | Neither B nor C; ordinary result filter is not used as a substitute for the traversal rule. |

#### V049 -- Native rule language for recurrence sources

Contract basis: A: use typed structured UTC periods and calendar rules with explicit pattern, time-reference, limit, and exception components as the native contract. Leave physical storage to the qualified host mapping; preserve existing recurrence scope, do not implicitly promise native RFC5545 text compatibility.

Responsible: Temporal validity/recurrence rules. Combination: T; typed UTC rule, finite query range. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-049P | UTC rule generates at U and U+1Day a window [00:00,00:01) each, second occurrence explicitly excluded; query range two days. | Check AsOf U+30Seconds. | Edge active; direct rule calculation confirms exactly this window, no RFC5545 text interpretation. |
| GA-049N | Same rule with exception for U+1Day. | Check AsOf U+1Day+30Seconds. | Edge inactive; exception and explicit limit are not ignored. |

#### V050 -- One or more validity intervals per edge

Contract basis: Option B: one interval remains the simple default mapping; multiple concrete windows of the same logical edge are supported through an explicitly declared mapping. No implicit multigraph switch, no mandatory collection for all hosts.

Responsible: Temporal validity/mapping. Combination: T; explicit multiwindow mapping. Independent expectation: O-I/O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-050P | One edge identity e with [U,U+10ticks) and [U+20ticks,U+30ticks); multiple windows explicitly mapped. | Query neighbors of A AsOf U+25ticks. | B reachable through the same edge e; exactly one logical edge, no multigraph switch. |
| GA-050N | Default single-interval mapping without window collection. | Supply two independent windows for an edge as a single-interval value. | Distinguishable contract rejection; no silent envelope [0,30) and no mandatory collection in the model. |

#### V051 -- Search direction in source-target queries

Contract basis: B: retain one-sided reference path and specifically implement, compare, and functionally qualify bidirectional search for suitable static pair queries; account for maintenance effort and total footprint. Production selection only after results, no blanket transfer to sets, signed weights, or journeys.

Responsible: Static pair search/search direction. Combination: S; one-sided reference path and qualified bidirectional route. Independent expectation: O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-051P | A->B->D, A->C->D and D->A; query minimum hops from A to D. | Qualify both production routes in separate executions. | Each returns a valid 2-edge path; each is checked against O-S, not solely against the other. |
| GA-051N | Non-FIFO journey or signed cost combination without bidirectional qualification. | Request bidirectional route for this combination. | Capability reporting and execution report the same lack of support; no silent transfer of the static proof. |

#### V052 -- Default ordering of paginated node sets

Contract basis: B: qualified unique default ordering from the mapping; automatically extend requested primary sorting with the necessary uniqueness components. Unpaginated sets have no sorting requirement; preserve existing identity, server, and consistency contracts.

Responsible: Pagination/ordering and mapping. Combination: P; Label primary, identity unique. Independent expectation: O-P.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-052P | Nodes (Id1,Label=x),(Id2,Label=x),(Id3,Label=y); qualified Id ordering. | Query first page, ascending by Label, page size 1. | Id1; effective ordering (Label,Id) bound in position; no ambiguous tie boundary. |
| GA-052N | Mapping with key converter without qualified server-side comparison ordering. | Request seek page. | Targeted qualification rejection; no client-side sorting and no arbitrary CLR comparison. |

#### V053 -- Technical target relevance of signed static pair queries

Contract basis: B: determine complete unweighted reflexive backward set R_t as the normal reference path before the restricted forward signed-cost search; specifically compare A with integrated target relevance by maintenance effort and total footprint. Shared read view and budgets, no new negative-cycle semantics.

Responsible: Signed pair queries/target relevance. Combination: Wlong signed; backward reference and integrated comparison. Independent expectation: O-C/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-053P | A->B cost 1,B->D cost 1; A->X0,X->Y-2,Y->X1; X/Y cannot reach D. | Query minimum costs from A to D through backward preliminary pass. | Found costs 2,hops 2; irrelevant negative cycle does not lead to NoFiniteMinimum. |
| GA-053N | As before, additionally Y->D0; all phases share one read view and one budget. | Execute the same cost query. | NoFiniteMinimum; target relevance includes D reflexively and must not hide the now relevant cycle. |

#### V054 -- Sources of temporal edge traversal durations

Contract basis: Option C: support a shared constant duration, fixed duration per edge, and explicit time-dependent profiles. The actual departure on the respective edge is decisive. Duration source unambiguous; no implicit fallback. Profile forms, FIFO, type/precision mapping, and concrete API remain to be defined separately. No blanket commitment for arbitrary functions or callbacks.

Responsible: Journey/duration sources. Combination: J; explicit edge-specific profile. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-054P | AB has constant duration 10 relative microsecond units; BC has d(t)=t in the same units in the available range; start exactly U, deadline U+100Microseconds. | Query Foremost from A to C. | Departure BC at U+10Microseconds,duration 10 microseconds,arrival U+20Microseconds; profile evaluated at actual edge departure. |
| GA-054N | BC simultaneously declares two contradictory duration sources or has no value at the required departure. | Execute journey or qualify mapping, respectively. | Distinguishable rejection of ambiguous/missing duration; no fallback to shared constant or null. |

#### V055 -- Demand and prefetch of edge projections

Contract basis: B: develop lean bounded on-demand edge projections as the reference and implement, compare, and qualify bounded operation-specific prefetch of sources not yet due. Preserve search order, shared read view/budgets, and total footprint; no additional cross-call cache commitment.

Responsible: Execution/edge projections. Combination: S; on-demand path and bounded prefetch. Independent expectation: O-S/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-055P | AB,AC,BD,CD; projection buffer limit 2 records explicitly in the experiment profile; payloads are wide. | Qualify reachability from A to D through each route. | True; only required columns, buffered records remain within limit; prefetched, unexamined edges do not yet consume transition work. |
| GA-055N | Prefetch has loaded AB,AC; work budget 1 and search-state budget qualified. | Start search and request second edge examination. | Stop before second attempt; no prefetch bypass and no cross-operation cache that returns an edge removed later. |

#### V056 -- Output of exploratory search states

Contract basis: A: one response per call at the intended stop or completion. Ongoing search messages during the same call are not included. Exactness and validity of statements remain binding.

Responsible: Queries/exploratory output. Combination: Q; exploratory explicitly. Independent expectation: O-S/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-056P | AB,BC; exploratory search stops after the first examined transition. | Execute call exactly once until the intended stop. | Exactly one response with valid partial state and declared incompleteness; no ongoing intermediate messages. |
| GA-056N | Same finite search without exploratory option, budget too small. | Execute exact search. | Budget abort instead of regular partial response or progress stream. |

#### V057 -- Domain outcomes of path/optimization queries

Contract basis: B: found and no admissible path as explicit regular results; for corresponding signed static cost questions, no finite minimum as an additional domain outcome. Execution errors and abort remain separate.

Responsible: Queries/domain results. Combination: Wlong signed; regular NoFiniteMinimum response. Independent expectation: O-C.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-057P | A->B0,B->C-2,C->B1,C->D0; A,D exist. | Query minimum costs from A to D. | Regular outcome no finite minimum; neither arbitrarily bounded path nor generic exception. |
| GA-057N | A,D exist in scope and are disconnected. | Query path from A to D. | Regular outcome no admissible path; no required reference error and no fabricated empty A-D connection. |

#### V058 -- Structural role of domain edge kinds

Contract basis: A: map categories with typed edge data and explicit traversal conditions; multiple independent relationships through the existing multigraph contract. B would additionally be a declared kind dimension in the logical set signature.

Responsible: Core/edge data and traversal. Combination: S/M; no kind dimension in simple signature. Independent expectation: O-H/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-058P | Simple graph AB with Kind=Member. | Set AB again with explicit Kind=Owner. | Creation-value conflict; no second simple edge solely because of a different kind. |
| GA-058N | Multigraph e1:AB Kind=Member,e2:AB Kind=Owner. | Read direct edges with traversal condition Kind=Member. | Exactly e1; e2 remains stored, kind is typed, and filter is explicit. |

#### V059 -- Storage and reconstruction of path witnesses

Contract basis: B: stable predecessor references per required search state or path witness as the normal reference path; reconstruct requested paths from them. Correctly preserve and account for required history, no mandatory full copies per extension and no blanket one-predecessor-per-node rule.

Responsible: Paths/predecessors and reconstruction. Combination: J; multiple states of the same node. Independent expectation: O-J/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-059P | AB from 0 duration 0; AC duration 9,CB duration 0; BD available[10,11),duration 1; exact start 0,max stay 2,deadline 20. | Query journey from A to D with path witness. | Valid path A-C-B-D, arrival 11; predecessor of later B state is preserved, no replacement based on node alone. |
| GA-059N | Search-state ledger contains two active witnesses with a shared predecessor and an old state still required. | Update candidate frontier and then reconstruct the winning path. | No deleted predecessor version or wrong edge; every actually retained record is budgeted, shared alias reference not counted twice. |

#### V060 -- Interval boundaries

Contract basis: Uniformly start included and end excluded: [X,Y).

Responsible: Temporal validity/interval algebra. Combination: T; [10,20). Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-060P | AB is valid [10,20). | Read direct neighbors of A AsOf10. | B included, start included. |
| GA-060N | AB is valid [10,20). | Read direct neighbors of A AsOf20. | B excluded, end excluded; BETWEEN with comparison closed on both sides would be inadmissible. |

#### V061 -- Public capability inquiry

Contract basis: B: targeted inquiry for the provider, graph mapping, and requested operation/option combinations. Inquiry and execution use the same qualified rules; advance inquiry is optional and does not guarantee success.

Responsible: Capabilities/Provider mapping inquiry. Combination: Q; targeted inquiry. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-061P | Mapping without weights; provider supports structural pair search. | Request targeted capability information for structural pair search. | Supported with the applicable prerequisites; no obligation to precompute all combinations that were not requested. |
| GA-061N | Same context; weighted journey combination is not qualified. | Inquire about exactly this combination. | Unsupported with a machine-readable classification; subsequent execution uses the same rule and cannot silently reduce semantics. |

#### V062 -- Adjacency guard rebuild procedures

Contract basis: C: A with a scope-specific write pause as the default; B as an explicitly requested online rebuild for qualified host/provider combinations. Both complete procedures preserve host authority and uninterrupted write protection.

Responsible: Maintenance/Adjacency rebuild. Combination: A/M; write-pause reference. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-062P | Undirected AB,BC; corrupt guard; scope-specific write pause acquired; host transaction controlled. | Explicitly rebuild the guard. | Guard contains exactly AB,BA,BC,CB; write protection until consistent switchover, no commit on behalf of another owner. |
| GA-062N | Online rebuild explicitly requested, host/provider combination unqualified. | Start online rebuild. | Prerequisite/capability rejection before any change; no silent online path and no unrequested write pause as a semantically different execution. |

#### V063 -- Updating tracked host instances

Contract basis: A: no automatic updating of already tracked host entities after graph mutations. The host explicitly coordinates their further use and persistence; the database read state and controlled write path remain binding.

Responsible: Host integration/Change tracker. Combination: M/H; tracked host edge. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-063P | Host tracks AB with Label=x; graph database mutation sets Label=y. | Complete graph mutation. | Database y; tracked host instance remains x, no automatic reload/tracker repair and no SaveChanges. |
| GA-063N | After mutation, tracked host value remains x; host explicitly chooses reload. | Host reloads the instance. | Instance becomes y through host action; graph must not use the previously stale tracker as the new database truth. |

#### V064 -- Native runtime diagnostics

Contract basis: B: graph traces and metrics through ActivitySource and Meter; listeners, collection, and export remain with the host. Bounded operation categories without payloads or IDs, no additional queries caused by diagnostics, and no automatic performance gates.

Responsible: Diagnostics/Host integration. Combination: Q; listener on/off. Independent expectation: O-B/O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-064P | Same structural query with host listener; node/edge values contain confidential markers. | Execute query and capture diagnostic events. | ActivitySource/Meter with bounded operation category; no markers, IDs, or payloads; same DB commands as without listener. |
| GA-064N | No host listener and no export configured. | Execute query. | No graph-owned collection, no export, no telemetry DB call, and no automatically running performance threshold test. |

#### V065 -- Tracking of host entity outputs

Contract basis: A: return host entities without tracking in the host context. The host explicitly coordinates subsequent attachment and editing; the agreed database state and server composition are preserved.

Responsible: Queries/Host entity projection. Combination: H/S; explicit host entity output. Independent expectation: O-M/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-065P | F0 with AB; host tracker initially empty. | Explicitly return reachable host entities from A. | B as a host entity; tracker remains empty; no copy with a different identity or set expanded on the client. |
| GA-065N | B as an untracked result; host subsequently attaches and edits B. | Host performs Attach and its own change. | Tracking arises only through host action; graph has no hidden Attach/SaveChanges side effect. |

#### V066 -- Value range of temporal edge traversal durations

Contract basis: Option B: d >= 0; zero is valid, negative durations are invalid. No artificial minimum duration. Start availability remains required even at zero. Missing duration is not implicitly interpreted as zero. Type, precision, FIFO, repetition, and target contracts remain separate.

Responsible: Journey/Duration validation. Combination: J; constant zero duration. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-066P | AB available [0,10), duration0; exact start0, arrival bound0. | Query journey from A to B. | Found, departure0, arrival0, duration0, one edge; no artificial minimum duration. |
| GA-066N | AB available [0,10), mapped duration -1tick. | Query journey from A to B. | Distinguishable duration error before use; no rounding up or correction to zero. |

#### V067 -- Journey time arithmetic in the instant profile

Contract basis: Option A: 100-ns ticks with TimeSpan durations; preserve original inputs, constant tick values are exact. Round affine raw duration up to the next tick once per traversal; reject negative values beforehand. All journey conditions use effective tick values. No claim of losslessness relative to fractional arithmetic; DATETIME(6) storage contract remains separate.

Responsible: Journey/Exact tick arithmetic. Combination: J; affine duration 1/2tick per traversal. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-067P | AB and BC each have raw duration1/2tick in the start range,start exactly U,deadline U+10ticks. | Query journey from A to C. | Round once to1tick per traversal; arrival U+2ticks,total duration2ticks; not1tick through late rounding of the total. |
| GA-067N | AB raw duration -1/2tick, start0. | Query journey from A to B. | Negative value rejected before rounding; ceil to0 must not hide the invalid duration. |

#### V068 -- Local input form for edge sets

Contract basis: B: in addition to complete collections, finite synchronous and asynchronous sources with bounded input buffers of their own. Single sequential enumeration per attempt, atomic overall request, and host responsibility for retries are preserved; no guarantee of constant total memory.

Responsible: Mutations/Sequential inputs. Combination: M; finite asynchronous source. Independent expectation: O-H/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-068P | Source yields AB,BC,CD exactly once; own input buffer at most2; iterator records MoveNext/Dispose. | Execute atomic set request. | All three edges, single enumeration per attempt; buffer at most2; iterator properly finalized; no O(1) total-memory claim. |
| GA-068N | Source yields AB, then MoveNext throws an identified input error. | Execute set request. | Overall request unsuccessful; no host edge AB left behind, stream closed; original error is not treated as domain success. |

#### V069 -- Unknown required start/target nodes

Contract basis: B: report missing required references in the valid graph scope as a distinguishable reference error; existing nodes that are disconnected or excluded by domain rules retain regular negative search results. Existence queries and pure result filters retain their own meaning.

Responsible: References/Required input nodes. Combination: S; scope G. Independent expectation: O-S/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-069P | A and D exist in G, without a path. | Query reachability from A to D. | False or regular no path; no reference error. |
| GA-069N | A exists in G, Z only in another scope or not at all. | Execute pair search from A to Z with a required target reference. | Distinguishable reference error for missing node in requested scope; no normal False and no access to another scope. |

#### V070 -- Default storage type for absolute instants in MariaDB

Contract basis: DATETIME(p) with explicit UTC normalization and UTC reconstruction: Option A. p=6 was adopted in the subsequent decision.

Responsible: Mapping/Instants and provider. Combination: T; MariaDB DATETIME(6) UTC. Independent expectation: O-M/O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-070P | UTC value U+1234560ticks, corresponding temporal role on MariaDB DATETIME(6). | Store and reconstruct through graph role. | Same effective UTC ticks, DateTime.Kind=Utc; neither session time zone shift nor implicit switch to TIMESTAMP. |
| GA-070N | Stored raw DATETIME value without Kind and server/client zone other than UTC. | Read raw value through qualified UTC mapping. | Reconstruct as UTC; no further local ToUniversalTime shift of already stored raw UTC values. |

#### V071 -- Existential filters over reachability sets

Contract basis: B: develop and retain a set-oriented pair-relation reference; for suitable existence queries with a shared target set, implement, compare, and qualify shared reverse evaluation without unnecessary target provenance. Preserve full scope/type identity, target conditions, self-pair semantics, shared budgets, and relational output; no individual query per user and no new persistent index.

Responsible: Queries/Existence filters and pairs. Combination: S; host users A,B,C; shared target set {T}. Independent expectation: O-S/O-P.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-071P | A->T,B->X->T,C isolated; target T satisfies condition; reference pair relation present. | Filter host users with any reachable target from {T} through server composition. | Exactly {A,B}; relation existence and shared reverse route each checked against O-S, no N+1 per user. |
| GA-071N | Target set {T,Z}; query requires the identity of each reached target, A reaches both. | Return source-target pairs. | Exactly (A,T),(A,Z); pure Exists route without target provenance must not be selected or returned as the full pair relation. |

#### V072 -- Domain time model

Contract basis: One UTC timeline with DateTime and TimeSpan. DateTimeOffset as a compatible input type; DateOnly/TimeOnly through explicit domain mapping. Preserve all adopted instant/journey functions and precision rules; no separate native calendar computation models.

Responsible: Time model/Input mapping. Combination: T; DateTimeOffset compatible. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-072P | DateTimeOffset 2026-01-01T02:00:00+02:00 and UTC DateTime U denote the same instant. | Execute AsOf with DateTimeOffset. | Same edge set as AsOf U; offset does not become an additional identity/calendar dimension. |
| GA-072N | DateOnly or TimeOnly without domain zone/date mapping. | Use this value as an absolute graph instant. | No automatic midnight/today mapping; explicit host mapping required, no additional calendar computation core. |

#### V073 -- Maintaining the prioritized search frontier

Contract basis: B: develop re-enqueuing with immutable priority snapshots and discarding obsolete entries as a simple reference; implement, compare, and qualify targeted updates with at most one retained frontier record per open search state. Production selection based on maintenance effort and total footprint; do not predetermine execution location or public API.

Responsible: Search frontier/Priority management. Combination: Wlong nonnegative; snapshot reference and update candidate. Independent expectation: O-C/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-073P | AB10,AC1,CB1,BD1; B is discovered first at higher cost, then at lower cost. | Qualify cost path from A to D for each route. | Cost3,Hops3; obsolete priority entry for B10 is never used as the current optimum; update candidate at most one open frontier record per state. |
| GA-073N | Snapshot route retains B10 and B2 in parallel, both records actually exist; budget sufficient for only one. | Reserve second record or use an alternative qualified update form. | No hidden failure to count the obsolete snapshot; stop before budget overrun or demonstrably only one record of its own, no priority based on mutable heap objects. |

#### V074 -- Unspecified query values not already interpreted

Contract basis: B as default: documented ToUniversalTime behavior. Preserve existing host converters; reconstruct stored raw UTC values as UTC when reading. Optional time conversion per temporal graph mapping was adopted in the subsequent decision.

Responsible: Time model/Unspecified and host converters. Combination: T; controlled local zone UTC+02 for fixture. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-074P | Uninterpreted DateTime U+2h with Kind Unspecified; default conversion, test time zone explicitly UTC+02. | Normalize query value. | Effective UTC instant U as with ToUniversalTime(); existing host converter is consistently taken into account. |
| GA-074N | Raw value U already stored as UTC with Kind Unspecified during materialization. | Reconstruct stored value. | Utc Kind with unchanged ticks; no second local interpretation to U-2h. |

#### V075 -- Coverage and unique duration

Contract basis: Option A: require a unique nonnegative duration for every start permitted by edge availability; gaps outside are allowed. Profile segments [X,Y). Conflicting values are invalid, identical redundant specifications are not a conflict. Check the combined atomic final state; no implicit substitute values.

Responsible: Journey/Duration profile coverage. Combination: J; availability [0,20), profile [0,10):1,[10,20):2. Independent expectation: O-J/O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-075P | AB with exactly these two constant segments; exact start10, deadline30. | Query journey from A to B. | Duration2, arrival12; exactly one value at segment boundary; gap outside [0,20) harmless. |
| GA-075N | AB available [0,20), profile only [0,10):1 or conflicting [5,15):2. | Check combined atomic final state of profile mutation. | Mapping/mutation rejection due to uncovered or ambiguous available starts; no substitute value. |

#### V076 -- Zero remaining time windows

Contract basis: Option B for explicit multi-window mapping: allow an intentionally empty availability set, preserve edge and data, temporally unusable at every instant. No automatic edge deletion or unboundedness. Empty or collapsed individual intervals remain errors; single-interval hosts do not silently acquire a new storage state.

Responsible: Temporal validity/Empty window set. Combination: T/M; explicit multi-window mapping. Independent expectation: O-I/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-076P | Edge e:AB Label=x with window [0,10). | Withdraw exactly [0,10) from availability. | e and Label=x preserved, window set empty; AB structurally present, temporally unusable at every instant. |
| GA-076N | Single-interval mapping; creation value [10,10). | Set empty individual interval. | Interval error, no silent new state without bounds, no empty collection or edge deletion. |

#### V077 -- Queries without a specified as-of instant

Contract basis: Option C: for temporally configured graphs, explicitly select a structural view or a view at a specified as-of instant at query entry. No hidden now and no unmarked ignoring of time; timeless mappings require no additional temporal selection. Concrete API remains to be developed.

Responsible: Queries/Temporal reference at entry. Combination: T/S; explicit view selection. Independent expectation: O-S/O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-077P | AB only [100,200), arbitrary t0=0. | Explicitly select structural view for neighbors of A. | B included; time intentionally disregarded, no clock read. |
| GA-077N | Temporally configured mapping; neither structural view nor AsOf specified. | Attempt a query entry requiring view selection. | Distinguishably rejected at type/call boundary; no hidden now. This does not make view selection mandatory for timeless mappings. |

#### V078 -- Overlapping and adjoining time windows

Contract basis: Option B for pure availability of the same edge: after individual validation and precision normalization, combine into the sorted union of maximal contiguous windows. Effective gaps are preserved. Provenance and independent host identities must not be lost; concrete mutation methods remain to be specified separately.

Responsible: Temporal validity/Normal form. Combination: T/M; pure availability of the same edge. Independent expectation: O-I/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-078P | e with windows [U,U+20ticks),[U+10ticks,U+30ticks),[U+30ticks,U+40ticks),[U+50ticks,U+60ticks). | Union windows. | Maximal windows [U,U+40ticks),[U+50ticks,U+60ticks); gap[U+40ticks,U+50ticks) remains; host row provenance can be assigned. |
| GA-078N | Different edge identities e1 with[U,U+20ticks),e2 with[U+20ticks,U+30ticks),same endpoints. | Normalize per edge. | No merging of edges/data/host identities; normal form only within the same logical edge. |

#### V079 -- Concurrency control for normal graph writes

Contract basis: C: fine-grained local mutations with complete invariant protection; coordinate connected effects and lifecycle and maintenance boundaries more strongly. Smaller protection scopes only with proof; qualify host view and protection duration appropriately.

Responsible: Mutations/Concurrency and coordination. Combination: M/H; local operations and scope boundary. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-079P | Two transactions change disjoint AB and CD under qualified local protection. | Drive both to commit in a controlled manner. | Both results valid; all respective invariants protected, no unnecessary global protection inferred from the contract. |
| GA-079N | ClearEdges for G races with Set AB; barrier between protection and execution. | Complete both in a controlled order. | Linearizable, qualified result: Clear then Set=>AB or Set then Clear=>empty; no guard/original contradiction and no mutation after instance termination. |

#### V080 -- Consistency between pages

Contract basis: A: Live as default with a coherent individual response and preservation of explicitly bound compatible host read views. No additional graph management of a retained paging traversal.

Responsible: Pagination/Live and host read view. Combination: P/H; Live without additional snapshot management. Independent expectation: O-P/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-080P | Ids1,2,3; first page {1}; host then inserts4; position compatible. | Query next live page after1. | Page from current coherent state {2,3,4} according to page size; position does not guarantee an old snapshot. |
| GA-080N | Host explicitly binds qualified stable read view with Ids1,2,3; another commit inserts4. | Query next page in the same host view. | 4 remains invisible according to host isolation; graph does not start its own cross-page snapshot storage. |

#### V081 -- Joint execution of page and requested exact count

Contract basis: B: retain direct relational evaluation as a reference and implement, compare, and qualify an explicitly shared operation-local result basis for suitable combinations; reuse suitable existing working sets normally. Preserve query/set definition, count before page boundary, empty pages, coherent host view, and shared budget; no count without a request and no cross-page graph storage.

Responsible: Pagination/Page and count. Combination: P; shared operation-local basis. Independent expectation: O-P/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-081P | Result identities {1,2,3}, page offset10/size2, exact count requested. | Execute page plus count for each qualified route. | Empty page and count3 from one coherent response; count before page boundary, shared budgets. |
| GA-081N | Same query without count request; command capture active. | Query page only. | No count call or full-count materialization solely for output; no result basis retained across calls/pages. |

#### V082 -- Execution of structural reachability sets

Contract basis: C: prefer native recursion for suitable qualified set queries and provide an explicitly coordinated DB working-set path for query/budget/provider combinations qualified for it. Preserve shared semantics and all composition/budget guarantees.

Responsible: Execution/Structural sets. Combination: S; native recursion and DB working-set path. Independent expectation: O-S/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-082P | AB,AC,BD,CD,DA; exact reachable set excluding start, host filter on D. | Evaluate server-composed set for each qualified route. | Exactly D, D once despite two paths; cycle terminates; shared search/memory/host-view rules. |
| GA-082N | Native route cannot enforce requested hard work budget with qualification in this combination. | Request exactly this route/option combination. | Reject requested native route/option combination with concrete capability reason; no silently weakened budget enforcement. |

#### V083 -- Generic graph access and key type binding

Contract basis: C: generic entry through the typed GraphAccess access type; bind canonical CLR key types once and preserve them through the facade. Bind instance separately. Custom ID types remain optional; host entities require no GraphAccess base.

Responsible: Public API/GraphAccess and types. Combination: API/H; generic access. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-083P | User is an ordinary host entity, FamilyAccess binds Guid for instance and long for nodes. | Create generic Graph<FamilyAccess>() access and bind InstanceGuid. | Node references and facade preserve long; User requires no GraphAccess inheritance and no Guid wrapper is mandatory. |
| GA-083N | GraphAccess binds long nodes; call uses a string node reference or an unbound instance. | Compile the unsuitable call or check the mandatory binding boundary. | Type error for incorrect key domain; no Object/String conversion as a substitute for canonical type binding. |

#### V084 -- Node model

Contract basis: Stable typed references; ability to map suitable existing host data; preserve isolated nodes; no mandatory payload copy, inheritance, or second identity row. Explicit registry possible for other host models, with proven host mapping.

Responsible: Node model/Host mapping. Combination: S/H; host data without mandatory registry. Independent expectation: O-M/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-084P | Host users A,B,I; AB; isolated I in mapped data, no graph payload copy. | Check node existence of I and its direct neighbors. | I exists, neighbors empty; no second identity row or inheritance required. |
| GA-084N | Explicit registry variant contains a reference to host entity Z that cannot be mapped. | Qualify registry mapping or participation. | Distinguishable mapping/reference rejection; no phantom host entity with unchecked identity. |

#### V085 -- Node population

Contract basis: Support a delimited mapped host population and explicitly registered graph participation; the form is unambiguously defined per graph mapping. Host existence alone does not imply participation in every graph.

Responsible: Participation/Population definition. Combination: S/H; explicit participation. Independent expectation: O-S/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-085P | Host A,B exist; only A is registered in G, B in G2. | Explicitly check participation of B in G. | False; host existence is not global graph participation. |
| GA-085N | Same mapping; create A->B in G. | Execute edge mutation. | Reference/participation rejection; B is not automatically enrolled in G. |

#### V086 -- Keys

Contract basis: Canonical typed key domain defined per mapping; preserve required kind/context distinctions. No global restriction of all consumers to String, Guid, or long.

Responsible: Identity/Canonical domains. Combination: S/H; heterogeneous typed references. Independent expectation: O-M/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-086P | User<long>(1) and Group<long>(1) in G are different declared kinds. | Compare references and query participation. | Both retain different full identities; no merging based on the same scalar1. |
| GA-086N | G canonicalizes nodes to a composite (Kind,long) key, host provides only long without kind mapping. | Validate graph roles. | Model rejection due to lost kind component; no global switch of all consumers to string/Guid/long. |

#### V087 -- Key forms

Contract basis: Support single and composite keys and custom typed wrappers. Concrete CLR/SQL mappings, comparisons, translations, and FK capability require technical evidence.

Responsible: Identity/Key forms and provider. Combination: H/S; composite wrapper. Independent expectation: O-M/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-087P | Wrapper for (TenantGuid,LocalLong) with qualified EF mapping, comparison, and FK; A and B differ in TenantGuid. | Create and read AB. | Complete typed keys unchanged; FK and server comparison correspond to components, no string concatenation. |
| GA-087N | Key form has no qualified SQL comparison/translation or FK mapping. | Qualify mapping/operation with this form. | Concrete lack of support before execution; no blanket claim that every CLR type is suitable solely because it is serializable. |

#### V088 -- Graph contexts

Contract basis: Generic explicit graph instance, multiple participation without merging, no implicit cross-context edges. SCIM maps tenant/source and membership purpose onto this.

Responsible: Contexts/Instance binding. Combination: S/M; G and G2 with the same local identifiers. Independent expectation: O-S/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-088P | A and B participate in G and G2; AB exists only in G. | Query reachability from A to B in G2. | False; no merging or cross-context edge due to the same local identifier. |
| GA-088N | SCIM contexts (Tenant1,Source1,Membership) and (Tenant1,Source2,Membership). | Create edge with source from first and target from second bound context. | Context/reference rejection; no implicit source/tenant migration. |

#### V089 -- Clearing and terminating entire graph instances

Contract basis: B: clearing edges while preserving nodes and instance, and additionally explicit instance termination as separate operations. Coordinate graph consequences with the declared host lifecycle; no implicit host resource deletion or mandatory registry.

Responsible: Lifecycle/Host coordination. Combination: M/H; graph instance without mandatory registry. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-089P | G with A,B,AB; host entities and instance are alive. | Execute ClearEdges for G. | No edge; A,B and usable instance G preserved; no host resource deletion. |
| GA-089N | G with AB; host coordinates explicit EndInstance. | Terminate instance G. | Declared graph consequences atomic, further bound mutations for terminated instance rejected; no hidden Clear as the sole termination. |

#### V090 -- Input preparation for atomic edge set creation

Contract basis: C: develop complete private typed DB staging before the host-edge write phase as a reference; for small inputs captured completely and successfully, implement, compare, and qualify a direct path without a full DB input relation. Preserve shared set/host semantics and total footprint; production selection only after qualification.

Responsible: Mutations/Input staging. Combination: M; DB staging reference and small direct candidate. Independent expectation: O-H/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-090P | Completely captured small input AB,BC without errors; both paths qualified. | Execute atomic request for each route. | Identical operation contract and original/derived data {AB,BC}; direct path selected only after complete capture. |
| GA-090N | Source yields AB and then throws; first row appears small enough for direct path. | Capture request. | No host-edge write phase before successful complete capture; AB remains absent; size alone does not justify a premature direct path. |

#### V091 -- Minimum journey duration

Contract basis: Option A: arrival minus actual first departure, including traversal and intermediate waiting times, excluding initial delay. Returning to the start does not reset the beginning. Time from readiness yields the same ranking as earliest arrival and requires no additional mode. Existing admissibility rules remain authoritative.

Responsible: Journey/Duration optimization objective. Combination: J; Fastest with return to start. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-091P | Start from0; AB takes10, BA takes0, AD available[20,21),duration5; deadline30. | Query minimum journey duration from A to D. | Direct first departure20, arrival25, duration5 beats departure0 with return; initial delay20 is not duration. |
| GA-091N | Only path A->B->A->D, first departure0, intermediate stay until20, arrival25. | Determine duration of valid path. | 25, not5; return to A does not reset actual first departure. |

#### V092 -- Waiting at intermediate nodes

Contract basis: Option C: explicitly support waiting allowed (next start >= arrival) and strictly no waiting (start = arrival) for temporally traversable paths. Edge conditions remain authoritative; waiting budgets, first start, node conditions, and algorithms follow separately.

Responsible: Journey/Waiting. Combination: J; explicit waiting mode. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-092P | AB duration10 available from0; BC only [20,30), duration1; exact start0, deadline40, waiting allowed. | Query journey from A to C. | Departure on BC20, stay10, arrival21. |
| GA-092N | Same fixture; strictly no waiting. | Query journey from A to C. | No admissible path; existing waiting budgets must not weaken NoWait. |

#### V093 -- Default scope of mutation returns

Contract basis: B: unambiguous operation information as the default; explicitly request required exact reachability deltas together with the mutation. Internal consistency maintenance, required change proofs, and neutral graph evaluation remain binding; no unrequested full set of all reachability pairs.

Responsible: Mutations/Results and deltas. Combination: M; explicitly requested exact delta. Independent expectation: O-H/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-093P | AB,BC; initial reflexive relation R0; AC already transitively reachable. | Set AC with exact reachability delta. | Operation information created; added/removed deltas both empty, no confusion between edge and reachability change. |
| GA-093N | Same fixture without delta request. | Set AC. | Operation information without unrequested full reachability relation; internal consistency remains maintained. |

#### V094 -- Time window mutations

Contract basis: Option B: explicitly replace temporal availability, extend it through union, or withdraw it through set difference. Individual validation, normal form, atomic maintenance, and version preconditions remain authoritative. Withdrawal can split windows or yield zero windows; edge and data are preserved. No implicit edge creation, source retraction, or mapping change.

Responsible: Temporal validity/Window operations. Combination: T/M; multi-window mapping. Independent expectation: O-I/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-094P | e:AB data x, availability [0,40). | Explicitly withdraw [10,30). | Exactly [0,10) and [30,40); e/data x preserved; atomic normalized final state. |
| GA-094N | Edge e missing. | Replace time windows of e. | Reference/mutation rejection; no implicit edge creation or mapping change. |

#### V095 -- Ties for weighted single paths

Contract basis: B: first minimum exact total cost, then minimum edge count among those. Remaining ties without a canonical selection guarantee.

Responsible: Weighted paths/Ties. Combination: Wdecimal nonnegative. Independent expectation: O-C.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-095P | AD cost0.3; AB0.1,BD0.2; exact decimal costs. | Query minimum-cost path from A to D. | AD with cost0.3,Hops1; exact tie broken by edge count. |
| GA-095N | AB0,BC0,CD0; AD cost1. | Query minimum-cost path from A to D. | Three edges at cost0 beat one edge at cost1; hop minimum is only secondary. |

#### V096 -- Responsibility for automatic retries

Contract basis: A: host coordinates the complete retryable unit of work; respect compatible configured EF/provider strategies. No independent general graph partial retry of unknown host effects. B would be an additional explicitly delegated capability.

Responsible: Host integration/Retries. Combination: M/H; host controls complete attempt. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-096P | Host unit comprises domain host row and graph edge; qualified transient error fully rolls back attempt1; host starts attempt2. | Host retries the entire unit. | Exactly one host row and one edge after success; source/transaction contract met per attempt. |
| GA-096N | Unknown commit state after host side effect; graph does not know the rest of the unit. | Handle error from graph operation. | No independent graph partial retry; host receives original/qualified enriched error and truthful rollback status. |

#### V097 -- Total count for page queries

Contract basis: B: explicitly request exact total count or independent count-only operation; normal pages without unrequested total count. Count the filtered total set deduplicated by node identity before offset/seek/page limit; required SCIM counts remain possible.

Responsible: Pagination/Total count. Combination: P; deduplicated filtered identities. Independent expectation: O-P.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-097P | AB,AC,BD,CD; result filter only D; D via two paths; count-only explicitly requested. | Execute pure exact count. | 1; deduplicated by identity and before any page boundary, no materialization of one host entity per path. |
| GA-097N | Result {B,C,D}, page afterD empty; count not requested. | Read normal page. | Empty page without invented total count0; no unrequested total count. |

#### V098 -- Maintenance access

Contract basis: B: inspection, optional non-mutating rebuild preview, and explicit execution as separate operations. Rebuild only for configured derived data; current state rechecked at execution.

Responsible: Maintenance/Inspection preview execution. Combination: A/H; configured adjacency derived data. Independent expectation: O-H/O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-098P | Original AB, guard missing BA; inspection and preview available. | Request non-mutating rebuild preview. | Plan identifies missing BA and affected scope; database remains unchanged. |
| GA-098N | Preview referred to original AB and missing BA; host subsequently replaced AB with AC under suitable protection; rebuild prerequisites now valid. | Execute explicit rebuild in current protected scope. | Guard exactly AC,CA; no old AB,BA from preview. Current data is reassessed. |

#### V099 -- Missing effective weights

Contract basis: A: no implicit substitute values and no silent edge exclusion. Weighted queries require a complete relevant cost source; explicit mappings with a substitute value or constant remain possible.

Responsible: Weights/Cost mapping. Combination: Wlong; explicit substitute mapping. Independent expectation: O-C.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-099P | AB has nullable cost=null; declared cost mapping explicitly supplies substitute7. | Query minimum-cost path from A to B. | Found cost7,Hops1; substitute comes from mapping. |
| GA-099N | AB cost=null, no substitute mapping, AB is relevant to query. | Query weighted path from A to B. | Cost-source error; neither null as0 nor silent edge exclusion with NoWay. |

#### V100 -- Default for persistent reachability derived data

Contract basis: A: determine structural reachability exactly on demand by default, without unrequested persistent transitive materialization. Qualified acceleration remains explicitly selectable; concrete algorithms and their evidence remain to be developed.

Responsible: Core/Derived data. Combination: S/A; on-demand default. Independent expectation: O-M/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-100P | F0 with AB,BC; no persistent reachability derived data configured. | Query reachability from A to C. | True exactly; no closure table or persistently stored transitive pair relation is created. |
| GA-100N | Explicit acceleration option without qualified provider/mapping evidence. | Select this route for production use. | Qualification rejected; feasibility study/prototype does not count as production evidence and does not change the default. |

#### V101 -- Initial state of requested reachability deltas

Contract basis: B: develop and retain an exactly captured selected R0 pair relation in advance as a reference; for qualified combinations, implement, compare, and qualify operation-locally retained old view projections and change information with reconstruction of the initial view. Prove complete dependencies, group beginning, host view, and total footprint; no persistent history and no restriction of existing callbacks.

Responsible: Mutations/Delta initial view. Combination: M; R0 reference and reconstructed comparison. Independent expectation: O-S/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-101P | AB,BC; group removes BC and sets AC; requested pair universe {A,B,C} complete; R0 contains AB,AC,BC plus self-pairs. | Execute group with exact net delta for each route. | Removed only (B,C), added empty; (A,C) remains reachable; initial view before first group command. |
| GA-101N | AB,BC; B.Enabled=true; traversal requires Enabled; group sets B.Enabled=false and removes BC; delta for pair(A,C); reconstruction retains old BC,but not old B.Enabled. | Qualify this reconstruction path for the group/filter combination. | Not qualified: correct R0 contained(A,C),R1 does not; required delta removed(A,C) is not proven without required old filter value. |

#### V102 -- Recurring schedules and additional conditions

Contract basis: D: support both groups optionally and declaratively; recurrence source supplies UTC availability, local conditions extend temporal admission, all previous contracts and the lean graph core are preserved.

Responsible: Temporal validity/Declarative extensions. Combination: T/J; recurrence plus local condition. Independent expectation: O-I/O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-102P | UTC periodic windows [0,20),[40,60); declared local condition blocks node B in [10,15); AB duration1. | Query journey at exactly0 from A to B. | Found arrival1; both groups act only within activated time function; rule is declarative, no arbitrary callback. |
| GA-102N | Same fixture, start10 and condition forbids B there. | Query journey at exactly10 from A to B. | No admissible path; active local condition is not bypassed by an existing recurrence window. |

#### V103 -- Rollback boundary of failed graph mutations

Contract basis: B: prefer qualified private savepoints within the host transaction for logical mutations/groups executed with multiple commands that require corresponding protection; report ability to continue only when complete rollback and valid host state are proven. Otherwise indicate required full host rollback, rollback already performed, or unknown state. No blanket savepoints per row, no graph-owned commit or retry.

Responsible: Host integration/Rollback. Combination: M/H; private qualified savepoint. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-103P | Host transaction already contains its own host row H; graph group writes AB and fails on second graph command; savepoint qualified. | Perform error handling through complete graph rollback. | H remains, AB and graph proofs fully rolled back; ScopeRolledBackHostUsable only after demonstrably valid host state. |
| GA-103N | Host transaction contains H; graph mutation has written AB and fails; provider has no qualified savepoint path and transaction remains open. | Complete graph operation error handling. | HostRollbackRequired; graph does not commit or retry independently. AB does not count as successfully completed partial creation before required host rollback. |

#### V104 -- Definition and instance binding

Contract basis: B: dedicated definition type as regular entry; bind graph instance separately with complete identity. No new mandatory entity or registry; concrete signatures follow.

Responsible: API/Definition and instance binding. Combination: API/H; lightweight definition type. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-104P | Definition FamilyAccess describes graph roles, separate InstanceId Guid g. | Establish access through definition and bind g. | Complete instance identity present; no new definition per instance, mandatory entity, or mandatory registry. |
| GA-104N | Definition exists; required context component of instance missing. | Create bound access. | Incomplete binding rejected at type/validation boundary, no unnamed global instance. |

#### V105 -- Reference solver for signed static pair queries

Contract basis: B: develop round-based Bellman-Ford with a completed previous-round basis as the normal reference path and selectively implement, compare, and qualify worklist variants. Preserve exact cost/edge ordering, relevant negative-cycle proof, shared read view/budgets, and total footprint including required proofs.

Responsible: Signed paths/Reference solver. Combination: Wlong signed; Bellman-Ford round reference and worklist candidate. Independent expectation: O-C/O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-105P | AB5,AC1,CB-3,BD1; no negative cycles; completed previous-round basis. | Qualify cost from A to D for each route. | Cost-1,Hops3; rounds read closed previous basis; both checked against independent simple path/cycle enumeration. |
| GA-105N | AB0,BC-2,CB1,CD0; cycle relevant; separately irrelevant cycle fixture V053. | Execute signed cost query from A to D. | NoFiniteMinimum with valid relevance; worklist must not hide endless improvements as lack of a budget or a coincidental minimum. |

#### V106 -- Finer .NET time values

Contract basis: UTC normalization and deterministic floor to microseconds as default for declared graph time fields of the MariaDB precision contract: Option B. Strict according to A explicitly selectable. Use effective values throughout; pure as-of checks retain the narrowly proven exact mapping. DateTime.UtcNow and the existing UTC converter shown work without additional user-side precision preparation; internal integration still requires functional proof.

Responsible: Time model/Precision mapping. Combination: T; MariaDB microsecond floor. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-106P | UTC input U+19ticks as declared window boundary; default profile. | Normalize time value. | U+10ticks effective, deterministic floor after UTC; do not present original input in result contract as stored without loss. |
| GA-106N | Same input with explicit Strict profile. | Normalize time value. | Precision rejection; this does not change the default. AsOf-U+19tick mapping is separately qualified exactly against stored endpoints. |

#### V107 -- Graph kind when omitted

Contract basis: B: specify explicitly once at mapping or unambiguously named setup entry; definition may prescribe the kind for its instances. No implicit default and no per-query selection.

Responsible: Definition/Graph kind. Combination: API/Mapping; kind fixed once. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-107P | Definition declares Directed; multiple instances with matching host model. | Validate definition and bind instance. | All instances use Directed without per-query kind selection; no hidden choice per data population. |
| GA-107N | Definition/setup omits graph kind. | Validate graph mapping. | Required graph kind missing: distinguishable model error; no Directed or Undirected default. |

#### V108 -- Explicit atomic mutation groups with net delta

Contract basis: B: additionally explicitly combine multiple logical graph changes into an atomic delta unit; requested reachability delta between beginning and end. Preserve individual operation information, preconditions, and required maintenance; host transaction does not form an automatic group.

Responsible: Mutations/Atomic groups. Combination: M/H; shared net delta. Independent expectation: O-H/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-108P | Initially empty; explicit group sets AB and removes AB; delta requested. | Execute group atomically. | Individual operations created/removed, final empty, net delta empty; shared rollback on error. |
| GA-108N | Host transaction contains two separate graph operations without explicit grouping. | Execute both operations, each with its own delta. | Two separate delta units; no automatic union solely because of shared transaction. |

#### V109 -- Lifetime of delta handoff

Contract basis: A: consume dependent delta source within the explicitly bound scope of the relevant host unit of work; independently copied values remain usable. No persistent graph delta storage that can be resolved again; this would be additional capability B.

Responsible: Mutations/Delta source and lifetime. Combination: M/H; bound work scope. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-109P | Mutation returns delta source in bound host scope; (A,B) copied within it. | End scope properly after consumption. | Own copied references remain usable; all scope-dependent readers and working tables released. |
| GA-109N | Unconsumed dependent delta source; scope already ended. | Enumerate source afterward. | Distinguishable lifetime error; no revival through hidden persistent delta storage or a new connection. |

#### V110 -- Edge creation input

Contract basis: B: structure and explicitly mapped typed creation values, without requiring a complete host entity. Existing host entities may supply values; data presence, retries, and host authority are preserved.

Responsible: Mutations/Typed creation values. Combination: M/API; structure plus CreateValues. Independent expectation: O-H/O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-110P | Nodes A,B exist; typed request AB, Label=x, no host entity object. | Create edge. | Host edge with AB/x and required host defaults; no complete host entity required. |
| GA-110N | Label explicitly null; non-null host role without null allowance. | Check typed creation request. | Explicit null remains supplied and is rejected according to the value contract; no default(T) as absence of input. |

#### V111 -- Default content of node sets

Contract basis: B: typed node references as default; explicitly request host entities or custom result projections. Full identity, heterogeneous resources, and promised server composition are preserved.

Responsible: Queries/Result projections. Combination: S/H; typed references. Independent expectation: O-M/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-111P | Heterogeneous User1 and Group1 in G; A reaches both; output form omitted. | Return reachable nodes. | Full typed references with kind/scope; no implicit host entity materialization. |
| GA-111N | Custom projection with required expression that cannot be translated on the server. | Qualify as server-composed output. | Translation/capability rejection instead of hidden client evaluation or loss of kind/context identity. |

#### V112 -- Temporal upper bounds for paths

Contract basis: Option C: latest first departure and latest arrival independently optional per temporal query; each inclusive, combined with AND. No hidden numeric bound or mandatory arrival deadline. Redundant bounds are allowed; incompatible start/departure conditions yield no match for nonempty paths.

Responsible: Journey/Temporal upper bounds. Combination: J; both bounds optional and inclusive. Independent expectation: O-J/O-JC.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-112P | AB available[10,11),duration5; start from0,latest first departure10,latest arrival15. | Query journey from A to B. | Found departure10/arrival15, equality at both bounds allowed. |
| GA-112N | Same AB; start from11, latest first departure10; nonempty target B. | Query journey. | No admissible path; no hidden shift, no configuration error solely due to contradictory valid bounds. |

#### V113 -- Changing graph kind with existing data

Contract basis: A: graph kind stable during normal operation; change as an explicitly planned host/mapping migration with a validated target data set. No generic runtime switch command. B would be an additional graph-coordinated compatibility migration.

Responsible: Definition/Planned migration. Combination: H/Mapping; kind remains stable. Independent expectation: O-M/O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-113P | Directed data AB and BA; host plans migration to Undirected and checks merge conflict. | Validate target data set before mapping migration. | Conflict visible before schema/semantic change; no generic runtime switching of the running graph. |
| GA-113N | Running bound Directed access; call wants to switch kind per operation. | Check API/model boundary. | No such generic normal-operation contract; new kind only through explicit qualified host/mapping migration. |

#### V114 -- Time types and DateOnly scope

Contract basis: Shared UTC instant processing with DateTime/TimeSpan and compatible input mappings. DateOnly/TimeOnly require explicit domain mapping; no separate native calendar computation model. Adopted instant/journey functions are preserved.

Responsible: Time model/Unification. Combination: T; explicit DateOnly mapping. Independent expectation: O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-114P | Host interprets DateOnly 2026-01-01 with explicit UTC day boundary [U,U+1Day). | Use this date as availability through host mapping. | Same UTC interval semantics as DateTime, no separate native DateOnly computation core. |
| GA-114N | TimeOnly 12:00 without date/zone. | Request value as absolute instant. | Missing domain mapping is not guessed; no today/local-zone default. |

#### V115 -- FIFO for time-dependent duration profiles

Contract basis: Option C: allow general nonnegative profiles including non-FIFO; offer FIFO as an explicitly verified stronger guarantee. No silent assumption or repair. Constants provide the proof directly. Profile FIFO alone does not justify blanket state reduction for windows, waiting, and budgets.

Responsible: Journey/FIFO guarantee. Combination: J; non-FIFO allowed, FIFO explicit. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-115P | AB available[0,30),d20 on[0,10),d1 on[10,30); start explicitly from0,waiting allowed,deadline30. | Query earliest arrival from A to B. | Departure10,arrival11 instead of20; non-FIFO is allowed, no implicit FIFO solver assumption. |
| GA-115N | Same profile explicitly declares FIFO. | Perform FIFO check. | Guarantee rejected: 0+20 > 10+1; no repair or false qualification. |

#### V116 -- Public reporting of domain mutation rejections

Contract basis: A: distinguishable graph exception with machine-readable reason. Regular operation information remains results; technical errors, cancellation, and existing atomicity contracts are preserved separately.

Responsible: Mutations/Rejections and errors. Combination: M/H; graph rejection. Independent expectation: O-H.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-116P | Self-edge without permission, valid host connection. | Set A->A. | Distinguishable graph exception with stable machine-readable reason for domain rejection; no generic native database exception. |
| GA-116N | CancellationToken already canceled; otherwise valid request. | Execute mutation. | Cancellation remains separate with original exception identity/token; no graph rejection or regular already present result. |

#### V117 -- Role mapping

Contract basis: B: explicitly map required graph roles; reuse existing qualified EF mapping including its metadata. No automatic addition of missing semantic roles and no duplicate schema description.

Responsible: Mapping/Roles and EF metadata. Combination: H/Mapping; existing host model. Independent expectation: O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-117P | EF model defines PK, FK, converter, table schema; graph explicitly maps roles. | Validate graph mapping. | Qualified existing metadata reused; no second table/column or duplicate converter definition. |
| GA-117N | Endpoint role missing, property happens to be named TargetId. | Validate graph model. | Missing explicit role rejected; name or navigation is not guessed. |

#### V118 -- Custom time conversion

Contract basis: B: optional input rule per temporal graph mapping, with unchanged default and coordinated reuse of existing host converters.

Responsible: Time model/Optional input rule. Combination: T; rule per mapping. Independent expectation: O-I/O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-118P | Mapping G uses explicit rule interpreting Unspecified as UTC; G2 uses default ToUniversalTime; controlled zone UTC+02. | Normalize Unspecified value U+2h in G. | G uses U+2h UTC; default G2 remains U, rule is mapping-bound and coordinated with host converter. |
| GA-118N | Host converter and input rule would shift the same already interpreted value twice. | Qualify integration of time conversion. | Interpret value according to domain rules exactly once; report conflicting/duplicate chain as unqualified, no silent double shift. |

#### V119 -- Edgeless temporal self-proof

Contract basis: Option A: reference/arrival t0, duration and waiting time zero, zero edges; no actual first departure. Check node existence and graph context. Arrival deadline applies; actual first departure bound does not, because there is no traversal. Previously decided structural reflexivity and result views remain in place.

Responsible: Journey/Already at target. Combination: J; edgeless self-proof. Independent expectation: O-JC.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-119P | A exists and is admissible in scope; t0=10, latest arrival10, latest first departure0. | Query journey from A to A. | Found arrival10,duration0,waiting0,Hops0,no actual first departure; departure bound0 irrelevant because there is no traversal. |
| GA-119N | A exists; t0=10, latest arrival9. | Query journey from A to A. | No admissible path due to arrival bound; zero-edge case must not bypass deadline. |

#### V120 -- Origin of operational search limits

Contract basis: B: optional central host defaults and binding host upper limits in addition to call arguments. Individual calls cannot override host upper limits; only budgets of the same kind are combined. No invented numeric values.

Responsible: Host integration/Budget policy. Combination: Q; defaults and binding upper limits. Independent expectation: O-B.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-120P | Host default work5, upper limit work10; call sets work8; numbers are test data only. | Determine effective work budget and execute query. | 8 effective; call replaces default within same dimension, other budgets are not converted. |
| GA-120N | Same host upper limit10; call requests work11 or unlimited. | Qualify/start query. | Upper limit remains binding according to validated option contract; never11/unlimited effective. No invented byte/time substitute. |

#### V121 -- Availability during traversal

Contract basis: Option C: support start contract and continuous availability as explicit domain traversal contracts. B requires an admitted start and coverage of [t,t+d); arrival at window end is allowed. Edges without windows remain unusable. Duration, waiting, precision, and algorithm details follow separately.

Responsible: Journey/Start and traversal validity. Combination: J; [0,10), d=10. Independent expectation: O-J/O-I.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-121P | AB available [0,10), duration10; exact start0; continuous availability. | Query journey from A to B. | Found arrival10; [0,10) fully covered, arrival at end allowed. |
| GA-121N | Same edge, start9,duration10; continuous availability. | Query journey from A to B. | No path; start is allowed, but traversal [9,19) is not covered. StartOnly must be tested positively separately. |

#### V122 -- Assignment of logical multiedge identifiers

Contract basis: B: preserve named multiedge creation; additionally explicit new creation with mapped qualified generation and return of the typed edge reference. No automatic delivery idempotency or commit confirmation; technical host PKs of simple graphs remain separate.

Responsible: Mutations/Multiedge generation. Combination: M; explicit new multiedge. Independent expectation: O-H/O-M.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-122P | Multigraph; mapped qualified ID generation; e1:AB exists. | Explicitly create new AB and request returned typed reference. | New e2 different from e1 with unique host mapping; e1 remains, reference is not commit proof. |
| GA-122N | Same new-edge request sent twice by host after unknown delivery, without its own idempotency identifier. | Execute second independent request. | Another new edge allowed; library claims no automatic delivery idempotency. Named idempotent creation remains a separate operation. |

#### V123 -- Internal exact representation of cost sums

Contract basis: B: develop BigInteger-based integer sums or coefficient/scale arithmetic as an exact reference and selectively implement, compare, and qualify compact checked forms with lossless widening. Production selection based on maintenance effort and total footprint, preserve public long/decimal profiles and exactness rules.

Responsible: Weights/Exact accumulators. Combination: Wlong/Wdecimal; BigInteger reference and compact widening. Independent expectation: O-C.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-123P | AB long.MaxValue,BC1,CD-long.MaxValue in signed profile; only path A-D. | Query cost for each qualified arithmetic form. | Exactly1,Hops3; compact form widens losslessly before overflow, result representable as long again. |
| GA-123N | Signed decimal: AB=decimal.MaxValue,BC=0.1m,CD=-decimal.MaxValue; alternative AD=0.2m; no cycles. | Query minimum-cost path from A to D for each exact/compact form. | AB-BC-CD wins with exact0.1m,Hops3; intermediate value decimal.MaxValue+0.1m widened losslessly, not rejected/rounded/saturated. |

#### V124 -- Repetitions in temporal journeys

Contract basis: Option B: allow repeated nodes and edges in finite journeys; observe all time/waiting/budget conditions on every visit. No resetting of total budget, no reinterpreting traversal time as waiting. Provide finite proof and handle zero-time cycles correctly; no blanket node exclusion or new family of simple-path modes.

Responsible: Journey/Repetitions. Combination: J; repeated node/reused edge. Independent expectation: O-J.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-124P | AB duration1,BA duration1; AD available[4,5),duration1; NoWait,exact start0,deadline5. | Query journey from A to D. | Finite path A-B-A-B-A-D, arrival5,Hops5; A/B and AB repeated, no blanket Visited(node) exclusion. |
| GA-124N | AB0,BA0 form zero-time cycle; AD1 available at0; deadline1. | Query time optimum with hop tie-breaker. | AD with1edge; zero-time cycles do not lead to endless proof or a preferred longer solution. |

#### V125 -- Sign of edge weights

Contract basis: C: nonnegative weights including zero as default; explicitly select signed cost mapping. Handle negative cycles under ordinary additive path semantics according to relevance to the query.

Responsible: Weights/Value range. Combination: Wlong; nonnegative default and explicitly signed. Independent expectation: O-C.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-125P | AB0,BC0,AC1; nonnegative profile. | Query cost from A to C. | Cost0,Hops2; zero allowed. |
| GA-125N | AB-1; nonnegative profile without signed declaration. | Execute weighted query. | Value-range rejection instead of silent signed processing; signed control case accepted separately. |

#### V126 -- Identity and structural roles

Contract basis: B: use mapped values and explicitly assigned components for identities and edge endpoints; preserve composite and typed keys and qualified EF converters. Filter, cost, and time contracts remain unchanged.

Responsible: Mapping/Structural roles and components. Combination: H/Mapping; composite endpoints. Independent expectation: O-M/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-126P | AB created; host edge has fully mapped SourceTenant,SourceId,TargetTenant,TargetId with qualified wrapper converter/FKs. | Filter on server by full target reference B. | Exactly AB with unchanged full endpoints and converter/FKs; no naming heuristic or client filtering. |
| GA-126N | TargetTenant omitted from role mapping, both tenants have TargetId1. | Validate model or resolve directed reference. | Missing identity component rejected; neither incorrect tenant target nor client-filter fallback. |

#### V127 -- Read basis for multi-command graph queries

Contract basis: A: use native qualified host isolation for the entire logical response; suitable single statements without a blanket additional transaction, multi-step procedures with prepared compatible host context. Report missing prerequisites recognizably; do not introduce an additional general optimistic graph validation contract.

Responsible: Host integration/Coherent read basis. Combination: H/S; multi-command reachability path. Independent expectation: O-H/O-S.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GA-127P | Host binds qualified stable read view: AB,BC; competing commit removes BC after phase1. | Produce entire reachability response for A from multi-step route. | Response {B,C} from bound old view; no mixing of old frontier and new edge data; no graph-owned transaction/commit. |
| GA-127N | Multi-step route requires coherent view, host does not provide one with qualification. | Start query. | Recognizable prerequisite report before unprotected partial response; no blanket new optimistic validation contract or additional snapshot. |

#### 7. Targeted interactions, boundaries, and proposed API integration

These cases supplement the contract groups. The designation API proposal or D-001/D-003 proposal identifies technical concretizations; their inclusion claims neither adoption nor implementation. The C# names of the previous drafts are not a prerequisite for the domain expectations.

#### GX-REFL -- Explicit self-inclusion

Contracts: V033. Responsible: Graph fundamentals. Combination: S; isolated A. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| A exists, no edges. | Query reachable nodes from A with explicit self-inclusion. | Exactly {A}; no self-edge required. |

#### GX-BIDIRECT -- Bidirectional as two directed edges

Contracts: V036, V037. Responsible: Graph fundamentals. Combination: M/S; Directed. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB and BA are separate directed signatures with different data. | Remove only AB. | BA remains with its data; pair of directed edges is not a third graph kind or a single undirected edge. |

#### GX-MIXED -- All three signatures coexist

Contracts: V036, V045. Responsible: Graph fundamentals/Provider. Combination: M; Mixed. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| G is Mixed; AB,BA,A--B each with its own data. | Query original edges together with qualified adjacency contribution. | Three originals, expected directional contributions with original provenance; guard must not merge undirected and directed originals. |

#### GX-MULTIDATA -- Independent parallel data

Contracts: V035, V037, V038, V122. Responsible: Graph fundamentals. Combination: M; Multigraph. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| e1:AB Label=x, e2:AB Label=y; separate full edge keys. | Update e2 to Label=z using its typed reference. | e1/x unchanged, e2/z; no anonymous edge count and no data conflict between different identities. |

#### GX-NOOP-PRE -- No-op checks preconditions

Contracts: V039, V042. Responsible: Graph fundamentals/Coordination. Combination: M/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB exists; supplied proof is stale. | Set AB idempotently with this proof. | Precondition rejection despite structural no-op; data/proofs unchanged. |

#### GX-NULL-PRESENCE -- Explicit null matches

Contracts: V039, V110. Responsible: Graph fundamentals. Combination: M; nullable Label. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB has Label=null, request explicitly supplies null. | Set AB again. | Present/unchanged; supplied null matches and is not generally rejected. |

#### GX-DETACH-FAIL -- Detach rolls back everything

Contracts: V043, V103. Responsible: Coordination/Host. Combination: M/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Registered A with AB and CA; error injection after first incident-edge removal; qualified savepoint. | Explicitly remove A with detach. | Entire participation/all edges/proofs as before; no partially removed node. |

#### GX-CONTROLLED-WRITER -- Host writer maintains sidecar

Contracts: V012, V044. Responsible: Host/Provider. Combination: M/H; private missing proofs. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Edge has host version and private incarnation; host writer changes relevant profile side row in same protection scope. | Execute integrated host writer. | Version/proof advanced atomically according to declared role contract; old precondition fails. |

#### GX-UNBOUND -- Unbounded on both sides

Contracts: V010, V046. Responsible: Temporal fundamentals. Combination: T. Oracle: O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB with explicitly unbounded beginning and end. | Query AsOf U. | AB active without DateTime Min/Max sentinel. |

#### GX-INTERVAL-EMPTY -- Originally empty

Contracts: V010. Responsible: Temporal fundamentals. Combination: T/M. Oracle: O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| Single interval [U+10ticks,U+10ticks). | Set interval. | Distinguishable reason empty input interval; no data change. |

#### GX-INTERVAL-COLLAPSE -- Normalization collapse

Contracts: V010, V106. Responsible: Temporal fundamentals. Combination: T/M; MariaDB. Oracle: O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| Input [U+11ticks,U+19ticks) has positive original length; floor profile. | Set interval. | After UTC/floor both bounds U+10ticks: specific normalization collapse, no minimum window or no-op. |

#### GX-DECIMAL-EXACT -- Decimal without binary float

Contracts: V005, V095, V123. Responsible: Cost rules. Combination: Wdecimal. Oracle: O-C.

| Arrange | Act | Assert |
| --- | --- | --- |
| AC0.3m, AB0.1m,BC0.2m. | Request minimum cost from A to C. | AC0.3m, one edge; exact equality of sums, no epsilon. |

#### GX-DECIMAL-OVERFLOW -- Unrepresentable winner

Contracts: V005, V123. Responsible: Cost rules. Combination: Wdecimal. Oracle: O-C.

| Arrange | Act | Assert |
| --- | --- | --- |
| Only path AB decimal.MaxValue,BC1m. | Request minimum cost from A to C. | Distinguishable result non-representability error only after exact minimum; no rounded/saturated response. |

#### GX-COST-NEGATIVE -- Signed finite winner

Contracts: V125, V105. Responsible: Cost rules. Combination: Wlong signed. Oracle: O-C.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB-1,BC2,AC4; no cycle. | Request minimum-cost path from A to C. | Cost1,Hops2; negative individual edge explicitly allowed, no NoFiniteMinimum without relevant negative cycle. |

#### GX-COST-SELFNEG -- Negative cycle with self as target

Contracts: V033, V125. Responsible: Cost rules. Combination: Wlong signed. Oracle: O-C.

| Arrange | Act | Assert |
| --- | --- | --- |
| A->B-2,B->A1. | Request minimum cost from A to A. | NoFiniteMinimum; empty path cost0 does not displace relevant negative cycle. |

#### GX-COST-FINALTIE -- No canonical selection promised

Contracts: V095. Responsible: Cost rules. Combination: Wlong nonnegative. Oracle: O-C.

| Arrange | Act | Assert |
| --- | --- | --- |
| ABD and ACD both cost2 with2edges. | Request minimum-cost path from A to D. | One of the two fully valid paths; cost2/Hops2 binding, no specific branch as API guarantee. |

#### GX-FORWARD -- Forward set

Contracts: V016. Responsible: Graph fundamentals. Combination: S. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB,BC. | Query other nodes reachable forward from A. | Exactly {B,C}. |

#### GX-REVERSE -- Reverse set

Contracts: V016. Responsible: Graph fundamentals. Combination: S. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB,BC. | Query other nodes reachable in reverse from C. | Exactly {A,B}. |

#### GX-CANREACH -- Directed Boolean reachability

Contracts: V016. Responsible: Graph fundamentals. Combination: S. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB,BC. | Query CanReach(A,C). | True without mandatory path reconstruction. |

#### GX-NO-REVERSE -- Direction preserved

Contracts: V016. Responsible: Graph fundamentals. Combination: S. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB,BC. | Query CanReach(C,A). | False; no implicit undirected mode. |

#### GX-SEEK-FWD -- Forward seek

Contracts: V025, V052. Responsible: Graph fundamentals/Pagination. Combination: P. Oracle: O-P.

| Arrange | Act | Assert |
| --- | --- | --- |
| Ids1..5, page size2, ascending; position after2. | Request next page. | {3,4} with compatible boundary positions. |

#### GX-SEEK-REV -- Reverse seek

Contracts: V025, V052. Responsible: Graph fundamentals/Pagination. Combination: P. Oracle: O-P.

| Arrange | Act | Assert |
| --- | --- | --- |
| Ids1..5, page size2, ascending; position before5. | Request previous page. | Adjacent {3,4} in declared output order; no jump to {1,2}. |

#### GX-PAGE-TIE -- Same sort value at page boundary

Contracts: V052, V013. Responsible: Pagination/Codec. Combination: P. Oracle: O-P.

| Arrange | Act | Assert |
| --- | --- | --- |
| Labels for Id1,2,3 all x; page size1; first boundary position afterId1. | Request next seek page. | Id2 exactly once; unique additional component in comparison and position. |

#### GX-CODEC-BIND -- Different binding

Contracts: V013, V025. Responsible: Codecs. Combination: P. Oracle: O-P.

| Arrange | Act | Assert |
| --- | --- | --- |
| Valid position exported for G; import context G2 with same CLR key types. | Import position. | Binding error; type equality does not legitimize a different Store/Definition/Instance tuple. |

#### GX-CODEC-DUP -- Duplicate codec fields

Contracts: V013. Responsible: Codecs. Combination: P. Oracle: O-P.

| Arrange | Act | Assert |
| --- | --- | --- |
| Otherwise valid UTF-8 JSON position with the same required field twice. | Import position. | Format error; no first-wins/last-wins for ambiguous fields. |

#### GX-CODEC-SIZE -- Codec limit

Contracts: V013. Responsible: Codecs. Combination: P. Oracle: O-P.

| Arrange | Act | Assert |
| --- | --- | --- |
| Token exceeds permissible limit qualified for codec by1Byte. | Import position. | Position format/size error before uncontrolled decoding; test limit is not a library default. |

#### GX-EDGE-ORIGIN-DELETE -- Remove a compact edge selectively

Contracts: V026. Owner: Graph foundations/Provider. Combination: M/A. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Two wide original PKs e1:AB,e2:AC; compact internal references are unique. | Remove e1 through its full public reference. | Only e1 and its contributions disappear; e2 remains, and the public reference remains the original PK. |

#### GX-FASTEST -- Minimum duration as an independent objective

Contracts: V022, V091. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| ABD d10+d10 from0; AD only from30,d5; start from0, Deadline50. | Request minimum duration from A to D. | AD departure30,arrival35,duration5; a longer initial delay is permitted and is not counted. |

#### GX-STARTONLY -- Availability only at the start

Contracts: V121. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB [0,10),d10, start exactly9, StartOnly, Deadline30. | Request a journey from A to B. | Found departure9/arrival19; the start is allowed, and a later window gap is no obstacle under this contract. |

#### GX-CONTINUOUS-GAP -- Traversal across an actual gap

Contracts: V121, V078. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB [0,10),[20,30),d30,Start0,Continuous,Deadline40. | Request a journey from A to B. | No path: [0,30) is not covered because of [10,20). |

#### GX-ZERO-AT-END -- Zero duration requires an allowed start

Contracts: V066, V121. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB [0,10),d0,start exactly10. | Request a journey from A to B. | No path; an empty traversal interval does not make the excluded start10 permissible. |

#### GX-DURATION-MISSING -- Missing is not zero

Contracts: V066, V054. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB available at0, duration source for0 missing. | Request a journey at exactly0. | Duration/coverage error, no zero-time path and no silent edge exclusion. |

#### GX-DURATION-SOURCES-CONSTANT -- Shared constant duration

Contracts: V054. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB,BC without their own duration fields; shared constant3ticks,start exactly U,Deadline U+10ticks. | Request a journey from A to C. | Arrival U+6ticks; no mandatory duration property per edge. |

#### GX-DURATION-SOURCES-FIXED -- Fixed duration per edge

Contracts: V054. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB duration2,BC duration3; explicit edge-specific source;Start0,Deadline10. | Request a journey from A to C. | Arrival5, without using a shared constant. |

#### GX-PROFILE-EQUAL-OVERLAP -- Equal redundant profiles

Contracts: V075. Owner: Journey rules. Combination: J. Oracle: O-J/O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB available[0,20); d=2 on[0,20) and redundantly on[5,10). | Validate the final profile state. | Permissible: every available departure unambiguously has the same value2, with no conflict solely due to redundancy. |

#### GX-PROFILE-ATOMIC -- Joint valid final state

Contracts: V075, V103. Owner: Journey rules/Coordination. Combination: M/J. Oracle: O-I/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Initially AB available[0,10),profile[0,10):1; an atomic request extends both to[0,20). | Execute the composite mutation. | Final state valid; an intermediate state between commands is not used as a public rejection of the valid unit. |

#### GX-FIFO-CONSTANT -- Constant FIFO guarantee

Contracts: V115. Owner: Journey rules. Combination: J. Oracle: O-J/O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB constant duration5, any allowed start range. | Check the FIFO guarantee. | Guarantee confirmed: t+5 is monotonic; no sampling-only check for finite affine segments. |

#### GX-TICK-ONCE -- Round once per traversal

Contracts: V067, V030. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| An AB duration is explicitly an affine sum with raw value3/2ticks at departure U. | Request a journey from A to B. | Effective duration2ticks,arrival U+2ticks; no separate rounding of a coefficient or individual terms. |

#### GX-FASTEST-TIE -- Break duration ties by hops

Contracts: V024, V091. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AD available from10,d2; ABCD from0 with durations1,0,1; start explicitly from0,Deadline20; both paths duration2. | Request minimum duration from A to D. | AD with1edge wins; a later first departure is not an additional undecided tie-break objective. |

#### GX-JOURNEY-FINALTIE -- Remaining time/hop tie

Contracts: V024. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| ABD and ACD both arrival2 with2edges from0. | Request Foremost from A to D. | One of the valid paths with arrival2/hops2; no canonical branch guaranteed. |

#### GX-WAIT-STOP-FAIL -- Maximum stay exceeded

Contracts: V011, V092. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB d10,BC not until20 d1;Start0,waiting allowed,MaxStay9,TotalWait100,Deadline30. | Request a journey from A to C. | No path; the total budget does not replace the stay limit. |

#### GX-WAIT-TOTAL-EQ -- Inclusive total budget

Contracts: V011. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB d10,BC not until20 d10,CD not until40 d10;Start0,MaxStay10,TotalWait20,Deadline60. | Request a journey from A to D. | Arrival50,total waiting20; both stays10, both equality boundaries allowed. |

#### GX-WAIT-VISIT -- Stay limited per actual visit

Contracts: V011, V124. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB d1,BA d1; A may start before first departure0; returnA2 waits untilAD4,d1;MaxStay2,TotalWait2,Deadline5. | Admit the specified finite path A-B-A-D temporally. | Valid, waiting2 at the second A visit; traversal times2 are not waiting, and the total waiting budget is not reset. |

#### GX-WAIT-TOTAL-NORESET -- Preserve the total budget on return

Contracts: V011, V124. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| Path A-B-A-D waits1 atB and2 at the second A; perStay2,TotalWait2,ArrivalDeadline10. | Admit this path temporally. | Impermissible because total waiting3; returning does not reset consumption. |

#### GX-DEPART-DEADLINE-FAIL -- Independent departure deadline

Contracts: V112. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB only from11,d1;start from0,LatestFirstDeparture10,no arrival deadline. | Request a journey from A to B. | No path despite the absence of an arrival deadline. |

#### GX-ARRIVAL-DEADLINE-FAIL -- Independent arrival deadline

Contracts: V112. Owner: Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB from0,d11;start exactly0,LatestArrival10,no departure deadline. | Request a journey from A to B. | No path. |

#### GX-NO-HIDDEN-HORIZON -- No mandatory arrival deadline

Contracts: V112. Owner: Journey rules. Combination: J; simple closed fixture. Oracle: O-JC.

| Arrange | Act | Assert |
| --- | --- | --- |
| Only AB edge, constant duration5ticks,availability unbounded in both directions,start exactly U,no deadlines. | Request Foremost from A to B. | Arrival U+5ticks; proof through the only direct edge, no implicit maximum duration or mandatory deadline. |

#### GX-SELF-MISSING -- A self-target must exist

Contracts: V119, V069. Owner: Graph foundations/Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| Z does not exist in the scope. | Request a journey from Z to Z. | Reference error instead of a free zero-edge success. |

#### GX-SELF-CONTEXT -- A self-target must preserve context

Contracts: V119, V088. Owner: Graph foundations/Journey rules. Combination: J. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| A exists only in G2, access is bound to G. | Request a journey from A to A in G. | Reference/context error, no success solely due to the scalar identifier. |

#### GX-CORE-NO-TIME -- A timeless graph stays lean

Contracts: V047, V072, V077. Owner: Graph foundations/Coordination. Combination: S. Oracle: O-M/O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| Definition without temporal roles; input rule is not registered; AB exists. | Query structural reachability from A to B. | True; no time normalization, no window/profile qualification or journey states. |

#### GX-RECURRENCE-BOUNDS -- Bounded periodic source

Contracts: V049, V102. Owner: Temporal foundations. Combination: T. Oracle: O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| Periodic rule produces[0,10) and[20,30), explicitly only these two occurrences. | Query AsOf40. | Edge inactive; no continuation beyond the declared bound. |

#### GX-RECURRENCE-TEXT -- No implicit RFC5545

Contracts: V049. Owner: Input adaptation/Mapping. Combination: T. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Mapping declares a typed rule, no text codec. | Bind an unmarked RFC5545 string as a native rule. | Do not report it as compatible; an explicit separate adapter would be its own qualified contract. |

#### GX-ASOF-EXACT -- Fine-grained point-in-time query

Contracts: V106, V060. Owner: Temporal foundations/Provider. Combination: T; MariaDB. Oracle: O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| Stored window[U+10ticks,U+20ticks); query U+19ticks. | Execute AsOf with qualified exact parameter mapping. | Active; a second parameterized variant at U+20ticks is inactive. No unproven global flooring of all query instants. |

#### GX-UTC-NOW -- Accept ordinary UTC queries

Contracts: V106, V074, V118. Owner: Temporal foundations. Combination: T; existing host converter. Oracle: O-I.

| Arrange | Act | Assert |
| --- | --- | --- |
| Controlled UTC clock returns U+19ticks; host converter ToUniversalTime/SpecifyKind exists; standard precision. | Execute a temporal request with this DateTime.UtcNow value. | Input accepted; UTC interpreted once, effective stored values floored where declared; no user-side tick cleanup. |

#### GX-OUTPUT-FILTER -- An output filter does not change a path

Contracts: V048, V111. Owner: Graph foundations/Provider. Combination: S. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB,BC; B does not satisfy the output projection, C does. | Limit server-composed output to matching targets. | C reachable, B remains allowed as an intermediate node; no whole-graph materialization for client filtering. |

#### GX-EXISTS-SELF -- Existential self-pairs

Contracts: V071, V033. Owner: Graph foundations/Provider. Combination: S. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| Source A and target set{A},no edges; reflexive pair semantics explicitly requested. | Evaluate Exists over the requested pair relation. | True; for the other-reachable-nodes view without self-inclusion, the corresponding control variant is false. |

#### GX-WORK-DIRECTION -- Count transitions by direction

Contracts: V031, V055, V082. Owner: Operation coordination. Combination: Q/S; undirected AB. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Search state A and later B; AB is checked in both allowed directions; prefetch loaded AB once. | Execute the logged search through both concrete attempts. | Exactly2 transition attempts A->B and B->A; loading alone0. Checking the same edge from another state is a separate attempt. |

#### GX-WORK-RETRY -- A repeated check counts again

Contracts: V031. Owner: Operation coordination. Combination: Q/J. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Two concrete temporal states of the same node B each check the same BD edge at their own departure. | Execute both attempts in the same call. | Work2; no deduction for the same physical edge ID or an already buffered projection. |

#### GX-RETAIN-ALIAS -- Do not count an alias twice

Contracts: V031, V059, V073. Owner: Operation coordination. Combination: Q. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| One independent search-state record, a view referring to it, and an alias without its own stored fields; ledger otherwise empty. | Provide the view. | One retained record, not3; reserved capacity is diagnostic and not another live state. |

#### GX-RETAIN-COPY -- Count actual copies

Contracts: V031, V059, V073. Owner: Operation coordination. Combination: Q. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| One search-state record and an independently materialized projection of the same values; Limit1. | Reserve the copied projection. | Stop before the second record; equal values do not make two retained records an alias. |

#### GX-RETAIN-ALL -- Count all required kinds

Contracts: V031, V055, V059, V082. Owner: Operation coordination. Combination: Q. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Search state1, predecessor helper1, frontier snapshot1, edge projection1, private native work row1; no aliases. | Record the jointly retained phase. | 5 records in the qualified ledger, including DB helper data and an obsolete but still retained snapshot; wide payload bytes diagnosed separately. |

#### GX-BUDGET-SHARED -- Phases share limits

Contracts: V031, V053, V081, V120. Owner: Operation coordination. Combination: Q/Wlong signed. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Reverse prepass consumes2 attempts, total limit3; forward search needs another2. | Start a signed pair query. | The fourth total attempt is not allowed; no new budget3 per phase, prefetch, or reconstruction. |

#### GX-BUDGET-RELEASE -- Reservation and release

Contracts: V031. Owner: Operation coordination. Combination: Q. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Limit2; two records retained, one releasable and no longer needed as a predecessor. | Release and then replace at a defined state boundary. | Maximum2; references to the released payload removed, reuse without old identities. A required predecessor would not be releasable. |

#### GX-BUDGET-TIME-ONLY -- Time independent of the work measure

Contracts: V006, V031. Owner: Operation coordination. Combination: Q. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Logical clock at execution start0; Limit5; only one long host phase reports completion at6, no work limit. | Continue at the qualified checkpoint. | Time budget exceeded despite a low transition count; no substitution with an SQL timeout and no hard return deadline claimed. |

#### GX-DEFAULT-MERGE -- Repeated host configuration

Contracts: V120. Owner: API and binding/Host. Combination: Q/API proposal. Oracle: O-M/O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Callback1 Defaults(work5,states7), Callback2 Defaults(work8,states=null), Limits separate; then parameterless entry. | Resolve effective host options. | Work8,states7; omitted values remain, parameterless entry resets nothing, Defaults do not override Limits. Numbers are fixtures only. |

#### GX-CAP-EFFECTIVE -- Clamp to the host upper limit

Contracts: V120. Owner: Operation coordination. Combination: Q/API proposal. Oracle: O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Host default work5, Limit10; call work11; proposal caps the effective value within the same dimension. | Resolve effective options. | Work10; an unbounded call-side value cannot lift10; no new model variant per query. |

#### GX-MODEL-ISOLATE -- Metadata ownership without the first instance

Contracts: V083, V104, V117. Owner: Mapping and model qualification. Combination: API/H; D-001 proposal. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| One qualified EF model, two DbContexts with different connections, instances G/G2, and query options. | Bind the definition in both contexts. | Shared immutable qualified model roles; no additional graph-owned roots or frozen parameters for the first connection,instance,transaction,options. Legitimate EF-owned model/context filter expressions remain permissible and are correctly bound late. |

#### GX-MODEL-VARIANT -- Separate actual models

Contracts: V117, V126. Owner: Mapping and model qualification. Combination: H; D-001 proposal. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Same CLR definition type in two EF models with different qualified table/converter metadata. | Bind access for the second model. | Its own roles/SQL targets; the cache must not use the definition CLR type alone as a global mapping identity. |

#### GX-PRIVATE-CONFLICT -- Conflicting private/host roles

Contracts: V012, V117. Owner: Mapping and model qualification. Combination: H/API proposal. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Edge maps a host version and also declares the same version component privately. | Validate the fully configured model. | Graph model error, although C# compiles; no duplicate version ownership. |

#### GX-PRIVATE-INCOMPLETE -- Incomplete private proof

Contracts: V012, V117. Owner: Mapping and model qualification. Combination: H/API proposal. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Private configuration without a selected component or without a complete table, each a separate parameterized case. | Validate the graph model. | Model error before DDL; no automatic table name or mandatory property as a repair. |

#### GX-PRIVATE-INIT -- Initialize missing proof addresses

Contracts: V012, V098. Owner: Maintenance/Host. Combination: M/H/API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Protected existing data with two missing logical role addresses; schema and all writers qualified; third address already initialized. | Explicitly initialize private proofs. | Receipt2 for logical addresses, not components/physical rows; existing incarnation unchanged; no host commit. |

#### GX-PRIVATE-INIT-UNSAFE -- Do not reinvent a damaged proof

Contracts: V012, V098. Owner: Maintenance/Host. Combination: M/H/API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| A previously assigned incarnation is damaged; no safe historical distinction can be proven. | Request initialization. | Recognizable rejection/missing prerequisite; no new apparently valid generation and no silent ReadVersion with a write effect. |

#### GX-PRIVATE-FIXED -- Fixed instance without a host entity

Contracts: V012, V104. Owner: Mapping/Maintenance. Combination: H/API proposal. Oracle: O-M/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Fixed graph instance ID g without a host instance table; missing private instance incarnation explicitly mapped. | Qualify the model and initialize the proof. | Instance proof at the full g address; no new mandatory instance entity and no global revision for all instances. |

#### GX-BATCH-ROW -- Exact row target and lookahead

Contracts: V068, V090. Owner: Input adaptation/Provider. Combination: M; D-003 proposal. Oracle: O-H/O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Single-read source3 entries AB,BC,CD; internal target2; valid staging route. | Capture and execute the set request. | Third entry transferred into staging as bounded lookahead without rereading; full request3 edges; no early direct completion after2. |

#### GX-BATCH-PAYLOAD -- Payload rather than row count alone

Contracts: V068, V090. Owner: Input adaptation/Provider. Combination: M; D-003 proposal. Oracle: O-H/O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Internal target B; contributions B/4 and3B/4 fit, third positive contribution does not; row target still has capacity. | Prepare input in batches. | Flush/route change before the third contribution without loss/duplication; B bounds internal preparation, no new public search-budget dimension. |

#### GX-BATCH-PARAM -- Independent parameter limit

Contracts: V068, V090. Owner: Provider-specific execution. Combination: M; D-003 proposal. Oracle: O-M/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Command fixture native parameter limit P=5, fixed parameters f=1, per row k=2; three otherwise small rows. | Split the request into qualified commands. | At most2rows per command (2*2+1=5); third row starts a new batch; no overrun despite available payload/row capacity. |

#### GX-BATCH-LARGE -- Large valid single item

Contracts: V068, V090. Owner: Input adaptation/Provider. Combination: M; D-003 proposal. Oracle: O-H/O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| One valid edge with mapped payload B+1, internal target B, and a single-item route proven natively representable. | Execute the request. | Edge created through a qualified single-item route; the internal target is no semantic reason for rejection, footprint disclosed. |

#### GX-BATCH-NATIVE-FAIL -- Item not natively representable

Contracts: V068, V090. Owner: Provider-specific execution. Combination: M; D-003 proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Second input requires a parameter value beyond all native routes qualified for this host; first AB already privately staged. | Execute the entire request. | Concrete provider/data prerequisite instead of a claimed internal batch limit; no authoritative partial creation of AB. |

#### GX-BATCH-SEMANTIC -- Duplicates across a batch boundary

Contracts: V039, V068, V090. Owner: Graph foundations/Input adaptation. Combination: M; D-003 proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Simple edge AB first without data, then AB explicitly Label=x after a flush; initially empty. | Execute the entire request. | One AB with x; presence merge across batch boundaries, no loss of the later creation value. |

#### GX-BATCH-CONFLICT -- Explicit data conflicts across batches

Contracts: V039, V068, V090. Owner: Graph foundations/Coordination. Combination: M; D-003 proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Input AB Label=x and AB Label=y after a flush; initially empty. | Execute the entire request. | Uniform creation-value conflict and complete rollback, no first-batch-wins rule. |

#### GX-BATCH-CREATE -- Equal Create contributions remain independent

Contracts: V009, V068, V122. Owner: Graph foundations/Provider. Combination: M; D-003 proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Two identical new AB creations with ordinals7,8 across batches; generation returns40 and45. | Create new multiedges and request the mapping. | Two original edges, ordinal7->40 and8->45 solely by correlation; no semantic deduplication or 40+index arithmetic. |

#### GX-INPUT-DISPOSE -- Failure only at source disposal

Contracts: V068, V090, V103. Owner: Coordination/Host. Combination: M; async source. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Source returns AB,BC successfully and throws only in DisposeAsync; only private staging prepared. | Execute the request including source disposal. | No success/no host edge; original disposal error and cleanup facts preserved; source not reread. |

#### GX-INPUT-CANCEL -- Cancellation between batches

Contracts: V068, V103, V116. Owner: Coordination/Host. Combination: M/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB privately staged; token canceled in a controlled manner before the next batch. | Complete the entire request through the error boundary. | Cancellation preserved identically; no partial creation; required cleanup uses an appropriate cleanup scope despite the canceled forward token. |

#### GX-INPUT-BORROW -- Borrowed reused buffer

Contracts: V068. Owner: Input adaptation. Combination: M; D-003 proposal. Oracle: O-H/O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Source returns the same modified buffer instance for AB and BC; qualified lease/copy stabilizes required parts. | Consume the set request once sequentially. | AB and BC instead of twiceBC; borrowed Span/Memory views are not treated as owned. |

#### GX-ASYNC-OWNER -- Return to the pool after the last owner

Contracts: V068, V109. Owner: Operation coordination. Combination: M/H; D-003 proposal. Oracle: O-H/O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Asynchronous host command retains an encoding buffer across an await boundary; controlled barrier before command completion. | Start the command and release only after the barrier. | No return/reuse of the buffer before completion of the provider and required correlation; no retained old payload after the scope ends. |

#### GX-READER-SOURCE -- Reader boundary on the host connection

Contracts: V003, V032, V068. Owner: Provider/Host. Combination: M/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| EF source reader is open on the same connection; another staging command would be impermissible; server-side projection is qualified. | Execute this projection route. | Native server-side preparation without a command parallel to the source reader; no hidden second connection/transaction. |

#### GX-STREAM-EARLY -- Early consumer completion

Contracts: V003, V109, V127. Owner: Operation coordination. Combination: S/H; streaming terminal. Oracle: O-H/O-B.

| Arrange | Act | Assert |
| --- | --- | --- |
| Result reader has returned B, consumer ends enumeration early; native work set is live. | Dispose the enumerator correctly. | Reader, work data, and operation-specific buffers released according to the ownership protocol; host connection/transaction neither committed along with them nor independently terminated. |

#### GX-STREAM-DOUBLE -- No parallel enumeration on the same scope

Contracts: V003, V127. Owner: Operation coordination/Host. Combination: H/S. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| One result reader occupies the same host connection incompatibly; second call is to start concurrently. | Start the second call with the same binding. | Concrete reader/execution prerequisite; no general ThreadSafety guarantee for DbContext and no hidden connection. |

#### GX-TEMP-CLEANUP -- Native temporary storage without an implicit commit

Contracts: V003, V103. Owner: Provider/Host. Combination: M/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Host transaction writes marker H before the graph; temporary storage requires creation and cleanup; provider qualifies precisely these command forms. | Execute the graph operation and roll back the outer host transaction. | H and graph effect gone; no cleanup TRUNCATE/DDL with a hidden commit; complete command sequence qualified. |

#### GX-INSTALLED-SCOPE -- Separate installed work rows

Contracts: V003. Owner: Provider/Coordination. Combination: S/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Explicitly configured work table; two operations with the same local keys, different operation scopes. | Execute both under controlled conditions and finish the first. | No mixing; cleanup removes only its own rows, the second remains usable; no permanent user results. |

#### GX-SNAPSHOT-SINGLE -- Suitable single command

Contracts: V127. Owner: Provider/Host. Combination: H/S. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| A single statement can answer the entire logical query coherently in qualified native host isolation. | Execute the query. | One suitable statement without a blanket additional graph transaction; no commit. |

#### GX-CALLBACK-FAIL -- Failed result handoff

Contracts: V093, V103, V109. Owner: Coordination/Host. Combination: M/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Graph edge created in the protected scope; requested host callback throws; callback has set a controlled external marker. | Complete the entire mutation through the outer error boundary. | Graph/host DB unit rolled back according to the savepoint contract; external marker not claimed to be automatically rolled back; receipt is not proof of commit. |

#### GX-ERR-NATIVE -- Original provider error

Contracts: V116, V103. Owner: Output and error mapping. Combination: H/M; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| A tagged native exception object with its stack is thrown from a host command. | Execute the mutation through the outer error boundary. | Same exception object/type/stack preserved; known rollback facts separately inspectable and immutable, no mandatory wrapper. |

#### GX-ERR-CLEANUP -- Error plus cleanup error

Contracts: V103, V116. Owner: Output and error mapping. Combination: H/M; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Native initial exception E; necessary rollback or reader cleanup throws C, host usability not proven. | Complete the error boundary. | E remains the original; C additionally preserved, disposition Unknown/HostRollbackRequired according to evidence, never success or HostUsable without proof. |

#### GX-ERR-NOWRITES -- No partial effect does not prove host health

Contracts: V103, V116. Owner: Coordination/Host. Combination: H; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Host transaction already faulty before the graph, graph has not written anything yet. | Inspect the graph error state. | No NoRollbackNeededHostUsable solely because of zero graph writes; honest qualified state. |

#### GX-ERR-NOGLOBAL -- Error data per outer boundary

Contracts: V116. Owner: Output and error mapping. Combination: H; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Two separate operations throw E1 and E2; different host scopes; no global last-error variable. | Inspect error E1 after both have completed. | Only immutable facts associated with E1; no E2 status, no AsyncLocal requirement, and old metadata is no current guarantee of resumability. |

#### GX-ONLINE-SUCCESS -- Online phases and capture

Contracts: V045, V062, V098. Owner: Maintenance/Host/Provider. Combination: H/M; explicitly online, qualified. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Active correct guard AB; host runner for PrepareCapture,Build,Activate,Cleanup with qualified isolation; BC will commit after capture. | Complete online rebuild with controlled phase commits. | Active replacement contains AB,BA,BC,CB; capture/catch-up and atomic activation complete, old protection until switchover, cleanup only after safe activation. |

#### GX-ONLINE-NOCOMMIT -- Callback return is not a commit

Contracts: V062, V098. Owner: Maintenance/Host. Combination: H; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Runner executes PrepareCapture but returns without the required host commit. | Attempt to continue the online flow into the next dependent phase. | Missing proof of effectiveness recognizable; build/activation are not considered safely prepared solely because the callback returned. |

#### GX-ONLINE-BIND -- Wrong phase context

Contracts: V062, V088. Owner: API and binding/Maintenance. Combination: H; API proposal. Oracle: O-H/O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Phase is bound to definition/store/G; runner supplies another store or G2 with the same CLR IDs. | Execute the phase. | Binding/prerequisite error before any effect; no private connection to bypass it. |

#### GX-ONLINE-SWALLOW -- Swallowed Execute error

Contracts: V062, V116. Owner: Maintenance/Coordination. Combination: H; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Phase Execute fails; host callback catches the error and returns normally. | Let online coordination complete. | No successful phase step/no unsecured activation; original error and known recovery situation preserved. |

#### GX-ONLINE-CLEANUP-FAIL -- Activation persists after a cleanup error

Contracts: V062, V103, V116. Owner: Maintenance/Output. Combination: H; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Activation of the replacement provably committed, cleanup fails afterward; earlier phase commits persist. | Complete the online operation through the error boundary. | ReplacementActive plus RecoveryRequired possible; RollbackDisposition refers only to the affected phase, no claimed rollback of all preceding phases. |

#### GX-ONLINE-UNKNOWN -- Unknown activation is not Boolean

Contracts: V062, V116. Owner: Maintenance/Output. Combination: H; API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Connection loss during activation commit, effectiveness unverifiable. | Form the recovery/error status. | Activation state Unknown; no false, no invented FailedPhase before it can be determined, no automatic continuation. |

#### GX-ONLINE-PROCESSLOSS -- Loss after the capture commit

Contracts: V062. Owner: Maintenance/Host. Combination: H/M. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Capture phase committed, process lost before build; qualified persisted maintenance state exists. | Execute the documented internal recovery route under host control. | Write protection/capture preserved without gaps or safely aborted; the phase object does not become a public persistent resume job. |

#### GX-ONLINE-CANCEL -- Recovery despite forward cancellation

Contracts: V062, V103, V116. Owner: Maintenance/Host. Combination: H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Forward token canceled after PrepareCapture; necessary abort/cleanup phase has an appropriate token. | Complete cancellation in a coordinated manner. | Cancellation preserved; required recovery must not fail because of the already canceled forward token; state remains honest. |

#### GX-MAINT-REPORT -- Bounded maintenance report

Contracts: V098, V031. Owner: Maintenance/Output. Combination: H/API proposal. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Configured derivation has3 individually known defects; report limit2, inspection only. | Execute Validate with a bounded report. | Two valid findings with honestly indicated report truncation; not 'valid' solely because of the limit, no automatic repair. |

#### GX-MAINT-CYCLE -- An allowed cycle is not a defect

Contracts: V034, V098. Owner: Maintenance. Combination: S/H. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Directed graph type allows cycles, AB,BC,CA, guards correct. | Execute Validate. | No cycle error and no attempt to introduce tree semantics or a DAG requirement. |

#### GX-CAP-RACE -- Prior capability information is no guarantee of success

Contracts: V061. Owner: Capabilities/Coordination. Combination: H. Oracle: O-M/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Capability information is positive; afterward, the host connection or necessary scope loses its validity. | Start the operation. | Current execution prerequisite/technical error remains recognizable; prior information does not replace an execution check. |

#### GX-PROVIDER-SQLSERVER -- A secondary provider does not limit others

Contracts: V061, V082. Owner: Provider/Mapping. Combination: S/H; SQL Server secondary. Oracle: O-M/O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| MariaDB combination qualified, SQL Server unqualified for the same option. | Query capabilities separately for both bindings. | MariaDB remains supported, SQL Server reports its specific gap; no shared lowest common denominator. |

#### GX-PROVIDER-ONEPACKAGE -- Shared MySQL/MariaDB integration

Contracts: V061, V117. Owner: Provider/Mapping. Combination: H; MySql package. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Doka provider binds MariaDB and MySQL through the same graph provider package; server-dialect-specific qualification exists. | Qualify both server bindings separately. | One package/semantics contract, separately proven native capabilities; no second MariaDB graph package and no equating all SQL details. |

#### GX-MODEL-CANON -- Compilable invalid canonical binding

Contracts: V083, V086, V117, V126. Owner: Mapping and model qualification. Combination: H/API proposal. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Access binds canonical node key ResourceKey, node role supplies compilable long without a qualified canonical conversion. | Validate the fully configured graph model. | Model error before execution; C# compilability does not prove canonical role compatibility. |

#### GX-JOURNEY-HOP-DOM -- Earlier intermediate arrival does not dominate fewer hops

Contracts: V024, V028, V059. Owner: Journey rules/Qualified domain algorithms. Combination: J; Foremost,waiting allowed. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB d3; AX d1,XB d1; BD available[10,11),d1;start exactly0,Deadline20;no waiting budgets. | Request Foremost from A to D with secondary hop minimum. | A-B-D with arrival11,hops2; earlier B state at2 with2predecessor edges must not dominate B at3 with1predecessor edge solely due to arrival. |

#### GX-NONFIFO-NOWAIT -- Later intermediate state under non-FIFO without waiting

Contracts: V028, V092, V115. Owner: Journey rules/Qualified domain algorithms. Combination: J; non-FIFO,NoWait. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB d0; AC d10,CB d0; BD available[0,30),d20 on[0,10),d1 on[10,30);start exactly0,NoWait,Deadline30. | Request Foremost from A to D. | A-C-B-D with arrival11 instead of A-B-D with20; later B must not be discarded despite earlier reachable B0. |

#### GX-SELF-INACTIVE -- Existing self-node is temporally impermissible

Contracts: V102, V119. Owner: Journey rules/Graph foundations. Combination: J; configured node availability. Oracle: O-J.

| Arrange | Act | Assert |
| --- | --- | --- |
| A exists in G,nodeavailability[10,20),t0=0;no edges;local condition explicitly mapped. | Request a journey from A to A. | Regular no-permissible-path result; no reference error and no unconditional already-at-target success; no edge-window/duration reads. |

#### GX-ERR-HOST-ABORTED -- Host already fully aborted

Contracts: V103, V116. Owner: Operation coordination/Output. Combination: M/H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Host transaction with H and AB is fully aborted by a qualified native error; abort status verified. | Complete the graph error boundary. | HostAlreadyRolledBack; H and AB not committed, no safe further host use claimed. |

#### GX-ERR-NO-ROLLBACK -- No effects and a healthy host

Contracts: V103, V116. Owner: Operation coordination/Output. Combination: H. Oracle: O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Host scope provably usable; required graph option unqualified, no reader/write command started. | Reject the query at the outer execution boundary. | NoRollbackNeededHostUsable only from both facts: no effects requiring rollback and a valid host; no SaveChanges/Commit. |

#### GX-STUDY-BIND -- Complete study binding before the run

Contracts: V100. Owner: Qualified domain algorithms/Host. Combination: Study D-004 V18; no production approval. Oracle: O-M.

| Arrange | Act | Assert |
| --- | --- | --- |
| Separate parameterized cases original/on-demand,targeted exact materialization,SV with SI,SVA with SI,SVC with SES; each has a named complete experiment sheet with concrete valid research/maintenance parameters,selection rule,seed,exact residual search,writer/validity/fallback contract; no implicit values. | Prepare the study run for the respective variant bound in advance. | Before domain measurement/acceptance, all binding fields present and unchanged in the run evidence; missing binding prevents study startup. No public research parameter and no waiting for a slow reference as an entry prerequisite. |

#### GX-STUDY-PAIRS -- Full pair relation after each study stage

Contracts: V100, V082. Owner: Qualified domain algorithms/Provider. Combination: Study; each V18 binding and S0-S7 separately. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| A study candidate bound in advance on exactly one stage S0-S7 defined below; its authoritative mutation sequence and required maintenance successfully completed in the coherent host scope. | Query the full reflexive pair relation of the existing participants. | Exactly the relation specified in the study table,no approximation. Each stage is its own test; algorithm feasibility and MariaDB/Doka/EF integration have separate run evidence. |

#### GX-STUDY-FORWARD -- Full forward set after a study mutation

Contracts: V100, V016. Owner: Qualified domain algorithms/Provider. Combination: Study; each V18 binding and S0-S7 separately. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| As GX-STUDY-PAIRS,a separate fresh stage; start A exists. | Return all other nodes forward-reachable from A. | Exactly the A set specified in the study table; no single Boolean pair question as a substitute. |

#### GX-STUDY-REVERSE -- Full reverse set after a study mutation

Contracts: V100, V016. Owner: Qualified domain algorithms/Provider. Combination: Study; each V18 binding and S0-S7 separately. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| As GX-STUDY-PAIRS,a separate fresh stage; target D exists. | Return all other nodes reverse-reachable from D. | Exactly the D reverse set specified in the study table; internal support direction does not change the domain direction. |

#### GX-STUDY-INVALIDATE -- Authorized external process and exact fallback

Contracts: V100, V044, V048. Owner: Host/Provider/Qualified domain algorithms. Combination: Study; existing invalidation proof. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| AB,BC,B.Enabled=true; traversal requires Enabled. A second integrated process removes BC and sets B.Enabled=false; atomically captured maintenance/invalidation marks old helper data as unusable. | Query CanReach(A,C) in the current coherent host view. | False from the currently maintained candidate or a qualified exact original-edge fallback; never stale True. No promise of retrospective detection of unintegrated raw SQL writes. |

#### GX-STUDY-RECOVERY -- Restart with an invalid helper state

Contracts: V100, V062. Owner: Maintenance/Host/Provider. Combination: Study; multiprocess/restart case. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Original AB,BC changed to AB only; valid invalidation/capture state persisted; process loss before helper construction completes. | After restart, query Reachable(A) under a qualified host binding. | Exactly{B}; safe recovery first or exact fallback, no use of an unconfirmed old{B,C} derivation. Capture/write protection and cleanup according to the proven route. |

#### GX-STUDY-FILTER-PAGE -- Study output remains server-composed

Contracts: V100, V048, V052, V081, V097. Owner: Qualified domain algorithms/Provider. Combination: Study; S0. Oracle: O-S/O-P.

| Arrange | Act | Assert |
| --- | --- | --- |
| S0; Reachable(A)={B,C}; result filter C only; unique ordering; page size1 and exact count requested. | Query the filtered page plus count through the qualified study route. | Page{C},Count1; search space B remains usable, no loss of projection/page/count semantics. |

#### GX-STUDY-GROUPDELTA -- Study maintenance for groups and net changes

Contracts: V100, V101, V108. Owner: Graph foundations/Coordination/Provider. Combination: Study; S7. Oracle: O-S/O-H.

| Arrange | Act | Assert |
| --- | --- | --- |
| Previously AB,BC; explicit group removes BC,sets AC; exact net pairs for{A,B,C} requested; respective study candidate integrated. | Execute the group atomically. | Originals{AB,AC}; added empty,removed only(B,C); A-C was already reachable before. No unrequested study materialization for the normal product default. |

#### GX-STUDY-SCIM -- Targeted group materialization without type loss

Contracts: V100, V071, V088, V111. Owner: Graph foundations/Qualified domain algorithms/Provider. Combination: Study; SCIM membership projection. Oracle: O-S.

| Arrange | Act | Assert |
| --- | --- | --- |
| Full scope(Tenant1,Source1,Membership); UserU1,UserU2,GroupG1,GroupG2; U1->G1,G1->G2; U2 isolated; targeted group closure only for the qualified group projection. | Return host users with reachable target GroupG2 using server composition. | Exactly{UserU1}; user/group kind and tenant/source/purpose preserved; group closure replaces neither the user population nor the entire graph semantics. |

#### 7a. Fixed stages of the dynamic reachability study

All stages are separate fresh fixtures, not repeated
Arrange/Act/Assert sections of one test. The variant binding comes
from GX-STUDY-BIND; concrete research/maintenance parameters are recorded
in full before the run, not adjusted in response to the results.
The mutation preparation specified below belongs to the setup
of the respective state. Maintenance/invalidation is performed through
the qualified write route. The query is the only Act
of the three separate templates GX-STUDY-PAIRS/FORWARD/REVERSE.

Ref(P) means exactly the self-pairs of all existing participants P;
N={A,B,C,D,I}. The notation AB in relations means the pair(A,B).
The relations are manually derived expectations and are additionally
checked against the original edges with O-S.

| Stage | Authoritative preparation and resulting edges | Full reflexive pair relation | Other nodes forward from A | Other nodes reverse to D |
| --- | --- | --- | --- | --- |
| S0 | Cycle AB,BC,CA; D/I isolated | {A,B,C}x{A,B,C} plus(D,D),(I,I) | {B,C} | {} |
| S1 | Add the actual edge CD to S0; originals AB,BC,CA,CD | S0 relation plus AD,BD,CD | {B,C,D} | {A,B,C} |
| S2 | Remove the actual edge CA from S1; originals AB,BC,CD | Ref(N) plus AB,AC,AD,BC,BD,CD | {B,C,D} | {A,B,C} |
| S3 | Diamond AB,AC,BD,CD; remove BD, originals AB,AC,CD | Ref(N) plus AB,AC,AD,CD | {B,C,D} | {A,C} |
| S4 | Strongly connected components AB,BA and CD,DC with DA; add BC,originals AB,BA,BC,CD,DC,DA | {A,B,C,D}x{A,B,C,D} plus(I,I) | {B,C,D} | {A,B,C} |
| S5 | Remove BC from S4; strongly connected component splits,originals AB,BA,CD,DC,DA | {A,B}x{A,B} plus {C,D}x{C,D} plus {C,D}x{A,B} plus(I,I) | {B} | {C} |
| S6 | Explicitly detach-remove B from S1; participants A,C,D,I; originals CA,CD | Ref({A,C,D,I}) plus CA,CD | {} | {C} |
| S7 | Initially AB,BC; atomic group removes BC and adds AC; originals AB,AC | Ref(N) plus AB,AC | {B,C} | {} |

For each stage, the three query templates are checked separately
for each study family actually prepared. An incomplete
study-parameter/SI/SES proof does not pass GX-STUDY-BIND and remains
visible in the study report as an outstanding proof. This does not
remove the families. The algorithmic feasibility run and
MariaDB/Doka/EF integration remain separate obligations.
Invalidation, exact fallback, external writers, restart, filter/page/count,
and group/delta maintenance are additionally covered in concrete terms
by the other GX-STUDY cases. Every alternative binding retains both
directions; a chosen supporting structure is not a restricted
domain contract.

#### 8. Keep compiler evidence and model validation separate

The design to date includes 40 documented positive
API usage forms and 56 negative compiler controls:17query,
24mutation, and15mapping controls. The existing probe logs
document successful positive full compilations and the
expected compiler rejections. This is narrow historical
signature evidence, not confirmation newly executed here or
valid indefinitely. Changes to source state or references
require the corresponding checks to be rerun.

The probes were built with declared local references without NuGet restore.
No database was opened, no SQL translation
or graph runtime functionality was qualified, and no performance was measured.
36offline EF model checks concern only the configured host model.
Executed signature shells or host model inspection do not make any
graph operation effective.

The two deliberately compilable invalid model controls remain
separate model boundaries: canonical key type versus role source
(GX-MODEL-CANON) and conflicting private/host proof roles
(GX-PRIVATE-CONFLICT). The compiler must not
misrepresent these examples as model proof. Future model validation
must reject them for the expected semantic reason.

The following matrix preserves each negative control as its own
O-COMP case. Each Arrange is a separate minimal
call/declaration fragment with precisely the specified type error;
Act is its compilation against the qualified signatures.
Assert is the specified expected diagnostic, not a failed
graph operation. Language/compiler changes may specifically
requalify diagnostics without silently removing the type contract.

| Case | Family and named control | Arrange | Act | Assert |
| --- | --- | --- | --- | --- |
| GC-Q01 | query-api: WrongGraphKey | Pass a foreign CLR key to the bound graph instance. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-Q02 | query-api: WrongNodeKey | Pass a foreign CLR key as a typed node reference. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-Q03 | query-api: WrongEdgeKey | Pass/assign an edge identifier in a different CLR key domain. | Compile exactly this fragment separately. | CS0029; no runtime/DB claim. |
| GC-Q04 | query-api: WrongCostResult | Assign a Decimal path result as a long path result. | Compile exactly this fragment separately. | CS0029; no runtime/DB claim. |
| GC-Q05 | query-api: UnsignedUnboundedCase | Access the NoFiniteMinimum branch on a result profile without signed unboundedness. | Compile exactly this fragment separately. | CS0426; no runtime/DB claim. |
| GC-Q06 | query-api: ImplicitEnumerable | Use graph sets as ordinary IEnumerable without an explicit terminal. | Compile exactly this fragment separately. | CS0411; no runtime/DB claim. |
| GC-Q07 | query-api: RawQueryableEscape | Return graph sets as an unbound IQueryable. | Compile exactly this fragment separately. | CS0266; no runtime/DB claim. |
| GC-Q08 | query-api: MissingDeparture | Use a journey family without the required departure binding. | Compile exactly this fragment separately. | CS1061; no runtime/DB claim. |
| GC-Q09 | query-api: UnsupportedCostType | Construct an unapproved numeric cost profile. | Compile exactly this fragment separately. | CS0122; no runtime/DB claim. |
| GC-Q10 | query-api: MissingEntityProjection | Access the host entity API without an explicit entity projection. | Compile exactly this fragment separately. | CS1061; no runtime/DB claim. |
| GC-Q11 | query-api: UnorderedThenBy | Invoke secondary ordering without prior primary ordering. | Compile exactly this fragment separately. | CS0411; no runtime/DB claim. |
| GC-Q12 | query-api: ReadOnlyValidation | Write to immutable validation information. | Compile exactly this fragment separately. | CS0200; no runtime/DB claim. |
| GC-Q13 | query-api: WrongIssueReference | Pass a finding reference with the wrong node/edge key domain. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-Q14 | query-api: ExecuteRebuildPlan | Invoke a non-mutating plan as an executable rebuild command. | Compile exactly this fragment separately. | CS1501; no runtime/DB claim. |
| GC-Q15 | query-api: RebuildUsingPlan | Pass a preview object as an authoritative execution prerequisite to the wrong signature. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-Q16 | query-api: WrongPhaseGraph | Bind a host phase to a graph access with incompatible generic types. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-Q17 | query-api: CountNeedsAccuracy | Assign exact count information to the wrong result type without its accuracy contract. | Compile exactly this fragment separately. | CS0029; no runtime/DB claim. |
| GC-M01 | mutation-api: WrongGraphKey | Pass a foreign CLR key to the bound graph instance. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M02 | mutation-api: WrongNodeKey | Pass a foreign CLR key as a typed node reference. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M03 | mutation-api: WrongEdgeKey | Pass/assign an edge identifier in a different CLR key domain. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M04 | mutation-api: WrongVersionRole | Pass an edge version where a node version is required. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M05 | mutation-api: WrongVersionKey | Pass a version proof from a different canonical key domain. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M06 | mutation-api: UnnamedMultiedge | Use an anonymous simple Add signature on the multigraph writer. | Compile exactly this fragment separately. | CS1929; no runtime/DB claim. |
| GC-M07 | mutation-api: WrongDataType | Pass creation values from a different typed data contract. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M08 | mutation-api: NonnullableData | Provide null for a non-nullable typed creation value. | Compile exactly this fragment separately. | CS8625; no runtime/DB claim. |
| GC-M09 | mutation-api: WrongCostType | Pass a cost value of the wrong typed profile. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M10 | mutation-api: VoidGroupCallback | Pass a non-awaitable void callback for an atomic group. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M11 | mutation-api: ReferenceIsNotVersion | Use a mere edge reference as a version precondition. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M12 | mutation-api: WrongCorrelation | Assign generated input correlation to the wrong key domain. | Compile exactly this fragment separately. | CS0266; no runtime/DB claim. |
| GC-M13 | mutation-api: WrongDeltaKey | Use a delta source with the wrong typed node key. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M14 | mutation-api: EffectQueryableEscape | Assign a scope-bound effect source as an unbound IQueryable. | Compile exactly this fragment separately. | CS0029; no runtime/DB claim. |
| GC-M15 | mutation-api: WrongGeneratedKey | Assign a generated typed edge reference to the wrong key type. | Compile exactly this fragment separately. | CS0029; no runtime/DB claim. |
| GC-M16 | mutation-api: RejectionIsNotAddOutcome | Access a semantic rejection as a regular Added/AlreadyPresent enum value. | Compile exactly this fragment separately. | CS0117; no runtime/DB claim. |
| GC-M17 | mutation-api: VoidHostCallback | Pass a non-awaitable void host callback. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M18 | mutation-api: WrongPatchValue | Pass a value of the wrong type for a mapped patch property. | Compile exactly this fragment separately. | CS0411; no runtime/DB claim. |
| GC-M19 | mutation-api: ReasonFromCommonFailure | Access mutation Reason on a general error without a rejection role. | Compile exactly this fragment separately. | CS1061; no runtime/DB claim. |
| GC-M20 | mutation-api: ReadOnlyRollbackDisposition | Write to immutable rollback information afterward. | Compile exactly this fragment separately. | CS0200; no runtime/DB claim. |
| GC-M21 | mutation-api: InitializationIsNotVersion | Pass an initialization receipt as a read version reference. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-M22 | mutation-api: OnlineRunnerMustBeAwaitable | Declare a host phase runner without the required awaitable return path. | Compile exactly this fragment separately. | CS1643; no runtime/DB claim. |
| GC-M23 | mutation-api: OnlineActivationIsNotBoolean | Assign a multivalued activation state as bool. | Compile exactly this fragment separately. | CS0029; no runtime/DB claim. |
| GC-M24 | mutation-api: ReadOnlyOnlineRecovery | Write to immutable online recovery requirements afterward. | Compile exactly this fragment separately. | CS0200; no runtime/DB claim. |
| GC-D01 | mapping-api: NotGraphAccess | Use an ordinary object type as the GraphAccess access type. | Compile exactly this fragment separately. | CS0311; no runtime/DB claim. |
| GC-D02 | mapping-api: WrongKeyComposition | Declare a composition function with the wrong canonical return key. | Compile exactly this fragment separately. | CS0029, CS1662; no runtime/DB claim. |
| GC-D03 | mapping-api: WrongComponentShape | Connect an identity shape to an incompatible component shape. | Compile exactly this fragment separately. | CS0411; no runtime/DB claim. |
| GC-D04 | mapping-api: WrongComponentType | Bind an individual component with an incompatible CLR type. | Compile exactly this fragment separately. | CS0411; no runtime/DB claim. |
| GC-D05 | mapping-api: WrongOptionalPayload | Bind an optional data role with an incompatible typed payload. | Compile exactly this fragment separately. | CS0411; no runtime/DB claim. |
| GC-D06 | mapping-api: WrongDataProperty | Pass a property expression from a different data role as a mapped property. | Compile exactly this fragment separately. | CS0411; no runtime/DB claim. |
| GC-D07 | mapping-api: WrongScalarPayload | Declare a scalar data source with an incompatible return type. | Compile exactly this fragment separately. | CS0029, CS1662; no runtime/DB claim. |
| GC-D08 | mapping-api: WrongCostRead | Declare a cost read expression with an incompatible numeric return type. | Compile exactly this fragment separately. | CS0266, CS1662; no runtime/DB claim. |
| GC-D09 | mapping-api: WrongDurationRead | Declare a duration read expression with an incompatible return type. | Compile exactly this fragment separately. | CS0029, CS1662; no runtime/DB claim. |
| GC-D10 | mapping-api: WrongTimeConverter | Pass a time conversion with the wrong input/output type. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-D11 | mapping-api: WrongRecurrenceRead | Declare a recurrence source with an incompatible structured return type. | Compile exactly this fragment separately. | CS0029, CS1662; no runtime/DB claim. |
| GC-D12 | mapping-api: WrongHostOptions | Pass a different options type as the shared GraphQueryOptions. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |
| GC-D13 | mapping-api: WrongHostBudgetValue | Set a value of the wrong type for a budget dimension. | Compile exactly this fragment separately. | CS0029; no runtime/DB claim. |
| GC-D14 | mapping-api: WrongPrivateProofBuilder | Access private proof configuration on an incompatible role builder. | Compile exactly this fragment separately. | CS1061; no runtime/DB claim. |
| GC-D15 | mapping-api: WrongFixedProofConfiguration | Pass an incompatible builder/callback for fixed private instance proofs. | Compile exactly this fragment separately. | CS1503; no runtime/DB claim. |

### Re-evaluation Triggers

- An existing domain contract is explicitly changed or another operation/option is accepted: update the contract basis, owner, counterexample, and affected consumers together.
- A new production provider/route combination, key shape, collation, converter, or generation form requires different native proof.
- A candidate introduces new retained states, shared buffers, prefetch, work relations, or a new host/reader boundary.
- A failure case shows that the oracle shares the same decisive algorithm error or its domain boundary does not support the claimed proof.
- New temporal/profile forms or unbounded journey questions can no longer be accepted using the specified finite fixture or closed proof.
- Compiler/EF/driver/server changes shift the previously qualified type, model, transaction, or SQL boundaries.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: Included all 127 accepted contract rows as an independent acceptance basis; proposed a technical refinement, with no claim of new acceptance or executed functional confirmation.

- 2026-10-29: Included the record in the standalone repository corpus; sources and contract/case identifiers preserved. Inclusion grants no new acceptance or implementation confirmation.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the [decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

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

### Implementation References

- The complete product implementation and the associated GA/GX runtime acceptance checks have not yet been confirmed. Individual existing core components do not replace that confirmation; the [coverage overview](../evidence/coverage.md) tracks the case-specific status.
- [Mapping metadata and lifetimes](D-001-mapping-metadata-ownership-and-lifetimes.md): metadata/binding contract.
- [Shared search resource accounting](D-002-shared-search-resource-accounting.md): concrete counting rules and checkpoints.
- [Bounded input and command batches](D-003-bounded-input-and-command-batches.md): capture, payload limits, and correlation.
- [Candidate maintainability](D-004-maintainability-review-of-candidates.md): shared review basis for the complete production routes.
- Compiler and offline model evidence remain narrow design evidence; private working artifacts are not required references for this standalone ADR.

### Sources

- No external sources; repository evidence only.
