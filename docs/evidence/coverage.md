# Contract and evidence ledger

Initial repository baseline: 2026-10-29. This ledger records the accepted
implementation target, current completed verification and historical scoped
results. The binding delivery matrix and its current
family proof links identify actual implemented consumers. Known runtime limits
are stated explicitly: the [Connector escaping control](../../tests/README.md#known-external-transport-failures)
now requires prepared and unprepared success on MySqlConnector 3.0.0; the former
2.6.2 rejection is historical evidence. Native SQL Server x64 qualification is
unavailable in this environment.
Those limits are not omitted tests or a reduction of primary-provider behavior.

The [2026-11-06 journey qualification](#unrestricted-journey-interval-qualification-2026-11-06)
records the correction for dominated departure-tick generation under unrestricted waiting.

Before the Doka 10.6.4 update, attribution was corrected on 2026-11-05: the pair consisted of
one Doka `BINARY(16)`/`byte[]` mapping failure and one Connector GUID escaping
failure per native profile. All historical counts, inputs and outcomes below
remain unchanged. That pre-update six-profile result contains six Doka failures plus
six Connector failures. Issue 1691 concerns separate `VARBINARY(16)` inference;
it is not the explanation or a fix for the fixed `BINARY(16)` mapping failure.
This documentation correction adds no new product-suite execution.

Older contract-ID tables retain their checkpoint's `Pending` cells and case
partitions as historical bookkeeping. They are not a current inventory of
missing online, telemetry, public query/mutation, cost or temporal consumers.
The authoritative current assembly/target/option scopes follow immediately;
no aggregate test count automatically declares every named GA/GX/GC refinement
executed on every provider. Release/publication/CI work remains separately scoped.

## Current verification entry point

The [NestedSet completion](#nestedset-1040-coexistence-completion-november-22-2026)
records the now-complete solution build and published 10.4.0 coexistence checks.
The preceding [dependency update qualification](#dependency-update-qualification-november-21-2026)
records the .NET 10 servicing baseline, Connector 3 integration and the
then-pending NestedSet publication separately from earlier execution results.

The [optional node-index qualification](#optional-node-index-qualification-november-11-2026)
records the new extension and its independently scoped evidence.

The [package and dependency-boundary qualification](#package-and-dependency-boundary-qualification-november-10-2026)
records Doka 10.6.5, SafeMigrations 10.7.1, supported positive lifecycles and
precise external-component boundaries. The
[responsibility and migration qualification](#responsibility-and-migration-qualification-november-9-2026)
retains the preceding bounded refactor, executed regressions and then-open
migration dependencies. The [Doka 10.6.4 integration](#doka-1064-integration-2026-11-05)
records the earlier provider update and its execution scope. The
[preceding source qualification](#remaining-review-repair-qualification-2026-11-05)
and earlier complete review remediation retain their separate scopes. Earlier
repair and step-7 runs below are historical checkpoints with their original
binaries and selection. Counts from overlapping selections must not be added
as distinct cases.

## Optional node-index qualification (November 11, 2026)

The [public index contract](../guides/node-indexes.md) covers independently selected k-d
and ordered indexes, process/database ownership, fixed/synchronous visibility,
current Host projections, complete reference identity, and protected lifecycle.
[D-070](../decisions/D-070-optional-node-index-ownership.md) records the ownership
and execution design as proposed; implementation does not accept that ADR.

Executed scopes include independent exact numerical oracles for k-d queries,
ordered operations against separately sorted references, persisted structures,
compiled-model and migration metadata, current projection batches, semantic
positions, cancellation, budgets, rollback and primary-plus-cleanup failures.
Telemetry uses the existing sources and excludes index names and input values.

| Executed scope | Observed evidence | Limit |
| --- | --- | --- |
| Primary portable providers | 230 passing cases across SQLite file/memory and PostgreSQL 15/16/17/18, including two SQL Server model/DDL cases and 24 clock-operand cases. | SQL Server cases forbid connection opening; native SQL Server remains unqualified on ARM. |
| Native index lifecycle and transport | 168 passing cases across MariaDB 10.11/11.4/11.8/12.3 and MySQL 8.4/9.7. | This is the index selection, not a new execution of every unrelated native suite. |
| Repeated synchronous publication | Twenty real coordinated saves preserve an old pinned generation, then the next publication after disposal retains only the active generation. | Active compatible native read views are protected; an idle crossprocess description is not a durable lease. |
| Native maintenance scale | Both storage forms pass at 100,000 source nodes, with 99,999 active entries after the selected membership change, valid ledgers and zero retained remainder. | Full-generation renewal remains proportional to the affected population. |
| Actual BenchmarkDotNet Dry execution | Sixteen core reports across eight operations and four native maintenance reports execute successfully. | Dry verifies executability; it establishes no steady-state performance ranking. |
| Executable consumer | Both consumer tests and the actual MariaDB 12.3 console sample pass. | The sample runs actual EF/Graph operations; it is not a claim about every application workload. |

The scale probes count driver `Execute` activities separately from EF command
interception. After bounded native insertion and automatic obsolete-generation
pruning, the database case records 1,626 driver activities and the process case
34. Both maintain two active indexes; these are execution counts, not network
packets, server round trips, elapsed-time limits or speedup promises. Peak
retention is 800,020 semantic records for each complete operation; it is not an
allocation-byte measurement. BenchmarkDotNet owns managed allocation measurement.
Construction, maintenance, retained generations and queries must all be included
when selecting a representation for an application.

The new sample is directly executable from Rider or `dotnet run`. Its source
lives in [the index consumer](../../samples/Doka.Graph.Indexes.Consumer/README.md).

<a id="review-remediation-qualification"></a>

## Review remediation qualification (historical checkpoint)

The November 3 re-review independently reran the sixteen-project build and the
retained primary suites. It reported 124,123 executed cases, with twelve known
transport failures across six MySQL/MariaDB profiles, two incorrect bootstrap
expectations on MariaDB 10.11/11.4, and one EF service-provider ownership failure
on MySQL 9.7. Those are the pre-remediation observations, not the result of the
new source changes. The earlier step-7 selected snapshot correction did not fix
the separate original bootstrap test.

The same review confirmed that the old portable Host-save path validated the
complete population for local changes. Its 48-node costs are retained as
**PRE-REMEDIATION BASELINE**, not current repair costs. Local point/incident
maintenance now consumes the common transition owner. The actual published
SCIM mapping and 10k/100k layouts have separate executed evidence in the
[scalability comparison](../performance/scalability.md); their mappings and units
must not be combined into an invented speedup ratio.

The completed scopes below are from the repaired source. They replace the older
intermediate 1,212-common/33-native checkpoint; those early setup failures were
corrected and are not silently omitted from the final native process.

| Repair qualification scope | Observed result | Boundary |
| --- | --- | --- |
| Complete Core, final repaired binary | 99,682 passed; zero failed. | Core semantics, recurrence, costs and journeys; not native integration by itself. |
| Complete common EF, final repaired binary | 1,270 passed; zero failed. | Includes model, weak configuration projection, uniform typed parameter and numeric diagnostic controls. |
| Complete MariaDB 12.3 native process | 3,438 passed; two failed out of 3,440 executed. | Only the retained external transport controls failed; the repaired bootstrap, native harness, 10k/100k and adjacency controls executed in this process. |
| Focused native uniform typed sets | 39 passed; zero failed. | Positive native results and converter/type/chunk fallbacks; not added to the complete-process count as distinct cases. |
| PostgreSQL 18 direct/adjacency 10k and 100k workload | Four passed; zero failed. | Includes real public rebuild, exact count/page, Graph writes, tracked Host endpoint changes and final counts. |
| PostgreSQL 18 native plan control | One passed; zero failed. | Separate native plan evidence, not a replacement for full provider integration. |
| Public SCIM on all six portable targets | Thirty-six public service cases and six footprint cases passed inside the complete provider process. | PostgreSQL 15/16/17/18, SQLite file and SQLite memory; the published composite/opaque/private-proof/compact mapping retains identity, exact effects and rollback. |
| Complete MariaDB 10.11 native process | 3,437 passed; two known external failures; 3,439 executed. | Original snapshot/bootstrap controls passed. |
| Complete MariaDB 11.4 native process | 3,438 passed; two known external failures; 3,440 executed. | Original snapshot/bootstrap controls passed. |
| Complete MariaDB 11.8 native process | 3,438 passed; two known external failures; 3,440 executed. | Separate complete native process. |
| Complete MySQL 8.4 native process | 3,440 passed; two known external failures; 3,442 executed. | Separate complete native process. |
| Complete MySQL 9.7 corrected-harness process | 3,440 passed; two known external failures; 3,442 executed. | Includes all four large cases after observer consolidation. |
| Corrected native scale observer on the other five targets | Twenty passed; zero failed, four cases per target. | Reexecutes the changed test-only harness; these cases overlap the complete-process workload scope. |
| Public MySQL/MariaDB consumer | 630 passed; zero failed, 105 on each of six targets. | External public APIs and SCIM paths in separate processes. |
| Actual NestedSet coexistence | Twenty-four passed; zero failed, four on each of six targets. | Both libraries' actual integration; isolated approved dependency profile. |
| Complete current PostgreSQL/SQLite provider matrix | 1,902 passed; zero failed; zero unexecuted; process exit zero. | Includes sixteen PostgreSQL large cases, four native plan controls and four owned-service lifetime/model controls across PostgreSQL 15/16/17/18, plus SQLite file/memory and the complete shared provider suite. |
| Native SQL Server | Unavailable on this ARM host; secondary-provider boundary unchanged. | Offline/model coverage is separate from x64 native execution. |

Two later complete-process attempts exposed test-harness service-profile limits
before Graph database execution. The portable attempt reported 1,893 passed and
five failures during PostgreSQL 18 `ScaleContext` construction. Its scale fixture
now owns one compatible native/Graph service root with the existing model-key
service; four focused lifetime/model/interceptor controls passed. The corrected
complete portable process passed all 1,902 cases with no failed or unexecuted
cases and exit zero. Its warning was not suppressed, and no target/data policy
or test selection was changed.

The first complete MySQL 9.7 attempt reported 3,436 passed and six failures:
the two known transport controls plus four large cases rejected by EF during
context construction. A redundant query-compilation singleton had created an
additional automatic EF service-provider profile. The large native workload now
uses the existing `NativeCommandProbe.Observe()`/`QueryCompilations` owner; the
duplicate class/project link is removed. No extra native DI root, fixture option,
product implementation, test exclusion or timeout change was introduced. The
complete MySQL 9.7 rerun passed 3,440 cases with only the two retained transport
failures; all twenty corrected-harness large cases on the other five targets
also passed. Those earlier failures are retained evidence, not successful
Graph workload executions or additional provider/driver defects.

The complete native matrix contains 20,631 passing and twelve failing controls
across six processes; each failure is one of the same two retained transport
defects. Those processes are not green. Doka and MySqlConnector remain
unchanged, and no test is omitted to hide their failures.

Binary scope is explicit: the five complete native processes other than MySQL
9.7 used the build-32 test assembly. The complete MySQL 9.7 rerun used the
build-34 test assembly after test-only observer consolidation. The twenty
focused scale repetitions qualify that changed harness on the other five
profiles. Public-consumer/coexistence processes also completed after that
correction. During those harness rebuilds, all product assemblies stayed
byte-identical to build 32; only native/provider test assemblies changed. This is not a
claim that six complete processes used one identical latest test assembly.
The complete portable all-profile rerun passed 1,902 cases on its corrected
test-only assembly. Its earlier failed process remains documented above rather
than being silently counted as passing.

The final nonincremental sixteen-project Release rebuild passed with zero
warnings/errors after all native processes ended. Thirteen assemblies remained
byte-identical to the executed files. The two changed product assemblies retain
identical executable bytes, resources and API metadata after strictly identified
module/debug identities are excluded. The common test assembly also changes two
xUnit source-line attributes after an XML-comment wrap; its complete final
1,270-case run passed again. No extra binary-normalization exception hides that
test-metadata change. Package restore/audit passed in locked mode and all sixteen
package lock files remained unchanged.

No timing, throughput, CPU, allocation or RAM threshold is a pass/fail gate.
Process-wide allocation/heap observations and material residual large-result
work remain visible in the comparison; passing functional cases do not establish
an application-invisible footprint. No test is excluded or reclassified merely
to produce a green count.

The per-finding register distinguishes completed source
repairs from actual complete-profile confirmation and retained external limits.
All sections below preserve their dated source/binary scope and do not qualify
later edits automatically.
The user's personal source review, formatting and commit selection remain
separate; no commit was created for this repair.

<a id="step-7-current-qualification"></a>

## Step 7 qualification (historical checkpoint)

Status: step-7 baseline completed on 2026-11-03, before review remediation.
This section reconciles that source with completed bounded runs. It supersedes earlier statements that online rebuild, telemetry,
public sets/pages/costs/journeys or the comparison candidates are absent.
It does not silently promote the 127 contract groups, individual GA/GX/GC
cases or every retained provider combination to passed.

| Current verification | Actual result | Limit |
| --- | --- | --- |
| Final Release solution build | Sixteen projects, zero warnings/errors. | Hash verification after this build confirms the current Core/common/provider product and test binaries are unchanged from their qualified runs. All 65 ADRs pass the profile/source/history/link audit; no approval status was inferred. |
| Complete EF-free Core | 99,674 passed, zero failed/skipped. | The Core binary remained unchanged through the final common/provider repair; includes 1,283 bidirectional and six prefetch cases, not native provider support. |
| Complete current common EF | 1,195 passed, zero failed/skipped. | Current corrected product binary; includes 36 telemetry controls (19 public-terminal and 17 operation-scope controls). |
| Complete current PostgreSQL/SQLite provider assembly | 1,710 passed, zero failed/not-executed. | Unfiltered documented `all` selector in one process: SQLite file and memory 277 each; PostgreSQL 15/16/17/18 280 each; 36 target-independent/offline cases once. Those 36 include SQL Server offline contracts, not native SQL Server execution. |
| Earlier complete MariaDB 12.3 native measurement run | 3,384 passed, two failed, zero skipped; 3,386 total. | Only the known external Doka byte-array/Binary16 and Connector unprepared GUID/NO_BACKSLASH_ESCAPES controls fail. Seven derived-read/Host-save and 25 set-candidate cases pass; no Graph failure is hidden by a filter. |
| Affected native qualification on five additional MySQL/MariaDB profiles | MySQL 8.4/9.7 and MariaDB 11.8: 241 passed each. MariaDB 10.11/11.4: 240 passed plus one obsolete test expectation failed each. | These are selected affected families, not five unfiltered complete-native runs. The historical family-based snapshot assertion is reconciled by the exact fresh native case below; the raw failed selections remain failed. |
| Exact snapshot/conflict reconciliation on all six MySQL/MariaDB profiles | Six passed, zero failed/skipped. | The corrected case observes the actual native flag and asserts its exact error/transaction/data branch: false on MariaDB 10.11/11.4, true on 11.8/12.3, unavailable on MySQL. No time gate or native isolation setting is relaxed. |
| Complete public-consumer assembly, all six MySQL/MariaDB profiles | 105 passed per profile; 630 passed, zero failed/skipped. | Actual SCIM/routing/family-tree/path/kind/maintenance public consumers, including committed online phases and fresh-binding cleanup recovery. No friend access substitutes for these public paths. |
| Published NestedSet coexistence, all six MySQL/MariaDB profiles | Four passed per profile; 24 passed, zero failed/skipped. | Both registration orders and actual composed operations use the isolated approved package pins. |
| Fresh public final-binary control | 22 passed, zero failed/skipped. | Current final DLLs repeat the added family/path/kind and all three maintenance consumers; the full six-profile public matrix above remains separately counted. |
| Final complete MariaDB 12.3 native assembly | 3,384 passed, two failed, zero skipped/not-executed; 3,386 total. | Executed against the final sixteen-project DLLs. Only the same external Doka byte-array/Binary16 and Connector unprepared GUID/NO_BACKSLASH_ESCAPES controls fail; the prepared GUID case passes. The earlier measurement run remains separate historical evidence, not an inferred result for this fresh run. |
| Prepared Host-save suspension regression | All 18 target/scenario cases passed within the current unfiltered provider run. | Real native before-image scan and invalid-before-state rejection, including failure/Host transaction/generation checks; this repairs a duplicate validation invocation, not its prerequisites. |
| ADO-inclusive adjacency comparison | All 72 current native cases passed within the unfiltered provider run. | All six PostgreSQL/SQLite targets use the exact owned connection and native probe; EF counts remain separately labeled subsets. Logical/process/physical-DB measurement limits remain explicit. |

Current source and the corresponding proof boundary for every delivery family
are listed below. A source/test link is an owner or reproducible acceptance
surface, not an assertion that the complete family has passed. The completed current-provider and public-consumer results are recorded above.
They qualify the actual declared inputs/options, not arbitrary Host models or
every proposed GA/GX/GC refinement solely through an aggregate count.

| Family | Current source and acceptance surface | Current evidence boundary |
| --- | --- | --- |
| <a id="f01-current-proof"></a>F01: Shared semantic and provider boundaries | [architecture](../architecture.md), [structural isolation controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalStructuralIsolationTests.cs) | Structural, validity and journey owners remain separate; Core/common complete runs pass. Native optional-feature and consumer scope is recorded per fixture, not inferred from Core. |
| <a id="f02-current-proof"></a>F02: Typed access and complete identity | access and identity, [SCIM public consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/ScimMembershipConsumerTests.cs) | Public access, composite/native identities and isolated participation execute in the current complete provider and all-six-profile public-consumer runs. |
| <a id="f03-current-proof"></a>F03: Explicit EF mapping roles | mapping seams E03, [provider identity contract](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderContract/ProviderIdentityContractTests.cs) | Mapped optional roles have native read/write consumers. Common model/generated-model qualification and actual provider contracts are distinct evidence. |
| <a id="f04-current-proof"></a>F04: Indexes and migration ownership | [index acceptance](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Indexes/GraphIndexAcceptanceTests.cs), [identity layouts](../performance/identity-layouts.md) | Common planner/reconciliation and native schema/index controls exist; physical plans/index bytes are reported only where measured. No universal optimal-index claim. |
| <a id="f05-current-proof"></a>F05: Graph kinds and relationship identity | rules and writers E05/E16, [public kind consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicGraphKindConsumerTests.cs) | Directed/undirected/mixed, simple/multiedge and self-edge owners exist. Both public kind cases pass on all six MySQL/MariaDB profiles within the 630-case public-consumer matrix. |
| <a id="f06-current-proof"></a>F06: Public pair/path operations | [path terminals](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphPathQuery.cs), [family path consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/FamilyTreeConsumerTests.Paths.cs), [V06](../performance/structural-search-candidates.md) | Public exact/exploratory pair/path consumers and qualified static bidirectional implementations exist. The 17-case public family/path slice passes on all six MySQL/MariaDB profiles; the portable family consumer also passes in the complete provider run. The 1,283 Core bidirectional cases remain a separate proof scope. |
| <a id="f07-current-proof"></a>F07: Populations, sets and origins | [public sets](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Sets.cs), [set candidates](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderSetCandidateTests.cs) | Productive native set/connection and common reverse existential consumers pass current provider/public matrices; their comparison records retain actual qualifier and storage boundaries. |
| <a id="f08-current-proof"></a>F08: Deferred composition and entity output | [public query consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicQueryContractTests.cs), [query owner](../../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphQuery.cs) | Filtering/projection/joins/existence and explicit no-tracking entities are integrated. Traversal admission and output filters retain different owners. |
| <a id="f09-current-proof"></a>F09: Ordering, paging, counts and positions | [paging owner](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQuery.Paging.cs), [set candidate controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderSetCandidateTests.cs) | Direct and shared result-basis paths exist, including forward/reverse seek and requested totals. All 25 native set-candidate cases pass within the complete MariaDB 12.3 assembly; corresponding native provider/public paging and ordering controls pass the current matrices above. |
| <a id="f10-current-proof"></a>F10: Exact and exploratory results | [public failure controls](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicQueryFailureTests.cs), [discovery failure controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderDiscoveryFailureTests.cs) | Structural, weighted and journey families have explicit exploration consumers. Passing Core/native controls apply to their bound input and proof semantics. |
| <a id="f11-current-proof"></a>F11: Exact weighted paths | [weighted implementation and results](../performance/weighted-searches.md), [native weighted controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderWeightedCandidateTests.cs) | Exact reference, integrated relevance, worklist, compact arithmetic, indexed frontier and qualified two-sided cost search execute in the completed native/provider/public matrices. References and qualified fallbacks remain explicit. |
| <a id="f12-current-proof"></a>F12: UTC validity and windows | [public time consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingTemporalConsumerTests.cs), [native journey controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderJourneyComparisonTests.cs) | Explicit Structural/AsOf and availability mutations consume native roles and shared interval rules. Current complete Core evidence does not independently close every calendar/native case ID. |
| <a id="f13-current-proof"></a>F13: Recurrence and calendars | [calendar evidence](#later-accepted-calendar-cases), [native profile controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderJourneyComparisonTests.cs) | UTC/calendar producers have native temporal and atomic consumers; retained 107 calendar IDs preserve their individual Core/structural/native distinctions. |
| <a id="f14-current-proof"></a>F14: Durations and exact tick arithmetic | [duration controls](../../tests/Doka.Graph.Tests/Durations/GraphDurationProfileTests.cs), [native profile controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderJourneyComparisonTests.cs) | Constant/affine/profile coverage and explicit FIFO validation feed native/public journeys and mutations. No second provider arithmetic authority is introduced. |
| <a id="f15-current-proof"></a>F15: Temporal journeys | [journey comparison scope](../performance/structural-search-candidates.md), [public journey consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.cs) | Conservative and R1-R6-qualified reductions execute through native sources in the current full provider run, including whole-operation observations and final source-cache cleanup. Public journey consumers pass all six MySQL/MariaDB profiles. |
| <a id="f16-current-proof"></a>F16: Single-edge mutations | writer and native controls E16, [public mutation consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicMutationContractTests.cs) | Idempotent ensure/remove and original/derived/proof atomic owners execute publicly; source presence does not independently close every provider/kind combination. |
| <a id="f17-current-proof"></a>F17: Data, generated edges and replacement | [extended native controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphExtendedEdgeMutationTests.cs), [mutation comparisons](../performance/mutation-representations.md) | Data/replacement/generated references and cost/duration/availability setters share native mutation boundaries; qualified generated readback has a real consumer. |
| <a id="f18-current-proof"></a>F18: Bounded bulk input and correlation | [mutation representations](../performance/mutation-representations.md), [portable mutation controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderMutationComparisonTests.cs) | Staging, complete-small-input direct capture and qualified generated grouping execute; decimal/correlation fallback and atomic failure limits remain explicit. |
| <a id="f19-current-proof"></a>F19: Atomic groups and net effects | groups/effects E19, [V14](../performance/mutation-representations.md) | Initial-pair reference and qualified old-view reconstruction feed the same net-difference/effect lifetime owner. Filtered combinations retain the exact reference. |
| <a id="f20-current-proof"></a>F20: Node and instance lifecycle | lifecycle controls E20, [online cleanup controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderOnlineRebuildTests.Cleanup.cs) | Participation, Restrict/Detach, Clear/End and Host callbacks have actual owners. Current complete provider/public runs include the corrected compact lifecycle and cleanup cases; no isolated repair is substituted for their current complete assembly outcome. |
| <a id="f21-current-proof"></a>F21: Adjacency, guards and compact identity | [adjacency comparison](../performance/adjacency-layouts.md), [identity comparisons](../performance/identity-layouts.md) | Adjacency is read as well as maintained; direct reference, compact node/original and protected canonical-signature workloads execute. Measured losses and unsupported generalizations are retained. |
| <a id="f22-current-proof"></a>F22: Host saves, proofs and protection | version/proof/save seams E22, [Host boundary](../decisions/D-046-host-physical-mapping-stability.md) | Native and common writers share explicit Host transaction/proof protocols. All seven native derived-read/Host-save cases pass in the complete MariaDB 12.3 assembly, including four multi-definition standalone/group success/rollback cases. All 18 prepared-suspension native regressions and all 24 NestedSet cases pass; arbitrary privileged Host behavior remains bounded by D-046. |
| <a id="f23-current-proof"></a>F23: Validation, preview and write-paused rebuild | maintenance source E23, [public maintenance consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicMaintenanceConsumerTests.cs) | Validate/PlanRebuild/Rebuild execute in current native/provider controls and all-six-profile public maintenance consumers. Preview Unknown/null remains an explicit count-accuracy result, with Host save/commit ownership checked. |
| <a id="f24-current-proof"></a>F24: Online rebuild and recovery | [online contract](../guides/online-rebuild.md), [portable failure/commit controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderOnlineRebuildTests.FailureProtocol.cs), [native cleanup regressions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Maintenance/GraphOnlineCleanupRegressionTests.cs) | Public Host phases, durable capture, activation/commit proof, retirement and recovery are implemented. Current complete provider and affected native qualification plus all-six-profile public maintenance runs exercise phases, rollback, commit evidence and cleanup/recovery; their exact scopes and snapshot-assertion reconciliation are recorded above. |
| <a id="f25-current-proof"></a>F25: Failure and rollback evidence | failure seams E25, [online failure protocol](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderOnlineRebuildTests.FailureProtocol.cs) | Single/group/online owners preserve actual rollback disposition, primary/cleanup errors and cancellation. Callback completion alone is never activation commit proof. |
| <a id="f26-current-proof"></a>F26: Budgets and resource owners | [execution owner](../../src/Doka.Graph/Execution/GraphExecutionScope.cs), [structural failure controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderDiscoveryFailureTests.cs) | Preparation, search, output and native cleanup use operation-bound budgets/owners. Ledger zero means balanced logical owners, not reclaimed CLR heap or a hard RAM bound. |
| <a id="f27-current-proof"></a>F27: Capability qualification | [qualification owner](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQueryQualification.cs), [online contract](../guides/online-rebuild.md) | Public qualification and productive execution share mapping/provider/option gates; online and comparison candidates preserve explicit prerequisites and reference fallbacks. |
| <a id="f28-current-proof"></a>F28: Native Graph telemetry | [diagnostic contract](../guides/diagnostics.md), [public telemetry controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Diagnostics/GraphTelemetryPublicTests.cs) | ActivitySource/Meter have real public operation consumers. All 36 telemetry controls pass within the complete 1,195-case common EF run; Host owns listeners/export. |
| <a id="f29-current-proof"></a>F29: Standards, documentation and examples | engineering standards, [family-tree example](../../samples/Doka.Graph.FamilyTree.Consumer/FamilyTreeService.cs), [family consumer](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/FamilyTreeConsumerTests.cs) | SCIM, routing and family-tree public examples pass all six MySQL/MariaDB consumer profiles and the declared portable family cases. All 65 MADR records pass the profile/source/history/link audit. XML/build success alone is not a complete documentation review. |
| <a id="f30-current-proof"></a>F30: Package/provider partition and native targets | retained inputs, [provider contracts](#remaining-provider-integration) | Six product packages retain .NET 10/EF 10 and shared semantics. The current complete provider matrix and all-six-profile public/coexistence matrices pass. The complete MariaDB 12.3 assembly retains two external transport failures; other MySQL/MariaDB affected scopes use the exact reconciliation above. SQL Server native x64 qualification remains unavailable. |

### Current public-example and Host-save proof anchors

- <a id="family-tree-public-proof"></a>The common-only
  [family-tree example](../../samples/Doka.Graph.FamilyTree.Consumer/FamilyTreeContext.cs)
  maps ordinary `Guid` identities and structural parentage; Host entities inherit
  no access type. [Public family/path tests](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/FamilyTreeConsumerTests.cs)
  and [path variants](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/FamilyTreeConsumerTests.Paths.cs)
  pass 17 cases per MySQL/MariaDB profile in the current 630-case public-consumer matrix. The additional
  [portable public consumer](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderFamilyTreeConsumerTests.cs)
  passes its six cases on every PostgreSQL/SQLite target in the completed
  provider matrix; it consumes the same common-only example.
- <a id="public-maintenance-proof"></a>[Public maintenance tests](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicMaintenanceConsumerTests.cs)
  use ordinary public access, preserve tracked/uncommitted Host state, run
  committed online phases and recover a cleanup failure from a fresh binding.
  The first three-case selection failed; all three corrected public maintenance
  cases now pass on each of the six MySQL/MariaDB profiles. Preview Unknown/null is
  an explicit count-accuracy result, not an erroneous exact zero.
- <a id="derived-read-eligibility-proof"></a>[Native eligibility controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphDerivedReadEligibilityTests.cs)
  exercise actual static-derived use and contextual fallback. Their current
  complete MariaDB 12.3 run passes, rather than inferring read consumption
  from storage maintenance alone.
- <a id="multi-definition-host-save-proof"></a>[Closed multi-definition Host-save controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphDerivedReadEligibilityTests.HostSave.cs)
  pass all four standalone/group and success/rollback combinations in the
  current complete MariaDB 12.3 run. One frozen selected-definition envelope
  is established before native effects; the Host callback executes once and
  its failure rolls back actual node/original changes while retaining the Host
  transaction. Other engine profiles remain independently qualified.

### Historical failures and exact current reconciliation

The final complete native run against the final sixteen-project DLLs independently
reproduces 3,384 passes and only the two known external transport failures.
Its prepared GUID control passes. Earlier native measurement outputs retain their
original source/run scope; no fully green native-suite result is claimed.

The earlier affected native selection passed 115 of 119 cases; its three
Host-save fixture envelopes and nullable-alias error were corrected and all
relevant cases pass in the later complete MariaDB 12.3 native run. The older
portable selection passed 114 of 115 cases; its compact fixture repair now
also passes inside the current complete provider run. Neither failed run is
retroactively labeled green.

The six earlier per-alias provider runs retained obsolete online-capability
assertions and platform-inapplicable theory discovery. SQLite's actual
UnitTestResult entries were 309 Passed, one Failed and one NotExecuted; the
summary Counters incorrectly grouped the NotExecuted case as a failure.
PostgreSQL had 312 Passed and two Failed per alias. The current unfiltered
`all` run uses the corrected applicability and assertions and has 1,710 actual
Passed entries with no failures or not-executed entries.

The native five-profile affected selections above contain one failed
family-based snapshot expectation on each of MariaDB 10.11 and 11.4. The exact
fresh case observes `innodb_snapshot_isolation` instead of assuming that every
MariaDB line has the same default. It preserves complete transaction, native
error and persisted-data assertions on each branch. Six fresh successful
executions reconcile that named method; they do not change the raw older
selection outcomes or claim that five complete native suites were rerun.

The portable prepared-definition fix removes a second invocation of an already
completed protected before-image validation before the Host callback. It does
not remove the first validation or weaken guard/generation/error checks.
Against the saved prior product binary, two actual regression cases failed:
the duplicate scan was observed and invalid-before-state behavior remained
separately checked. Six focused corrected PostgreSQL 18/SQLite cases passed,
followed by all 18 cases in the current complete provider run. The source,
[real native regression](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderPreparedSuspensionTests.cs)
and current common/provider evidence qualify the correction; no mock call
count is substituted for actual native before-image work.

### Native measurement boundary

Reference/candidate routes and the complete V01-V18 inventory are recorded in
the provider matrix.
Their diagnostic records retain setup, reads/writes, temporary/installed objects,
indexes, cleanup/recovery, logical state and process samples. Missing physical
DB/page/index bytes or process ownership attribution are unmeasured, never zero.
EF interceptors see only EF commands; direct ADO workspace commands require the
native observation surface. The test-owned PostgreSQL probe counts driver
command starts/stops/failures and protocol-buffer bytes using a private data
source identity. These are not TCP/TLS wire bytes, SQL statement counts or
literal round trips. SQLite trace counts statement starts and verb categories,
not successful completion or network IO. Unavailable fields remain nullable.
Whole-process allocation/heap/working-set samples include fixture, observer,
CLR/EF and concurrent-test activity; lifetime peak is not an operation peak.
No CPU, time, allocation, RAM or relative-performance threshold is a test gate.

### Earlier qualification records

The following sections preserve the inputs and results of their recorded
steps. Phrases such as "pending" in those historical records describe that
checkpoint; the current family proof table above identifies later consumers
and remaining current verification. An individual acceptance ID remains open
unless its exact scope has evidence; family-level source updates do not
manufacture GA/GX/GC or calendar/MS passes.

## Remaining-provider integration

The step-6 provider bindings and implemented public operation families have
current native acceptance on PostgreSQL 15-18, SQLite file/memory, MySQL 8.4/9.7
and MariaDB 10.11/11.4/11.8/12.3. The actual fourteen-project solution builds
with zero warnings/errors. All six product projects share execution authorities;
this is not a claim that every possible Host mapping, optional algorithm or
remaining whole-product feature is qualified.

The provider matrix retains every operation family,
optional path and comparison requirement. Proposed
[D-057](../decisions/D-057-shared-relational-provider-execution.md) records shared
rule ownership and native execution boundaries. SQL Server runtime qualification
requires a supported native x64 environment, unavailable in the current ARM
environment; offline registration or DDL is not a substitute.

The current completed acceptance includes the following independently counted runs.
Native qualification applies to the tested mappings and options, rather than every
possible Host model or optional algorithm candidate.

| Step-6 execution | Result | Evidence boundary |
| --- | --- | --- |
| Shared EF contracts | 1,119 passed, zero failed/skipped. | Complete common test assembly, including native SQLite wide-count completion/cancellation and real generated-model integrity controls. |
| PostgreSQL 15, 16, 17 and 18 | 153 native-target cases per engine passed, zero failed/skipped. | Public adapter operations, actual schema/migrations, equality, query composition, costs/time/journeys, mutations, Host saves, failure cleanup and scalar/composite navigation output. |
| SQLite file and memory | 150 native-target cases per profile passed, zero failed/skipped. | Same retained operation families with genuine connection/transaction lifetime, SQLite-native schema/equality and joins without APPLY. Actual native build: 3.53.3; the declared minimum is 3.46.1, not a second tested runtime. |
| Provider offline contracts | 35 passed, zero failed/skipped. | Registration, model/DDL and negative contracts; includes secondary SQL Server, without a native SQL Server runtime claim. |
| Published NestedSet coexistence | 24 passed, zero failed/skipped. | Both registration orders and paging composition on all six MySQL/MariaDB inputs, using the isolated approved Doka/NestedSet package pins. |
| MySQL/MariaDB critical boundaries | 92 passed, zero failed/skipped. | All six profiles: current cursors, scoped pair protection, independent native lock controls and named Host output; includes two compiler-only controls. |
| MySQL/MariaDB affected storage/SQL families | 117 passed per target, zero failed/skipped. | Six isolated processes; 702 checks including repeated offline controls. Complete native keys, broad worksets, copied facets, actual plan metadata, lookup indexes, literals, staging and temporal endpoint admission. |
| Public SCIM/routing consumers | 498 passed, zero failed/skipped; six affected entity/composition cases repeated successfully after the final join change. | All six MySQL/MariaDB profiles; public-only structural, mutation, cost, temporal, recurrence and journey contracts. |
| Current external transport controls | One passed, two failed, zero skipped on MariaDB 12.3. | The two retained transport controls still fail: byte-array materialization under Binary16 and unprepared binary Guid transport with aligned NO_BACKSLASH_ESCAPES. Prepared Guid transport passes. No driver edit, skip or suppression. |

The complete 947-case provider assembly consists of 912 native-target PostgreSQL/SQLite cases
and those 35 offline contracts. Pair reachability now consumes the existing shared
database frontier in TEMP and explicitly installed modes. Its bounded edge reader
remains the on-demand reference; these correctness tests do not establish an I/O
or performance improvement. Online rebuild, Graph telemetry and the remaining
reference/candidate comparisons retain their separate delivery obligations.

Native acceptance is cumulative: complete earlier MySQL/MariaDB runs are retained,
and every subsequent affected boundary has fresh focused acceptance above. Those
earlier runs contained diagnostic and projection failures since corrected and
rechecked; they are not relabeled as green whole-suite runs. The two external
controls remain visibly red. The narrow foreign-progress limit in the MySQL
covering-key profile is independently reproduced and recorded in
[D-048](../decisions/D-048-current-native-upper-bounds-for-physical-pages.md).

## Public costs, temporal validity and journeys

Completed step-5 baseline: 2026-11-02, SDK 10.0.403, .NET 10, Release,
EF Core 10.0.14, Doka MySql 10.6.2 and MySqlConnector 2.6.2. The actual
10-project solution builds with zero warnings/errors. Default native evidence
uses the unchanged pinned MariaDB 12.3.3 Testcontainers profile. The routing
example adds only existing project references; package versions, image pins,
Doka/Connector source, CI and hardware performance thresholds are unchanged.

| Completed step-5 execution | Result | Scope |
| --- | --- | --- |
| EF-free Core | 58,265 passed, zero failed/skipped. | All prior algorithms/oracles plus finite availability and 57 continuation/target-bound regression cases. |
| Common EF | 1,048 passed, zero failed/skipped. | Complete common mapping/compiler/API regression suite. |
| External public consumer | 79 passed, zero failed/skipped. | All 53 prior SCIM/public cases and 26 new routing cases execute together. |
| Real NestedSet coexistence | 4 passed, zero failed/skipped. | Published-package registration order and long-offset regression cases. |
| Unfiltered native suite | 2,970 passed, 2 failed, zero skipped; 2,972 total. | Only the two known unchanged driver controls below fail. |

Typed signed/nonnegative long/decimal cost queries, exact/exploratory terminals,
role inspection and setters reach the native bounded feature reader and existing
Core arithmetic/search. Sources without a selected role retain missing costs;
nonnegative qualification covers the admitted view before an early optimum.
Signed target relevance and winning-only range rules remain Core-owned.

Explicit AsOf/Structural selection is shared by identity, sets, paths, costs,
page bindings and requested initial/final deltas. Native bounded multi-owner
projections preserve owner ordinals, actual comparison and rule-local exceptions.
Finite, UTC-periodic and calendar sources reuse the existing expansion and proof
authorities. Structural-only calls do not load optional feature data or invoke
time converters. Unknown Host SQL roots remain rejected; only actual temporal
owner receipts join result preparation's known roots.

Node/edge availability and duration/profile replacement share original mutation,
proof/version, adjacency, rollback and group ownership. Validation includes the
complete affected owner and unchanged independent contributions. Controlled Host
saves use the same validator, including feature-only mappings without adjacency
or private proofs. Ordinary Host-save coordination policy stays explicit. Empty
availability retains identity and data; independent Host windows cannot be
silently rewritten. New simple-edge Host creation with a converted child-window
owner has an executed native regression.

All four journey objectives and their explicit exploratory variants consume native
facts and the existing Core solver. Deferred duration preparation preserves errors
at applicable departures. Wait/departure/deadline, transfer/stay, edge availability,
profile, repeated-visit and timed witness rules retain their accepted meanings.
The public routing example has no friend access or consumer-side graph solver.

The unchanged seconds-scale affine and calendar gap/fold consumers exposed
initial tick-by-tick family enumeration. Both now pass after the private R5
necessary-continuation reduction. Fifty-seven Core controls cover exact reference
parity, disjoint and opposite-slope intervals, duration errors, target and positive
transfer cases, cancellation and zero retained records. The large examples carry
96-transition budgets so regression fails by deterministic work, never CPU speed.
The public source-revisit cycle exposed a separate optimum-proof expansion.
R6 now derives a necessary target-arrival floor, lazily after an actual initial
non-target alternative. Counted agenda replacement floors every ordered key;
actual incumbents remain unchanged. All eight existing fused-credit/cancellation/
elapsed tests pass with their two original source files unchanged. New queue
controls verify ordering, cancellation, reservation failure and exact cleanup.
Both unchanged public cycle/revisit cases pass. These bounded qualifications do
not establish a general temporal complexity bound; unqualified cases retain the
conservative exact fallback.

Proposed [D-052](../decisions/D-052-public-native-cost-execution.md),
[D-053](../decisions/D-053-public-native-temporal-validity.md),
[D-054](../decisions/D-054-public-native-journeys.md),
[D-055](../decisions/D-055-qualified-journey-continuation-pruning.md) and
[D-056](../decisions/D-056-qualified-journey-target-arrival-bound.md) record the design.
The only nonpassing current controls are
`Char36_model_option_preserves_byte_keys_under_the_required_Binary16_driver_transport`
and `Aligned_NoBackslashEscapes_Guid_parameters_preserve_bytes_on_both_native_wire_paths`
with `prepared: false`. The prepared control passes. Ordinary EF byte-array
materialization is a Doka mapping finding; unprepared GUID escaping is a
Connector finding. No transport test was omitted, reclassified as passing or weakened.

Nine old Host-proof positive cases initially used incomplete duration fixtures:
unbounded recurrence had only two days of duration coverage, and the second
owner had none. Their seed now supplies unbounded constant coverage for both
actual owners. All original proof/scope/rollback assertions remain. The complete
native run confirms the correction while the new invalid-coverage controls still
reject malformed state.

The complete run adds 157 executed test cases over the prior delivery:
64 Core, 67 native and 26 public routing cases. All 62,368 current cases execute;
62,366 pass, with only the two unchanged driver failures and zero skips.
Native database IO, all lookup/validation work and retained search state remain
real costs. No universal throughput, CPU or peak-memory advantage follows.
Other provider adapters, the full retained-engine/mapping matrix, comparison
program, online maintenance and native telemetry remain separate delivery
obligations under the unchanged binding matrix.

## Public structural APIs and SCIM consumer

Earlier step-4 integration: 2026-11-02, SDK 10.0.403, .NET 10, Release,
EF Core 10.0.14, Doka MySql 10.6.2 and MySqlConnector 2.6.2. The actual
nine-project solution builds with zero warnings/errors. The default native
profile is the pinned MariaDB 12.3.3 Testcontainers image. No package version,
driver code, image pin, CI workflow or hardware performance threshold changed.

| Current complete execution | Result | Scope |
| --- | --- | --- |
| EF-free Core | 58,201 passed, zero failed/skipped. | All existing structural, exact-cost, recurrence, duration and journey Core cases. Core success does not bind native temporal/cost consumers. |
| Common EF | 1,048 passed, zero failed/skipped. | Complete common mapping/compiler/API suite, closed scalar transport, paging, cancellation priority and native SQL constructor-key composition. |
| External public consumer | 53 passed, zero failed/skipped. | Separate assembly without friend access; actual SCIM schema, query/mutation/rollback/version/lifecycle integration and all three bulk source forms. |
| Real NestedSet coexistence | 4 passed, zero failed/skipped. | Existing published-package integration and long-offset paging in both registration orders. |
| Unfiltered native suite | 2,903 passed, 2 failed, zero skipped; 2,905 total. | All native cases execute. Only the two known driver cases below fail. |

The current native failures are exactly these unchanged controls:

- `GraphPrivateInstanceProofSchemaTests.Char36_model_option_preserves_byte_keys_under_the_required_Binary16_driver_transport`:
  ordinary EF byte-array materialization under Binary16.
- `GraphPrivateInstanceProofSchemaTests.Aligned_NoBackslashEscapes_Guid_parameters_preserve_bytes_on_both_native_wire_paths`,
  unprepared case. The prepared control passes.

The first is a Doka mapping finding and the second a Connector escaping finding
with MySqlConnector 2.6.2; the native suite is not fully green.
The previously failing Graph-owned
`Rejected_binary_input_mutation_does_not_rewrite_the_retained_native_point`
now passes unchanged through Graph's qualified raw byte transport. This does not
repair ordinary EF materialization or the driver. No test was excluded or relaxed.

The two intentional opaque-compilation-factory tests disable provider caching and
route only EF's process-wide `ManyServiceProvidersCreatedWarning` to visible test
output if emitted. The event can reflect other tests' distinct configurations;
all other warning policies remain unchanged. No warning is ignored and product
configuration is unaffected. The final run did not emit that event.

The public structural surface includes node/edge populations, direct neighbors,
original/oriented edges, forward/reverse reached sets and multi-origin connections.
Native result relations retain full identity and direct precedence. Graph/Host
existence and joins, filters, projection, explicit no-tracking entities, exact counts,
offset/seek pages and exploratory completion share qualified EF translation and
owned read lifetimes. Constructor composite joins compare native scalar coordinates;
they do not invoke CLR record equality or materialize either side for local matching.

Single/bulk/data/replacement/selected-deletion, node/instance lifecycle, versioned
preconditions and explicit Host callbacks reuse the actual native mutation frame.
Requested direct and initial-to-final reachability effects remain scoped database
relations with filtering, projection, counts and batches. Unrequested capture does
not create a transitive closure or retain all generated references. Bulk staging
has bounded input buffers; the reference write path can still dispatch row-wise
commands. No new throughput or peak-memory advantage is claimed by these tests.

The [SCIM example](../../samples/Doka.Graph.Scim.Consumer/README.md) consumes only
public APIs. Its tests cover typed opaque IDs, tenant/source directories, cycles,
alternative paths, directness-only representation changes, Host concurrency tokens,
bounded representation reads and journal fanout. A failure after an actual Host save
restores membership, revisions and journal under the same rollback boundary.
Host tracking recovery and the eventual commit remain explicit application duties.

The native reader retains strict wire checks. Exact integral envelopes preserve
64-bit limits and noncanonical Boolean data. Nullable result coordinates preserve
their actual selected source mapping, including converted GUIDs. Canonical key
decoding invokes the declared converter once. Positions bind closed scalar data;
proof-free fixed literals do not require private native proof metadata.

[D-050](../decisions/D-050-public-relational-set-results.md) and
[D-051](../decisions/D-051-public-atomic-mutations-and-effects.md) remain proposed.
At that point cost/time/journey consumers remained open; the later current
integration above supplies those consumers. Other adapters, online rebuild,
native ActivitySource/Meter and complete provider/comparison qualification remain
open under the unchanged delivery matrix. These structural results
do not accept those separate obligations or publish a release.

## Integrated adjacency and Host save

Current bounded integration: 2026-11-01, SDK 10.0.403, .NET 10, Release, Doka MySql 10.6.2,
MySqlConnector 2.6.2 and the pinned MariaDB 12.3.3 Testcontainers profile. The actual seven-project
solution builds with zero warnings/errors. No dependencies, driver code or image pins changed.

| Current execution | Result | Evidence scope |
| --- | --- | --- |
| Complete common EF suite | 942 passed, zero failed/skipped. | Model-wide adjacency-only selection, original proof coverage and legacy serialized manifest controls. |
| Complete native suite, no test filter | 2,770 passed, 3 failed, zero skipped; 2,773 total. | Includes new read/Host-save/comparison cases and all existing native tests. The three failures below remain visible. |
| Real NestedSet coexistence | 2 passed, zero failed/skipped. | Existing published-package registration-order/ordinary-read composition on MariaDB 12.3.3. This is not new combined optional-proof qualification. |
| Isolated matched comparison | 20 passed, zero failed/skipped. | Fifteen public read/local-write/Host-save/rebuild workloads and five concrete unrelated-row lock schedules. |
| Repaired literal identity class plus comparison | 64 passed, zero failed/skipped. | All 44 literal identity cases, including independent complete converted-key adjacency and negative native witness constraints, plus the 20 comparison cases. |

The focused development checks additionally passed all 34 new Host-save cases, 40 read/reference
controls, 122 model-index cases and 607 existing pair-guard/schema/compact cases. These overlap the
complete suites and are not additional unique test totals. The EF-free Core was unchanged in this
step; the earlier 58,201-case result is retained as baseline evidence, not a new execution claim.

The complete native failures are exactly:

- `GraphPrivateInstanceProofSchemaTests.Char36_model_option_preserves_byte_keys_under_the_required_Binary16_driver_transport`.
- `GraphTypedPointReaderOwnershipTests.Rejected_binary_input_mutation_does_not_rewrite_the_retained_native_point`.
- `GraphPrivateInstanceProofSchemaTests.Aligned_NoBackslashEscapes_Guid_parameters_preserve_bytes_on_both_native_wire_paths`,
  unprepared case. The prepared control passes.

These are the three already recorded transport observations with MySqlConnector
2.6.2 retained by explicit operator decision. They were neither filtered nor
changed. The complete native suite is therefore not green.
No driver workaround or change to Doka/MySqlConnector is included.

The productive adjacency reader qualifies a scoped active generation and full shape document in the
existing coherent Host view. Both path-cursor and database-workset original candidates consume the
same adjacency predicate. Original participation, typed data, provenance and native equality remain
authoritative. Node-only reads need no adjacency IO; reads never create coverage or writer locks.

Local changes, explicit `SaveGraphHostChangesAsync` and rebuild now compose. The genuine EF write
set, old/current participation, generated outputs and retained generations participate atomically.
Tests cover actual post-EF node/instance/dependency rejection and rollback, positive incident upkeep,
new owners, all selected compact/named layouts, conflicting batches, retained generations and failure
identity. The mixed native writer schedule preserves error 1020 and `HostAlreadyRolledBack`.
Finite budget cases reject without retained residue; they do not isolate every allocation site.

Relevant ordinary EF saves now reject without the prepared coordinator, including adjacency-only
mappings. Existing fixtures therefore seed physical rows and independent derived oracles through
mapped native parameters. Their assertions and negative Acts remain intact. One converted literal
fixture now supplies both actual known arcs and activates coverage after that complete relation;
the expected two-edge path is independent of product rebuild code.

The [comparison report](../performance/adjacency-layouts.md) records higher fixed/query/write/storage
costs and one smaller observed unrelated-row lock scope. It does not establish a universal default
winner, isolated per-Graph peak memory or full V01-V18 acceptance. Relevant schema/index/EXPLAIN
observations remain bounded to the executed shapes. Current execution does not qualify MySQL,
other MariaDB versions or the missing adapters. [D-049](../decisions/D-049-integrated-adjacency-reads-and-host-writes.md)
remains a proposed technical composition under the accepted candidate contract.

Public set/page/count, complete mutation/group/delta/lifecycle, private-proof initialization,
cost/time/journey, online-rebuild and remaining provider/study obligations retain their individual
status in the delivery matrix. No full-family pass is inferred from this step.

## Evidence categories

The foundation was verified on 2026-10-29 with SDK 10.0.403 and runtime
10.0.14. `dotnet test Doka.Graph.slnx --configuration Release` built both
projects without warnings and passed all 84 cases (zero failed or skipped).
The [structural tests](../../tests/Doka.Graph.Tests/Structure/GraphRulesTests.cs),
[reference tests](../../tests/Doka.Graph.Tests/Identity/GraphReferenceTests.cs)
and [presence tests](../../tests/Doka.Graph.Tests/Mutations/GraphValueTests.cs)
exercise the implemented value and validation contracts. They cover
qualified comparer composition and scope separation, adversarial hash
collisions, reversed undirected edges, independent directed/parallel
identities, explicit null, default values and rejected invalid operands.

This historical foundation evidence does not complete the operation-level
groups below. Later sections record the separately executed traversal,
model, native and journey profiles. Mutations, remaining temporal/native
integrations and complete comparisons retain their own evidence requirements.

The following core components were independently verified on 2026-10-29
with the same SDK/runtime. The shared structural, weighted, UTC source
and duration baseline passed 56,253 cases. The later complete core run,
including 330 calendar cases, passed 56,583 cases (zero failed or skipped)
with `dotnet test tests/Doka.Graph.Tests/Doka.Graph.Tests.csproj --configuration Release`.
Both runs reported no build warnings. The earlier isolated structural snapshot passed 12,169 cases;
the shared run also verifies the extracted common batch and arc owners:

| Component | Executed cases | Evidence and limit |
| --- | --- | --- |
| Structural values, references and presence | 84 | The foundation tests above; the exact user-formatted staged snapshot was also tested separately. |
| UTC interpretation and stored precision | 63 | [Time-policy tests](../../tests/Doka.Graph.Tests/Validity/GraphTimePolicyTests.cs) and [D-018](../decisions/D-018-utc-and-interval-validity.md); no native converter/storage claim. |
| Canonical interval algebra | 3,017 | [Window-set tests](../../tests/Doka.Graph.Tests/Validity/GraphWindowSetTests.cs), including independent raw predicates and tick sets; no journey solver claim. |
| Shared optional budget execution | 119 | [Execution tests](../../tests/Doka.Graph.Tests/Execution/GraphExecutionScopeTests.cs) and [D-019](../decisions/D-019-shared-search-budget-execution.md); no traversal/native enforcement claim. |
| Exact cost arithmetic and lossless widening | 134 | [Numeric tests](../../tests/Doka.Graph.Tests/Costs/ExactCostTests.cs) and [D-020](../decisions/D-020-exact-cost-arithmetic.md), including independent exact expectations and nonthrowing projection; no measured candidate advantage claim. |
| Structural traversal, paths and owned reads/results | 8,765 | [Traversal](../../tests/Doka.Graph.Tests/Traversal/GraphTraversalTests.cs), [path](../../tests/Doka.Graph.Tests/Paths/GraphPathTests.cs) and [ownership tests](../../tests/Doka.Graph.Tests/Traversal/GraphReadOwnershipTests.cs), with independent relation/distance oracles and controlled asynchronous faults; [D-021](../decisions/D-021-structural-traversal-and-read-ownership.md). No EF/native read or relational-composition qualification. |
| Exact static weighted reference search | 17,943 | [Independent oracle](../../tests/Doka.Graph.Tests/Paths/GraphCostOracleTests.cs), [Dijkstra](../../tests/Doka.Graph.Tests/Paths/DijkstraSearchTests.cs), [Bellman-Ford](../../tests/Doka.Graph.Tests/Paths/BellmanFordSearchTests.cs) and [owned reads/results](../../tests/Doka.Graph.Tests/Costs/GraphCostReadOwnershipTests.cs); [D-022](../decisions/D-022-exact-static-cost-search.md). No native weight-join qualification or optimization winner claim. |
| UTC-periodic selection, contributions and coverage | 1,356 | [Source](../../tests/Doka.Graph.Tests/Recurrences/UtcPeriodCursorTests.cs), [contribution](../../tests/Doka.Graph.Tests/Recurrences/GraphRecurrenceContributionTests.cs) and [ownership tests](../../tests/Doka.Graph.Tests/Recurrences/GraphRecurrenceOwnershipTests.cs); [D-023](../decisions/D-023-utc-recurrence-and-coverage.md). Calendar, duration and native exception-reader obligations remain separate. |
| Duration arithmetic, normal form, coverage and FIFO | 24,772 | [Arithmetic](../../tests/Doka.Graph.Tests/Durations/GraphDurationArithmeticTests.cs), [profiles](../../tests/Doka.Graph.Tests/Durations/GraphDurationProfileTests.cs), [coverage](../../tests/Doka.Graph.Tests/Durations/GraphDurationCoverageTests.cs) and [FIFO tests](../../tests/Doka.Graph.Tests/Durations/GraphDurationFifoTests.cs); [D-024](../decisions/D-024-exact-duration-profiles.md). No complete journey solver, repeated-duration or native qualification claim. |
| Qualified calendar source, native clock-map inverse and ownership | 330 | [Literal UTC map tests](../../tests/Doka.Graph.Tests/Recurrences/CalendarZonePartitionTests.cs), [named gaps](../../tests/Doka.Graph.Tests/Recurrences/CalendarClockGapTests.cs), [folds](../../tests/Doka.Graph.Tests/Recurrences/CalendarClockFoldTests.cs), [bounds](../../tests/Doka.Graph.Tests/Recurrences/CalendarBoundsTests.cs) and [ownership](../../tests/Doka.Graph.Tests/Recurrences/CalendarOwnershipTests.cs); [D-025](../decisions/D-025-calendar-clock-map-and-recurrence-execution.md). Core JIT/raw-schema profile; later core journey and native structural-isolation evidence is below. Atomic and native journey integrations remain pending. |

## Current recovery verification

On 2026-11-01 the actual seven-project solution built in Release with SDK
10.0.403 and zero warnings/errors. Fresh complete Core and common EF runs
passed 58,201 and 941 tests respectively, with zero failures/skips. Both
real NestedSet coexistence tests passed on MariaDB 12.3.3, also without
failures/skips. The historical common proof-domain counterexamples below
are repaired and no cases were excluded from the current common run.

A focused native run executed four cases: the prepared GUID control passed;
three known transport cases (using MySqlConnector 2.6.2) failed. They cover ordinary EF
byte-array materialization under Binary16, short binary model reads under
Binary16, and unprepared binary GUID parameters with NO_BACKSLASH_ESCAPES.
The failures remain visible, without weakened assertions or added skips.
The full native suite and other server targets were not rerun, so this is
not a full native green result. These external failures do not suspend
the remaining Graph implementation or reduce its accepted target scope.

## Current model, reference and current-source integration

This section preserves the historical 2026-10-30 snapshot. The recovery
verification above supersedes its statements about current common test
failures; its native matrix remains evidence for its own frozen inputs.

On 2026-10-30 an independently frozen integration of 449 source/configuration
inputs built all seven Release projects with zero warnings/errors. Its full
native suite passed 2,357/2,357 on MariaDB 10.11.19, 11.4.13, 11.8.9 and
12.3.3, with zero failures/skips. The actual NestedSet baseline passed eight
cases across both registration orders and all four patches. The isolated
10.6.3 coexistence provider and main 10.6.2 profile remain distinct.

| Executed scope | Result | Evidence and limit |
| --- | --- | --- |
| Common EF model/reference integration | 392/392, zero failed/skipped. | [Comparison binding](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Access/GraphReferenceBindingTests.cs), [generated models](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Design/GraphCompiledModelTests.cs), literal/adjacency schema and common mutation forwarding. This separately executed common source set is unchanged by the current-source producer. |
| Native reference qualification | 69/69 on MariaDB 12.3.3; also included in the full matrix. | Complete nonsecret store addresses, full declaration-family conflicts, actual converted provider comparison and native Unicode alias controls. No arbitrary unknown-alias equality promise. |
| Current full-scalar writer source | 61/61 on MariaDB 12.3.3 and 244/244 in the full matrix. | [Actual source controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphWriteReadBasisTests.cs) and [D-035](../decisions/D-035-native-writer-read-basis-qualification.md): real old-RR participation/deletion, typed/shared/TPH roots, native converted/literal/unsigned addresses, full-row locks, exact cursor budgets and interrupted-reader cleanup. Not a productive original/derived writer. |
| Full native regression | 2,357/2,357, zero failed/skipped. | Current model/schema/reference/source foundations plus existing ordinary traversal, workset and lifetime regressions. Does not complete later productive consumers. |
| Real NestedSet baseline | 8/8, zero failed/skipped. | Existing actual package/registration-order baseline with optional Graph save proof unselected. |
| Capture validation | 18/18 new common cases, zero failed/skipped; the actual native snapshot-failure case passed on all four patches within the full matrix. | [Capture controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mapping/GraphCaptureTraversalTests.cs): iterative reference-identity traversal, pointer fields classified before reflection reads, managed contexts still rejected through inherited fields, boxed values, delegates, arrays and exceptions. No constant-memory or arbitrary expression-depth guarantee. |
| Model-wide proof metadata | Two known global instance-family counterexamples remain failing; a bounded common run passed 469 cases excluding exactly those two. | [Model-index controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Proofs/GraphHostProofModelIndexTests.cs) cover ordinary/generated metadata and malformed inventories. The global proof domain must retain every admitted literal instance branch; source-local constraints do not define the global domain. Neither the bounded run nor the metadata index establishes save admission, current-state protection or a passing full common suite. |
| Core failure-attachment regression | 9/9 focused and 58,110/58,110 full Core, zero failed/skipped. | [Attachment tests](../../tests/Doka.Graph.Tests/Failures/GraphFailureAttachmentTests.cs) and [D-037](../decisions/D-037-common-failures-and-boundary-metadata.md): one weak identity authority never calls Host Exception.Data. Core sources are unchanged by the native producer. |

Generated comparison positives and actual expression/origin/manifest drift
controls use the selected actual Host comparison. Exact known Host static
methods preserve the converted byte-array test profile; upstream C# extension
rebinding to a different method is not accepted as expression equivalence.
Removed runtime provenance cannot prove historical configuration channels.

The source producer bounds retained client records and materializes no Host
entities. It does not bound byte payloads, server scans or lock ranges. Native
first-page tests record exact SQL/EXPLAIN estimates and actual later-row
competitor outcomes; these observations do not establish a universal scale or
lock-footprint guarantee. A filtered source root supplies no absence proof.

Original-edge DML, atomic derived maintenance, bootstrap/coverage activation,
retained-generation Host transitions, the completed native failure publisher,
optional Host proof/save capture and complete productive APIs remain pending.
The original accepted groups and comparison inventory below retain their full
requirements. Historical foundation sections describe their own earlier
source compositions rather than the whole current working tree.

## Failure and native session foundation

On 2026-10-30 a separately frozen composition of 408 inputs combined the
previous qualified model implementation with the current shared failure,
budget-evidence, native lease and real NestedSet baseline components. The 41
active literal/adjacency model paths were excluded. These results qualify that
composition; qualification of the current whole working tree remains pending.
The earlier fully integrated journey/model/native records below retain their
own historical revision and counts.

| Executed scope | Result | Evidence and limit |
| --- | --- | --- |
| Seven-project Release build | Zero warnings/errors. | Previous model baseline plus the foundation components; excludes active model integration. |
| Core | 58,041 passed; zero failed/skipped. | Also passed in the separate product Core-only run. Includes [failure metadata/category controls](../../tests/Doka.Graph.Tests/Failures/GraphFailureContractTests.cs), [actual budget evidence](../../tests/Doka.Graph.Tests/Execution/GraphExecutionScopeTests.cs) and the 85 [complete orientation controls](../../tests/Doka.Graph.Tests/Mutations/GraphArcSetTests.cs). |
| Common EF | 187 passed; zero failed/skipped. | Includes the 36 [common hierarchy/diagnostic controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Failures/GraphExceptionHierarchyTests.cs) against that previous model baseline; no claim for active adjacency/literal changes. |
| Main native matrix | 1,669 passed; zero failed/skipped. | 417 cases for each pinned MariaDB patch plus one independent case; main provider remains Doka 10.6.2. This includes selected source/read/workset/lease and writer-read-basis probes, not productive writers. |
| Focused native lease | 22 passed on MariaDB 12.3.3. | [Lease tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphSessionLeaseTests.cs), including startup/published-Task reentry and disposal-first idempotence. These overlap the matrix; they are not extra accepted IDs. |
| Real NestedSet coexistence | Eight passed; zero failed/skipped. | [Baseline](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests/Coexistence/GraphNestedSetCoexistenceTests.cs): two real native registration orders on each of four patches, optional Graph save proof unselected. |

A controlled regression restored only the previous lease source while keeping
its surrounding inputs fixed. The build still had zero warnings/errors, but
all four asynchronous explicit-close callback controls failed their
immediate-completion assertion. Restoring the fixed owner passed those same
four. These intentional old-code failures remain separate evidence; they are
not counted as passing final runs. Interceptor gates expose the actual callback
schedule without a CPU/wallclock threshold.

The source now has one GraphException.Code hierarchy, precise subtype reasons,
actual immutable EffectiveLimits, and copied GraphFailureInfo inspection/
attachment mechanics. The tests exercise immutable lists, original objects,
cancellation token/stack, absent/stale metadata and real budget-owner identity.
There is no productive mutation-boundary attachment consumer yet. Existing
read primary/cleanup aggregation remains unchanged. Proposed
[D-037](../decisions/D-037-common-failures-and-boundary-metadata.md) records that
boundary; [D-038](../decisions/D-038-shared-native-session-lifetime.md) records the
single shared rental/lease authority and serialized close semantics. Neither
record's proposal status changes because code or tests exist.

The isolated [coexistence project](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests.csproj)
uses NestedSet core/adapter 10.1.0 with Doka MySql 10.6.3, separately from the
main provider 10.6.2. Actual assembly reports identify provider
10.6.3+0372df8dd0c77b6f04e72fa94adae837e4deba7a and NestedSet core/adapter
10.1.0+66cbf80b4180921c08b5a41d0952f33312cfc232, EF 10.0.14 and connector
informational version 2.6.2. Both profiles retain the selected driver 2.6.2.
The configured NuGet.org audit reported no advisories for that coexistence
closure on this date; this is a dated metadata result, not a global security
assessment.

The native targets remain 10.11.19, 11.4.13, 11.8.9 and 12.3.3 from the same
[pinned catalog](../../docker/database-images.Dockerfile). The source-linked server/
database fixture owns containers, per-case databases, tracked contexts and
its unique pools; the isolated project adds no second fixture framework.
At that checkpoint, local/Rider defaults selected 12.3.3 through the
runsettings/catalog. The current default is owned by the shared target
resolver, without a project runsettings dependency.
No active Graph-labeled test containers were observed after the final cleanup.
This is a bounded teardown observation, not a general leak guarantee.

Both coexistence orders preserve the real NestedSet IDatabase, generate and
persist root/child identities and literal bounds 1/4,2/3 with depths 0/1 and
positions 0, then read known Graph nodes and a directed edge with positive and
negative answers. This does not establish proof-selected first saves, Graph
output correlation, tracked Parent/sort changes, callback-added writes,
rollback/disposition or pooling/external-provider/retry composition.

All 12 MS cases below remain Pending. The atomic negative portions of
GA-075N/GW-009, full early-baseline/own-write-lineage Host proof, generated
capture, guarded bootstrap and retained-generation maintenance still require
productive consumers. Bulk/lifecycle/groups/net deltas, online recovery,
independent providers, native journey integration and the complete comparison
program remain binding. No complete accepted group is promoted by this
foundation evidence.

After the active model changes join one frozen product revision, rerun the
build and complete Core/common/native/coexistence gates before recording
whole-product success. Commands select the current checkout and do not
reconstruct the earlier foundation composition by themselves:

```sh
dotnet build Doka.Graph.slnx --configuration Release
dotnet test tests/Doka.Graph.Tests/Doka.Graph.Tests.csproj --configuration Release
dotnet test tests/Doka.EntityFrameworkCore.Graph.Tests/Doka.EntityFrameworkCore.Graph.Tests.csproj --configuration Release
DOKA_GRAPH_TEST_TARGET=all-mariadb dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release
DOKA_GRAPH_TEST_TARGET=all-mariadb dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests.csproj --configuration Release
```

## Core journey qualification

The earlier integrated journey/comparison baseline was verified on 2026-10-30
with SDK 10.0.403, runtime and EF Core 10.0.14. All six Release projects built with
zero warnings or errors. The complete Core suite passed 57,892/57,892 and the
common EF suite passed 151/151, with no failures, skips or required-case
exclusions. The preceding integrated production-source run passed 57,873
Core cases and the same 151 common EF cases. Those additions changed only
core comparison tests/fixtures, source-transfer and direction-accounting controls;
production libraries/configuration were unchanged for that successor. Earlier
counts retain their historical source and component scope.

That journey/comparison baseline includes 503 journey executions: 72 contract/source
protocol cases and 431 other journey cases. They are not 503 new accepted IDs. Exact
and exploratory Existence, Any, EarliestArrival and Fastest consume one
EF-free engine and execution scope. The conservative full-state reference,
R1-R4 preconditions, original timed witnesses and bounded temporal sources
are exercised with independent literal, finite-state and witness oracles.

| Journey test class | Executed cases | Evidence and limit |
| --- | --- | --- |
| [Acceptance](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyAcceptanceTests.cs) | 151 | Literal P/N outcomes, typed failure channels, sources, objectives, original identity and predecessor history. |
| [Contract/source protocol](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyContractTests.cs) | 72 | Requests, true bounds, owned partial batches, duration selection, complete-definition certificates and honest coverage. |
| [Search](../../tests/Doka.Graph.Tests/Journeys/GraphJourneySearchTests.cs) | 32 | Independent finite corpus, revisits, interior starts, unread winners and bounded ordinary/future/residual scheduling. |
| [Exact inverse](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyInverseTests.cs) | 11 | Signed division, integer interiors, decreasing arrival, finite K and independent domain/deadline/occupancy bounds. |
| [Reductions](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyReductionTests.cs) | 25 | Positive and disabling preconditions for R1-R4, compared with the conservative engine and independent answers. |
| [Range](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyRangeTests.cs) | 52 | Finite versus infinite bounds, relevant unrepresentable families and negative-only qualified target-tail exclusion. |
| [Ownership](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyOwnershipTests.cs) | 33 | Real attempt credits, separate retained owners, stable parents, output overlap and source/cleanup failures. |
| [Calendar consumer](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyCalendarTests.cs) | 43 | Actual UTC/calendar duration producers, raw phase, Count/partners, exceptions, reverse demands and hard-end semantics. |
| [Observation](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyObservationTests.cs) | 26 | Null default diagnostics, actual roles/capacities/source work, sampled history, numeric widths and in-loop clock/token checks. |
| [Existing comparison controls](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyComparisonTests.cs) | 9 | Semantic reference/reduction agreement and enriched actual observation reports. |
| [Bounded footprint](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyFootprintTests.cs) | 10 | Larger literal, recurring, wide-boundary and failure/ownership comparisons; complete bounded assessment below. |
| [Source minimum/return](../../tests/Doka.Graph.Tests/Journeys/GraphJourneySourceTransferTests.cs) | 6 | Actual initial-source exemption versus a real return, with conservative and combined reductions. |
| [Finite oracle self-tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyOracle.cs) | 25 | Independent raw-state solver checked against literal cases. |
| [Witness oracle self-tests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyWitnessOracle.cs) | 8 | Deliberately invalid original edge, timing, waiting and optimum evidence is rejected. |

The source protocol is an optional extension of structural reading. Raw
recurring duration templates retain original domains and phase before
clipping; partial availability/duration batches cannot fabricate complete
coverage or a global tail. The shared progress authority validates demand
identity and monotonic proof. A filtered array end does not certify an
omitted future contribution. Structural calls need no temporal work.

Optional internal observations share the actual budget scope. They record
real role lifetimes, active backing-slot capacities, source/copy/preparation
work, existing numeric magnitudes and sampled predecessor subsets. Default
calls leave diagnostics and collector null. Signed encoding widths are not
physical heap bytes; independent role maxima are not one simultaneous peak,
and sampled old history is not an operation-wide maximum. Observer scans,
conversions and snapshot copies have costs of their own. The residual-row
loop records real visits and checks the existing clock/token within the loop.
No per-label observation field or second budget authority is introduced.

### Accepted-case boundary

The nineteen journey-related GA rows below retain their exact positive and
negative IDs. Literal cases run conservative and combined-reduction modes;
separate methods check rejected implicit interpolation, missing/conflicting
or negative durations, explicit FIFO, old-parent survival and recurring node
conditions. In particular, GA-075N checks core gap/conflict validation only:
its atomic end-state/rollback portion remains pending. V028's semantic state
tradeoff and bounded resource/maintenance comparison are checked; additional
broader V15 input families retain their own comparison scope. No row here
qualifies the corresponding EF/native journey integration.

Twenty-four of the twenty-five journey GX core assertions have executed
checks in those acceptance methods. GX-PROFILE-ATOMIC remains pending; a
comment excluding its mutation sequencing is not implementation evidence.
The original full 127-group contract and all 434 base-case identities remain
unchanged. Core checks do not silently complete unrelated mutation, native,
provider or comparison obligations.

ExecuteAsync_Source_TransferIsIgnoredOnlyBeforeTheFirstRealEdge closes the isolated source
minimum/return evidence gap. With Exact0 and NoWait, a source minimum of one
allows its initial edge but rejects a continuation after a real return at tick
one; minimum zero admits that same continuation. All three literal controls
passed with conservative and combined reductions, including original witness
and released-owner assertions. This adds six executions and no accepted IDs.

### Shared component evidence and retained host scope

Shared GX rows distinguish component checks from their original complete
host contracts. Retry attempts, shared scopes, real copies, alias lifetimes,
controlled elapsed limits and original cleanup objects have core evidence.
Typed recurrence declarations alone do not execute a text-adapter negative.
The core GX-WORK-DIRECTION component has isolated actual terminal and projection
controls. Native private working rows, writer input/encoding/correlation,
host-connection staging and rollback usability retain their own qualification.
The calendar ledger below also preserves every native and atomic portion.

[Undirected attempt tests](../../tests/Doka.Graph.Tests/Traversal/GraphTraversalAttemptTests.cs)
check three core cases. Projecting the real uncharged edge consumes zero work.
`Reachable(A)` with one undirected original AB completes with only B as output
and two attempts, including the already-visited return to A. A limit of one
instead fails that second attempt. Batch/cursor ownership is released in each
case. These are three additional structural executions, separate from the 503
journey cases above. They do not claim actual once-only query prefetch;
optimized/native prefetch retains its later qualification.

The proposed [D-036](../decisions/D-036-exact-journey-search-and-source-proofs.md)
explains the engine choice and source proofs. Its status remains proposed;
implementation does not manufacture decision approval. Native journey
facades/mapped sources/read views, productive mutations and lifecycle work
are not qualified by this EF-free run.

The EF model integration was verified on 2026-10-29 with SDK 10.0.403,
runtime/EF Core 10.0.14, Doka 10.6.2 and MySqlConnector 2.6.2.
`dotnet build Doka.Graph.slnx --configuration Release` built all five
projects with zero warnings/errors. The complete EF suite passed 129
cases, zero failed or skipped, using
`dotnet test tests/Doka.EntityFrameworkCore.Graph.Tests/Doka.EntityFrameworkCore.Graph.Tests.csproj --configuration Release`.
Its [role](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mapping/GraphRoleAcceptanceTests.cs),
[binding](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Access/GraphBindingAcceptanceTests.cs),
[schema](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Indexes/GraphIndexAcceptanceTests.cs),
[parity](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Design/GraphModelParityTests.cs)
and [compiled-model](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Design/GraphCompiledModelTests.cs)
controls exercise actual product assemblies and native design services with
zero connection opening. All six definition profiles generated, compiled
and bound through actual `UseModel`; additional simple-owner, joined-key
and changed-assembly-version profiles passed their own controls.

The [compiler controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Compiler/GraphMappingCompilationTests.cs)
execute a positive compile/bind baseline before each of the 15 independent
mapping negatives and verify the exact diagnostics recorded below.
Three separately compiled models reject at runtime with `GX-MODEL-CANON`,
`GX-PRIVATE-CONFLICT` and `GX-PRIVATE-INCOMPLETE`. The isolated GC-D12
compiler invocation also reports CS1702 for Doka's EF 10.0.8 reference
against the selected 10.0.14 assemblies; that is separate from the
warning-free solution build. These are compiler/model/DDL checks, not
applied migrations, database integrity, isolation or native query execution.
See [D-026](../decisions/D-026-typed-ef-roles-and-model-qualification.md),
[D-027](../decisions/D-027-model-index-ownership-and-schema-reconciliation.md)
and [D-028](../decisions/D-028-runtime-and-generated-graph-model-metadata.md).

The earlier integrated native verification on 2026-10-30 accompanies the
six-project warning/error-free Release build above. Its matrix passed
1,580/1,580: 395 cases on each of MariaDB 10.11.19, 11.4.13, 11.8.9 and
12.3.3, zero failed or skipped. All 387 product/build inputs and two
configurations stayed fixed during the checks. Each partition includes the
original 227 structural cases, 167 test-only writer qualification cases and
one foreign-budget propagation regression. Thus the matrix retains 908
structural and 668 writer executions and adds four foreign-budget executions.
The Core 57,873-case and common EF 151-case suites also ran against that
integrated revision. The later 57,889-case comparison/source-transfer successor
and its 57,892-case direction-accounting successor changed only core tests and
fixtures, with production sources/configuration unchanged. Neither Core result
is a fresh native matrix.
The actual native test project used EF Core 10.0.14, Doka 10.6.2,
MySqlConnector 2.6.2 and Testcontainers.MariaDb 4.16.0.

The earlier structural default run passed 227/227 on MariaDB 12.3.3, and
an earlier standalone writer-only run passed 167/167 there. The preceding
1,576-case matrix remains historical evidence for its own revision. The
current 395-case MariaDB 12.3.3 partition belongs to the actual 1,580-case
matrix above. A separate one-case native foreign-budget run also passed.
Changed source still requires matching build/test evidence; none of these
results qualifies native journey execution or productive writers.
Reproduction commands select the current source and configured target:

```sh
dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release
DOKA_GRAPH_TEST_TARGET=all-mariadb dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release
```

The [direct cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphDirectReadTests.cs)
and [admission/observer cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.cs)
include the following initial 29-case scalar-long directed subset. Counts
below are per engine; they are executions of these specific cases, not completed
accepted contract groups or additional accepted IDs.

| Exercised direct profile | Cases per engine | Evidence and limit |
| --- | --- | --- |
| Population existence | 1 | Actual node SELECT, no host entity construction/materialization or tracking, closed readers and unchanged host transaction/connection. |
| Reachability over literal cycles, diamond and isolated node | 6 | Independent literal true/false expectations, including reflexivity and disconnected negatives; direct core route only. |
| Shortest path over the same literal graph | 6 | Independent expected hop counts and original-edge witness validation, including zero-hop and NoRoute. |
| Admissible path finding | 1 | Witness endpoints, continuity, graph scope, directed kind and original edge tuples checked against the literal graph. |
| Corresponding parameterized population queries | 1 | Equal SQL shape for distinct and equal graph/node values, distinct parameter names and actual native Int64 parameter values/types. |
| Admission during shortest-path search | 4 | Node-reference, node-data, edge-reference and edge-data predicates select the longer admissible literal route. |
| Required graph/source/target references | 4 | Required-reference failures precede an ordinary negative answer despite a rejected start; missing target is actually queried. |
| Rejected-start terminal outcomes | 3 | Population existence stays independent of admission; reachability is false and shortest path is NoRoute for the tested existing rejected start. |
| Untranslatable row-dependent predicates | 2 | Actual native translation failure identifies the method; client callback count remains zero. |
| Positive materialization observer control | 1 | Two separately owned databases each observe exactly one host construction and materialization from intentional entity reads; counters remain isolated. This is not a concurrent execution/race test. |

That complete 227-case native profile includes that subset and the following
test classes. These counts include parameterized executions, not extra
accepted IDs or blanket qualification of their subject areas.

| Native class/profile | Cases per engine | Executed scope and limit |
| --- | --- | --- |
| [Direct reads](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphDirectReadTests.cs) | 15 | Literal directed population, reachability, path and native parameter controls above. |
| [Traversal admission](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.cs) | 15 | The 14 admission/reference/observer cases above plus reuse of one captured-value query across two completed calls. |
| [Path witnesses and source continuation](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphPathExecutionTests.cs) | 56 | Literal directed/undirected/mixed Find/Shortest, typed parallel originals, orientation, self/isolated nodes and two full original-source pages with exact-budget EOF. |
| [Native identity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeIdentityTests.cs) | 10 | Selected composite scope/kind, converted case/accent keys and stored representatives, canonical Guid through physical long FK, named shared roots, shadow/field roles and conflicting original identity. |
| [Global filters](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphGlobalFilterTests.cs) | 5 | Named tenant/enabled filters on shared models and DbSet-property filter dependencies with actual InnoDB/MyISAM qualification; the separate pooled profile appears below. |
| [Selected backend matrix](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphReachabilityBackendTests.cs) | 19 | Four small literal route profiles, a 259-node/262-edge wide/deep graph on recursive/temporary/installed routes, eight observed recursion exclusions with productive workset fallback, opaque-expression Conditional inspection, warning and endpoint-corruption controls. |
| [Temporary worksets](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Worksets/GraphTemporaryWorksetTests.cs) | 16 | Productive distinct roles, bounded batches/native equality, stable SQL shape, no host commit, collision ownership, cancellation cleanup, pooled-session cleanup, unknown CREATE completion, zero-capacity and UTF8 helper-key boundaries. |
| [Installed worksets](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Worksets/GraphInstalledWorksetTests.cs) | 8 | Scoped operation ownership/deletion, rollback/disconnect, unknown owner-INSERT completion, missing transaction, actual PK drift and externally deleted owner disposition. |
| [Workset model parity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mapping/GraphWorksetModelTests.cs) | 2 | Actual schema, snapshot/generated bindings and ordinary/compiled native execution for selected temporary and installed composite profiles. |
| [Private operational conventions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mapping/GraphWorksetConventionTests.cs) | 3 | Host converter round trips, native private Guid/long/bool semantics, CTE header decoding and numeric frontier sequence. |
| [Read views](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphReadScopeTests.cs) | 13 | Previous view/transaction controls plus two same-running-search temporary/installed interference cases, overlap rejection before IO, native READ ONLY behavior and driver ChangeDatabase invalidation on a held physical session. |
| [Session/failure controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphSessionCleanupTests.cs) | 3 | Stale pool-rental cleanup, transaction revalidation before duplicate classification and absent participating direct-key values before canonical construction; actual joined-principal negatives appear below. |
| [Budget policy](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeBudgetTests.cs) | 27 | Exact caps/exploration/charges/elapsed/cleanup controls plus three public terminals canceled after closed admission, two Explore helper-claim cancellations and two original native READ ONLY Explore failures. |
| [Request qualification](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphQualificationTests.cs) | 3 | No-IO support inspection, unmapped data rejection before IO and HostNodes data admission. |
| [Temporal structural isolation](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalStructuralIsolationTests.cs) | 6 | Contains/reachability/shortest with and without calendar sources; exact eight calendar IDs and assertions are recorded below. |
| [Joined/projection/pooling profiles](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeQualificationGapTests.cs) | 9 | Three actual physical-long principal negatives before Guid results, five independently scoped/filtered HasEntity projections, and one pooled-context control spanning three rentals with current tenant/flag parameters. |
| [Native physical continuation](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeContinuationTests.cs) | 13 | Eight existing direct/frontier profiles plus direct cap8/9, frontier cap17/18 and one-record replacement-denial controls; exact order/charges/ownership, with OFFSET retained for the arbitrary-codec case. |
| [Global-converter model parity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mapping/GraphWorksetConventionParityTests.cs) | 2 | Actual snapshot and generated UseModel profiles with host long/bool/Guid converters, native private Header/OperationId/Sequence fields, recursive answers and frontier continuation. |
| [Physical workspace identity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Worksets/GraphWorksetPhysicalIdentityTests.cs) | 2 | Actual latin1 binary property identity overrides utf8mb4 model defaults; installed column-collation drift is qualified against physical source columns before claiming an operation. |

The additional
[foreign-budget control](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphForeignBudgetFailureTests.cs)
passed once per engine in that matrix. A real budget exception captured from
another execution is rethrown by a native reader interceptor; exploration
preserves the same exception rather than treating it as its own stop. Readers
close and the host transaction remains unchanged. This is a source-failure
provenance control, not another structural accepted ID.

The larger backend control checks literal forward/reverse answers and a
66-edge witness on each selected route, bounded helper portions and direct
physical-source pages. Eight separate exclusions cover source/global filters,
inheritance, shared tables, joined endpoints, work/state caps and self rules;
each observes no-IO Conditional inspection and actual temporary execution.
An opaque predicate remains Conditional with no callback or connection IO.
READ ONLY permits the tested CTE but rejects workspace attempts with native
1792 without changing the host transaction. Actual overlap and driver-reported
database-change controls reject reuse of an invalid read unit. The database
control calls the driver's ChangeDatabase API; arbitrary raw USE statements
and disabled schema tracking are not qualified by that result.

### Native continuation and diagnostic plan boundary

The [address query](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphAddressQuery.cs)
uses the complete ordered physical key on its native mapped columns. A
frontier additionally orders by `Current.Sequence` before that key. One copied
last position has counted retained ownership and is released on source
advance/cleanup; it is not an all-previous-keys buffer. Predeclared edge-only
Address roots apply the native range and compose with the ordinary filtered
EF source. Arbitrary codecs without a qualified stored/model/stored round
trip retain the stable OFFSET reference. These are internal traversal
positions, not the separate public result-page/seek-token contract.

Diagnostic EXPLAIN output on MariaDB 12.3.3 shows full-position primary-key
ranges for the tested composite, text and native-UUID cases. Binary/text-Guid
and frontier continuation show residual filtering and/or extra lookups rather
than a universal full-position range. EXPLAIN row estimates are not actual
runtime rows examined. Correct continuation and bounded returned batches do
not establish lower scan cost, universal optimizer behavior or a performance
winner; the full database/process footprint comparisons remain pending.

All 227 structural cases per engine were exercised again in the final matrix, but further mappings,
native charset/key-width or failure combinations still require their own
qualification. The accepted 127 groups, full atomic/native-calendar/native-journey work,
other providers and comparison families are not completed by these runs.
The checked-in local target and CLI default are observed; actual Rider GUI
execution remains untested.

Two new view controls pause one running temporary/installed search after B
is actually present in Visited and the reader/warning boundary is closed.
A separate context commits replacement of A-to-B by B-to-C; resuming that
same query returns false under the original host transaction. This adds a
running-search interference result to the earlier across-call control.

Seven public exploration cases preserve cancellation or the original native
failure rather than returning partial success: Explore, ExploreFind and
ExploreShortest cancel after an actual closed admission reader; Explore also
cancels after successful temporary CREATE or installed owner INSERT. Cleanup
touches only acquired state and preserves the caller token/host transaction.
Two Explore READ ONLY cases propagate the same native 1792 exception object.

Five continuation cases exercise lower and sufficient retained-state caps:
direct 8/9, frontier 17/18 and an actual address owner limited to one record.
Replacement denial preserves the old native bound until explicit disposal;
the controls check denied work/charges and zero retained ownership after
cleanup. These exact cases do not qualify every interleaving or cap setting.
See [D-030](../decisions/D-030-native-structural-reads-and-host-view-ownership.md),
[D-031](../decisions/D-031-typed-worksets-and-session-lifetimes.md),
[D-032](../decisions/D-032-native-reachability-path-qualification.md),
[D-033](../decisions/D-033-testcontainers-and-local-mariadb-default.md) and
[D-034](../decisions/D-034-stable-traversal-predicate-dependencies.md).

### Native writer read-basis and protection qualification

The 167-case-per-engine test-only writer profile accounts for 668 executions
in the earlier 1,580-case matrix. Every RV-01 through RV-18 probe has actual
selected-profile evidence on all four pinned engines; this does not mean
that every profile is safe for a writer or that a productive writer exists.
Proposed [D-035](../decisions/D-035-native-writer-read-basis-qualification.md)
records the complete outcome and qualification boundary.

| Writer qualification class | Cases per engine | Executed scope and limit |
| --- | --- | --- |
| [Read basis](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphWriterReadBasisTests.cs) | 123 | Default/OFF/ON old-RR, direct/mapped/derived reads, participation flips, new/deleted/own rows, key-only/semijoin negatives, stale independent Rules predicates, explicit native dependency control, typed/named reuse and separate ordinary EF compiled-query values. |
| [Source shapes](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphWriterSourceShapeTests.cs) | 21 | Scoped Guid/physical-long and converted composite identity, TPH, split/owned dependencies, TPT/TPC restriction and physical/MERGE/TEMPTABLE/UNDEFINED views with default or disabled derived merge. Six split/owned/TEMPTABLE profiles are explicitly unqualified. |
| [Protection and failure](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphWriterProtectionTests.cs) | 23 | Actual retained physical update/delete waits, covering-index negative, native 1020 whole-host abort/savepoint 1305, local1062 contrast, RC fresh statements/phantom, Serializable nested EXISTS/NOT EXISTS, shared/exclusive barriers and four observer/cleanup failure controls. |

The observed default innodb_snapshot_isolation is OFF on 10.11.19/11.4.13
and ON on 11.8.9/12.3.3. Explicit test-session OFF/ON branches are exercised
without a proposed library setting change. Flat OFF current roots return
committed payload/participation values; visited changed-row ON probes can
raise native 1020 and roll back the caller's prior sentinel. Its savepoint is
then gone (1305). The separate 1062 case preserves prior host writes after
savepoint rollback while its acquired physical lock remains held.

A locked node alone leaves the tested independent Rule predicates stale.
Split/owned aliases likewise read old dependent participation/data; split
physical protection does not make the alias current, while the separate owned
detail is unprotected. TEMPTABLE returns the old row and permits its competing
base-row update. The six negative profiles pass by asserting those unsafe
outcomes, not by granting writer eligibility. TPT/TPC reject FromSqlRaw before
SQL. Selected physical/MERGE/UNDEFINED and TPH OFF controls prove current
values and physical waits; they do not qualify arbitrary views or dependencies.

Actual full-row share/update controls block noncovered update/delete until
host end in RC/RR. In contrast, the tested key-only covering-index read permits
the payload update in both isolations on all four patches. RC observes new
statement values but permits the demonstrated nested-rule phantom;
Serializable protects the tested nested row/range. A graph barrier coordinates
its actual shared/exclusive competitors without refreshing an older RR view.

Lock diagnostics require the fixture's server-owned gate and a 125ms quiet
interval before the joined metadata read: the pinned engine cache refresh
condition is strictly more than 100ms since its last read. Native UInt64/ulong
thread parameters and CHAR-projected transaction IDs retain numeric join
identity. This is a test observation prerequisite, not a product lock, a
performance threshold or proof by elapsed delay; actual native wait rows and
competitor completion establish the result. Typed/named query captures change
only between completed calls, preserving accepted
[D-034](../decisions/D-034-stable-traversal-predicate-dependencies.md).

Productive adjacency/pair ownership, atomic mutations, lifecycle/ABA,
initialization/rebuild and all other-provider and comparison obligations
remain pending. These qualification executions change no accepted ledger ID
or calendar/atomic/journey status.

These component checks do not promote a complete GA/GX/GC group to passed.
Unfinished contract groups, numeric comparisons and untested provider
combinations retain their separate pending evidence requirements.

| Category | What it establishes | What it does not establish |
| --- | --- | --- |
| Contract/document review | Complete rule text, ownership and specified cases. | Executed behavior or provider support. |
| Compiler control | A selected typed API expression is accepted or rejected by the selected compiler. | Model validity, native SQL or runtime graph correctness. |
| Offline EF model/DDL | The inspected model, indexes and generated schema for its declared configuration. | Executed integrity, isolation, lock or cleanup behavior. |
| Semantic runtime test | The exact tested rule/algorithm and input. | All graphs, all option combinations or native provider behavior. |
| Native provider qualification | Executed server/driver/EF/mapping/route behavior. | Untested engine versions, routes or options. |
| Diagnostic experiment | Observed correctness/maintenance/resource results for prebound inputs. | Universal performance superiority or a hardware-independent pass threshold. |

A completed entry names the code/test or experiment, the command and
result, the effective versions and the qualified combination. Candidate
agreement alone is not an independent correctness oracle. Provider inquiry
and execution must share qualification rules; no support is inferred from
an installed package or advertised server feature.

## Original accepted groups

This section preserves the original per-ID checkpoint evidence. Its Pending
cells are historical bookkeeping, not current missing-function findings;
the current crosswalk links every
group to its current family proof without manufacturing individual passes.

The authoritative text, independent oracles and detailed GA/GX/GC cases are
in [D-005](../decisions/D-005-contract-and-acceptance-case-traceability.md).
Its 127 V groups preserve the accepted contract; its proposed technical
refinements retain their proposal status. There are 254 GA cases, 124 GX
interaction cases and 56 GC compiler controls: 434 distinct base cases.
Parameterizations create separate executions, not extra claimed passes.

| Group | Contract | Owner | Base cases | Evidence |
| --- | --- | --- | --- | --- |
| [V001](../decisions/D-005-contract-and-acceptance-case-traceability.md#v001----visibility-of-changes-to-queries) | Visibility of changes to queries | Host/Coordination | `GA-001P`, `GA-001N` | Pending. |
| [V002](../decisions/D-005-contract-and-acceptance-case-traceability.md#v002----automatic-index-and-migration-mapping) | Automatic index and migration mapping | Mapping/Provider | `GA-002P`, `GA-002N` | Pending. |
| [V003](../decisions/D-005-contract-and-acceptance-case-traceability.md#v003----storage-of-explicit-db-work-sets) | Storage of explicit DB work sets | Coordination/Provider | `GA-003P`, `GA-003N` | Pending. |
| [V004](../decisions/D-005-contract-and-acceptance-case-traceability.md#v004----comparison-of-the-basic-layout-of-direct-edges) | Comparison of the basic layout of direct edges | Domain algorithms/Provider | `GA-004P`, `GA-004N` | Pending. |
| [V005](../decisions/D-005-contract-and-acceptance-case-traceability.md#v005----numeric-types-and-arithmetic-rules) | Numeric types and arithmetic rules | Cost rules/Algorithms | `GA-005P`, `GA-005N` | Pending. |
| [V006](../decisions/D-005-contract-and-acceptance-case-traceability.md#v006----consumer-pauses-in-the-search-time-budget) | Consumer pauses in the search time budget | Budget/Coordination | `GA-006P`, `GA-006N` | Pending. |
| [V007](../decisions/D-005-contract-and-acceptance-case-traceability.md#v007----additional-public-partial-state-api) | Additional public partial-state API | Algorithms/Output | `GA-007P`, `GA-007N` | Pending. |
| [V008](../decisions/D-005-contract-and-acceptance-case-traceability.md#v008----resumability-of-exploratory-searches) | Resumability of exploratory searches | API/Coordination | `GA-008P`, `GA-008N` | Pending. |
| [V009](../decisions/D-005-contract-and-acceptance-case-traceability.md#v009----retrieval-and-assignment-of-generated-edge-identifiers-in-set-creation) | Retrieval and assignment of generated edge identifiers in set creation | Mutation/Provider | `GA-009P`, `GA-009N` | Pending. |
| [V010](../decisions/D-005-contract-and-acceptance-case-traceability.md#v010----invalid-and-empty-validity-intervals) | Invalid and empty validity intervals | Time foundations/Mapping | `GA-010P`, `GA-010N` | Pending. |
| [V011](../decisions/D-005-contract-and-acceptance-case-traceability.md#v011----limits-on-intermediate-waiting-times) | Limits on intermediate waiting times | Journey rules | `GA-011P`, `GA-011N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V012](../decisions/D-005-contract-and-acceptance-case-traceability.md#v012----storage-of-version-and-incarnation-proofs) | Storage of version and incarnation proofs | Mapping/Mutation | `GA-012P`, `GA-012N` | Pending. |
| [V013](../decisions/D-005-contract-and-acceptance-case-traceability.md#v013----value-codec-for-exported-seek-page-positions) | Value codec for exported seek page positions | Codecs/Output | `GA-013P`, `GA-013N` | Pending. |
| [V014](../decisions/D-005-contract-and-acceptance-case-traceability.md#v014----mariadb-default-precision-for-absolute-points-in-time) | MariaDB default precision for absolute points in time | Time mapping/Provider | `GA-014P`, `GA-014N` | Pending. |
| [V015](../decisions/D-005-contract-and-acceptance-case-traceability.md#v015----first-start-time-of-temporal-paths) | First start time of temporal paths | Journey rules | `GA-015P`, `GA-015N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V016](../decisions/D-005-contract-and-acceptance-case-traceability.md#v016----relationships-and-reachability) | Relationships and reachability | Graph foundations | `GA-016P`, `GA-016N` | Pending. |
| [V017](../decisions/D-005-contract-and-acceptance-case-traceability.md#v017----path-witness) | Path witness | Graph foundations/Output | `GA-017P`, `GA-017N` | Pending. |
| [V018](../decisions/D-005-contract-and-acceptance-case-traceability.md#v018----shortest-unweighted-path) | Shortest unweighted path | Domain algorithms | `GA-018P`, `GA-018N` | Pending. |
| [V019](../decisions/D-005-contract-and-acceptance-case-traceability.md#v019----weighted-paths) | Weighted paths | Cost rules/Algorithms | `GA-019P`, `GA-019N` | Pending. |
| [V020](../decisions/D-005-contract-and-acceptance-case-traceability.md#v020----interval-validity) | Interval validity | Temporal validity | `GA-020P`, `GA-020N` | Pending. |
| [V021](../decisions/D-005-contract-and-acceptance-case-traceability.md#v021----as-of-queries) | As-of queries | Temporal validity/Algorithms | `GA-021P`, `GA-021N` | Pending. |
| [V022](../decisions/D-005-contract-and-acceptance-case-traceability.md#v022----temporally-traversable-paths) | Temporally traversable paths | Journey rules/Algorithms | `GA-022P`, `GA-022N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V023](../decisions/D-005-contract-and-acceptance-case-traceability.md#v023----explicit-methods) | Explicit methods | API/Graph foundations | `GA-023P`, `GA-023N` | Pending. |
| [V024](../decisions/D-005-contract-and-acceptance-case-traceability.md#v024----ties-in-temporal-single-path-queries) | Ties in temporal single-path queries | Journey rules/Algorithms | `GA-024P`, `GA-024N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V025](../decisions/D-005-contract-and-acceptance-case-traceability.md#v025----shared-offsetseek-page-selection) | Shared offset/seek page selection | Pagination/Output | `GA-025P`, `GA-025N` | Pending. |
| [V026](../decisions/D-005-contract-and-acceptance-case-traceability.md#v026----physical-original-edge-reference-in-adjacency-data) | Physical original-edge reference in adjacency data | Mapping/Provider | `GA-026P`, `GA-026N` | Pending. |
| [V027](../decisions/D-005-contract-and-acceptance-case-traceability.md#v027----physical-node-references-in-adjacency-data) | Physical node references in adjacency data | Mapping/Provider | `GA-027P`, `GA-027N` | Pending. |
| [V028](../decisions/D-005-contract-and-acceptance-case-traceability.md#v028----state-reduction-in-time-dependent-journey-searches) | State reduction in time-dependent journey searches | Journey algorithms | `GA-028P`, `GA-028N` | Core P/N and bounded cost/maintenance checked; broader comparison/native journey retained. [Scope](#accepted-case-boundary). |
| [V029](../decisions/D-005-contract-and-acceptance-case-traceability.md#v029----state-layout-of-structural-db-work-sets) | State layout of structural DB work sets | Domain algorithms/Provider | `GA-029P`, `GA-029N` | Pending. |
| [V030](../decisions/D-005-contract-and-acceptance-case-traceability.md#v030----forms-of-time-dependent-duration-profiles) | Forms of time-dependent duration profiles | Journey rules | `GA-030P`, `GA-030N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V031](../decisions/D-005-contract-and-acceptance-case-traceability.md#v031----kinds-of-operational-search-budgets) | Kinds of operational search budgets | Budget/Coordination | `GA-031P`, `GA-031N` | Pending. |
| [V032](../decisions/D-005-contract-and-acceptance-case-traceability.md#v032----input-sources-for-edge-creation-as-a-set) | Input sources for edge creation as a set | Mutation/Provider | `GA-032P`, `GA-032N` | Pending. |
| [V033](../decisions/D-005-contract-and-acceptance-case-traceability.md#v033----self-reachability) | Self-reachability | Core/Queries | `GA-033P`, `GA-033N` | Pending. |
| [V034](../decisions/D-005-contract-and-acceptance-case-traceability.md#v034----self-loops) | Self-loops | Core/Mutations and model validation | `GA-034P`, `GA-034N` | Pending. |
| [V035](../decisions/D-005-contract-and-acceptance-case-traceability.md#v035----parallel-edges) | Parallel edges | Core/Mutations | `GA-035P`, `GA-035N` | Pending. |
| [V036](../decisions/D-005-contract-and-acceptance-case-traceability.md#v036----coexistence) | Coexistence | Core/Identity and mutations | `GA-036P`, `GA-036N` | Pending. |
| [V037](../decisions/D-005-contract-and-acceptance-case-traceability.md#v037----edge-identity) | Edge identity | Core/Identity | `GA-037P`, `GA-037N` | Pending. |
| [V038](../decisions/D-005-contract-and-acceptance-case-traceability.md#v038----edge-data) | Edge data | Core/Edge data and mapping | `GA-038P`, `GA-038N` | Pending. |
| [V039](../decisions/D-005-contract-and-acceptance-case-traceability.md#v039----presence-and-repetition) | Presence and repetition | Mutations/Presence contract | `GA-039P`, `GA-039N` | Pending. |
| [V040](../decisions/D-005-contract-and-acceptance-case-traceability.md#v040----structural-changes) | Structural changes | Mutations/Relationship replacement | `GA-040P`, `GA-040N` | Pending. |
| [V041](../decisions/D-005-contract-and-acceptance-case-traceability.md#v041----mutations) | Mutations | Mutations/Operation inspection | `GA-041P`, `GA-041N` | Pending. |
| [V042](../decisions/D-005-contract-and-acceptance-case-traceability.md#v042----preconditions) | Preconditions | Mutations/Preconditions and Host proofs | `GA-042P`, `GA-042N` | Pending. |
| [V043](../decisions/D-005-contract-and-acceptance-case-traceability.md#v043----node-removal) | Node removal | Participation/Node removal | `GA-043P`, `GA-043N` | Pending. |
| [V044](../decisions/D-005-contract-and-acceptance-case-traceability.md#v044----write-path) | Write path | Host integration/Controlled write path | `GA-044P`, `GA-044N` | Pending. |
| [V045](../decisions/D-005-contract-and-acceptance-case-traceability.md#v045----uniqueness-of-undirected-simple-edges) | Uniqueness of undirected simple edges | Storage/Adjacency guard and rebuild | `GA-045P`, `GA-045N` | Pending. |
| [V046](../decisions/D-005-contract-and-acceptance-case-traceability.md#v046----unbounded-validity) | Unbounded validity | Temporal validity/Intervals | `GA-046P`, `GA-046N` | Pending. |
| [V047](../decisions/D-005-contract-and-acceptance-case-traceability.md#v047----responsibility-boundaries) | Responsibility boundaries | Architecture/Core and time domains | `GA-047P`, `GA-047N` | Pending. |
| [V048](../decisions/D-005-contract-and-acceptance-case-traceability.md#v048----filter-role-for-search-space-and-output) | Filter role for search space and output | Queries/Traversal and output | `GA-048P`, `GA-048N` | Pending. |
| [V049](../decisions/D-005-contract-and-acceptance-case-traceability.md#v049----native-rule-language-for-recurrence-sources) | Native rule language for recurrence sources | Temporal validity/Recurrence rules | `GA-049P`, `GA-049N` | Pending. |
| [V050](../decisions/D-005-contract-and-acceptance-case-traceability.md#v050----one-or-more-validity-intervals-per-edge) | One or more validity intervals per edge | Temporal validity/Mapping | `GA-050P`, `GA-050N` | Pending. |
| [V051](../decisions/D-005-contract-and-acceptance-case-traceability.md#v051----search-direction-in-source-target-queries) | Search direction in source-target queries | Static pair search/Search direction | `GA-051P`, `GA-051N` | Pending. |
| [V052](../decisions/D-005-contract-and-acceptance-case-traceability.md#v052----default-ordering-of-paginated-node-sets) | Default ordering of paginated node sets | Pagination/Ordering and mapping | `GA-052P`, `GA-052N` | Pending. |
| [V053](../decisions/D-005-contract-and-acceptance-case-traceability.md#v053----technical-target-relevance-of-signed-static-pair-queries) | Technical target relevance of signed static pair queries | Signed pair queries/Target relevance | `GA-053P`, `GA-053N` | Pending. |
| [V054](../decisions/D-005-contract-and-acceptance-case-traceability.md#v054----sources-of-temporal-edge-traversal-durations) | Sources of temporal edge traversal durations | Journey/Duration sources | `GA-054P`, `GA-054N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V055](../decisions/D-005-contract-and-acceptance-case-traceability.md#v055----demand-and-prefetch-of-edge-projections) | Demand and prefetch of edge projections | Execution/Edge projections | `GA-055P`, `GA-055N` | Pending. |
| [V056](../decisions/D-005-contract-and-acceptance-case-traceability.md#v056----output-of-exploratory-search-states) | Output of exploratory search states | Queries/Exploratory output | `GA-056P`, `GA-056N` | Pending. |
| [V057](../decisions/D-005-contract-and-acceptance-case-traceability.md#v057----domain-outcomes-of-pathoptimization-queries) | Domain outcomes of path/optimization queries | Queries/Domain results | `GA-057P`, `GA-057N` | Pending. |
| [V058](../decisions/D-005-contract-and-acceptance-case-traceability.md#v058----structural-role-of-domain-edge-kinds) | Structural role of domain edge kinds | Core/Edge data and traversal | `GA-058P`, `GA-058N` | Pending. |
| [V059](../decisions/D-005-contract-and-acceptance-case-traceability.md#v059----storage-and-reconstruction-of-path-witnesses) | Storage and reconstruction of path witnesses | Paths/Predecessors and reconstruction | `GA-059P`, `GA-059N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V060](../decisions/D-005-contract-and-acceptance-case-traceability.md#v060----interval-boundaries) | Interval boundaries | Temporal validity/Interval algebra | `GA-060P`, `GA-060N` | Pending. |
| [V061](../decisions/D-005-contract-and-acceptance-case-traceability.md#v061----public-capability-inquiry) | Public capability inquiry | Capabilities/Provider mapping request | `GA-061P`, `GA-061N` | Pending. |
| [V062](../decisions/D-005-contract-and-acceptance-case-traceability.md#v062----adjacency-guard-rebuild-procedures) | Adjacency guard rebuild procedures | Maintenance/Adjacency rebuild | `GA-062P`, `GA-062N` | Pending. |
| [V063](../decisions/D-005-contract-and-acceptance-case-traceability.md#v063----updating-tracked-host-instances) | Updating tracked host instances | Host integration/Change Tracker | `GA-063P`, `GA-063N` | Pending. |
| [V064](../decisions/D-005-contract-and-acceptance-case-traceability.md#v064----native-runtime-diagnostics) | Native runtime diagnostics | Diagnostics/Host integration | `GA-064P`, `GA-064N` | Pending. |
| [V065](../decisions/D-005-contract-and-acceptance-case-traceability.md#v065----tracking-of-host-entity-outputs) | Tracking of host entity outputs | Queries/Host entity projection | `GA-065P`, `GA-065N` | Pending. |
| [V066](../decisions/D-005-contract-and-acceptance-case-traceability.md#v066----value-range-of-temporal-edge-traversal-durations) | Value range of temporal edge traversal durations | Journey/Duration validation | `GA-066P`, `GA-066N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V067](../decisions/D-005-contract-and-acceptance-case-traceability.md#v067----journey-time-arithmetic-in-the-instant-profile) | Journey time arithmetic in the instant profile | Journey/Exact tick arithmetic | `GA-067P`, `GA-067N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V068](../decisions/D-005-contract-and-acceptance-case-traceability.md#v068----local-input-form-for-edge-sets) | Local input form for edge sets | Mutations/Sequential input | `GA-068P`, `GA-068N` | Pending. |
| [V069](../decisions/D-005-contract-and-acceptance-case-traceability.md#v069----unknown-required-starttarget-nodes) | Unknown required start/target nodes | References/Required input nodes | `GA-069P`, `GA-069N` | Pending. |
| [V070](../decisions/D-005-contract-and-acceptance-case-traceability.md#v070----default-storage-type-for-absolute-instants-in-mariadb) | Default storage type for absolute instants in MariaDB | Mapping/Instants and provider | `GA-070P`, `GA-070N` | Pending. |
| [V071](../decisions/D-005-contract-and-acceptance-case-traceability.md#v071----existential-filters-over-reachability-sets) | Existential filters over reachability sets | Queries/Existence filters and pairs | `GA-071P`, `GA-071N` | Pending. |
| [V072](../decisions/D-005-contract-and-acceptance-case-traceability.md#v072----domain-time-model) | Domain time model | Time model/Input mapping | `GA-072P`, `GA-072N` | Pending. |
| [V073](../decisions/D-005-contract-and-acceptance-case-traceability.md#v073----maintaining-the-prioritized-search-frontier) | Maintaining the prioritized search frontier | Search frontier/Priority management | `GA-073P`, `GA-073N` | Pending. |
| [V074](../decisions/D-005-contract-and-acceptance-case-traceability.md#v074----unspecified-query-values-not-already-interpreted) | Unspecified query values not already interpreted | Time model/Unspecified and Host converter | `GA-074P`, `GA-074N` | Pending. |
| [V075](../decisions/D-005-contract-and-acceptance-case-traceability.md#v075----coverage-and-unique-duration) | Coverage and unique duration | Journey/Duration profile coverage | `GA-075P`, `GA-075N` | Core P and N gap/conflict checked; atomic N and native journey pending. [Scope](#accepted-case-boundary). |
| [V076](../decisions/D-005-contract-and-acceptance-case-traceability.md#v076----zero-remaining-time-windows) | Zero remaining time windows | Temporal validity/Empty window set | `GA-076P`, `GA-076N` | Pending. |
| [V077](../decisions/D-005-contract-and-acceptance-case-traceability.md#v077----queries-without-a-specified-as-of-instant) | Queries without a specified as-of instant | Queries/Time reference at entry | `GA-077P`, `GA-077N` | Pending. |
| [V078](../decisions/D-005-contract-and-acceptance-case-traceability.md#v078----overlapping-and-adjoining-time-windows) | Overlapping and adjoining time windows | Temporal validity/Normal form | `GA-078P`, `GA-078N` | Pending. |
| [V079](../decisions/D-005-contract-and-acceptance-case-traceability.md#v079----concurrency-control-for-normal-graph-writes) | Concurrency control for normal graph writes | Mutations/Concurrency and coordination | `GA-079P`, `GA-079N` | Pending. |
| [V080](../decisions/D-005-contract-and-acceptance-case-traceability.md#v080----consistency-between-pages) | Consistency between pages | Pagination/Live and Host read view | `GA-080P`, `GA-080N` | Pending. |
| [V081](../decisions/D-005-contract-and-acceptance-case-traceability.md#v081----joint-execution-of-page-and-requested-exact-count) | Joint execution of page and requested exact count | Pagination/Page and count | `GA-081P`, `GA-081N` | Pending. |
| [V082](../decisions/D-005-contract-and-acceptance-case-traceability.md#v082----execution-of-structural-reachability-sets) | Execution of structural reachability sets | Execution/Structural sets | `GA-082P`, `GA-082N` | Pending. |
| [V083](../decisions/D-005-contract-and-acceptance-case-traceability.md#v083----generic-graph-access-and-key-type-binding) | Generic graph access and key type binding | Public API/GraphAccess and types | `GA-083P`, `GA-083N` | Pending. |
| [V084](../decisions/D-005-contract-and-acceptance-case-traceability.md#v084----node-model) | Node model | Node model/Host mapping | `GA-084P`, `GA-084N` | Pending. |
| [V085](../decisions/D-005-contract-and-acceptance-case-traceability.md#v085----node-population) | Node population | Participation/Population definition | `GA-085P`, `GA-085N` | Pending. |
| [V086](../decisions/D-005-contract-and-acceptance-case-traceability.md#v086----keys) | Keys | Identity/Canonical domains | `GA-086P`, `GA-086N` | Pending. |
| [V087](../decisions/D-005-contract-and-acceptance-case-traceability.md#v087----key-forms) | Key forms | Identity/Key shapes and provider | `GA-087P`, `GA-087N` | Pending. |
| [V088](../decisions/D-005-contract-and-acceptance-case-traceability.md#v088----graph-contexts) | Graph contexts | Contexts/Instance binding | `GA-088P`, `GA-088N` | Pending. |
| [V089](../decisions/D-005-contract-and-acceptance-case-traceability.md#v089----clearing-and-terminating-entire-graph-instances) | Clearing and terminating entire graph instances | Lifecycle/Host coordination | `GA-089P`, `GA-089N` | Pending. |
| [V090](../decisions/D-005-contract-and-acceptance-case-traceability.md#v090----input-preparation-for-atomic-edge-set-creation) | Input preparation for atomic edge set creation | Mutations/Input staging | `GA-090P`, `GA-090N` | Pending. |
| [V091](../decisions/D-005-contract-and-acceptance-case-traceability.md#v091----minimum-journey-duration) | Minimum journey duration | Journey/Duration objective | `GA-091P`, `GA-091N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V092](../decisions/D-005-contract-and-acceptance-case-traceability.md#v092----waiting-at-intermediate-nodes) | Waiting at intermediate nodes | Journey/Waiting | `GA-092P`, `GA-092N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V093](../decisions/D-005-contract-and-acceptance-case-traceability.md#v093----default-scope-of-mutation-returns) | Default scope of mutation returns | Mutations/Results and deltas | `GA-093P`, `GA-093N` | Pending. |
| [V094](../decisions/D-005-contract-and-acceptance-case-traceability.md#v094----time-window-mutations) | Time window mutations | Temporal validity/Window operations | `GA-094P`, `GA-094N` | Pending. |
| [V095](../decisions/D-005-contract-and-acceptance-case-traceability.md#v095----ties-for-weighted-single-paths) | Ties for weighted single paths | Weighted paths/Ties | `GA-095P`, `GA-095N` | Pending. |
| [V096](../decisions/D-005-contract-and-acceptance-case-traceability.md#v096----responsibility-for-automatic-retries) | Responsibility for automatic retries | Host integration/Retries | `GA-096P`, `GA-096N` | Pending. |
| [V097](../decisions/D-005-contract-and-acceptance-case-traceability.md#v097----total-count-for-page-queries) | Total count for page queries | Pagination/Total count | `GA-097P`, `GA-097N` | Pending. |
| [V098](../decisions/D-005-contract-and-acceptance-case-traceability.md#v098----maintenance-access) | Maintenance access | Maintenance/Validation preview execution | `GA-098P`, `GA-098N` | Pending. |
| [V099](../decisions/D-005-contract-and-acceptance-case-traceability.md#v099----missing-effective-weights) | Missing effective weights | Weights/Cost mapping | `GA-099P`, `GA-099N` | Pending. |
| [V100](../decisions/D-005-contract-and-acceptance-case-traceability.md#v100----default-for-persistent-reachability-derived-data) | Default for persistent reachability derived data | Core/Derivations | `GA-100P`, `GA-100N` | Pending. |
| [V101](../decisions/D-005-contract-and-acceptance-case-traceability.md#v101----initial-state-of-requested-reachability-deltas) | Initial state of requested reachability deltas | Mutations/Initial delta view | `GA-101P`, `GA-101N` | Pending. |
| [V102](../decisions/D-005-contract-and-acceptance-case-traceability.md#v102----recurring-schedules-and-additional-conditions) | Recurring schedules and additional conditions | Temporal validity/Declarative extensions | `GA-102P`, `GA-102N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V103](../decisions/D-005-contract-and-acceptance-case-traceability.md#v103----rollback-boundary-of-failed-graph-mutations) | Rollback boundary of failed graph mutations | Host integration/Rollback | `GA-103P`, `GA-103N` | Pending. |
| [V104](../decisions/D-005-contract-and-acceptance-case-traceability.md#v104----definition-and-instance-binding) | Definition and instance binding | API/Definition and instance binding | `GA-104P`, `GA-104N` | Pending. |
| [V105](../decisions/D-005-contract-and-acceptance-case-traceability.md#v105----reference-solver-for-signed-static-pair-queries) | Reference solver for signed static pair queries | Signed paths/Reference solver | `GA-105P`, `GA-105N` | Pending. |
| [V106](../decisions/D-005-contract-and-acceptance-case-traceability.md#v106----finer-net-time-values) | Finer .NET time values | Time model/Precision mapping | `GA-106P`, `GA-106N` | Pending. |
| [V107](../decisions/D-005-contract-and-acceptance-case-traceability.md#v107----graph-kind-when-omitted) | Graph kind when omitted | Definition/Graph kind | `GA-107P`, `GA-107N` | Pending. |
| [V108](../decisions/D-005-contract-and-acceptance-case-traceability.md#v108----explicit-atomic-mutation-groups-with-net-delta) | Explicit atomic mutation groups with net delta | Mutations/Atomic groups | `GA-108P`, `GA-108N` | Pending. |
| [V109](../decisions/D-005-contract-and-acceptance-case-traceability.md#v109----lifetime-of-delta-handoff) | Lifetime of delta handoff | Mutations/Delta source and lifetime | `GA-109P`, `GA-109N` | Pending. |
| [V110](../decisions/D-005-contract-and-acceptance-case-traceability.md#v110----edge-creation-input) | Edge creation input | Mutations/Typed creation values | `GA-110P`, `GA-110N` | Pending. |
| [V111](../decisions/D-005-contract-and-acceptance-case-traceability.md#v111----default-content-of-node-sets) | Default content of node sets | Queries/Result projections | `GA-111P`, `GA-111N` | Pending. |
| [V112](../decisions/D-005-contract-and-acceptance-case-traceability.md#v112----temporal-upper-bounds-for-paths) | Temporal upper bounds for paths | Journey/Temporal upper bounds | `GA-112P`, `GA-112N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V113](../decisions/D-005-contract-and-acceptance-case-traceability.md#v113----changing-graph-kind-with-existing-data) | Changing graph kind with existing data | Definition/Planned migration | `GA-113P`, `GA-113N` | Pending. |
| [V114](../decisions/D-005-contract-and-acceptance-case-traceability.md#v114----time-types-and-dateonly-scope) | Time types and DateOnly scope | Time model/Unification | `GA-114P`, `GA-114N` | Pending. |
| [V115](../decisions/D-005-contract-and-acceptance-case-traceability.md#v115----fifo-for-time-dependent-duration-profiles) | FIFO for time-dependent duration profiles | Journey/FIFO guarantee | `GA-115P`, `GA-115N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V116](../decisions/D-005-contract-and-acceptance-case-traceability.md#v116----public-reporting-of-domain-mutation-rejections) | Public reporting of domain mutation rejections | Mutations/Rejections and failures | `GA-116P`, `GA-116N` | Pending. |
| [V117](../decisions/D-005-contract-and-acceptance-case-traceability.md#v117----role-mapping) | Role mapping | Mapping/Roles and EF metadata | `GA-117P`, `GA-117N` | Pending. |
| [V118](../decisions/D-005-contract-and-acceptance-case-traceability.md#v118----custom-time-conversion) | Custom time conversion | Time model/Optional input rule | `GA-118P`, `GA-118N` | Pending. |
| [V119](../decisions/D-005-contract-and-acceptance-case-traceability.md#v119----edgeless-temporal-self-proof) | Edgeless temporal self-proof | Journey/Already at the target | `GA-119P`, `GA-119N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V120](../decisions/D-005-contract-and-acceptance-case-traceability.md#v120----origin-of-operational-search-limits) | Origin of operational search limits | Host integration/Budget policy | `GA-120P`, `GA-120N` | Pending. |
| [V121](../decisions/D-005-contract-and-acceptance-case-traceability.md#v121----availability-during-traversal) | Availability during traversal | Journey/Departure and traversal validity | `GA-121P`, `GA-121N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V122](../decisions/D-005-contract-and-acceptance-case-traceability.md#v122----assignment-of-logical-multiedge-identifiers) | Assignment of logical multiedge identifiers | Mutations/Multiedge generation | `GA-122P`, `GA-122N` | Pending. |
| [V123](../decisions/D-005-contract-and-acceptance-case-traceability.md#v123----internal-exact-representation-of-cost-sums) | Internal exact representation of cost sums | Weights/Exact accumulators | `GA-123P`, `GA-123N` | Pending. |
| [V124](../decisions/D-005-contract-and-acceptance-case-traceability.md#v124----repetitions-in-temporal-journeys) | Repetitions in temporal journeys | Journey/Repetitions | `GA-124P`, `GA-124N` | Core P/N checked; native journey pending. [Scope](#accepted-case-boundary). |
| [V125](../decisions/D-005-contract-and-acceptance-case-traceability.md#v125----sign-of-edge-weights) | Sign of edge weights | Weights/Value range | `GA-125P`, `GA-125N` | Pending. |
| [V126](../decisions/D-005-contract-and-acceptance-case-traceability.md#v126----identity-and-structural-roles) | Identity and structural roles | Mapping/Structural roles and components | `GA-126P`, `GA-126N` | Pending. |
| [V127](../decisions/D-005-contract-and-acceptance-case-traceability.md#v127----read-basis-for-multi-command-graph-queries) | Read basis for multi-command graph queries | Host integration/Coherent read basis | `GA-127P`, `GA-127N` | Pending. |

## Interaction cases

The Evidence column below retains the historical per-ID checkpoint. Current
implemented interaction families and native/public execution are recorded in
[the current proof table](#step-7-current-qualification); an old Pending cell
is not a statement that the present implementation lacks that interaction.

These cases retain the independent expectation in D-005. Their headings
provide the canonical fixture and Arrange/Act/Assert definition.

| Case | Subject | Evidence |
| --- | --- | --- |
| [GX-REFL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-refl----explicit-self-inclusion) | Explicit self-inclusion | Pending. |
| [GX-BIDIRECT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-bidirect----bidirectional-as-two-directed-edges) | Bidirectional as two directed edges | Pending. |
| [GX-MIXED](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-mixed----all-three-signatures-coexist) | All three signatures coexist | Pending. |
| [GX-MULTIDATA](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-multidata----independent-parallel-data) | Independent parallel data | Pending. |
| [GX-NOOP-PRE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-noop-pre----no-op-checks-preconditions) | No-op checks preconditions | Pending. |
| [GX-NULL-PRESENCE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-null-presence----explicit-null-matches) | Explicit null matches | Pending. |
| [GX-DETACH-FAIL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-detach-fail----detach-rolls-back-everything) | Detach rolls back everything | Pending. |
| [GX-CONTROLLED-WRITER](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-controlled-writer----host-writer-maintains-sidecar) | Host writer maintains sidecar | Pending. |
| [GX-UNBOUND](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-unbound----unbounded-on-both-sides) | Unbounded on both sides | Pending. |
| [GX-INTERVAL-EMPTY](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-interval-empty----originally-empty) | Originally empty | Pending. |
| [GX-INTERVAL-COLLAPSE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-interval-collapse----normalization-collapse) | Normalization collapse | Pending. |
| [GX-DECIMAL-EXACT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-decimal-exact----decimal-without-binary-float) | Decimal without binary float | Pending. |
| [GX-DECIMAL-OVERFLOW](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-decimal-overflow----unrepresentable-winner) | Unrepresentable winner | Pending. |
| [GX-COST-NEGATIVE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-cost-negative----signed-finite-winner) | Signed finite winner | Pending. |
| [GX-COST-SELFNEG](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-cost-selfneg----negative-cycle-with-self-as-target) | Negative cycle with self as target | Pending. |
| [GX-COST-FINALTIE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-cost-finaltie----no-canonical-selection-promised) | No canonical selection promised | Pending. |
| [GX-FORWARD](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-forward----forward-set) | Forward set | Pending. |
| [GX-REVERSE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-reverse----reverse-set) | Reverse set | Pending. |
| [GX-CANREACH](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-canreach----directed-boolean-reachability) | Directed Boolean reachability | Pending. |
| [GX-NO-REVERSE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-no-reverse----direction-preserved) | Direction preserved | Pending. |
| [GX-SEEK-FWD](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-seek-fwd----forward-seek) | Forward seek | Pending. |
| [GX-SEEK-REV](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-seek-rev----reverse-seek) | Reverse seek | Pending. |
| [GX-PAGE-TIE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-page-tie----same-sort-value-at-page-boundary) | Same sort value at page boundary | Pending. |
| [GX-CODEC-BIND](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-codec-bind----different-binding) | Different binding | Pending. |
| [GX-CODEC-DUP](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-codec-dup----duplicate-codec-fields) | Duplicate codec fields | Pending. |
| [GX-CODEC-SIZE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-codec-size----codec-limit) | Codec limit | Pending. |
| [GX-EDGE-ORIGIN-DELETE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-edge-origin-delete----remove-a-compact-edge-selectively) | Remove a compact edge selectively | Pending. |
| [GX-FASTEST](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-fastest----minimum-duration-as-an-independent-objective) | Minimum duration as an independent objective | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-STARTONLY](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-startonly----availability-only-at-the-start) | Availability only at the start | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-CONTINUOUS-GAP](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-continuous-gap----traversal-across-an-actual-gap) | Traversal across an actual gap | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-ZERO-AT-END](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-zero-at-end----zero-duration-requires-an-allowed-start) | Zero duration requires an allowed start | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-DURATION-MISSING](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-duration-missing----missing-is-not-zero) | Missing is not zero | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-DURATION-SOURCES-CONSTANT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-duration-sources-constant----shared-constant-duration) | Shared constant duration | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-DURATION-SOURCES-FIXED](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-duration-sources-fixed----fixed-duration-per-edge) | Fixed duration per edge | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-PROFILE-EQUAL-OVERLAP](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-profile-equal-overlap----equal-redundant-profiles) | Equal redundant profiles | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-PROFILE-ATOMIC](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-profile-atomic----joint-valid-final-state) | Joint valid final state | Pending atomic end-state and rollback; core gap/conflict checks do not complete it. [Scope](#accepted-case-boundary). |
| [GX-FIFO-CONSTANT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-fifo-constant----constant-fifo-guarantee) | Constant FIFO guarantee | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-TICK-ONCE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-tick-once----round-once-per-traversal) | Round once per traversal | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-FASTEST-TIE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-fastest-tie----break-duration-ties-by-hops) | Break duration ties by hops | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-JOURNEY-FINALTIE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-journey-finaltie----remaining-timehop-tie) | Remaining time/hop tie | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-WAIT-STOP-FAIL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-wait-stop-fail----maximum-stay-exceeded) | Maximum stay exceeded | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-WAIT-TOTAL-EQ](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-wait-total-eq----inclusive-total-budget) | Inclusive total budget | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-WAIT-VISIT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-wait-visit----stay-limited-per-actual-visit) | Stay limited per actual visit | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-WAIT-TOTAL-NORESET](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-wait-total-noreset----preserve-the-total-budget-on-return) | Preserve the total budget on return | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-DEPART-DEADLINE-FAIL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-depart-deadline-fail----independent-departure-deadline) | Independent departure deadline | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-ARRIVAL-DEADLINE-FAIL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-arrival-deadline-fail----independent-arrival-deadline) | Independent arrival deadline | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-NO-HIDDEN-HORIZON](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-no-hidden-horizon----no-mandatory-arrival-deadline) | No mandatory arrival deadline | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-SELF-MISSING](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-self-missing----a-self-target-must-exist) | A self-target must exist | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-SELF-CONTEXT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-self-context----a-self-target-must-preserve-context) | A self-target must preserve context | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-CORE-NO-TIME](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-core-no-time----a-timeless-graph-stays-lean) | A timeless graph stays lean | Core/native structural isolation checked; native journey pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-RECURRENCE-BOUNDS](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-recurrence-bounds----bounded-periodic-source) | Bounded periodic source | Core selection/bounds checked; mapped native consumer pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-RECURRENCE-TEXT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-recurrence-text----no-implicit-rfc5545) | No implicit RFC5545 | Typed declarations present; text-adapter/compiler scope pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-ASOF-EXACT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-asof-exact----fine-grained-point-in-time-query) | Fine-grained point-in-time query | Pending. |
| [GX-UTC-NOW](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-utc-now----accept-ordinary-utc-queries) | Accept ordinary UTC queries | Pending. |
| [GX-OUTPUT-FILTER](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-output-filter----an-output-filter-does-not-change-a-path) | An output filter does not change a path | Pending. |
| [GX-EXISTS-SELF](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-exists-self----existential-self-pairs) | Existential self-pairs | Pending. |
| [GX-WORK-DIRECTION](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-work-direction----count-transitions-by-direction) | Count transitions by direction | Core two-direction/projection controls checked; optimized/native prefetch retained. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-WORK-RETRY](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-work-retry----a-repeated-check-counts-again) | A repeated check counts again | Core repeated-state attempt checked; other consumer scopes retained. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-RETAIN-ALIAS](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-retain-alias----do-not-count-an-alias-twice) | Do not count an alias twice | Core arena/parent aliases checked; provider scope retained. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-RETAIN-COPY](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-retain-copy----count-actual-copies) | Count actual copies | Core real-copy overlap checked; writer copies pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-RETAIN-ALL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-retain-all----count-all-required-kinds) | Count all required kinds | Core real roles checked; original native working-row scope retained. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-BUDGET-SHARED](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-budget-shared----phases-share-limits) | Phases share limits | Core subphase sharing checked; native operations retain qualification. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-BUDGET-RELEASE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-budget-release----reservation-and-release) | Reservation and release | Core capacity reuse checked; native lifecycle scope retained. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-BUDGET-TIME-ONLY](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-budget-time-only----time-independent-of-the-work-measure) | Time independent of the work measure | Core controlled clock/pause checked; no hard return-time guarantee. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-DEFAULT-MERGE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-default-merge----repeated-host-configuration) | Repeated host configuration | Pending. |
| [GX-CAP-EFFECTIVE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-cap-effective----clamp-to-the-host-upper-limit) | Clamp to the host upper limit | Pending. |
| [GX-MODEL-ISOLATE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-model-isolate----metadata-ownership-without-the-first-instance) | Metadata ownership without the first instance | Pending. |
| [GX-MODEL-VARIANT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-model-variant----separate-actual-models) | Separate actual models | Pending. |
| [GX-PRIVATE-CONFLICT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-private-conflict----conflicting-privatehost-roles) | Conflicting private/host roles | Pending. |
| [GX-PRIVATE-INCOMPLETE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-private-incomplete----incomplete-private-proof) | Incomplete private proof | Pending. |
| [GX-PRIVATE-INIT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-private-init----initialize-missing-proof-addresses) | Initialize missing proof addresses | Pending. |
| [GX-PRIVATE-INIT-UNSAFE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-private-init-unsafe----do-not-reinvent-a-damaged-proof) | Do not reinvent a damaged proof | Pending. |
| [GX-PRIVATE-FIXED](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-private-fixed----fixed-instance-without-a-host-entity) | Fixed instance without a host entity | Pending. |
| [GX-BATCH-ROW](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-row----exact-row-target-and-lookahead) | Exact row target and lookahead | Pending. |
| [GX-BATCH-PAYLOAD](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-payload----payload-rather-than-row-count-alone) | Payload rather than row count alone | Pending. |
| [GX-BATCH-PARAM](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-param----independent-parameter-limit) | Independent parameter limit | Pending. |
| [GX-BATCH-LARGE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-large----large-valid-single-item) | Large valid single item | Pending. |
| [GX-BATCH-NATIVE-FAIL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-native-fail----item-not-natively-representable) | Item not natively representable | Pending. |
| [GX-BATCH-SEMANTIC](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-semantic----duplicates-across-a-batch-boundary) | Duplicates across a batch boundary | Pending. |
| [GX-BATCH-CONFLICT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-conflict----explicit-data-conflicts-across-batches) | Explicit data conflicts across batches | Pending. |
| [GX-BATCH-CREATE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-batch-create----equal-create-contributions-remain-independent) | Equal Create contributions remain independent | Pending. |
| [GX-INPUT-DISPOSE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-input-dispose----failure-only-at-source-disposal) | Failure only at source disposal | Pending. |
| [GX-INPUT-CANCEL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-input-cancel----cancellation-between-batches) | Cancellation between batches | Pending. |
| [GX-INPUT-BORROW](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-input-borrow----borrowed-reused-buffer) | Borrowed reused buffer | Core synchronous borrowing checked; mutation codecs pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-ASYNC-OWNER](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-async-owner----return-to-the-pool-after-the-last-owner) | Return to the pool after the last owner | Core awaited ownership checked; host encoding/correlation pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-READER-SOURCE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-reader-source----reader-boundary-on-the-host-connection) | Reader boundary on the host connection | Core cursor lifetime checked; host writer staging pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-STREAM-EARLY](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-stream-early----early-consumer-completion) | Early consumer completion | Pending. |
| [GX-STREAM-DOUBLE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-stream-double----no-parallel-enumeration-on-the-same-scope) | No parallel enumeration on the same scope | Pending. |
| [GX-TEMP-CLEANUP](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-temp-cleanup----native-temporary-storage-without-an-implicit-commit) | Native temporary storage without an implicit commit | Pending. |
| [GX-INSTALLED-SCOPE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-installed-scope----separate-installed-work-rows) | Separate installed work rows | Pending. |
| [GX-SNAPSHOT-SINGLE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-snapshot-single----suitable-single-command) | Suitable single command | Pending. |
| [GX-CALLBACK-FAIL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-callback-fail----failed-result-handoff) | Failed result handoff | Pending. |
| [GX-ERR-NATIVE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-err-native----original-provider-error) | Original provider error | Pending. |
| [GX-ERR-CLEANUP](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-err-cleanup----error-plus-cleanup-error) | Error plus cleanup error | Core original errors checked; mutation rollback disposition pending. [Limits](#shared-component-evidence-and-retained-host-scope). |
| [GX-ERR-NOWRITES](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-err-nowrites----no-partial-effect-does-not-prove-host-health) | No partial effect does not prove host health | Pending. |
| [GX-ERR-NOGLOBAL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-err-noglobal----error-data-per-outer-boundary) | Error data per outer boundary | Pending. |
| [GX-ONLINE-SUCCESS](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-success----online-phases-and-capture) | Online phases and capture | Pending. |
| [GX-ONLINE-NOCOMMIT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-nocommit----callback-return-is-not-a-commit) | Callback return is not a commit | Pending. |
| [GX-ONLINE-BIND](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-bind----wrong-phase-context) | Wrong phase context | Pending. |
| [GX-ONLINE-SWALLOW](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-swallow----swallowed-execute-error) | Swallowed Execute error | Pending. |
| [GX-ONLINE-CLEANUP-FAIL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-cleanup-fail----activation-persists-after-a-cleanup-error) | Activation persists after a cleanup error | Pending. |
| [GX-ONLINE-UNKNOWN](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-unknown----unknown-activation-is-not-boolean) | Unknown activation is not Boolean | Pending. |
| [GX-ONLINE-PROCESSLOSS](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-processloss----loss-after-the-capture-commit) | Loss after the capture commit | Pending. |
| [GX-ONLINE-CANCEL](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-online-cancel----recovery-despite-forward-cancellation) | Recovery despite forward cancellation | Pending. |
| [GX-MAINT-REPORT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-maint-report----bounded-maintenance-report) | Bounded maintenance report | Pending. |
| [GX-MAINT-CYCLE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-maint-cycle----an-allowed-cycle-is-not-a-defect) | An allowed cycle is not a defect | Pending. |
| [GX-CAP-RACE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-cap-race----prior-capability-information-is-no-guarantee-of-success) | Prior capability information is no guarantee of success | Pending. |
| [GX-PROVIDER-SQLSERVER](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-provider-sqlserver----a-secondary-provider-does-not-limit-others) | A secondary provider does not limit others | Pending. |
| [GX-PROVIDER-ONEPACKAGE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-provider-onepackage----shared-mysqlmariadb-integration) | Shared MySQL/MariaDB integration | Pending. |
| [GX-MODEL-CANON](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-model-canon----compilable-invalid-canonical-binding) | Compilable invalid canonical binding | Pending. |
| [GX-JOURNEY-HOP-DOM](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-journey-hop-dom----earlier-intermediate-arrival-does-not-dominate-fewer-hops) | Earlier intermediate arrival does not dominate fewer hops | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-NONFIFO-NOWAIT](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-nonfifo-nowait----later-intermediate-state-under-non-fifo-without-waiting) | Later intermediate state under non-FIFO without waiting | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-SELF-INACTIVE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-self-inactive----existing-self-node-is-temporally-impermissible) | Existing self-node is temporally impermissible | Core semantic assertion checked; native journey pending. [Scope](#accepted-case-boundary). |
| [GX-ERR-HOST-ABORTED](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-err-host-aborted----host-already-fully-aborted) | Host already fully aborted | Pending. |
| [GX-ERR-NO-ROLLBACK](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-err-no-rollback----no-effects-and-a-healthy-host) | No effects and a healthy host | Pending. |
| [GX-STUDY-BIND](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-bind----complete-study-binding-before-the-run) | Complete study binding before the run | Pending. |
| [GX-STUDY-PAIRS](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-pairs----full-pair-relation-after-each-study-stage) | Full pair relation after each study stage | Pending. |
| [GX-STUDY-FORWARD](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-forward----full-forward-set-after-a-study-mutation) | Full forward set after a study mutation | Pending. |
| [GX-STUDY-REVERSE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-reverse----full-reverse-set-after-a-study-mutation) | Full reverse set after a study mutation | Pending. |
| [GX-STUDY-INVALIDATE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-invalidate----authorized-external-process-and-exact-fallback) | Authorized external process and exact fallback | Pending. |
| [GX-STUDY-RECOVERY](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-recovery----restart-with-an-invalid-helper-state) | Restart with an invalid helper state | Pending. |
| [GX-STUDY-FILTER-PAGE](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-filter-page----study-output-remains-server-composed) | Study output remains server-composed | Pending. |
| [GX-STUDY-GROUPDELTA](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-groupdelta----study-maintenance-for-groups-and-net-changes) | Study maintenance for groups and net changes | Pending. |
| [GX-STUDY-SCIM](../decisions/D-005-contract-and-acceptance-case-traceability.md#gx-study-scim----targeted-group-materialization-without-type-loss) | Targeted group materialization without type loss | Pending. |

## Compiler controls

The compiler table retains its recorded checkpoint and exact diagnostics.
Current public/source compilation and acceptance are recorded above; the table
is not converted to 56 new passes merely because a complete assembly builds.

These controls must be rerun against the actual repository API. Historical
signature-only checks do not make the implementation controls pass.

| Case | Control | Evidence |
| --- | --- | --- |
| `GC-Q01` | query-api: WrongGraphKey | Pending compiler execution. |
| `GC-Q02` | query-api: WrongNodeKey | Pending compiler execution. |
| `GC-Q03` | query-api: WrongEdgeKey | Pending compiler execution. |
| `GC-Q04` | query-api: WrongCostResult | Pending compiler execution. |
| `GC-Q05` | query-api: UnsignedUnboundedCase | Pending compiler execution. |
| `GC-Q06` | query-api: ImplicitEnumerable | Pending compiler execution. |
| `GC-Q07` | query-api: RawQueryableEscape | Pending compiler execution. |
| `GC-Q08` | query-api: MissingDeparture | Pending compiler execution. |
| `GC-Q09` | query-api: UnsupportedCostType | Pending compiler execution. |
| `GC-Q10` | query-api: MissingEntityProjection | Pending compiler execution. |
| `GC-Q11` | query-api: UnorderedThenBy | Pending compiler execution. |
| `GC-Q12` | query-api: ReadOnlyValidation | Pending compiler execution. |
| `GC-Q13` | query-api: WrongIssueReference | Pending compiler execution. |
| `GC-Q14` | query-api: ExecuteRebuildPlan | Pending compiler execution. |
| `GC-Q15` | query-api: RebuildUsingPlan | Pending compiler execution. |
| `GC-Q16` | query-api: WrongPhaseGraph | Pending compiler execution. |
| `GC-Q17` | query-api: CountNeedsAccuracy | Pending compiler execution. |
| `GC-M01` | mutation-api: WrongGraphKey | Pending compiler execution. |
| `GC-M02` | mutation-api: WrongNodeKey | Pending compiler execution. |
| `GC-M03` | mutation-api: WrongEdgeKey | Pending compiler execution. |
| `GC-M04` | mutation-api: WrongVersionRole | Pending compiler execution. |
| `GC-M05` | mutation-api: WrongVersionKey | Pending compiler execution. |
| `GC-M06` | mutation-api: UnnamedMultiedge | Pending compiler execution. |
| `GC-M07` | mutation-api: WrongDataType | Pending compiler execution. |
| `GC-M08` | mutation-api: NonnullableData | Pending compiler execution. |
| `GC-M09` | mutation-api: WrongCostType | Pending compiler execution. |
| `GC-M10` | mutation-api: VoidGroupCallback | Pending compiler execution. |
| `GC-M11` | mutation-api: ReferenceIsNotVersion | Pending compiler execution. |
| `GC-M12` | mutation-api: WrongCorrelation | Pending compiler execution. |
| `GC-M13` | mutation-api: WrongDeltaKey | Pending compiler execution. |
| `GC-M14` | mutation-api: EffectQueryableEscape | Pending compiler execution. |
| `GC-M15` | mutation-api: WrongGeneratedKey | Pending compiler execution. |
| `GC-M16` | mutation-api: RejectionIsNotAddOutcome | Pending compiler execution. |
| `GC-M17` | mutation-api: VoidHostCallback | Pending compiler execution. |
| `GC-M18` | mutation-api: WrongPatchValue | Pending compiler execution. |
| `GC-M19` | mutation-api: ReasonFromCommonFailure | Pending compiler execution. |
| `GC-M20` | mutation-api: ReadOnlyRollbackDisposition | Pending compiler execution. |
| `GC-M21` | mutation-api: InitializationIsNotVersion | Pending compiler execution. |
| `GC-M22` | mutation-api: OnlineRunnerMustBeAwaitable | Pending compiler execution. |
| `GC-M23` | mutation-api: OnlineActivationIsNotBoolean | Pending compiler execution. |
| `GC-M24` | mutation-api: ReadOnlyOnlineRecovery | Pending compiler execution. |
| `GC-D01` | mapping-api: NotGraphAccess | Passed exact CS0311 after its positive compile/bind baseline. |
| `GC-D02` | mapping-api: WrongKeyComposition | Passed exact CS0029, CS1662 after its positive compile/bind baseline. |
| `GC-D03` | mapping-api: WrongComponentShape | Passed exact CS0411 after its positive compile/bind baseline. |
| `GC-D04` | mapping-api: WrongComponentType | Passed exact CS0411 after its positive compile/bind baseline. |
| `GC-D05` | mapping-api: WrongOptionalPayload | Passed exact CS0411 after its positive compile/bind baseline. |
| `GC-D06` | mapping-api: WrongDataProperty | Passed exact CS0411 after its positive compile/bind baseline. |
| `GC-D07` | mapping-api: WrongScalarPayload | Passed exact CS0029, CS1662 after its positive compile/bind baseline. |
| `GC-D08` | mapping-api: WrongCostRead | Passed exact CS0266, CS1662 after its positive compile/bind baseline. |
| `GC-D09` | mapping-api: WrongDurationRead | Passed exact CS0029, CS1662 after its positive compile/bind baseline. |
| `GC-D10` | mapping-api: WrongTimeConverter | Passed exact CS1503 after its positive compile/bind baseline. |
| `GC-D11` | mapping-api: WrongRecurrenceRead | Passed exact CS0029, CS1662 after its positive compile/bind baseline. |
| `GC-D12` | mapping-api: WrongHostOptions | Passed exact CS1503 after its positive compile/bind baseline. |
| `GC-D13` | mapping-api: WrongHostBudgetValue | Passed exact CS0029 after its positive compile/bind baseline. |
| `GC-D14` | mapping-api: WrongPrivateProofBuilder | Passed exact CS1061 after its positive compile/bind baseline. |
| `GC-D15` | mapping-api: WrongFixedProofConfiguration | Passed exact CS1503 after its positive compile/bind baseline. |

## Later accepted calendar cases

The following partition is historical per-ID bookkeeping for the original
Core/structural-isolation checkpoint. Current native recurrence, temporal
mutation and journey consumers pass the declared provider/public matrices
above. This does not reinterpret 107 base IDs as 107 native cases per engine.

All 107 calendar rows remain additional requirements. Each separately
qualified route/strategy/zone parameter is a separate test execution.
Exact cases and independent expectations are in their owning records.
The original qualified core covers 98 base IDs through the 330 executions
above. Eight structural-isolation IDs have the exact native profile below.
The remaining ID, `RB-019`, now has actual positive/negative core journey
consumer checks within the 43-case calendar-consumer class. `GW-009` retains
its atomic-mutation end-state and rollback portion. All native journey
portions remain pending. These partitions preserve all 107 IDs; parameterized
executions add no accepted IDs and do not complete the retained integrations.

| Owner | Cases | Rows | Evidence |
| --- | --- | --- | --- |
| [D-006](../decisions/D-006-calendar-nonexistent-local-times.md) | `GAP-001` through `GAP-008` | 8 | Core checked; `GAP-008` native structural-isolation profile below checked on four MariaDB versions. |
| [D-007](../decisions/D-007-calendar-window-boundary-composition.md) | `CW-001` through `CW-014` | 14 | Core checked; `CW-014` native structural-isolation profile below checked on four MariaDB versions. |
| [D-008](../decisions/D-008-unusable-generated-calendar-windows.md) | `GW-001` through `GW-013` | 13 | Core checked; `GW-013` native structural-isolation profile below checked; `GW-009` atomic portion remains pending. |
| [D-009](../decisions/D-009-calendar-ambiguous-local-times.md) | `CF-001` through `CF-010` | 10 | Core checked; `CF-010` native structural-isolation profile below checked on four MariaDB versions. |
| [D-010](../decisions/D-010-calendar-ambiguous-boundary-pairing.md) | `CP-001` through `CP-013` | 13 | Core checked; `CP-013` native structural-isolation profile below checked on four MariaDB versions. |
| [D-011](../decisions/D-011-calendar-missing-target-days.md) | `MD-001` through `MD-011` | 11 | Core checked; `MD-011` native structural-isolation profile below checked on four MariaDB versions. |
| [D-012](../decisions/D-012-recurrence-occurrence-counting.md) | `RC-001` through `RC-018` | 18 | Core checked; `RC-018` native structural-isolation profile below checked on four MariaDB versions. |
| [D-013](../decisions/D-013-recurrence-end-bounds.md) | `RB-001` through `RB-020` | 20 | Core checked; `RB-020` native structural-isolation profile below checked; `RB-019` core journey P/N checked; native journey remains pending. |

### Core calendar journey consumer

[GraphJourneyCalendarTests](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyCalendarTests.cs)
executes RB019_HardAvailabilityEndDoesNotBecomeAnArrivalDeadline with both
availability modes. An original 09:00-11:00 UTC window has hard availability
end 10:00; departure 09:30 and duration one hour reaches 10:30 under
AtDeparture, while Throughout returns NoRoute. The controls preserve owner
release. This qualifies the core `RB-019` distinction, not a native temporal
read, atomic profile change or rollback. Actual gap/fold/missing-day/Count,
raw-template and exception consumers are also exercised by that class;
their existing accepted IDs and remaining integration portions are retained.

### Native calendar structural isolation

[GraphTemporalStructuralIsolationTests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalStructuralIsolationTests.cs)
passed six cases per engine, 24 in the four-version matrix. Two mapped
profiles each execute ContainsNode, reachability and shortest path, checking
positive and absent/reverse-negative results. The first profile has no
calendar source (`GAP-008`, `CW-014`); the second includes unusable calendar
profiles and exceptions (`GW-013`, `CF-010`, `CP-013`, `MD-011`, `RC-018`,
`RB-020`). Both include actual mapped temporal roles, an opaque time
converter, window/duration rows and periodic rules/exceptions.

Assertions verify no time/calendar activation, no temporal table reads,
and native table qualification limited to the structural graph/node/edge
sources. Implicit timed views reject with `ExplicitStructuralViewRequired`;
explicit Structural support inspection performs no IO and remains conditional
on runtime prerequisites. The two-edge witness, closed readers, zero host
materialization/tracking and unchanged host transaction/connection are
checked. These cases establish this structural isolation, not temporal
evaluation, atomic mutation or journey execution.

## Framework and secondary-provider policy cases

The table preserves historical named-case bookkeeping. Current .NET 10/EF 10
project boundaries/builds and SQL Server offline versus native distinctions
are in [F30](#f30-current-proof). The Pending labels do not introduce another
framework matrix or claim native SQL Server execution.

The six framework and five SQL Server policy cases retain their full
Arrange/Act/Assert definitions in D-014 and D-015. A metadata inspection
may satisfy only its named assertion; it is not a native execution.

| Case | Owner | Evidence |
| --- | --- | --- |
| `FB-001` | [D-014](../decisions/D-014-framework-and-ef-core-baseline.md) | Pending. |
| `FB-002` | [D-014](../decisions/D-014-framework-and-ef-core-baseline.md) | Pending. |
| `FB-003` | [D-014](../decisions/D-014-framework-and-ef-core-baseline.md) | Pending. |
| `FB-004` | [D-014](../decisions/D-014-framework-and-ef-core-baseline.md) | Pending. |
| `FB-005` | [D-014](../decisions/D-014-framework-and-ef-core-baseline.md) | Pending. |
| `FB-006` | [D-014](../decisions/D-014-framework-and-ef-core-baseline.md) | Pending. |
| `SP-001` | [D-015](../decisions/D-015-secondary-sql-server-investment.md) | Pending. |
| `SP-002` | [D-015](../decisions/D-015-secondary-sql-server-investment.md) | Pending. |
| `SP-003` | [D-015](../decisions/D-015-secondary-sql-server-investment.md) | Pending. |
| `SP-004` | [D-015](../decisions/D-015-secondary-sql-server-investment.md) | Pending. |
| `SP-005` | [D-015](../decisions/D-015-secondary-sql-server-investment.md) | Pending. |

## MariaDB structural integrity cases

The table below retains the original named conditions and historical Evidence
cells. Current real native writer/schema/identity/maintenance evidence is linked
by the MS crosswalk and current
family proofs; these cells are not a current assertion that all MS behavior is
unimplemented or twelve independently executed additional native tests.

These 12 schema cases are planned native qualification. The symbols are:
S full graph scope, N full node key, F/T traversal endpoints, K structural
edge kind, L logical multiedge identity, Q physical edge-source binding,
E original edge address and O arc orientation. A physical source binding
must not split a shared simple-edge guard. Every logical multiedge has
one original owner; a reverse arc alone cannot claim another owner.

| Case | Arrange | Act | Assert | Evidence |
| --- | --- | --- | --- | --- |
| MS-001 | Simple graph, the same undirected relationship with reversed endpoints and two physical sources. | Execute the second creation concurrently against the shared guard. | Only one logical relationship; Q does not split the guard, and both orientations take effect or roll back together. | Pending. |
| MS-002 | The same endpoints, one directed and one undirected relationship in a simple mixed graph. | Create both. | K separates their identities; no domain data property becomes an additional unique-key component. | Pending. |
| MS-003 | Multigraph, distinct L values between the same endpoints. | Create both edges. | Parallel edges remain permitted; no simple-pair uniqueness constraint blocks them. | Pending. |
| MS-004 | Two physical sources attempt to claim the same multiedge identifier L. | Coordinate execution of both complete creations. | One unique original owner; no second owner through an independently created reverse direction. | Pending. |
| MS-005 | Permitted undirected self-edge. | Build the expected set. | Exactly one arc and no duplicate orientation entry. | Pending. |
| MS-006 | The same local IDs in two graph scopes; resource types with colliding IDs. | Resolve references and endpoints. | Complete S/N isolation, for both native and compact representations. | Pending. |
| MS-007 | A physically present Host row no longer satisfies the participation/activity predicate. | Execute a mutation targeting it. | An existing Host FK is not presented as sufficient proof of participation; the lifecycle/reference contract applies. | Pending. |
| MS-008 | Mixed neighborhood query without a K predicate. | Inspect generated SQL and native index access paths. | I_Out/I_In provide suitable access through complete endpoints; guard identity and index ordering are not confused. | Pending. |
| MS-009 | Suitable existing Host index and physical roles renamed late. | Finalize the model and migrate again without changes. | Access path reused, Host ownership preserved and no phantom diff. | Pending. |
| MS-010 | Wide native key and an explicit compact variant. | Compare DDL, equality and the complete population. | Exact identity is preserved; no prefix/hash substitute identity and no blanket performance claim. | Pending. |
| MS-011 | Incomplete guard during interruption/rebuild. | Attempt a concurrent creation. | No unprotected write admission; an invalid derivation is not an exact answer source. | Pending. |
| MS-012 | Timeless mapping without compaction, private proofs or online rebuild. | Inspect the final schema. | No tables/columns invented solely for these optional paths and no time/profile indexes. | Pending. |

## Proposed technical acceptance details

[D-001](../decisions/D-001-mapping-metadata-ownership-and-lifetimes.md)
contains OWN-001 through OWN-016. These 16 ownership cases are preserved
as proposed technical qualification alongside D-002's resource-counting
examples and D-003's input/command cases. They are not silently counted
as accepted user additions or as executed tests.

## Required productive optional paths

Each row requires real implementation and qualification, not a
study-only sketch. An unconfigured optional path must add no compulsory
state to ordinary operation.

| Path | Required boundary | Evidence |
| --- | --- | --- |
| Compact node mapping | Explicit mapping for broad keys, exact lookup/lifecycle and no write-on-read; reuse suitable native narrow keys. | [Current native/compact implementation and qualification](#f21-current-proof); [V03](../performance/identity-layouts.md). |
| Explicit database worksets | Full operation semantics, composition, budgets, cancellation and cleanup; native recursion only when equivalent. | [Current workset/search implementation and qualification](#f07-current-proof); [V05](../performance/structural-search-candidates.md). |
| Installed worktables | Explicit host configuration, isolated operation ownership, transaction/session contract, indexes and complete cleanup. | [Current workset ownership scope](#f26-current-proof); temporary and installed source consumers and failure controls exist. |
| Private version/incarnation evidence | Explicit missing-role/protection scope, safe initialization and participation of every relevant writer. | [Current proof/Host-save scope](#f22-current-proof); initialization and writer participation have productive consumers. |
| Online rebuild | Explicit qualified host/provider combination; capture, activation, guard coverage, rollback/unknown outcome and multiprocess recovery. | [Current online implementation and native/cleanup boundary](#f24-current-proof); [Host protocol](../guides/online-rebuild.md). |

## Comparison and study ledger

[D-004](../decisions/D-004-maintainability-review-of-candidates.md) is the
canonical inventory and manual evaluation rubric. Every comparison has
prebound inputs, an independent correctness oracle, a concrete change
scenario, explicit ownership/recovery and the whole DB/process footprint.
No automatic weighted score or machine-dependent threshold is required.

### Current core journey comparison

The bounded expanded packet has executed ten larger/failure cases and the
nine enriched original comparison cases. Their 63 operation/owner records
include 42 valid observed ledgers ending with zero retained roles, closed
source owners and zero active capacity gauges, plus 21 collector-null controls.
Those controls still contain scalar diagnostics and test-recorder overhead;
they are not a bare production allocation measurement. Independent literal
outcomes and witness checks accompany the tested terminal profiles.

Observed conservative-to-combined-reduction values illustrate both gains and
costs for these fixed inputs. Work means actual examined attempts; peak means
simultaneously retained logical records, not heap bytes or elapsed time.

| Literal core profile | Examined attempts | Logical retained peak | Boundary |
| --- | --- | --- | --- |
| Layered finite DAG | 1,956 to 504 | 1,359 to 617 | Complete terminal optimum for the bound graph. |
| NoWait antichain | 250 to 250 | 1,007 to 1,259 | No pruning; reduction structures add ownership. |
| Calendar gap/fold partners | 2 to 2 | 19 to 21 | Same literal schedule, more retained reduction state. |
| UTC recurring phase/cuts | 1 to 1 | 109 to 109 | Same bound workload and retained peak. |
| Wide raw boundary profile | 1 to 1 | 263 to 263 | True range/phase and tail obligations retained. |
| Forced predecessor owner history | No terminal work count | 577 to 865 | Component protocol only; 193 live payloads include 48 noncurrent parents and overlap 144 output steps. |
| Original R1 control | 6 to 6 | 29 to 35 | Incomparable histories remain; indexes add cost. |
| Original R2 control | 4 to 3 | 24 to 21 | Qualified same-window simulation lowers work and ownership. |
| Original isolated R3 | 8 to 3 | 21 to 21 | Same source program; inverse calls rise from twelve to thirteen. |
| Original R3 input with All | 8 to 3 | 21 to 26 | Combined indexes add ownership. |
| Original R4 control | 12 to 2 | 43 to 18 | Actual whole-relation translation certificate. |

The predecessor-history case is a valid ownership construction, not an
optimized terminal result or a source-IO comparison. Its history is a subset
of the live payloads. Independent role maxima and numeric signed widths are
not physical heap totals. Existing individual R1-R3 controls also differ
from the collector-null All control and do not isolate observation overhead
for an identical reduction mode. Source recording, collector copies, numeric
probes, capacity changes and preparation remain separately reported work.

The cost interpretation includes actual added work, not only favorable peak
ratios. The NoWait antichain makes 15,500 dominance comparisons, discards no
labels and adds 126 buckets plus 126 entries at its simultaneous peak. The
DAG instead lowers acquisitions from 27,475 to 7,369 and recorded source calls
from 7,872 to 2,028. UTC recurrence has sixty-four declared occurrences, three
raw sections and sixty-six cuts; availability and duration read the common
cuts independently, returning/copying 132 cut rows and copying 194 duration
rows for one traversal. No hidden cross-producer cache is claimed. Immutable
input counts are separate from query-owned preparation; fixture construction
time and physical memory are unmeasured.

The wide-raw peak includes 128 projection rows and 128 copied duration rows
at once. Signed origin/coefficient encodings reach thirteen bytes and an
inverse intermediate nine bytes. Those widths are not unique BigInteger
backing allocations. Active capacity includes slack; its withdrawal ends an
owner gauge rather than proving that the garbage collector freed an array.
Original isolated R3 lowers attempts from eight to three at unchanged peak
21, while combined reductions on that input reach peak 26. The certified-cycle
reference remains incomplete after twelve attempts; the certified reduction
proves NoRoute after two. That contrast is not two completed equal proofs.

Optional observation is itself expensive. The DAG's observed reference
records 6,381,064 arena-slot scans, 36,727,843 parent-link scans and 525,732,901
map-entry scans. A sample can require `O(S + L*D + L*M)` work for used slots S,
live payloads L, parent depth D and current-map entries M. The normal
collector-null path performs none of those ownership scans. The collector's
five arrays hold 292 long cells, or 2,336 raw payload bytes, before its object,
references and scalars; a snapshot copies 110 entries. Test recorders add
lists, wrappers, captures, serialization and demand-summary scratch. These
are disclosed measurement costs, not algorithm time, total CLR heap sizes
or optimization savings.

The actual empty-owner reporting regression preserves all four observed
finite/unknown-tail BeforeCleanup samples with zero live/pending payloads and
one used/free slot. Null denotes an unsampled default only. The targeted
report correction changed no outcome, cost or actual source-call tuple;
the regression and complete product suites passed after the correction.

Concrete maintenance changes remain at named authorities. Visit/transfer
changes update GraphJourneyAdmission.DepartureDomain/Evaluate, then review
the state key and the one dominance function when continuation equivalence
changes. Affine/raw changes update common duration arithmetic and the shared
GraphJourneyTickIntervals.Solve inverse, also used by R3. Coverage changes
update ValidateProgress/HasCompleteGlobalTailProof and the affected producer,
then its departure/target-tail consumers. Weighted/journey arena ownership,
typed batch reservation/copy/clear/compensation and UTC/calendar selectors
are shared. Independent oracle arithmetic remains intentionally separate.
Changed guarantees still require their proof gates, negative controls and
observation sites to stay coherent; no extra semantics framework is introduced.

These interpreted, source-checked costs confirm the current bounded
reference/reduction and maintenance obligation. They support keeping the
qualified combined reductions with their conservative reference and private
isolated controls while retaining the measured losses. No automatic shape
classifier, public strategy flag, universal CPU/heap winner or completion of
the broader 18-family program follows. Additional V15 input families,
native/database comparisons and the other program families remain required.

The actual
[literal fixture and recorder](../../tests/Doka.Graph.Tests/Journeys/GraphJourneyFootprintFixtures.cs)
and linked test classes bind these scopes. After building, reproduce the
nineteen comparison cases and six source-minimum controls separately:

```sh
dotnet test tests/Doka.Graph.Tests/Doka.Graph.Tests.csproj \
  --configuration Release --no-build \
  --filter "FullyQualifiedName~GraphJourneyFootprintTests|FullyQualifiedName~GraphJourneyComparisonTests"
dotnet test tests/Doka.Graph.Tests/Doka.Graph.Tests.csproj \
  --configuration Release --no-build --filter FullyQualifiedName~GraphJourneySourceTransferTests
```

### Complete comparison inventory

All eighteen references/candidates or experimental owners now have actual
consumers. The following source/evidence boundaries replace the earlier pending
inventory; they do not assert universal performance wins or whole-provider closure.
The current native/public verification checkpoint is [above](#step-7-current-qualification).

| Family | Productive comparison / study | Evidence and qualification boundary |
| --- | --- | --- |
| V01 | Productive direct/adjacency reads, atomic local/Host saves and retained rebuild execute. | [Adjacency workloads](../performance/adjacency-layouts.md); preserve measured write/read/lock costs and broader-provider limits, not a universal winner. |
| V02 | Protected canonical full-native signature and shared directed pair guard have actual simple-undirected writer workloads. | [Native identity comparison](../performance/identity-layouts.md#canonical-undirected-originals-and-directed-pair-guards); table-local canonical uniqueness is not cross-source/provider qualification. |
| V03 | Wide native node-key and real compact-node representations execute reads, Graph/Host writes, lifecycle and rebuild. | [Wide identity workloads](../performance/identity-layouts.md#broad-node-and-original-keys-without-narrow-host-locators); include actual maps, native equality and all storage/maintenance costs. |
| V04 | Native broad original keys and real compact-original maps execute with the same original-preserving witnesses. | [Identity layouts](../performance/identity-layouts.md); no mandatory ID allocation for direct narrow Host locators, and unmeasured bytes remain unmeasured. |
| V05 | Separate Visited/Current/Next reference and request-local canonical sequence-round worksets are productive on temporary/installed routes. | [Structural comparison](../performance/structural-search-candidates.md); include retained installed schema/indexes and native direct-ADO observation, not EF-only counts as total IO. |
| V06 | One-sided reference, whole-layer structural bidirectional BFS and qualified two-sided nonnegative cost search execute. | [Structural](../performance/structural-search-candidates.md#static-bidirectional-pairs-v06) and [weighted](../performance/weighted-searches.md#v06-two-sided-nonnegative-pair-search) boundaries; no extrapolation to signed costs, sets or journeys. Boolean backend changes are disclosed. |
| V07 | Reverse target-relevance reference and integrated signed target relevance are selected by actual weighted consumers. | [Weighted relevance](../performance/weighted-searches.md#v07-relevance-integrated-with-signed-search); preserve exact relevant negative-cycle and no-path outcomes. |
| V08 | Completed-round Bellman-Ford and qualified signed worklist search both execute through native cost sources. | [Weighted worklists](../performance/weighted-searches.md#v08-completed-rounds-and-fifo-worklists); include queue/index/state/cycle-proof maintenance and actual complete-operation evidence. |
| V09 | BigInteger exact and checked compact-lossless widening arithmetic are integrated in full typed integer/decimal searches. | [Exact/compact searches](../performance/weighted-searches.md#v09-exact-and-compact-arithmetic-in-complete-searches); retain promotion and winning-result range checks, not only arithmetic microtests. |
| V10 | Duplicate-record and indexed-update weighted frontiers have productive request-local consumers and ownership diagnostics. | [Frontier comparison](../performance/weighted-searches.md#v10-duplicate-records-and-indexed-update); count queue and index together, and retain equal-cost hop/witness rules. |
| V11 | Narrow demand reference and bounded early raw-address prefetch execute through shared native structural/cost sources. | [Prefetch boundary](../performance/structural-search-candidates.md#bounded-early-raw-address-reading-v11); preserve demand admission, same Host view, order, budgets and independent cleanup. |
| V12 | Full native staging and complete-small-input direct capture both execute under one bulk mutation contract. | [Mutation input representations](../performance/mutation-representations.md); projected/correlated and nonqualifying inputs retain qualified staging fallbacks. |
| V13 | Immediate rowwise stored-original readback and qualified bundled attributed readback are productive. | [Generated readback](../performance/mutation-representations.md); candidate groups readbacks, not inferred generated-ID blocks or input/output-order correspondence. |
| V14 | Exact selected R0-pair capture and qualified initial-origin/one-hop reconstruction both feed actual net deltas. | [Old-view reconstruction](../performance/mutation-representations.md); filtered/nonqualifying inputs retain initial-pair reference and the same scoped difference owner. |
| V15 | Conservative complete temporal state and proved R1-R6 reductions execute through the shared native journey source. | [Core result](coverage.md#current-core-journey-comparison) and [native result](../performance/structural-search-candidates.md#bounded-native-journey-observations); preserve added preparation/state on losing profiles, no universal reduction winner. |
| V16 | Origin-preserving pair relation and qualified common reverse existential evaluation have actual public set/existence consumers. | [Set candidate controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderSetCandidateTests.cs); preserve origin/target/self/filter qualification and native comparisons. |
| V17 | Direct and shared operation-local result-basis page/count strategies have productive native consumers. | [Set candidate controls](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderSetCandidateTests.cs); exact requested totals, empty pages, native ordering and both seek directions retain their own checks. |
| V18 | On-demand, targeted exact materialization and SV/SVA/SVC have separate algorithmic and real native experimental owners. | [Dynamic study results](../performance/dynamic-reachability.md); retain parameters/support/SI-SES maintenance, recovery and failed/limited integration as results. On-demand remains the product default. |

V18 includes each named algorithm, representative bound parameters, seed
and support choice, and a documented SI or SES maintenance procedure.
Algorithmic C# feasibility and real MariaDB/Doka/EF relational integration
are separate evidence. Both pair directions, full sets, filtering,
projection, paging/count, atomic groups/deltas, external writers,
activation/invalidation, rebuild/restart/multiprocess, rollback and
unknown outcome are required study scenarios. All closure/support/graph
copies and maintenance/cleanup costs are included. An unsuccessful native
integration remains an explicit result; it is not omitted from delivery.

## Retained provider qualification inputs

| Adapter | Engine inputs | Qualification |
| --- | --- | --- |
| Shared Doka MySql | MariaDB 10.11, 11.4, 11.8 and 12.3. | Prior per-target native/public acceptance and current affected runs are [separately scoped](#step-7-current-qualification); primary provider family. |
| Shared Doka MySql | MySQL 8.4 and 9.7. | Independently executed native inputs in the same adapter; retain historical and current affected scopes, not MariaDB-inferred support. |
| Postgres | PostgreSQL 15, 16, 17 and 18. | Productive native contracts and comparison fixtures; [step-6](#remaining-provider-integration) and expanded current evidence remain distinct. |
| Sqlite | Actual platform/native build at least 3.46.1. | File/memory native scopes recorded; actual tested build 3.53.3, not a claim that every build above the minimum was exercised. |
| SqlServer | 2019, 2022 and 2025 with requested compatibility combinations. | Pending and subject to D-015; not automatic full parity. |

SQL Server input combinations are (engine: database level / EF level):
2019: 150/150; 2022: 150/150, 160/150, 160/160; 2025: 150/150,
160/150, 160/160, 170/150, 170/160, 170/170. Recording demand is not a
support or full-parity promise. Supported combinations still require
correct results, context, atomicity and budget behavior.

## Recording completed evidence

Update only the scope actually verified, with the source/test/report link
and command result. A source file can be linked as an implementation
reference while its complete group remains pending. Preserve failures,
unsupported qualification and cleanup/recovery gaps until resolved.
Do not infer another provider/version/option from a passing neighbor.
The accepted implementation objective remains open while required work
or confirmation is missing.

## Test execution repair: R-37, R-38 and R-41 (2026-11-03)

The [test execution guide](../../tests/README.md) defines ordinary versus explicit execution,
shared-engine ownership, cancellation and timeout settings.
[D-066](../decisions/D-066-explicit-test-lanes-and-timeout-ownership.md) records the
technical choice as proposed; this repair does not accept other ADRs.

All commands use the pinned .NET 10 SDK and Release binaries. The complete
solution builds with zero warnings and errors. These results are distinct
executed scopes, not additive coverage totals:

| Executed scope | Passed | Failed | Observed wall time |
| --- | ---: | ---: | --- |
| Core, complete | 99,682 | 0 | 6 s |
| Common EF, complete | 1,292 | 0 | 1 min 18 s |
| Native functional matrix, all six MySQL/MariaDB profiles, six parallel engine processes | 20,007 | 12 known transport controls | 26 min 58 s parallel wall time |
| Native ownership, compiler dispatch, public EF replacement, offline models and cleanup, all six profiles | 426 | 0 | 36 s |
| Portable functional matrix, both SQLite forms and PostgreSQL 15-18 | 1,558 | 0 | 6 min 23 s |
| Final portable fixture startup/schema checks, all six targets | 12 | 0 | 7 s |
| Public consumer suite, all six native profiles | 630 | 0 | 4 min 34 s |
| Published NestedSet coexistence, both registration orders on all six profiles | 24 | 0 | 21 s |
| Explicit native Load/Comparison/Study, MariaDB 12.3, VSTest | 117 | 0 | 1 min 16 s including adapter lifecycle |
| Explicit portable Load/Comparison, SQLite and PostgreSQL 18 | 113 | 0 | 5 min 13 s |
| Deterministic assembly-lifetime cancellation regressions, VSTest | 2 | 0 | 3 s including adapter lifecycle |

The six native functional processes together report 702 explicit rows as not run; the portable
functional process reports 344. They are not counted as passed or hidden driver
failures. All 30 separated methods retain their original data and behavioral
assertions: four load, thirteen comparison and thirteen study methods. Ordinary
cases retain small online-rebuild, negative, rollback, native timeout and
external transport controls. Combined native discovery, used only for inventory, has 19,629 rows (18,927
ordinary and 702 explicit). Per-engine qualification repeats target-independent
offline controls in each process. Execution also expands one non-serializable
payload theory into 33 rows per process. Do not compare discovery placeholders
to runtime counts as if they were missing tests.

The two retained transport controls (using MySqlConnector 2.6.2) remain ordinary failures on every
native profile: `Char36_model_option_preserves_byte_keys_under_the_required_Binary16_driver_transport`
and `Aligned_NoBackslashEscapes_Guid_parameters_preserve_bytes_on_both_native_wire_paths`
with `prepared: false`. No new failure or EF service-provider warning remains
in the final complete per-engine native processes.

The native matrix uses separate engine processes because the legitimate public
EF replacement contracts and unrelated metadata controls exceed EF's global
provider-profile warning threshold when all six engines share one process.
Warnings remain enabled; original automatic-cache/public replacement assertions
are preserved. The mixed-engine diagnostic runs are not passing qualifications.

The complete portable functional run preceded the final fixture cancellation
lifetime correction. The subsequent six-target fixture checks and the selected
explicit SQLite/PostgreSQL 18 runs use that corrected lifecycle; no portable
Graph algorithm changed after the complete functional run. The explicit native
VSTest run uses final shared service ownership and exercises real child-process
loss/recovery. Other explicit portable targets and native SQL Server were not
rerun in this repair; historical qualification is not silently promoted.

The six native processes explicitly share the available CPU budget using
`-maxThreads 0.166666x` per runner; the ordinary single-engine default remains
CPU-based. The earlier mixed-engine and CPU-oversubscribed diagnostic runs are
not successful qualifications. One unchanged standalone MariaDB 11.8 control
passed with exactly its two known failures. The balanced matrix above retained
server logs and completed without additional failures. This is not proof of a
specific network cause for the earlier incomplete-handshake diagnostics.

Native compatible EF roots are shared across isolated databases and released
after their contexts. Regression tests verify surviving neighboring contexts,
actual injected interceptor identities and exactly-once compiler callbacks. A
passive native SQL sample observed simultaneous distinct test databases on
multiple engines. xUnit emits TestStarting before its conservative body gate,
so overlapping TRX start times alone do not measure executing-body concurrency.

Six common cleanup cases and six native cleanup cases per selected engine cover
Host timeout null, zero and finite settings, canceled forward execution and
balanced resource ownership;
the six common cases were first observed failing against the old implementation.
Existing failure/provenance/rollback controls remain intact. Graph's independent
30-second cleanup limit is removed; Host/native per-command policy remains.

Times above are diagnostics from these executions, including native setup and
cleanup where applicable. Some scopes ran concurrently. They are neither
performance gates nor controlled speedup comparisons. No CPU, elapsed-time,
allocation or RAM pass/fail threshold was added. The documented upstream
Testcontainers 4.16.0 internal 15-second port-binding limit remains outside its
public readiness configuration; this repair does not claim to remove it.

## Complete review remediation, 2026-11-04

The sixteen-project .NET 10 Release solution was rebuilt without incrementality:
zero warnings and zero errors. Source and DLL hashes stayed unchanged throughout
final qualification. Core product/test DLLs were byte-identical between the
preliminary and final builds, so their completed Core result remains applicable.
The source and index were preserved; no commit or staging was performed.

| Final execution scope | Observed result | Boundary |
| --- | --- | --- |
| Complete Core | 99,682 passed. | No native qualification inferred from Core alone. |
| Complete common EF | 1,354 passed. | Includes 53 shared-maintenance cases and nine canonical-key cases through ordinary/reconstructed model frontends. |
| MariaDB 10.11 | 3,364 passed, two known transport failures; 117 explicit cases not selected. | Complete functional process. |
| MariaDB 11.4 | 3,365 passed, two known transport failures; 117 explicit cases not selected. | Complete functional process. |
| MariaDB 11.8 | 3,365 passed, two known transport failures; 117 explicit cases not selected. | Complete functional process. |
| MariaDB 12.3 | 3,365 passed, two known transport failures; 117 explicit cases not selected. | Complete functional process. |
| MySQL 8.4 | 3,367 passed, two known transport failures; 117 explicit cases not selected. | Complete functional process. |
| MySQL 9.7 | 3,367 passed, two known transport failures; 117 explicit cases not selected. | Complete functional process. |
| PostgreSQL 15/16/17/18 and both SQLite profiles | 1,558 passed; 344 explicit cases not selected. | Complete functional portable process. |
| Public consumers across six MySQL/MariaDB profiles | 630 passed. | Public SCIM/routing/family/maintenance consumers, without friend access. |
| Published NestedSet coexistence across six profiles | 24 passed. | Actual registration orders and coordinated behavior. |
| Explicit MariaDB 12.3 load/comparison/study lanes | 117 passed. | Ordinary cases not selected in this separate process. |
| Explicit PostgreSQL 18, SQLite file and SQLite memory lanes | 167 passed. | Other portable profiles not selected in this separate process. |

The final portfolio executed 123,737 cases: 123,725 passed and twelve retained
transport failures. The six native functional processes account for 20,193 passed
and those twelve failures. Both names and leading exception messages match the
previous balanced native run: byte-array materialization receives Guid, and
unprepared GUID transport with NO_BACKSLASH_ESCAPES produces the same native
failure. These processes are not green. There were no additional test failures,
harness errors, timeouts, aborted runs, disconnected results or warnings.

Explicit-profile repetitions not rerun in this repair remain selectable:
585 native cases on the other five profiles and 177 portable cases on the other
three profiles. This is not a claim that every retained explicit profile ran on
the final binary. Native SQL Server qualification still requires an x64 host and
remains secondary. Release/CI/publication and the user's commit review remain
separate authorized boundaries.

The six native processes used the documented explicit `0.166666x` CPU share.
Additional qualification processes used two workers; explicit measurements were
serial within their process. These are invocation choices, not repository-default
caps. Large measurements overlapped other processes, so elapsed values are
execution diagnostics rather than isolated performance comparisons or gates.
Rider and single-engine defaults remain MariaDB 12.3 and CPU-based scheduling.

The initial common run exposed four failures in newly added reconstructed-model
tests: malformed cases mutated the same EF-cached RuntimeModel. Captured per-case
configuration and distinct physical table names now isolate their models. The
complete final common run passes; no product check, EF warning or test assertion
was weakened. A preliminary native parser/parameter/lifecycle/schema scope passed
419 cases; it overlaps final qualification and is not added to the portfolio.

Source review confirmed shared adjacency maintenance ordering and native index,
parameter, lifecycle and generation ownership. It also found and corrected
unregistered lifecycle evidence and externally callable certificate registration
before final qualification. Raw .NET 10 timezone capture and distinct finite/true-
bound recurrence outputs remain justified boundaries. CHECK inventory compilation
reduces repeated parsing while retaining expected token lists simultaneously;
no universal reduction in peak memory or execution time is claimed.

## Explicit cancellation and API analysis amendment (2026-11-04)

The later explicit API decision supersedes the earlier member-exception policy.
All Graph-owned cancellation parameters are required, including declarations
that implement framework contracts. Calls through external framework types
remain governed by those external declarations. Public factories use nongeneric
owners, offset conversion is static, and dependency/profile operations have
distinct names. Only the two CA1720 cost-selector exceptions remain.

The complete seventeen-project .NET 10 solution builds with zero warnings and
errors. The amended contract has the following executed evidence:

| Scope | Passed | Qualification |
| --- | ---: | --- |
| Complete Core suite | 99,683 | Identity, omitted/null values, UTC interpretation and cancellation. |
| Complete common EF suite | 1,402 | Required-token compiler/reflection checks and four new input-layout regressions included. |
| Public mutation and volatile-input consumers | 228 | All six MySQL/MariaDB profiles; includes every previously failing consumer case. |
| Portable mutation and projected-input controls | 45 | SQLite file mode and PostgreSQL 18; includes every previously failing portable case. |

An earlier full consumer run executed 642 cases: 606 passed and 36 exposed a
stale factory-owner check in the shared SQL input normalizer. The portable
two-profile functional run executed 544 cases: 525 passed and 19 exposed the
same integration gap. The normalizer now recognizes the exact nongeneric
GraphValue factories and preserves explicit null, omission and foreign factory
behavior. All 36 and 19 failed test names are present and passing in the
respective focused repetitions above. The complete consumer and portable suites
were not repeated after this isolated correction; their earlier failed results
remain part of the evidence rather than being relabeled green.

Before that final projection-only correction, 200 selected MariaDB 12.3
cancellation, mutation, maintenance and lifetime controls also passed. This is
not a fresh full native-provider matrix. The existing transport findings and
secondary SQL Server qualification boundary remain unchanged.

The initial source migration accidentally removed two local token-observation
initializers; both original defaults were restored. One Core control now
explicitly requests CancellationToken.None because its purpose is to separate
an uncancelable operation from a canceled individual read. Its original
assertions remain. The reflection guard checks required tokens on all public
members; compiler-generated delegate BeginInvoke additionally has the CLR's
appended callback/state parameters, while the declared Invoke retains the
token-last check.

All 67 ADRs have the declared maintainer information group. Their approval
statuses remain unchanged: 18 accepted and 49 proposed. No new analyzer
suppression, dependency, performance threshold, staging or commit was introduced.

## Independent Review 04 baseline (2026-11-04)

The independent review dated 2026-11-04 reports a complete preceding-source
matrix of 124,586 executions: 124,574 passed and twelve known transport
controls failed, with no additional failures or nonexecuted cases. The reported
families were Core 99,683, common EF 1,402, consumers 642, portable 1,904,
coexistence 24 and the six native profiles totaling 20,931 executions. The
reviewer also reports a nonincremental seventeen-project Release build with
zero warnings/errors and no known vulnerable packages in that snapshot.
These are attributed independent results; this repair did not reexecute or
independently parse that matrix.

The same review found that benchmark discovery succeeded but workload
execution failed, and identified package, diagnostic-output, cache and source-
style issues. The current repair register
tracks those repairs. Earlier full-suite proof does not qualify their changed
sources, generated packages or measured benchmark results. Native SQL Server
remains unexecuted in the ARM environment, and the twelve transport failures
remain visible rather than being excluded from the total.

## Review 04 targeted repair evidence (2026-11-04)

The repair register
records the current nonincremental build, functional, package and benchmark
scopes separately from the independent review baseline. All fourteen benchmark
classes produced actual Dry results; the measured Core/MariaDB pairs use BDN
warmup and three result samples per case. Other providers have only their
explicitly named Dry/functional scope. No timing/allocation threshold is a
functional acceptance gate. The remaining host cache risk and native/portable
architecture boundaries are not closed by passing executions.

## Owned asynchronous work qualification (2026-11-04)

The subsequent cancellation amendment covers internal helpers, local functions
and owned callback contracts as well as the public surface. Normal work requires
an explicit token; mandatory cleanup remains tokenless. Fixed framework entry
points retain their prescribed signature and use the token supplied at the
owning entry, or explicitly choose `None` for a benchmark or intentionally
uncancelable scenario. A semantic inventory includes all six libraries, tests,
samples, benchmarks and the experiment entry point. Remaining tokenless entries
are classified by their actual cleanup or framework responsibility, rather
than by an `Async` suffix alone.

| Executed scope | Evidence and limits |
| --- | --- |
| Core | Complete suite: 99,689 passed. Includes demand cancellation before buffered/seed results and safe cursor adoption after cancellation. |
| Common EF | Complete repetition: 1,428 passed after correcting a new test's counter configuration. Final telemetry/batch-focused repetition is recorded separately. |
| MariaDB 12.3 native | 3,372 ordinary executions: three failures, including the two unchanged transport controls and one shared regression-scenario helper. The helper-only correction's single affected case passed on repetition. 117 unrequested Explicit cases were not run. |
| PostgreSQL 18 and SQLite memory | 546 executions: two failures in that same shared regression helper. Both affected cases passed after correction. 113 unrequested Explicit cases were not run. |
| Public consumers and NestedSet coexistence | 107 and four ordinary MariaDB executions passed respectively. |
| Benchmark policy/model controls | 28 passed; fourteen Explicit benchmark controls were not requested. |
| Actual benchmark execution | All 27 first-tuple methods across fourteen classes passed real BDN Dry execution after token-aware helper changes. These are execution checks, not new comparative performance measurements. |
| Local packages | Six fresh RC.1 artifacts passed their package controls. An isolated SDK 10 consumer built and ran all four adapter registrations; two incompatible dependency controls retained their expected exact-range conflict. |

The shared regression helper initially passed a token in the SQL parameter-data
position. Its correction restores the original payload and forwards the actual
token separately. This was a test-helper migration defect, not a provider
failure. The unsuccessful runs remain evidence; the targeted repetitions do not
turn them into successful full-suite reruns. Native reader-cleanup controls
passed in the ordinary MariaDB execution. Full provider/Explicit matrix and
native SQL Server execution are not claimed for this amendment.

The Release solution build has twenty projects and zero warnings/errors.
Locked restore, twelve unchanged public API baselines, six matching packaged
binaries and unchanged dependency/configuration files are separate checks.
Cleanup cannot be abandoned by forward cancellation, and no performance
threshold, new dependency, analyzer suppression, staging or commit was added.
The prior R-08/R-30 architecture boundaries and R-19 host cache risk remain open.

## Rider cleanup qualification (2026-11-05)

The repository's C# sources were processed with the actual Rider
`Built-in: Custom` profile using temporary CleanupCode 2026.2.4, explicitly
running on .NET 10.0.14 with SDK 10.0.403. Only the profile entry was exported;
personal indentation and other global settings were not imported. The existing
EditorConfig remains unchanged. A preview preceded the guarded application of
1,228 changed C# files; no formatter dependency or personal settings entered
the repository.

This profile performs refactorings as well as layout changes. The complete
build exposed shortened names that could not bind in every linked-source
consumer; required qualifications were restored. The common EF suite also
detected conversion of the deliberately mapped `_nodeCode` field into an
auto-property. The original field contract was restored with its existing
assertion intact. The unsuccessful runs remain part of the evidence.

All 45 initialization-order flags received body-specific review. Seven literal
count changes are equivalent Boolean predicates or omissions of unchanged
optional defaults. No string or interpolated text value changed. The final
source parses without errors and retains all twelve public API baselines.

Release solution builds, including a nonincremental run, passed across twenty
projects. The final complete build after the field/layout corrections reports
zero warnings/errors. The latest qualified functional scopes executed
105,174 cases: 105,172 passed and the two unchanged MariaDB transport controls
failed. These comprise Core 99,689, common EF 1,428, MariaDB 12.3 native 3,372,
PostgreSQL 18 plus SQLite memory 546, public consumers 107, NestedSet
coexistence four and benchmark policy/model controls 28. Common EF was repeated
in full after the field repair. Unrequested Explicit cases remain unexecuted;
this is not a fresh complete provider matrix or native SQL Server proof.

The raw count of lines over 120 characters in src/tests/benchmarks decreased
from 449 to 134. An AST-aware check finds no overlong ordinary C# code line:
70 retained lines are documentation and 64 are string content, including
embedded compilation inputs. Their preservation follows the profile's prose
and literal rules. No performance threshold, dependency update, analyzer
suppression, staging or commit was added.

## Remaining review repair qualification (2026-11-05)

This qualification covers the subsequent constructor, adjacency-policy, native
protection, formatting and SDK-tooling repairs. It supersedes the earlier
partial source dispositions listed in the
repair register.
It does not replace historical results with newer counts.

The final nineteen-project .NET 10 Release solution build passed with zero
warnings and errors. Twelve public API baselines, EditorConfig and central
package declarations are unchanged. All 1,321 owned C# files are ASCII, have no
line longer than 120 characters and contain no regular primary constructor.
The inventory contains 524 positional records. Independent source review
reconciled captures, value types, dependent initializers and the actual shared
maintenance/protection consumers. No additional analyzer package was added.

| Current executed scope | Passed | Failed | Qualification boundary |
| --- | ---: | ---: | --- |
| Core | 99,689 | 0 | Complete ordinary suite. |
| Common EF | 1,455 | 0 | Complete ordinary suite, including 37 new physical-policy cases; ten retired SDK style-task controls are removed with that tool. |
| Native MySQL/MariaDB | 20,397 | 12 | Complete ordinary suites in six engine-selected processes; six Doka mapping failures and six Connector GUID escaping failures, one of each per profile. |
| PostgreSQL 15-18 and SQLite file/memory | 1,564 | 0 | Complete ordinary portable matrix, including actual invalid-orientation inspection on both SQLite forms. |
| Public consumers | 642 | 0 | All six MySQL/MariaDB profiles. |
| NestedSet coexistence | 24 | 0 | All six MySQL/MariaDB profiles. |
| Explicit adjacency comparisons | 264 | 0 | 204 native and sixty portable executions; ordinary cases in those classes are already counted above. |
| Benchmark policy/model controls | 28 | 0 | Complete ordinary benchmark-test scope. |
| Generated-process BDN Dry controls | 14 | 0 | All fourteen workload classes execute their 27 actual first-tuple methods on .NET 10; execution checks, not steady-state timing evidence. |
| Fresh local package controls | 6 | 0 | All six RC.1 artifacts, exact private-ABI dependency ranges, useful content and metadata. |
| Total | 124,083 | 12 | 124,095 actual executions; zero skipped cases. The twelve failures are the six Doka and six Connector cases above. |

The native scope uses MariaDB 10.11, 11.4, 11.8 and 12.3 plus MySQL 8.4 and
9.7. An initial combined-engine ordinary invocation incorrectly shared EF's
process-global automatic service-provider cache. That invocation was stopped
and is not qualification evidence. The six documented engine-isolated runs
replace it without a source change, warning suppression or cache reset.

The earlier new cleanup controls also initially asserted gate release before
disposing their scope. Their corrected lifecycle preserves the release
assertions and checks completion and closure before disposal. A focused
31-case repetition and the current complete native runs pass those controls.
Actual native commands, Host saves, compact references, generation transitions,
online rebuild, cleanup and concurrent boundaries remain in the ordinary scope.

There are 782 other unrequested Explicit cases in the selected ordinary
inventories after accounting for the separately executed adjacency and benchmark
controls. They are not counted as passed. This repair is not a fresh all-lane
load/study/comparison matrix. Native SQL Server execution remains unavailable
on this ARM host; its build, model/admission and package-registration evidence
does not become native database qualification.

The existing SCIM compact-identity/public-Host-save workload was also run with
BDN Short against the immutable pre-repair source and final source, sequentially
after the functional processes completed. Both produced real warmup, three
result samples and allocation observations for the same MariaDB 12.3 input.
Mean and median moved in opposite directions; no timing improvement or
regression is established. The small observed total-workload allocation
difference is not isolated Graph-only attribution or a scalability result.
No hardware-based timing/allocation threshold was introduced. The normal
successful native insertion path retains its actual query footprint; anomalous
affected counts require real tuple evidence instead of becoming success proof.

The NuGet vulnerability audit found no vulnerable direct or transitive package.
An isolated SDK 10 consumer restored the six fresh packages, built and executed
all four adapter registrations. Its six Graph binaries match the fresh package
and shipping-build hashes. Source and test-assembly freshness were checked after
generated-process execution. Nothing was published.

All 67 ADR approval states remain unchanged: eighteen accepted, forty-nine
proposed, all with the informed maintainers. No staging, commit, fabricated
revision, sibling change or global configuration change belongs to this repair.

## Review 07 focused follow-up (2026-11-05)

The independent Review 07 reports 124,829 executions including Explicit lanes
for the preceding source: twelve known external transport failures (six Doka
mapping and six Connector escaping cases) and one isolated MariaDB 11.8
administration-connection failure during database cleanup. The review's affected
class rerun passed 195 cases and its three single-case repetitions passed.
It also reports nineteen built projects, six package controls and 42 benchmark
controls including fourteen actual Dry executions. These remain attributed
review results; they are not fresh executions of the subsequent changes below.

The focused repair adds failure-only container-log preservation and removes the
unused compact-original wrapper. The replacement withdrawal regression exercises
the actual productive owner with its existing assertions. The original connection
interruption has no established root cause; diagnostics preserve evidence for a
future occurrence rather than treating the incident as reproduced or fixed.

The final nineteen-project .NET 10 Release build passes with zero warnings and
errors. A focused native selection passed nineteen cases on each of MariaDB
11.8, MariaDB 12.3 and MySQL 8.4: 57 executions, no failed, skipped or unexecuted
cases. It includes three diagnostic writer controls, the actual cleanup-failure
control, two fixture cancellation controls, five service-ownership controls,
four productive withdrawal catalog/disposal cases and four missing-covered-map
cases per engine. Four additional NestedSet coexistence cases passed on
MariaDB 12.3. These 61 executions are not a fresh full-provider matrix.

The native cleanup control intentionally removes only its own database before
disposal. Cleanup then reports the real server error 1008 and retains both log
streams. After all three engine processes exited, their actual containers were
confirmed removed and the six saved log files still existed. Unit controls
verify credential redaction, original failure identity/order and secondary
capture errors, including partially saved evidence. No automatic cleanup retry
or incidental deadline was added. The normal successful cleanup path performs
no diagnostic I/O.

The first sandbox build attempt produced no build evidence and was stopped.
The first unsandboxed build exposed a missing shared-source link in the benchmark
project; the next exposed unsafe concatenated SQL in the new regression setup.
All consumers now link the diagnostic owner, and the setup uses the provider's
identifier delimiter with an owned command. The final complete build and all
executed controls above use that corrected source, without suppression.

The existing twelve external failures were outside this selected regression
scope. Their known cause attribution and Graph's qualified dependency versions
remain unchanged; no provider or Connector fix is qualified by these results.
Public API baselines, ADR approval states and the Git index remain unchanged.

## Doka 10.6.4 integration (2026-11-05)

The user approved updating the joint MySQL/MariaDB provider to Doka 10.6.4.
The current qualification and shipping lower bound use that version; the
shipping range is `[10.6.4,10.7.0)`. MySqlConnector remains exactly 2.6.2 in
qualification, with its shipping `[2.6.2,3.0.0)` range unchanged. Eleven lockfiles
resolve the new provider. Their other package records, including Connector
content hashes, remain unchanged; project-reference records only propagate the
new provider floor. The nineteen-project .NET 10 Release solution builds with
zero warnings/errors, and the NuGet audit reports no vulnerable packages.

Six engine-isolated targeted native runs executed 56 cases each on MariaDB
10.11, 11.4, 11.8 and 12.3 plus MySQL 8.4 and 9.7: 336 executions, 330 passed
and six failed. Every failure is the unchanged unprepared GUID escaping case
from issue 1692, one per engine; all six prepared counterparts pass. None was
skipped, excluded or relabeled as passing. No other failure occurred in these
selected native scopes. These are focused integration results, not a fresh
complete native, Explicit or 124k-case matrix.

All 54 fixed-binary positive controls pass: four direct/buffered and
tracked/untracked host/private-proof cases per engine, four public graph cases
per engine, and the existing Char36-model control per engine. The public cases
use a composite graph-instance key with a `BINARY(16)` component, either opaque
bytes or a deliberately little-endian GUID-to-bytes converter. Ordinary and
generated models are both executed. A mapped Host owner advances its declared
version in the same save as the new node; the public Graph query and independent
stored-hex read preserve exact asymmetric bytes. Private-proof materialization
is covered separately; this does not claim private-proof Host advancement,
binary node/edge IDs or binary compact-layout coverage.

The existing selected regressions cover raw binary carriers, short
`VARBINARY(16)` outputs, native GUID/binary paging, converted/composite identities,
compact references and adjacency Host saves. The shared EF/mapping suite passes
all 1,455 cases, and actual NestedSet coexistence passes four cases on MariaDB
12.3. The complete public consumer suite, including SCIM, passes 107 cases on
MariaDB 12.3. Fresh local package inspection passes six cases. The final selected
portfolio therefore contains 1,908 executions: 1,902 passed and the six known
Connector failures above, with no skipped or unexecuted cases. Earlier repeated
nine-case probes overlap this portfolio and are not added to its count. No
Core-only or portable database matrix is inferred from these results.

Six new local RC.1 packages were consumed by a separate .NET 10 application with
an isolated Graph package cache. Its six Graph binaries match the fresh package
and shipping-build hashes. It builds and runs all four adapter registrations,
loading official Doka `10.6.4+581047a524d25163818fd144146440ea4440a838` and
Connector `2.6.2+775689bb3e1ab55d16171e0795264fa746e364c4` binaries. Their hashes
match the selected native test binaries. These are package/registration checks,
not native PostgreSQL/SQLite/SQL Server qualification.

Early versions of the new Host-save scenario were correctly rejected for an
incomplete domain declaration, missing incarnation and missing proof advancement.
The final scenario uses a complete mapped Host owner and actual version-plus-node
EF save; no product guard or assertion was relaxed. A first scratch consumer
build included fallback-cache source files because they lived under its source
directory. Moving application sources into their own directory fixed the layout;
the final isolated restore/build/run uses only application sources. Those early
attempts are not counted as successful qualification.

Historical matrices above retain their original provider versions, counts and
failures. The Doka half of the old twelve-failure attribution is resolved in the
current source; the driver half remains visible. Existing compiled models must
be regenerated to embed the corrected mapping. No upstream source, public API
baseline, ADR approval, staged content or commit is changed by this integration.

## Unrestricted journey interval qualification (2026-11-06)

A profile-backed three-node earliest-arrival query with two two-minute links
and a ten-minute direct alternative previously generated dominated departures
one tick at a time. Four reproductions exhausted 256 concrete examinations
without a result. The correction applies the existing R2 continuation predicate
to both endpoints of one proved rounded-affine family before retiring its
deferred interval. [D-068](../decisions/D-068-journey-interval-dominance.md) records
the proof, eligibility and retained fallbacks as a proposal.

Executed .NET 10 qualification:

| Scope | Passed | Failed | Evidence in the repository |
| --- | ---: | ---: | --- |
| Complete Core journey selection | 629 | 0 | [Journey tests](../../tests/Doka.Graph.Tests/Journeys) |
| Public consumer suite on MariaDB 12.3 | 109 | 0 | [Public minute-scale regression](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.Waiting.cs) and existing consumer contracts |
| Native MariaDB 12.3 journey selection, including explicit comparisons | 49 | 0 | [Native journey cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Journeys) |
| PostgreSQL 15/16/17/18 and SQLite file/memory journey selection, including explicit comparisons | 66 | 0 | [Provider journeys](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderJourneyTests.cs) and [comparisons](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderJourneyComparisonTests.cs) |

All 853 selected cases passed, with none skipped. The 33 new Core cases include
minute/hour-scale families, parallel prefixes already discarded by the state
store, actual intermediate waiting without deadlines and 26 independent finite
oracle/reference controls. Controls retain finite wait budgets, per-visit limits,
availability gaps, fastest clocks, forbidden waiting, transfers, hop ties and
positive/negative affine slopes with fractional rounding. Existing source,
overflow, cancellation and ownership cases remain active.

The deterministic Core reproduction uses an explicit examination budget to
detect renewed tick enumeration; it has no elapsed-time threshold. Native
regressions use no execution limits and test both presence and absence of the
caller's optional arrival deadline. The [routing executable](../../samples/Doka.Graph.Routing.Consumer/RoutingDemo.cs)
also completed with unrestricted waiting, no first-departure/arrival deadline and
no execution budget, returning 08:04 UTC initially and 08:10 UTC after the closure.

The actual solution builds with 19 projects, zero warnings and zero errors.
This is targeted qualification, not a fresh complete solution matrix or native
SQL Server run. The conservative route remains available when the complete
interval proof does not hold; no universal journey complexity guarantee follows.

## Review 08 infrastructure qualification (2026-11-06)

Review 09 supersedes the earlier Docker-request qualification claim: those
adapter-only controls did not establish the actual cached client's timeout.
Testcontainers had already cached a default 100-second client during builder
construction. The recorded 60-case benchmark run also used a smaller explicit
worker allocation; it did not qualify the shared eight-worker default, whose
parallel generated builds later reached BDN's 120-second build deadline. The
historical passing counts below are retained with those narrower boundaries.
The later Review 09 section records the corrective runtime scope separately.

The nonshipping infrastructure changes use .NET 10 and unchanged provider and
Connector packages. No test or expectation was removed to hide a failure. This
is complete affected native/provider lane qualification plus targeted consumer,
compiler, benchmark and sample checks, not a fresh 124,000-case product audit.

| Executed scope | Passed | Failed | Boundary |
| --- | ---: | ---: | --- |
| Complete native suite including Explicit cases, all six MySQL/MariaDB profiles | 21,189 | 6 | 21,195 executed, no skipped/not-run cases; exactly one unchanged Connector escaping control fails per profile |
| Complete SQLite file/memory and PostgreSQL 18 selection including Explicit cases | 967 | 0 | Actual shared eight-worker default |
| Complete PostgreSQL 15-17 selection including Explicit cases and two fixed SQLite controls | 987 | 0 | One unchanged no-data discovery placeholder for a SQLite-only theory; its two real cases passed in the separate SQLite selection |
| Final benchmark/policy suite | 60 | 0 | Includes all 18 policy/request-ownership controls and all 14 real generated-process BenchmarkDotNet Dry entry points |
| Directly executed samples | 3 | 0 | SCIM, family tree and routing, each with its own MariaDB 12.3 and final resource profile |
| Public consumer suite | 218 | 0 | Earlier affected suite on MariaDB 12.3 and MySQL 9.7 |
| NestedSet coexistence | 4 | 0 | Earlier default MariaDB 12.3 selection |
| Affected common EF compiler/design fixtures | 79 | 0 | Actual compilation with preserved embedded source values |
| Affected Core literal/observation fixtures | 36 | 0 | Exact literals and deterministic budgets remain intact |

The initial native subsets and twelve representative 10,000/100,000-edge load
cases also remain recorded as passing shorter observations. They did not
qualify the first resource candidate for a complete shared-server lifetime.
Some table rows repeat controls from larger selections; they are not a count
of distinct new tests. SQL Server remains a secondary x64 target and is not
claimed as natively executed on this ARM host.

The actual solution built after the final source change with 19 projects,
zero warnings and zero errors. The exact source-controlled Custom profile also
ran through the actual CLI under .NET 10 without personal settings in an
isolated one-file control: operator layout changed and the backing field stayed.
All C# lines are at most 120 characters. The compiler fixtures' constant and
raw-string values were compared before and after the layout correction.

### Resource observations and limits

The final owned-server profile uses independent 2-GiB native, 1-GiB PostgreSQL
and 3-GiB secondary SQL Server ceilings, equal memory-plus-swap limits and the
explicit engine buffers documented in the [capacity model](../../tests/README.md#owned-server-resource-profiles).
Newly owned MySQL/MariaDB processes additionally set `MALLOC_ARENA_MAX=2`.
The actual MariaDB 12.3 process confirmed glibc 2.39, the selected value and no
observed `GLIBC_TUNABLES` or `LD_PRELOAD` override. This bounds allocator arena
count; it is not a byte-allocation limit or proof that every retained byte was
fragmentation. It does not change the Host's environment or production Graph.

All six full native lanes completed under their actual eight-worker default
with only the known Connector case. Docker inspection and cgroup observation
recorded the configured limits and no OOM-killed state in the corrected runs.
PostgreSQL 15-18 and both SQLite forms completed their selected portable lanes:
1,954 executed cases passed. The one PostgreSQL-only no-data placeholder is
not counted as an execution; its actual SQLite cases passed in their own selection.

Docker CLI sampling is not an exact high-water mark. Teardown can race a
read-only inspect/stats call after removal, and host sleep created explicit
observation gaps; missing samples are never treated as zero memory. These
observations qualify the executed workloads and concurrency, not arbitrary
duplicate matrices or a smaller Docker VM. Configured caps and capacity sums
are operating conditions, not machine-dependent performance pass/fail gates.
Benchmark Dry success establishes execution, not steady-state performance.

### Retained failure history and root-cause controls

The first 1-GiB native candidate passed shorter subsets and edge loads but
failed complete lifetimes with OOM-killed servers. A subsequent 2-GiB candidate
without an allocator arena cap also OOM-killed MariaDB 12.3. The five remaining
obsolete baseline runs were explicitly canceled once that candidate was
rejected; they were not counted as successful qualification. Live engine
accounting substantially below anonymous resident allocation motivated the
supported allocator-arena experiment. The final complete native results,
rather than the shorter runs, qualify the corrected native profile.

An initial resource optimization also lowered MySQL table caches and triggered
stored-CHECK reparsing after eviction. An engine-only same-session control
reproduced this on both pinned MySQL versions. Only that newly introduced
tuning was reverted; original CHECK tests, SQL modes, provider behavior and
expected outcomes stayed intact. Startup facts now guard the retained native
MySQL table-cache defaults.

The old abort helper could legally full-scan and request the host-held conflict
row before forming its intended cycle. Deterministic actual InnoDB lock-wait
controls reproduced this on MySQL 8.4 and 9.7 without a stopwatch. Separate
ballast and conflict tables removed that access-path dependency. Genuine native
1213, row counts, victim/transaction assertions and a no-cycle negative control
remain checked.

During the first corrected full matrix, two MariaDB servers exited in their
internal dictionary-latch watchdog at the same instant as documented host
sleep/wake interruptions. This was distinct from OOM; the error string alone
was not treated as proof of the environmental cause. Their complete unchanged
awake repetitions passed with only the known Connector case. No engine health
watchdog was raised or disabled. The original failed runs and captured server
logs remain failures, not reclassified successes.

A PostgreSQL-only selection exposed two fixed SQLite corruption controls whose
fixture reapplied discovery selection when creating their explicit targets.
The fixture now uses the existing catalog resolver; discovery still owns
parameterized selection. Both controls remain active and create no additional
server. The initial failures and explicit cancellation of obsolete-binary work
remain recorded; the complete final repetition passed without weakening either control.

The final request-ownership review also corrected an early-exit test task that
needed independent draining. Adversarial observation-failure/cancellation
controls passed as part of the 60-case benchmark/policy run. A restricted-sandbox
attempt could not bind loopback; the unchanged socket tests passed with the
required local permission. Deliberately induced diagnostic files are removed
only by their owning test; unexpected-failure evidence remains retained.

## Review 09 infrastructure corrections (2026-11-06)

This qualification corrects the first-client, generated-build, descriptor and
Markdown findings without changing shipping Graph code or dependency versions.
All application, test, benchmark and cleanup-probe execution uses .NET 10.

| Executed scope | Passed | Failed | Boundary |
| --- | ---: | ---: | --- |
| Actual cached-client, server facts, deadlock, cleanup and fault-origin selection on all six native profiles | 198 | 0 | Thirty-three cases per engine; real container startup, not only adapter construction |
| Centralized diagnostic-cache and existing writer-isolation controls on all six profiles | 60 | 0 | Includes the blocked-ballast negative control and existing observer/physical-scope contracts |
| PostgreSQL 15-18 owned-server facts | 4 | 0 | Real portable fixture startup |
| Complete benchmark/policy suite, Explicit enabled | 83 | 0 | All fourteen actual generated-process Dry entry points; default shared runner settings without a worker override |
| Direct sample execution | 3 | 0 | SCIM, family tree and routing, each on its own MariaDB 12.3 |

These selected scopes overlap. They are not counts of distinct new tests, a
fresh complete product matrix or native SQL Server qualification. The unchanged
Connector escaping control remains ordinary; it was not selected in this targeted
run, and no passing result is claimed for it.

The actual nineteen-project Release solution builds with zero warnings and
errors. The benchmark run used eight explicitly owned one-CPU load containers,
each with a 32-MiB memory/swap ceiling, throughout execution. Native and sample
checks used the same additional load. Server batches respected the documented
capacity sums; the benchmark runner's actual start/end sequence had a maximum
of one active BDN run. This qualifies that exercised contention pattern, not
arbitrary aggregate workloads or a portable execution-time guarantee. Dry
execution is functional evidence rather than steady-state measurement.

A fresh-process negative reproduction constructed a builder before installing
the process default and started a real container with the cached 100-second
client. The corrected order started a real container with the effective infinite
client timer. Native regressions read that actual cache on every profile. The
public platform decorator preserves endpoint authentication, session metadata
and platform normalization; private dependency state is never replaced. Separate
upstream discovery, port-binding and Ryuk boundaries remain documented in
[testing](../../tests/README.md#owned-server-and-docker-request-boundaries).

The explicit smoke path sets infinity on final attributed run/case configs,
after BDN merging, and ordinary tests inspect actual build partitions. The
smoke theory disables parallel execution through xUnit's supported method-level
setting; the shared ordinary worker profile remains intact. Native startup also
owns soft/hard `nofile=16384`, requests the same server limit and verifies it
alongside the unchanged MySQL cache facts. Unit controls preserve unrelated
limits and replace inherited 1,024/4,096 descriptor values.

The initial new ballast observer passed but repeatedly read a stale diagnostic
snapshot. Its cached `INNODB_TRX` reads now use the existing server-owned gate
and centrally defined quiet interval, including the existing MariaDB observer.
MySQL's live `performance_schema` observer retains its direct path. The control
observes actual premature lock waits independently of old SQL text, cancels and
drains the blocked writer, and still verifies the genuine intended native abort.
No elapsed-time threshold defines success.

Deliberate failure diagnostics remove their unique leaf and only an empty
container parent; sibling evidence and profile directories survive. Filesystem
controls cover both forms. Existing empty parents were removed nonrecursively;
nonempty failure evidence was retained.

The repository Custom profile disables Markdown reformatting, and the documented
CLI excludes Markdown. An isolated actual Custom CLI run under .NET 10 changed
C# layout, preserved Markdown bytes and compiled all three linked container
helpers in both narrow and broad import contexts. The profile's only additional
semantic change is its Markdown flag. The coverage expressions are restored as
inline code. Both engineering standards versions retain matching structure and
examples. Source checks found no C# line over 120 characters; local documentation
file links resolve. No global Rider settings, staged content or commit changed.


## Fresh-process startup qualification (2026-11-07)

The explicit `ContainerStartup` lane extends actual-client regression coverage
beyond the native fixture. It uses the existing executable xUnit assemblies,
without new projects, dependencies, sample switches or shipping changes. One
shared test-only observer reads the actual initialized cache; it does not
initialize the Graph endpoint while observing. Each selected process first
requires that cache to be empty.

| Executed scope | Passed | Failed | Boundary |
| --- | ---: | ---: | --- |
| Portable provider, three sample entry points and intentional early-builder rejection | 5 | 0 | One fresh child per case; real PostgreSQL 18 or owned MariaDB 12.3 |
| Native and PostgreSQL benchmark startup branches | 2 | 0 | Actual database owner startup and cleanup; no generated BDN workload builds |
| Existing native actual-client control on all six profiles | 6 | 0 | Same shared cache observer, real fixture servers |
| Ordinary benchmark/policy selection | 72 | 0 | Sixteen explicit cases not run: fourteen BDN smoke cases and two startup cases |

The sample checks invoke each executable assembly's actual compiler-generated
entry point, require exit zero and inspect the initialized client afterward.
The external sample connection override is removed in the child so a configured
external server cannot bypass the container path. Samples retain their normal
console cancellation contract; the parent owns the child process lifetime.

The intentional early-builder case must produce a failing child with the
specific finite-client assertion, which the parent verifies as its expected
negative result. An unrelated failure or a passing child cannot satisfy that
control. The parent checks exactly one selected type/method and a completed XML
outcome consistent with exit status. Ordinary guards reject empty selections,
skipped outcomes and calls canceled before launching. The post-launch
kill/reap/output-drain cancellation path was source-reviewed, not separately
fault-injected during this qualification.

The actual nineteen-project .NET 10 Release solution builds with zero warnings
and errors. Initial test harness attempts expected a Task from the sample entry
point; the compiler-generated binary entry point actually returned an integer
after completing the sample. Correcting that expectation required no sample or
product change, and the complete seven-case startup lane then passed.

This is targeted startup qualification without CPU-load injection or a new
complete product matrix. The fourteen BDN Dry workloads, native SQL Server and
the known Connector escaping control were not rerun here. Earlier evidence
retains its original scope. The ordinary selection starts no extra containers
for the new startup lane. The accepted fixed resource environment is documented
as a prerequisite; there is no reduced fallback profile or change to consumer
database support. ADR approval status remains unchanged.
## Responsibility and migration qualification: November 9, 2026

This entry records the bounded responsibility refactor and the first complete
scaffolded migration-chain qualification. It does not supersede historical
execution counts or establish unexecuted provider combinations.

### Responsibility review

Every baseline product file over 1,000 lines and method body over 100 lines was
reviewed: 45 files and 248 methods, with no missing or duplicate candidate keys.
The review distinguishes mixed responsibilities from closed grammars, algorithms
and resource-owning state machines. The latter retain specific ownership and
ordering explanations; file movement alone does not close a finding.

Source/model/proof planning, compiled binding records, native acquisition and
query preparation, Host-save rules and journey input processing now have
explicit function boundaries. See [architecture](../architecture.md) and
[D-069](../decisions/D-069-responsibility-decomposition-and-migration-qualification.md).
Source-size values include layout, local functions and literals and are not
performance or correctness thresholds. Files over 2,000 lines decreased from
five to zero; method bodies over 400 lines decreased from four to zero.

Actual compiled baseline/current comparisons preserve public/protected API,
nullability/defaults, assembly references and friend contracts in Core, EF-common
and MySQL. Async-state-machine counts remain 97, 499 and 653 respectively.
The introduced node-validation closure was detected and removed. No IL boxing
targets the new readonly helper contexts; the existing direct-field-address
reader proof remains intact. These checks do not measure allocation bytes,
throughput or end-to-end memory consumption.

The saved `Built-in: Custom` profile ran through the existing Rider CLI on the
changed C# sources with .NET 10. Decoded SQL/string values and field initializers
were unchanged by that cleanup. Subsequent bounded corrections were separately
checked. No global settings, driver changes, staging or commits were performed.

### Executed regression scope

| Run | Actual result |
| --- | --- |
| Core, ordinary | 99,724 executed and passed. |
| Offline EF, final artifact | 1,515 executed and passed, including adversarial compiled-model/proof cases. |
| Portable providers, ordinary primary selection | 1,570 executed and passed; 349 explicit cases not run. SQLite file/memory and PostgreSQL 15 through 18 selected. |
| MariaDB 12.3, complete ordinary native suite | 3,724 executed: 3,723 passed and the unchanged Connector escaping control failed; 117 explicit cases not run. |
| MySQL 9.7, complete ordinary native suite before selector correction | 3,726 executed: 3,717 passed, the Connector control failed, and eight health-probe test-selector cases failed; 117 explicit cases not run. |
| Corrected complete origin, pair-guard and Host-domain classes | 214 executed and passed on each of MariaDB 12.3 and MySQL 9.7. |

The MySQL health SQL expectations contained a different line break than the
unchanged product command. An isolated immutable HEAD build reproduced four
selected failures in ten executed cases; the other four failures consumed the
same stale oracle. The correction centralizes the exact complete-command
expectation and retains all origin, single-hit, tampering, failure-order and
cleanup assertions. The complete MySQL suite was not repeated after that
test-only correction; the three complete affected classes were repeated.

No new load, benchmark or native SQL Server run is claimed. The host is ARM;
SQL Server remains an explicitly selected secondary native target. The other
four joint-provider profiles were not rerun as complete native suites here.
The dependency audit reported no vulnerable packages in the configured sources.

### Complete migrations and remaining dependencies

The two new test assemblies use actual provider scaffolding, complete generated
C# compilation, `IMigrator`, native catalogs and migration history. They reuse
the existing container fixtures and SDK compiler, with independent case
databases and assembly-owned server lifetimes. SafeMigrations 10.7.0 adapters are
test-only dependencies. See [migrations](../guides/migrations.md) and
[target selection](../../tests/README.md#migration-qualification).

| Run | Actual result after harness corrections |
| --- | --- |
| Ordinary migrations before explicit host preparation: MariaDB 12.3, PostgreSQL 18, SQLite file/memory | 30 executed: 20 passed and 10 SQLite populated-upgrade cases failed on EF Core 10.0.14 rebuild ordering. |
| Ordinary migrations with explicit SQLite host preparation: the same four targets | 42 executed: 32 passed and 10 SQLite Down/retirement cases failed at unsupported `DropForeignKeyOperation`. Both populated staged upgrades and the separate exact one-step failure controls passed. |
| Optional SafeMigrations: the same four targets | 38 executed: 26 passed, eight MariaDB scaffolding cases rejected required engine metadata, and four SQLite downgrade cases rejected the private-table retirement plan. |

Initial runs additionally exposed incorrect harness setup: omitted InnoDB table
metadata and dependency-unaware seed ordering against an already migrated
schema. The harness corrections preserve Graph qualification and FK enforcement;
the final results above isolate the actual remaining dependency boundaries.

The exact ordinary SQLite generated SQL was independently replayed and failed
at the same child copy before the new parent key was published. The explicitly
selected host preparation now establishes the complete parent keys in a
separate actual scaffolded migration. Both SQLite forms passed staged Up,
data/catalog/history preservation, unchanged prepared rescaffolding, public
rebuild/reachability and physical cross-graph FK rejection. The original direct
Up failure controls also verified unchanged data, history and catalogs after
that specific failure; this does not establish rollback for arbitrary migrations.

The generated ordinary SQLite Down and forward retirement still fail when
removing a relationship from a retiring private table absent from the target
model. Five positive lifecycle scenarios per SQLite form remain visibly red.
Preparing host parent keys does not change that private adjacency cycle.
SafeMigrations applied the populated upgrade, but rejected its later cyclic-table downgrade.
The native optional table contract cannot currently preserve the required
InnoDB annotation. These are open qualification limits, not passing cases or
malformed Graph-model fixes. No affected case was removed or weakened.

Complete lifecycle qualification for these combinations remains open. The user
selected the staged ordinary upgrade and keeping both SafeMigrations findings
open. The user separately selected keeping the additional ordinary SQLite
retirement boundary open as well. No duplicate migration
executor, weakened scoped FK, mandatory optional dependency or sibling-project
patch was introduced. D-069 remains proposed; implementation authorization does
not accept other ADRs.


## Package and dependency-boundary qualification: November 10, 2026

The maintenance baseline is Doka 10.6.5 and the four existing test-only
SafeMigrations 10.7.1 adapters. MySqlConnector remains 2.6.2 and all application,
test and sample targets remain .NET 10. Fourteen lockfiles changed only the
approved Doka/Safe versions and associated dependency metadata; the audit
reported no vulnerable packages across the twenty-one solution projects.

The direct-ADO GUID probe retains its two distinct contracts on every native
profile: exact prepared-byte success, and exact pinned-driver error 1406 with
no inserted row for unprepared NO_BACKSLASH_ESCAPES. All twelve selected cases
passed. This is neither a driver fix nor an alternative failure accepted by a
Graph success test.

Ordinary SQLite without the optional adjacency cycle has positive Down/reapply
and forward-retirement checks with proofs, workspaces and prepared host keys.
The unsupported generated cyclic retirement has separate exact exception and
unchanged host/private values, catalog and history controls. Five supported
cyclic lifecycle scenarios execute positively through SafeMigrations, on both
SQLite storage forms and in both registration orders, over populated adjacency.

| Executed scope | Result |
| --- | --- |
| Initial full Release solution build | Twenty-one projects, zero warnings/errors. |
| Core | 99,724 passed. |
| Common EF | 1,515 passed. |
| Connector prepared/unprepared characterization, all six native profiles | Twelve passed, no skipped cases. |
| Ordinary migrations, all twelve primary targets | 104 passed, no skipped cases. |
| Optional Safe migrations, all twelve primary targets | 122 executed: 110 passed and twelve MySQL failures, no skipped cases. |
| Optional Safe default selection | 58 passed, no skipped cases. |
| Documented MariaDB-only migration selections | Eight ordinary and fourteen optional passed. Only unrelated empty SQLite-family theories were not executed. |
| Local package contracts | Six passed against six locally packed artifacts; no publication. |
| Ordinary benchmark declaration/contracts | 72 passed; sixteen explicit cases not selected in that particular run. |
| Complete benchmark contract and explicit process suite, isolated after functional matrices | 88 passed, including fourteen actual generated-process BenchmarkDotNet Dry cases; no skipped or unexecuted cases. |

The all-target optional run exposed a different SafeMigrations 10.7.1 MySQL
postcondition defect. MySQL 8.4.13 and 9.7.4 create the required Scope table
correctly, but flatten associative CHECK chains into displays not recognized by
the adapter's comparison candidates. Both native catalogs were captured before
cleanup; ActiveTuple and TargetTuple fail comparison while DistinctTarget and
NextGeneration match. Table columns, ordering, null/defaults and InnoDB agree
with authored DDL. Two registration-order cases reproduce it on each engine.
The twelve affected cases retain their positive assertions. No Graph CHECK is
removed, no guard disabled, and no version-regression attribution is inferred
without a previous-version run. See the [migration boundary](../guides/migrations.md).

The complete native ordinary/explicit matrix finished with 23,049 passed and
zero failed or unexecuted cases across all six MySQL/MariaDB profiles. Its
captured test/product/provider/driver binaries remained unchanged during the
run. The complete portable ordinary/explicit process passed 1,919 cases on
PostgreSQL 15-18 and SQLite file/memory, with no failed or unexecuted cases;
its captured binaries also matched after the final solution build. The public
consumer process passed 654 cases and NestedSet coexistence passed twenty-four
across all six native profiles. All three real sample entry points returned
success after executing their demos and owning their container cleanup.

The final ordinary `dotnet test` solution run returned exit zero: 106,816
executed and passed across ten test assemblies. Its 488 unselected explicit
cases are retained separately from executed tests; they are not counted as
passes. Each of those same named cases passed in the separately selected full
native, portable, benchmark or packaging run. Both migration suites passed
again in this standard run, including
forty ordinary and fifty-eight optional cases on the default selection.
The separate all-target optional Safe run remains 110 passed and twelve
MySQL failures. A green standard run does not make that broader integration
green. SQL Server remains unexecuted on this ARM host. No commit, push, CI or
release workflow is included.

The nonoverlapping Core/common, six native, portable, public consumer,
coexistence, two migration, full benchmark and local packaging processes contain
127,205 actual executions: 127,193 passed and twelve failed. Every failure is
the independently reproduced optional SafeMigrations MySQL CHECK-display
boundary above. Focused probes, the standard solution run and sample launches
are separate overlapping validation and are not added to that portfolio count.
Dry execution is not a steady-state timing or memory-performance claim. The
scoped Custom cleanup ran on .NET 10; the file-level inspection reports no
pattern/enumeration/cancellation categories in the changed files, with sixty-seven
other IDE hints retained rather than a blanket IDE-clean claim. HEAD and index
remain unchanged.

## Central standards adoption qualification (2026-11-19)

The central standards migration preserves the .NET 10 product contract and the
existing provider/package baseline. The Release solution build completed with
zero warnings and zero errors. These results qualify the current working tree;
they do not imply a new release or approval of proposed architectural decisions.

| Selection | Executed | Result |
| --- | ---: | --- |
| Core, ordinary | 99,796 | All passed. |
| EF foundation, ordinary | 1,840 | All passed, including nine shared target-selection cases. |
| Native MariaDB 10.11, ordinary | 3,775 | All passed; 117 explicit cases were not selected. |
| Native MariaDB 12.3, ordinary | 3,776 | 3,775 passed; one database-cleanup failure, described below. |
| Native MySQL 8.4, ordinary | 3,778 | All passed; 117 explicit cases were not selected. |
| MariaDB 11.4/11.8 and MySQL 9.7, focused | 128 each | All passed. Image, direct/feature-read and adjacency/rebuild classes. |
| Portable PostgreSQL 15-18 and both SQLite targets, ordinary | 1,800 | All passed; 350 explicit cases were not selected. |
| Consumer, MariaDB 12.3 | 121 | All passed, including four actual demo outcomes and four pre-cancellation cases. |
| NestedSet coexistence, MariaDB 12.3 | 4 | All passed. |
| EF migrations, default targets | 40 | All passed. |
| SafeMigrations, default targets | 58 | All passed; this does not qualify the known MySQL-specific adapter gap. |
| Benchmark infrastructure, ordinary | 105 | All passed; 28 explicit cases were not selected. |
| Actual fresh-process startup lanes | 8 | Six provider/sample and two benchmark cases passed. |
| Local shipping package contracts | 6 | All passed. |
| Actual generated BenchmarkDotNet Dry selections | 2 | CoreWeightedBenchmarks and StructuralBenchmarks passed. |

The MariaDB 12.3 failure occurred during `DROP DATABASE` after the rollback test
body completed. The server reported that its database directory was not empty;
a remaining `NativeEdges.TRG-` trigger metadata file was observed and the server
logs were retained. Repeating the entire affected `GraphMutationRollbackTests`
class in a fresh fixture passed all eight cases. The original failure remains
part of the qualification result: the underlying cause was not established,
and the successful repetition is not proof that it has been fixed. No retry,
skip, assertion relaxation or cleanup-error suppression was introduced.

Four explicitly requested Coverlet runs completed successfully: the complete
Core and EF suites, ordinary benchmark infrastructure, and 65 provider-model
cases. All six shipping assemblies have real measured line and branch records;
HTML, Cobertura and JSON reports were generated with the repository-local
ReportGenerator tool. SQL Server measurement covers model code, not a native
SQL Server. These selections overlap other rows and must not be added as
independent functional cases. No coverage threshold or timing gate was added.

All six actual shipping DLLs, dependency manifests and NuGet packages were
inspected. Conditional IDE annotations emit no JetBrains attributes or assembly
reference; annotations, collectors, reporting tools and other development assets
do not leak into shipping dependencies. Exact internal package-version pins and
all eight original static `UseGraphs` binary signatures remain intact.

A bounded Release IL comparison of shared target selection and extracted
adjacency row helpers found no added per-row heap owner or display class. The
single asynchronous source-page ownership frame and its relevant cleanup order
remain intact. This is not a whole-library allocation or throughput measurement.
SQL/numeric literal preservation and binding-aware test renaming were checked
separately. No fresh whole-repository Rider inspection, complete explicit matrix,
native SQL Server run or performance comparison campaign is claimed here.

## Dependency update qualification (November 21, 2026)

The selected baseline is SDK 10.0.404 / runtime 10.0.15, EF Core 10.0.15,
Doka 10.7.0, MySqlConnector 3.0.0, Npgsql and its EF adapter 10.0.4, and the four
optional SafeMigrations adapters 10.7.3. Test tooling uses Test SDK 18.12.0,
xUnit v3 mtp-off 4.0.3 and Testcontainers 4.17.0. The local ReportGenerator
manifest selects 5.6.1 and its actual .NET 10 asset. Graph package version
10.0.0-rc.1 and exact internal package dependencies remain unchanged.

At the initial checkpoint, a 21-project Release build, the final native
test-control rebuild and a strict locked restore/audit succeeded. This was the
independently restorable selection: the actual 22-project solution still needed
a compatible published NestedSet MySql adapter. The then-published 10.x adapters
excluded Doka 10.7.0, so its new lock, actual solution restore/build and
coexistence execution remained pending. NU1608 was not suppressed. The
[later completion](#nestedset-1040-coexistence-completion-november-22-2026) below
records the compatible publication and actual closure of that prerequisite.

| Executed selection | Passed | Boundary |
| --- | ---: | --- |
| Core | 99,796 | Complete ordinary suite. |
| Common EF | 1,840 | Complete ordinary suite. |
| Native MariaDB 12.3 | 3,779 | Complete ordinary suite; 117 explicit cases not selected. |
| Native MySQL 8.4 | 3,781 | Complete ordinary suite; 117 explicit cases not selected. |
| Four other native transport profiles | 256 | 64 cases each on MariaDB 10.11, 11.4, 11.8 and MySQL 9.7; not full ordinary suites. |
| Portable providers | 1,800 | PostgreSQL 15-18 and both SQLite forms; 350 explicit cases not selected. |
| Public consumers | 121 | Actual consuming assemblies. |
| Normal EF migrations | 40 | MariaDB 12.3, PostgreSQL 18 and both SQLite forms. |
| SafeMigrations primary selection | 66 | MariaDB 12.3, MySQL 9.7, PostgreSQL 18 and both SQLite forms. |
| SafeMigrations MySQL 8.4 | 14 | Five existing SQLite-only theories have no rows in this target selection. |
| SafeMigrations SQLite selection | 42 | Both SQLite forms; overlaps the primary selection. |
| Benchmark infrastructure | 105 | 28 explicit cases not selected. |
| Fresh-process container startup | 8 | Six provider/sample and two benchmark entry checks. |
| Actual BenchmarkDotNet Dry selections | 2 | StructuralBenchmarks and CoreWeightedBenchmarks; four workload methods in total. |
| Shipping package contracts | 6 | Actual packed NuGet artifacts and exact internal dependency boundaries. |

These selections overlap and are not an aggregate count of independent cases.
The two complete native processes each used two workers while the portable
process ran concurrently; the repository's ordinary eight-worker configuration
was not changed. All started repaired-state selections passed without retries.
No coverage percentage, performance comparison or full explicit matrix is claimed.
Native SQL Server execution remains unavailable on this ARM host. Earlier dated
qualification and failure rows above retain their original inputs and results.

Connector 3.0.0 changed variable-binary metadata: VARBINARY(16) reports byte[],
while fixed BINARY(16) retains Guid under binary Guid formatting. The initial
native preflight exposed 33 old-header/expectation failures. The Graph header
qualification and corresponding controls now select the exact type from the
protected physical column kind. All 64 corrected preflight cases passed,
including three new wrong-kind witness controls. Prepared and unprepared GUID
inserts both require exact successful bytes; the old error-1406 result is not
accepted. No binary witness, parameterization or transaction guard was relaxed.

The actual six packages target net10.0. Private development dependencies remain
outside their shipped dependencies. Native NuGet version comparisons verify the
shipping floors and reject next-major prereleases. The canonical local tool
manifest is now [.config/dotnet-tools.json](../../dotnet-tools.json), where
Dependabot's native NuGet discovery finds it. The tool ran against an existing
coverage fixture; this validates report generation, not new coverage collection.

[Dependabot](../../.github/dependabot.yml) covers NuGet, the pinned SDK and the
actual Docker image catalog. Its framework-family exclusions reject .NET 11,
including prereleases, without capping independently versioned tools at 10.
Source-backed discovery and finite native NuGet comparison controls were checked;
a live Dependabot update job was not executed. All 21 actual restored project
graphs select net10.0 and no framework-aligned version-11 packages.

All thirteen database image pins were verified against their registry manifests.
Published numeric MariaDB/MySQL tags were retained with current digests;
unavailable successor MariaDB image tags were not invented. PostgreSQL pins are
15.20, 16.16, 17.12 and 18.7. SQL Server image pins were checked as registry
artifacts, not executed natively. The separately reproduced MariaDB 12.3 parallel
DDL/trigger-backup cleanup defect remains an engine finding; these dependency
updates do not claim to fix it or authorize MariaDB source changes.

## NestedSet 10.4.0 coexistence completion (November 22, 2026)

The published MySql adapter 10.4.0 targets net10.0, pins the common NestedSet EF
package exactly to 10.4.0 and permits Doka `[10.7.0,10.8.0)`. The actual
coexistence lock resolves all three NestedSet packages to 10.4.0, Doka to
10.7.0, MySqlConnector to 3.0.0 and EF Core to 10.0.15. The package remains a
private test dependency; shipping Graph packages gain no NestedSet dependency.

The actual 22-project solution restored successfully, then passed a locked
restore with the strict NuGet audit and a Release build with zero warnings and
zero errors. All 22 restored project graphs select net10.0 and no
framework-aligned version-11 packages. No project was removed, substituted or
isolated to bypass a dependency conflict, and NU1608 was not suppressed.

The full coexistence assembly passed all 24 cases, with zero failures, skips or
not-run cases: four each on MariaDB 10.11, 11.4, 11.8 and 12.3 and MySQL 8.4 and
9.7. Both registration orders use the real published NestedSet implementation;
the tests retain actual save/read and long-offset paging assertions. The
configured-version diagnostic now matches 10.4.0.

Only the central NestedSet pin, its test diagnostic and the coexistence lock
changed the compiled/test dependency inputs in this continuation. Other project
locks and production source are unchanged. The previously recorded native,
portable, migration, consumer and benchmark selections were not repeated; this
completion does not claim a new whole-solution test run, complete explicit
matrix or native SQL Server execution. The independent MariaDB engine cleanup
finding remains open. No commits, staging or publication were performed.
