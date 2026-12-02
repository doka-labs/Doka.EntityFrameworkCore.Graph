---
id: D-032
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Complete-operation qualification for native recursive, explicit-workset and direct structural queries"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-032 -- Qualify the complete structural request before selecting its native route

## Context and Problem Statement

A provider's ability to run recursive SQL does not establish support for
every graph query. Filters, joined membership, native key identity, direction,
budgets, witness requirements and the host read view all affect whether a
particular route can return an exact answer. Reporting independent capability
flags would hide unsupported combinations and could route a filtered query
through SQL that never represents its population predicate.

This decision selects among a narrow native CTE, productive explicit DB
worksets and the direct shared-core reference. It consumes the source/view
contract in [D-030](D-030-native-structural-reads-and-host-view-ownership.md)
and workset contract in
[D-031](D-031-typed-worksets-and-session-lifetimes.md). Direct, recursive and
productive workset routes execute the specific native profiles confirmed
below. Broader parity and performance conclusions require separate evidence.

## Decision Drivers

- Qualify every requested semantic dimension through one consumed authority.
- Prefer native recursion only when it implements the complete request.
- Preserve ordinary filtered EF sources through the explicit route.
- Share exact/exploratory, budget and witness semantics with the core.
- Keep support inspection free of IO and unknown runtime facts visible.
- Distinguish missing references, proved no route and incomplete execution.
- Never relabel native faults or silently retry another route after effects.

## Considered Options

- One complete-request qualifier with native CTE, workset and direct routes
- Always execute handwritten recursive SQL for structural reachability
- Execute every request through the direct core reference only

## Decision Outcome

Chosen option: "One complete-request qualifier with native CTE, workset and direct routes", because
it can use native set execution while preserving complete source, view,
resource and result contracts when a narrower route cannot represent them.

Select only among implemented routes that qualify the whole operation.
Native CTE is preferred when eligible; explicit DB worksets are productive
for combinations needing controlled candidate/state processing or source
semantics outside that CTE. The direct core remains the reference and path
consumer. Qualification cannot advertise an unimplemented route or convert a
native execution fault into an unsupported result or a silent fallback.

`InspectSupport` and actual execution consume the same qualifier. Inspection
validates actual binding/model/provider, operation, direction, explicit view,
predicates, key shape and effective budgets without opening a connection,
reading rows, starting a clock or creating a workspace. `Supported`,
`Conditional`, `Unsupported` and `Undetermined` retain machine-readable
requirements. Execution rechecks the then-current native/session prerequisites;
an earlier positive inspection is not a permanent permission or proof.

### Consequences

- Good, because a filter or budget unsupported by the CTE stays part of the
  request and can select a qualified explicit route.
- Good, because support inspection and execution cannot drift into separate
  provider capability catalogs.
- Good, because existing core results remain the semantic authority for
  exact negatives, incomplete exploration and path witnesses.
- Bad, because every eligible route needs actual native equivalence and
  failure-path evidence for its advertised combination.
- Bad, because engine recursion support alone cannot qualify arbitrary work
  or retained-state bounds inside the recursive term.

### Confirmation

On 2026-10-29 the native suite passed 227/227 on MariaDB 12.3.3 and
908/908 across 10.11.19, 11.4.13, 11.8.9 and 12.3.3, with no failures or
skips. All six Release projects built with zero warnings/errors. Only three
native test files changed; production/EF source stayed unchanged. Earlier
EF 151-case and core 56,589-case runs are retained baselines, not rerun here.
Four selected small route profiles per engine compare actual
recursive-directed, recursive-undirected, temporary-admission and composite
installed execution with independent literal expectations and the direct
reference, in forward and reverse directions. Commands distinguish real CTE,
temporary CREATE/DROP and transactional installed owner INSERT/DELETE from
the reference route. A separate 259-node/262-edge wide/deep literal graph
also runs through recursive, temporary and installed selections, checking
forward/reverse truth, bounded helpers and a 66-edge witness against
independent originals. This establishes those actual route profiles.

A recursion-limit control verifies native warning 1931, then disables stored
warning capacity. Both exact and exploratory terminals reject the resulting
incomplete recursive output with `QualificationUndetermined`; the immediate
`@@warning_count` check is observed without relying on `SHOW WARNINGS`.
Physically dangling/wrong-scope originals reject with endpoint-integrity
failure in selected and direct execution despite intact FK metadata.
Additional header/converter controls decode native status independently of
host boolean conventions.

Direct paths exercise literal directed/undirected/mixed witnesses and typed
parallel originals, self/reflexive/disconnected outcomes, and two full source
pages including exact-budget EOF. Admission, required references, fresh
captured values between completed calls, selected identity/global-filter
profiles, no-IO inspection, transition/state caps and exploratory unknown
also have native controls. Six temporal structural-isolation cases per engine
execute explicit Structural terminals without reading or activating mapped
time/calendar/exception roles. The positive two-database observer control
remains distinct from concurrent operation qualification.

Required confirmation runs the actual native test project using
`DOKA_GRAPH_TEST_TARGET=all-mariadb dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release`.
For every additional route/profile compare actual output with independent expected
graphs, then the direct reference. Cover cycles, disconnected and isolated
nodes, reflexivity, missing graph/start/target, directed/reverse/undirected
and mixed orientation, simple versus multiedge identity, duplicates and
filtered intermediate nodes. Require observed route-specific commands and
productive workset rows rather than a route label over the same reference.

Eight native exclusion cases now observe productive temporary execution for
source filters, global filters, inheritance, shared tables, joined endpoints,
work caps, state caps and self rules. Inspection is Conditional, reports the
workspace prerequisite and issues no IO. An opaque admission expression
separately remains Conditional with `NativeQueryTranslationRequired`, no
user callback and a closed connection. Unused temporal roles under explicit
Structural retain the confirmed structural-isolation behavior.

Actual joined-principal negatives, five independently scoped/filtered
`HasEntity` cases, three pooled rentals, overlap/database-change controls and
READ ONLY behavior now complement the route profiles. Controlled-clock
IO/held-batch pauses, completed/unknown boolean and path exploration,
rejected/duplicate charges and early-positive cleanup/failure controls
exercise the shared result/resource boundary. Thirteen physical continuation
cases exercise exact native order, position ownership and tight caps,
including the unqualified-codec OFFSET fallback.

All 227 cases in the recorded native profile were exercised. Additional
mappings, native representations, engine configurations and failure sequences
still require their own controls and must never turn incomplete work into an
exact false or NoRoute. Whole-footprint comparisons are in the measurement
reports, and other-provider and contract qualification in the provider tests.

Two added controls pause and resume the same running temporary/installed
search after actual Visited insertion, while a separate writer commits
A-to-B replacement by B-to-C. The original search returns false under the
held host view. Seven public exploration cases preserve cancellation/native
failure after closed admission or successful helper claim, with no partial
success or host-unit completion. Five tight continuation cases cover direct
caps 8/9, frontier 17/18 and one-record replacement denial with its previous
native bound preserved. These exact controls close their recorded gaps;
other interleavings/failure sequences still need their own qualification.

The database-change control uses the driver's ChangeDatabase API and its
reported database. Arbitrary raw USE statements or disabled schema tracking
are not qualified by that control.

## Pros and Cons of the Options

### One complete-request qualifier with native CTE, workset and direct routes

- Good, because each route has explicit eligibility and every requested
  semantic dimension remains represented in the selected execution.
- Good, because the direct core supplies an independent comparison route
  while DB worksets provide a real set/state consumer.
- Bad, because qualification, diagnostics and equivalence tests must track
  every supported combination rather than a short engine feature list.

### Always execute handwritten recursive SQL for structural reachability

- Good, because one server statement can compute a finite native fixpoint
  without client round trips for every frontier.
- Bad, because a raw SQL source cannot inherit arbitrary EF population and
  global filters or joined membership automatically.
- Bad, because recursion limits and returned-row limits do not implement
  the core's candidate-work, retained-state or witness contracts.

### Execute every request through the direct core reference only

- Good, because shared traversal already owns endpoint ordering, exact versus
  exploratory completion and predecessor/result semantics.
- Bad, because it omits the required productive DB-workset and native-recursion
  consumers even for combinations where they are qualified.
- Bad, because retaining only the reference prevents measuring the intended
  native alternatives on equivalent graph workloads.

## More Information

The first CTE profile is flat structural mapped sources with complete native
scope, node identity and endpoint tuples, known engine support and proven
identity/integrity facts. It excludes consumed SourceFilters, ordinary EF
global filters, discriminator/inheritance/table-splitting or joined
membership semantics that its SQL does not represent. It also excludes any
requested work/state bound without a proven enforcing mechanism. Inspect
only dependencies actually consumed by the request. Merely having temporal
metadata does not disqualify an explicitly structural operation.

The CTE deduplicates complete node identity, with a source anchor when
required. `UNION` distinct computes the finite structural fixpoint; changing
depth or path text must not enter the deduplication identity. Anchor from the
declared node population so an existing isolated node can reach itself.
The same statement returns one fixed Header row with `GraphExists`,
`SourceExists`, `TargetExists`, `EndpointIntegrityValid` and `Reachable`,
including when traversal produces no rows. Shape it through the predeclared query-only model root,
not an unmapped runtime DTO. Preserve mapped parameters and interception.
Engine limits, warnings or partial results require explicit handling;
`max_recursive_iterations` is not a logical graph search budget.

The explicit coordinator owns the common frontier/visited fixpoint and
exact/exploratory completion through D-031's three-role protocol. Qualify
temporary and installed storage separately. Neither store changes graph
population, admission, original edge orientation or logical identity.
Outward/reverse reads require their complete scoped endpoint and unique
physical-locator access tuples. Undirected nonself originals emit two
traversal orientations; self edges emit one. Opposite directed originals
remain distinct. No per-edge node inspection or full host-graph copy is
substituted for bounded candidate processing.

All routes resolve required graph/start/target before returning an ordinary
negative result, including both endpoints when one is inadmissible. A proved
positive reachability answer can finish once its proof is complete. Exact
false and NoRoute require completed negative proof; exhausted budgets or
interrupted search remain failures or explicit exploratory undecided states.
Exploration is an explicit terminal choice, never a cleanup-error success.

`ReachabilityBetween(...).ExecuteAsync(cancellationToken)` and `CanReachAsync` share one exact
executor. `ExploreAsync` uses the explicit exploratory result. `PathsBetween`
offers admissible `FindAsync`, minimum-edge `ShortestAsync` and their explicit
exploratory variants, reusing core `GraphPathResult` and
`GraphPathExploration`. Boolean-only routes retain no predecessor state.
Path routes own stable core witness/predecessor records under the same
budget and host view. A reachability CTE does not imply a shortest-path,
weighted, temporal or projection-query implementation.

Support inspection distinguishes immutable metadata rejection from unknown
physical or host facts. Runtime engine/table/view and identity obligations
remain conditional until actually established. Graph-owned prerequisite or
invariant errors use classified Graph query failures. Native SQL/driver
faults and cancellation remain their original failures. No blanket execution
strategy ban is introduced, and Graph adds no independent retry, commit or
last-step recovery after the complete answer's view is lost.

### Re-evaluation Triggers

- A native CTE can represent an excluded source/request dimension completely.
- An engine/version changes recursion-limit, warning or snapshot behavior.
- Native evidence contradicts a route's identity, budget or completion proof.
- A witness operation requires a different qualified native execution plan.
- Inspection and execution disagree on the same complete request's requirements.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recorded complete-request routing and the narrow CTE/explicit
  workset contracts; pair/path, CTE and workset execution evidence remains
  pending.
- 2026-10-29: Confirmed the literal directed direct-route pair/path profile
  on four MariaDB versions; CTE/workset execution, route equivalence and
  broader mapping/view/budget/failure qualification remain pending.
- 2026-10-29: Confirmed selected CTE/temporary/installed literal matrices,
  warning/integrity controls, additional native path/identity/view/budget
  profiles and temporal structural isolation. Broad/deep parity and the
  named concurrency/elapsed/join/projection/pooling combinations remain open.
- 2026-10-29: Confirmed the wide/deep three-route graph, eight productive
  exclusion profiles, opaque Conditional inspection and the added resource,
  join/projection/pooling/read-only/continuation controls in the 213-case
  per-engine run. Retained proposed status pending human architecture review
  and no performance or whole-contract completion claim.
- 2026-10-29: Confirmed 14 additional native cases per engine for same-running
  view interference, public exploration cancellation/native failure and tight
  position caps, bringing the profile to 227/908. Retained prior EF/core
  evidence separately and preserved proposed status.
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

- [Common executor boundary](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQueryExecutor.cs),
  [complete structural request](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphStructuralRequest.cs)
  and [support result](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphSupport.cs).
- [Reachability query](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphReachabilityQuery.cs)
  and [path query](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphPathQuery.cs).
- [Existing direct native executor](../../src/Doka.EntityFrameworkCore.Graph.MySql/Reachability/MySqlGraphQueryExecutor.cs)
  and [native source prerequisites](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphOperationQualification.cs).
- [Recursive query](../../src/Doka.EntityFrameworkCore.Graph.MySql/Reachability/MySqlGraphRecursiveQuery.cs),
  [recursive qualification](../../src/Doka.EntityFrameworkCore.Graph.MySql/Reachability/MySqlGraphRecursiveQualification.cs)
  and [relational workset coordinator](../../src/Doka.EntityFrameworkCore.Graph/Reachability/GraphRelationalReachability.cs)
  are consumed by the tested selected-route profiles.
- [Core structural traversal](../../src/Doka.Graph/Traversal/GraphTraversal.cs)
  is the semantic reference exercised through the native source by
  [direct literal cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphDirectReadTests.cs)
  and [admission/reference controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.cs).
- [Selected backend matrix/warning/integrity cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphReachabilityBackendTests.cs),
  [path orientation/source-continuation cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphPathExecutionTests.cs)
  and [temporal structural-isolation cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalStructuralIsolationTests.cs)
  establish their exact native profiles.
- [Joined/projection/pooling cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeQualificationGapTests.cs),
  [budget/exploration/cleanup cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeBudgetTests.cs),
  [native continuation](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeContinuationTests.cs)
  and [read-scope controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphReadScopeTests.cs)
  supply the added combination evidence without qualifying untested profiles.
- [D-021](D-021-structural-traversal-and-read-ownership.md) describes the core
  structural semantics; D-030 and D-031 above describe native dependencies.

### Sources

- [MariaDB recursive common table expressions](https://mariadb.com/docs/server/reference/sql-statements/data-manipulation/selecting-data/common-table-expressions/recursive-common-table-expressions-overview) (primary source; retrieved 2026-10-29)
- [MariaDB recursion and server variables](https://mariadb.com/docs/server/server-management/variables-and-modes/server-system-variables#max_recursive_iterations) (primary source; retrieved 2026-10-29)
- [Microsoft mapped SQL roots and composition](https://learn.microsoft.com/en-us/ef/core/querying/sql-queries) (primary source; retrieved 2026-10-29)
