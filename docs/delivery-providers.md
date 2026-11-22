# Provider, optional-path and comparison delivery

Dependency inventory updated: 2026-11-21. This is part of the
[binding matrix](delivery-matrix.md). The operation matrices and execution counts
below retain their recorded qualification scopes. They do not automatically
qualify the new dependency or image revisions. An input target is not a tested
support claim; current source and completed acceptance remain distinct.

## Setup and operational requirements

The [provider quickstart](provider-quickstart.md) is the user-facing transaction
and permission contract. In particular, the MySQL/MariaDB write level is
`RepeatableRead`; PostgreSQL, SQLite and secondary SQL Server writes require
`Serializable`. Multi-step read levels differ and are listed separately. The
Host owns transaction retries and completion. An absent usable instance/scope
anchor can cause graph-wide range or exclusive source-table protection; the
quickstart explains the existing instance-anchor mapping and remaining native
lock costs. Temporary DDL is a normal route requirement, not a hidden migration.

The [review repair register](review-remediation.md#review-04-follow-up) tracks the
current benchmark, package, cache and source-style repairs. Execution numbers
below retain their own recorded source scopes; the
[independent Review 04 baseline](coverage.md#independent-review-04-baseline-2026-11-04)
is attributed separately. Neither earlier result qualifies changed binaries.

## Package and target inventory

The selected source baseline is .NET 10, SDK 10.0.404, EF 10.0.15,
Doka MySql 10.7.0 and MySqlConnector 3.0.0. Npgsql/EF qualification uses
10.0.4, and the optional SafeMigrations adapters use 10.7.3. The shipping
MySql adapter declares provider compatibility `[10.7.0,10.8.0-0)` and direct
driver compatibility `[3.0.0,4.0.0-0)` in
[central packages](../Directory.Packages.props). These package requirements
exclude the former driver defect; actual native execution remains necessary.
The optional coexistence project uses published NestedSet MySql 10.4.0, whose
provider range admits Doka 10.7.0. All 24 coexistence cases passed on the six
native profiles after the complete solution restore/build; see the
[dated qualification](coverage.md#nestedset-1040-coexistence-completion-november-22-2026).
No range override or diagnostic suppression is used. These are repository
dependency contracts, not a claim that every historical result exercised these versions.
Dated 10.6.2 results below and in coverage retain their original source and package scope. The [10.6.4 integration](coverage.md#doka-1064-integration-2026-11-05)
has its own focused execution evidence; it is not a repeated complete matrix.

| Adapter responsibility | Retained input targets | Actual project/execution | Qualification boundary |
| --- | --- | --- | --- |
| EF-free semantics | .NET 10; no EF/provider dependency. | `Doka.Graph` exists. Public values and internal engines have extensive Core tests. | The recorded API-contract Core run passed 99,683 cases; native/public consumers require their separate evidence. Core success alone is not native support. |
| Common EF core | EF Core 10; actual Host mappings/converters/models. | Shared structural, cost/time/journey, mutation, Host-save, online maintenance and diagnostics routes; the recorded API-contract common suite passed 1,402 cases. | Native/public acceptance retains its recorded source scope; common rules keep one owner and explicit provider prerequisites. |
| Shared Doka MySql | MariaDB 10.11, 11.4, 11.8, 12.3; primary reference and local/Rider default 12.3. | One `Doka.EntityFrameworkCore.Graph.MySql` project; native structural queries, single/bulk/group/lifecycle writes, scoped effects, write-paused and online maintenance exist. Current per-target native, public consumer and critical-boundary results cover all four retained lines. | The current ledger distinguishes whole-run inputs and fresh affected checks. The fixed Doka byte-array path requires success; Connector 3.0.0 requires prepared and unprepared direct-ADO GUID exact-byte success. Older rejection controls remain historical evidence. |
| Same shared Doka MySql | MySQL 8.4, 9.7. | Same actual project, independently exercised on both native engines. No separate MariaDB package is intended. | Retain external transport controls and the qualified native lock boundary in D-048. Connector patch experiments are not Graph support evidence. |
| Postgres | PostgreSQL 15, 16, 17, 18. | Native adapter consumes shared query/mutation/maintenance owners; the recorded step-6 scope passed 153 native-target cases per engine; the historical step-7 unfiltered scope passed 280 target cases per engine. | Qualification covers tested operation/mapping/options combinations; it is not unconditional support for arbitrary Host models or unqualified native combinations. |
| Sqlite | Actual native/platform build at least 3.46.1. | Native adapter consumes shared owners; the recorded step-6 scope passed 150 cases per file/memory profile on actual SQLite 3.53.3; the historical step-7 unfiltered scope passed 277 target cases per file/memory profile. | The minimum version check and actual tested source build remain distinct; no APPLY-dependent output route is required. |
| SqlServer | SQL Server 2019, 2022, 2025; input combinations below. | Native adapter consumes the shared routes; offline DDL builds, native x64 qualification remains open under bounded secondary priority. | Qualify the useful shared routes and small isolated adaptations under [D-015](decisions/D-015-secondary-sql-server-investment.md). No automatic full parity or primary-provider restriction. |

The [earlier complete repair scopes](coverage.md#complete-review-remediation-2026-11-04)
separate functional and explicit lanes: native six-engine functional execution
recorded 20,193 passed, [twelve known transport failures](testing.md#known-external-transport-failures) and 702 explicit cases not
selected. Portable functional execution passed 1,558 with 344 explicit cases not
selected. Separate explicit runs passed 117 native and 167 portable cases on the
named primary profiles. Public consumers passed 630 and NestedSet coexistence 24.
The ledger records remaining explicit-profile repetitions and exact invocation
choices. These executions qualify the shared-maintenance/protection source repair;
aggregate counts do not prove every possible Host/provider/options combination.
Earlier unfiltered step-6/step-7 counts retain their historical scope.

The retained MariaDB test pins are 10.11.19, 11.4.13, 11.8.9 and 12.3.3
in the [image catalog](../docker/database-images.Dockerfile). Their separate
results cannot be inferred from a default-target run. No additional
framework line, dependency, test framework or workflow is introduced here.

### SQL Server input combinations

Keep engine version, actual database compatibility level and effective EF
SQL target distinct. These are ten retained consumer inputs for evaluation,
not unconditional parity promises for every operation. No Graph default is
derived from another consumer's EF configuration.

| ID | Engine | Database level | EF SQL target |
| --- | --- | --- | --- |
| SS-01 | 2019 | 150 | 150 |
| SS-02 | 2022 | 150 | 150 |
| SS-03 | 2022 | 160 | 150 |
| SS-04 | 2022 | 160 | 160 |
| SS-05 | 2025 | 150 | 150 |
| SS-06 | 2025 | 160 | 150 |
| SS-07 | 2025 | 160 | 160 |
| SS-08 | 2025 | 170 | 150 |
| SS-09 | 2025 | 170 | 160 |
| SS-10 | 2025 | 170 | 170 |

If an input needs a separate SQL-Server-only search/state/maintenance
subsystem, apply D-015's explicit bounded decision rather than silently
cutting a shared feature or building an unlimited special implementation.
Supported combinations retain full correctness, atomicity and budget rules.

## Operation-by-provider matrix

Every PM row is retained for MariaDB, MySQL, Postgres and Sqlite. SQL Server
uses the same family definitions within its expressly qualified D-015
scope. This is a precise family/input cross-product to qualify, not a
requirement to execute every redundant syntactic permutation. Interacting
options must retain their independent acceptance cases and real routes.

`Native-qualified` below refers to the actual declared models, options and
operations in the completed current suites. It does not promise every possible
Host schema or unlimited native optimizer/locking behavior. The
[current ledger](coverage.md#step-7-current-qualification) separates the complete
MariaDB 12.3 assembly, affected native scopes on the other five MySQL/MariaDB
inputs, current complete PostgreSQL/SQLite assembly and public/coexistence runs.
All six product projects exist; SQL Server remains offline-only.

Schema lifecycle support follows the precise [migration boundaries](migrations.md):
ordinary SQLite supports the noncyclic mapping lifecycle, while optional cyclic
adjacency retirement has separate ordinary-EF rejection and positive
SafeMigrations controls. The retained 10.7.1 MySQL CHECK-display comparison
failure remains a historical failing positive integration. The selected 10.7.3
adapters must be re-executed before the ledger can claim that the new baseline
repairs that boundary. Current executed scopes are recorded separately from the
historical matrix counts below.

| ID | Required operation family / delivery owner | MariaDB current boundary | MySQL | Postgres / Sqlite / SqlServer |
| --- | --- | --- | --- | --- |
| PM-01 | Roles, identity, index/constraint/migration integration; F02-F05. | Native-qualified mapping/identity/index/migration owners and applicable metadata; full native key and Host index ownership remain authoritative. | Native-qualified on both inputs in their affected scope; native key/index limits remain explicit. | Current native PostgreSQL/SQLite schema/migration/identity cases pass; SQL Server offline only. |
| PM-02 | Direct neighbors and original edges; F05-F08. | Public native neighbors, populations and original/oriented edges pass complete native/public acceptance. | Public native consumers pass both input profiles. | Current native PostgreSQL/SQLite contracts pass; SQL Server offline only. |
| PM-03 | Transitive sets, multiple anchors and existence; F06-F08. | Native pair/reached-set/multi-anchor/origin-preserving relations and temporary/installed routes pass current native/public scopes. | The same public set families pass both input profiles under their qualified native routes. | Current PostgreSQL/SQLite set/existence consumers and qualified V16 cases pass; SQL Server offline only. |
| PM-04 | Relational output, sorting, pages, exact counts and positions; F08-F09. | Deferred SQL filtering/projection/joins/existence, native order, offset/seek/count/position consumers pass; direct/shared V17 bases retain qualified fallbacks. | Current public composition/page/count cases pass on both inputs; native order/locking boundaries remain explicit. | Current PostgreSQL/SQLite relational output and both seek directions pass; SQL Server offline only. |
| PM-05 | Structural witness and minimum-edge pair paths; F06/F10. | Public exact/exploratory witness/shortest operations and structural candidate comparisons pass; Boolean backend confounds remain disclosed. | Public path consumers and affected native candidate scopes pass both inputs. | Current native PostgreSQL/SQLite path consumers pass; SQL Server offline only. |
| PM-06 | Nonnegative long/decimal costs; F11. | Public nonnegative long/decimal paths and setters consume shared exact Core solvers and pass current native/public scopes. | Current public cost consumers pass both inputs. | Current PostgreSQL/SQLite cost contracts/candidates pass; SQL Server offline only. |
| PM-07 | Signed exact costs and relevant negative cycles; F11. | Signed exact costs, relevance/cycle outcomes and cost-hop ties pass current native/public scopes; exact references remain retained. | Current public signed-cost consumers pass both inputs. | Current PostgreSQL/SQLite signed-cost and qualified worklist/relevance cases pass; SQL Server offline only. |
| PM-08 | UTC validity, windows, AsOf and temporal mutations; F12/F17. | Explicit Structural/AsOf, windows and atomic availability changes pass native/public scopes; no implicit Now or ignored time mapping. | Current public time/window consumers pass both inputs. | Current PostgreSQL/SQLite temporal readers/writers and converter contracts pass; SQL Server offline only. |
| PM-09 | UTC/calendar sources and exceptions; F13. | Native bounded recurrence/exception projections reuse Core engines; public DST/month/count/bounds consumers pass. | Current public recurrence consumers pass both inputs. | Current PostgreSQL/SQLite calendar consumers pass; the 107 named Core/calendar cases are not claimed as 107 native cases per engine. SQL Server offline only. |
| PM-10 | Journeys, durations and local conditions; F14-F15. | Public exact/exploratory journeys, duration/profile setters and controlled Host validation pass current native/public scopes. | Current public journey/profile consumers and affected native scopes pass both inputs. | Current PostgreSQL/SQLite native conservative/reduced journeys and profile contracts pass; SQL Server offline only. |
| PM-11 | Single/bulk mutations, creation data and generated references; F16-F18. | Plain/typed named/generated/data mutations and bounded sync/async/query bulk sources pass; V12/V13 retain exact native correlation and qualified fallbacks. | Current public and affected native mutation/correlation cases pass both inputs. | Current PostgreSQL/SQLite mutation/staging/readback contracts pass; SQL Server offline only and full-domain decimal correlation remains explicitly unavailable there. |
| PM-12 | Groups, version/incarnation, Host callbacks and exact net deltas; F19/F22/F25. | Atomic groups, version/private proof, scoped net effects and coordinated Host saves pass; Host commit remains explicit. | Current public group/version/Host consumers and exact snapshot-case reconciliation pass both inputs. | Current PostgreSQL/SQLite group/effect/Host-save cases and all 18 prepared-suspension regressions pass; SQL Server offline only. |
| PM-13 | Node/instance lifecycle, validation, preview and rebuild; F20-F24. | Public lifecycle, validation/preview/write-paused rebuild and committed online phases/recovery pass; preview Unknown/null is retained. | All public maintenance cases pass both inputs; affected native scope uses the exact completed reconciliation in the ledger. | Current native PostgreSQL/SQLite lifecycle, online commit/failure/cleanup and recovery controls pass; SQL Server offline only. |
| PM-14 | Inputs, Host binding, budgets, errors, ownership, capability and diagnostics; F01/F10/F25-F29. | Shared budgets, qualification, failures, native ownership and public diagnostics execute; 36 common telemetry controls pass. | Current public/capability/error/budget consumers pass both inputs. | Current PostgreSQL/SQLite controls pass; capability gates reflect productive execution. SQL Server offline only. |

Every qualified PM cell preserves: full mapping identity and
actual converter/comparison; required isolation and already-executed own
Host changes; explicit structural/AsOf/cost/journey selection; exact versus
exploratory result; native/DB-workset route; projection/page/count shape;
input kind; original/derived/proof write participation; effective budgets;
cleanup/rollback and pooled/borrowed session ownership. Record unavailable
or conditional combinations through the same rules used by execution.

Current source and actual results are reconciled in the
[current ledger](coverage.md#step-7-current-qualification). MySQL's covering-key
cursor profile can retain a foreign parent record until Host completion; its
independent native control and exact scope are recorded in
[D-048](decisions/D-048-current-native-upper-bounds-for-physical-pages.md).
This is not a promise of conflict-free execution or a narrower native lock range.
SQL Server's unavailable native x64 evidence is not counted among primary-provider
passes. The two external transport controls are not skipped or hidden.

## Productive optional paths

These paths require implementation and qualification, not merely a study.
An unconfigured path adds no compulsory normal-operation state.

| ID | Required path | Current boundary | Completion criterion |
| --- | --- | --- | --- |
| OP-01 | Explicit compact node mapping for broad keys. | Store/lookup/schema and productive adjacency cursor/workset reads exist; actual broad-key lifecycle and layout comparison controls pass in current native/provider scopes; measured byte/peak limitations remain explicit. | Exact full-identity lookup/lifecycle, no write-on-read, native narrow-key reuse and total-cost comparison V03. |
| OP-02 | Qualifiable explicit DB worksets alongside native recursion. | Temporary and installed pair/set result relations and composed public query routes exist. | Full required set/pair/composition/options/budget coverage and deterministic session/transaction cleanup. |
| OP-03 | Explicit installed worktables. | Installed schema and execution owners exist for the current pair/set result routes. | Operation ownership, isolation, indexes, no cross-call leakage, failure/cancel cleanup and no unrequested installation. |
| OP-04 | Missing-role private version/incarnation proofs. | Explicit mapping, model index and selected Host-save protocol exist. | Correct initialization for existing data and atomic participation/invalidation by every relevant writer; no compulsory global revision or token per edge. |
| OP-05 | Explicit online rebuild. | Public Host phase runner, capture/build/activation/commit proof, retirement/cleanup/abort and durable recovery are implemented; current native/provider and all-six-profile public maintenance controls pass within the exact scope in the ledger. | Host phases, capture/catch-up, continuous guard, atomic activation, durable recovery, cleanup and no write-pause fallback. |
| OP-06 | Complete exact/exploratory public families. | Public reachability, path, set/page, cost and journey terminals have execution routes with explicit exploration results. Current native/provider/public acceptance qualifies the declared exact/exploratory profiles, with explicit fallback/prerequisite boundaries. | Sets/pages/costs/journeys expose only valid bounded results with explicit proof status; no fabricated exact answer. |
| OP-07 | Bounded sync/async inputs and qualified DB-projection bulk source. | Public plain/typed-data bulk inputs, finite sync/async capture and qualified DB-projection staging execute through native mutation owners, including generated-reference correlation. Current provider/public input/correlation cases pass; native representation qualification and fallback remain explicit. | Entire source trio, plain and typed-data, once-per-attempt capture and whole-unit failure atomicity. |
| OP-08 | Existing Host proof versus explicit private supplementation and selected Host save. | Productive selected saves include adjacency-only and combined proof/adjacency transitions; current complete provider/public and coexistence runs exercise initialization/lifecycle and the protected before-image suspension regression. | Complete proof scope/writer/lifecycle integration, including the retained-generation adjacency transition and generated Host outputs. |

The source inventory above is traceable within this repository:

- PostgreSQL binds the shared [query executor](../src/Doka.EntityFrameworkCore.Graph.Postgres/Queries/PostgresGraphQueryExecutor.cs)
  and [mutation executor](../src/Doka.EntityFrameworkCore.Graph.Postgres/Mutations/PostgresGraphMutationExecutor.cs).
- Public [set selection](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Sets.cs),
  [composition and counts](../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphQuery.cs) and
  [paging](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQuery.Paging.cs) have execution consumers.
- Public [bulk inputs](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphBulkMutationExtensions.cs)
  feed native [MySql staging](../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphEdgeWriter.Bulk.cs)
  and the [shared relational owner](../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphRelationalMutationExecutor.Bulk.cs).
- Exact [initial/final delta capture](../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphRelationalMutationDelta.cs)
  and [native journey dispatch](../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/GraphRelationalQueryExecutor.Journeys.cs)
  consume the corresponding public contracts.

These anchors establish source presence. They neither close a qualification
row nor substitute for the retained reference/candidate comparisons below.

## Comparisons and feasibility study

Comparison IDs V01-V18 have a separate namespace from contract IDs
V001-V127. A candidate must be implemented and compared as agreed; a
reference/candidate label is not a preselected measured winner. Core-only
or bounded results do not qualify the entire native product.

| ID | Retained reference and candidate | Current productive implementation | Evidence and qualification boundary |
| --- | --- | --- | --- |
| V01 | Authoritative native Host-edge access versus preferred maintained directed adjacency. | Productive direct/adjacency reads, atomic local/Host saves and retained rebuild execute. | [Adjacency workloads](performance/adjacency-layouts.md); preserve measured write/read/lock costs and broader-provider limits, not a universal winner. |
| V02 | Canonical complete native undirected signature versus complete directed pair guard. | Protected canonical full-native signature and shared directed pair guard have actual simple-undirected writer workloads. | [Native identity comparison](performance/identity-layouts.md#canonical-undirected-originals-and-directed-pair-guards); table-local canonical uniqueness is not cross-source/provider qualification. |
| V03 | Native node keys versus explicit compact mapping for broad keys. | Wide native node-key and real compact-node representations execute reads, Graph/Host writes, lifecycle and rebuild. | [Wide identity workloads](performance/identity-layouts.md#broad-node-and-original-keys-without-narrow-host-locators); include actual maps, native equality and all storage/maintenance costs. |
| V04 | Existing native original-edge locator versus compact broad-edge locator. | Native broad original keys and real compact-original maps execute with the same original-preserving witnesses. | [Identity layouts](performance/identity-layouts.md); no mandatory ID allocation for direct narrow Host locators, and unmeasured bytes remain unmeasured. |
| V05 | Separate Visited/Current/Next versus canonical state plus discovery round. | Separate Visited/Current/Next reference and request-local canonical sequence-round worksets are productive on temporary/installed routes. | [Structural comparison](performance/structural-search-candidates.md); include retained installed schema/indexes and native direct-ADO observation, not EF-only counts as total IO. |
| V06 | One-sided reference versus qualified bidirectional static pair search. | One-sided reference, whole-layer structural bidirectional BFS and qualified two-sided nonnegative cost search execute. | [Structural](performance/structural-search-candidates.md#static-bidirectional-pairs-v06) and [weighted](performance/weighted-searches.md#v06-two-sided-nonnegative-pair-search) boundaries; no extrapolation to signed costs, sets or journeys. Boolean backend changes are disclosed. |
| V07 | Reverse target-relevance prepass versus integrated relevance. | Reverse target-relevance reference and integrated signed target relevance are selected by actual weighted consumers. | [Weighted relevance](performance/weighted-searches.md#v07-relevance-integrated-with-signed-search); preserve exact relevant negative-cycle and no-path outcomes. |
| V08 | Completed-round Bellman-Ford versus qualified worklists. | Completed-round Bellman-Ford and qualified signed worklist search both execute through native cost sources. | [Weighted worklists](performance/weighted-searches.md#v08-completed-rounds-and-fifo-worklists); include queue/index/state/cycle-proof maintenance and actual complete-operation evidence. |
| V09 | BigInteger exact reference versus checked compact lossless promotion. | BigInteger exact and checked compact-lossless widening arithmetic are integrated in full typed integer/decimal searches. | [Exact/compact searches](performance/weighted-searches.md#v09-exact-and-compact-arithmetic-in-complete-searches); retain promotion and winning-result range checks, not only arithmetic microtests. |
| V10 | Immutable duplicate frontier records versus indexed update, at most one record per open state. | Duplicate-record and indexed-update weighted frontiers have productive request-local consumers and ownership diagnostics. | [Frontier comparison](performance/weighted-searches.md#v10-duplicate-records-and-indexed-update); count queue and index together, and retain equal-cost hop/witness rules. |
| V11 | Narrow on-demand edge reading versus bounded operation-local prefetch. | Narrow demand reference and bounded early raw-address prefetch execute through shared native structural/cost sources. | [Prefetch boundary](performance/structural-search-candidates.md#bounded-early-raw-address-reading-v11); preserve demand admission, same Host view, order, budgets and independent cleanup. |
| V12 | Complete private DB input staging versus small fully successful capture/direct input. | Full native staging and complete-small-input direct capture both execute under one bulk mutation contract. | [Mutation input representations](performance/mutation-representations.md); projected/correlated and nonqualifying inputs retain qualified staging fallbacks. |
| V13 | Rowwise actual generated identity capture versus proven bundled correspondence. | Immediate rowwise stored-original readback and qualified bundled attributed readback are productive. | [Generated readback](performance/mutation-representations.md); candidate groups readbacks, not inferred generated-ID blocks or input/output-order correspondence. |
| V14 | Captured exact selected R0 relation versus operations-local old-view reconstruction. | Exact selected R0-pair capture and qualified initial-origin/one-hop reconstruction both feed actual net deltas. | [Old-view reconstruction](performance/mutation-representations.md); filtered/nonqualifying inputs retain initial-pair reference and the same scoped difference owner. |
| V15 | Conservative full journey state versus proved combination-specific dominance. | Conservative complete temporal state and proved R1-R6 reductions execute through the shared native journey source. | [Core result](coverage.md#current-core-journey-comparison) and [native result](performance/structural-search-candidates.md#bounded-native-journey-observations); preserve added preparation/state on losing profiles, no universal reduction winner. |
| V16 | Origin-preserving pair relation versus qualified common reverse existential evaluation. | Origin-preserving pair relation and qualified common reverse existential evaluation have actual public set/existence consumers. | [Set candidate controls](../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderSetCandidateTests.cs); preserve origin/target/self/filter qualification and native comparisons. |
| V17 | Direct page/count evaluation versus shared operation-local result basis. | Direct and shared operation-local result-basis page/count strategies have productive native consumers. | [Set candidate controls](../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderSetCandidateTests.cs); exact requested totals, empty pages, native ordering and both seek directions retain their own checks. |
| V18 | On-demand baseline, targeted exact materialization, SV, SVA and SVC. | On-demand, targeted exact materialization and SV/SVA/SVC have separate algorithmic and real native experimental owners. | [Dynamic study results](performance/dynamic-reachability.md); retain parameters/support/SI-SES maintenance, recovery and failed/limited integration as results. On-demand remains the product default. |

Every comparison binds the same complete input/Host semantics, candidate
parameters and seeds. Report a realistic change scenario, central rule
owners, native specializations, duplicate semantics, state ownership,
concurrency/recovery and evidence surface under [D-004](decisions/D-004-maintainability-review-of-candidates.md).
Its technical rubric remains proposed; the accepted requirement to compare
maintainability and total footprint remains binding.

Include setup/build, reads, writes, temporary/persistent tables and indexes,
native command/protocol observations where available, DB work/locks, allocations, retained/peak process state,
rebuild, cleanup and failure/recovery costs. Measurements are diagnostic;
no CPU, wallclock, latency, throughput, allocation or RAM threshold becomes
a local-test/build/CI gate. EF command counts alone omit direct ADO. PostgreSQL driver protocol-buffer bytes
are not TCP/TLS wire bytes or literal round trips; SQLite statement starts do not
prove successful completion. Missing physical DB/index bytes stay unmeasured.
No weighted score or isolated microbenchmark
stands in for the concrete maintenance and integration conclusion.

### V18 mandatory study outputs

Both algorithmic C# feasibility and actual MariaDB/Doka/EF relational
integration are required and reported separately. Targeted exact closure
and each of SV/SVA/SVC retain a representative bound parameter/support
choice, reproducible seed and documented SI or SES maintenance procedure.
Research parameters do not become public configuration knobs by default.

Required scenarios include chains/diamonds/layers/SCCs/isolation; true
insert/delete, alternative paths, parallel edges and node removal; both
pair directions and complete sets; traversal/output filters, joins,
projection, pages/counts, exact deltas and atomic groups; all relevant
writers, Host uncommitted changes/rollback, activation/invalidation,
fallback, rebuild, multiple contexts/processes, restart, cancellation
and unknown commit. Include every graph/support/closure copy and its
maintenance cost. Report exact support, qualified fallback and failed
integration distinctly. A negative finding is a study result; an omitted
candidate is not. Product adoption remains a later evidence-based decision.

## MS integrity acceptance

All twelve named schema/integration conditions retain their full definitions in
[coverage](coverage.md#mariadb-structural-integrity-cases). The following table
identifies relevant owners and the actual integrity condition to inspect; it
is an acceptance crosswalk, not a current missing-feature list or twelve
extra runtime passes. Current native/public evidence is governed by the ledger.

| Case | Relevant implementation / proof owner | Integrity condition |
| --- | --- | --- |
| MS-001 | Pair-guard race tests, original writer and adjacency store. | Actual reverse undirected creation across physical sources, one shared logical guard and atomic orientations. |
| MS-002 | Mixed identity/index rules and local writer. | Actual directed/undirected simple-edge coexistence without a payload identity dimension. |
| MS-003 | Named directed/undirected/self writer cases. | Independent actual parallel identities/data with no simple-pair constraint blocking them. |
| MS-004 | Multiedge-owner guard/storage tests. | Concurrent real duplicate logical-owner attempts across sources; reverse-only row cannot evade original ownership. |
| MS-005 | Shared arc projection and local self-edge cases. | Exactly one persisted self arc/orientation on both writer and rebuild paths. |
| MS-006 | Native comparison/reference and compact-reference tests. | Combined actual native/compact resolution and mutations with colliding local scope/type keys. |
| MS-007 | Participation/current-source and selected Host-proof tests. | Actual mutation/lifecycle rejection after eligibility withdrawal, including adjacency/Host-save integration. |
| MS-008 | Index planner/owner-path tests. | Public mixed-neighbor query without kind predicate and actual full outgoing/incoming native access evidence. |
| MS-009 | Index reuse/reconciliation/rename tests. | Native finalize/migrate/re-finalize with no phantom diff or Host ownership change. |
| MS-010 | Compact node/original storage and equality controls. | Complete wide-native/compact DDL/equality/whole-footprint comparison, no prefix/hash substitute identity. |
| MS-011 | Interrupted guard/bootstrap tests and real write-paused rebuild. | Actual concurrent writer during incomplete/failed rebuild, continuous protection, activation and rollback. |
| MS-012 | Optional model/index conventions. | Final ordinary native schema has no unrequested time/compact/private-proof/online tables, columns or indexes. |

The current controls execute real writers, native source/index/identity and
maintenance boundaries. Each MS condition still refers to its named outcome
and relevant failure/concurrency variants; assigning an ID to an unrelated
passing test does not manufacture that evidence.
