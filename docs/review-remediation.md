# Review remediation register

Status: Review 06 cleanup follow-up qualified, 2026-11-05. The earlier complete-scope
qualification below belongs to its preserved source snapshot; it does not close
the newer benchmark, package, cache or source-style findings. The [current ledger](coverage.md#complete-review-remediation-2026-11-04)
records actual scopes, known external failures and retained user boundaries.
Source responsibility review and executed runtime evidence remain separate.

The public function scope remains unchanged. No commit, staging, publication, CI,
Doka source change or MySqlConnector change is part of this repair. The later
Review 03 follow-up has three individually approved package changes.
SQL Server remains secondary. Known external transport controls remain visible
in every profile where they reproduce.

The [2026-11-05 attribution correction](testing.md#known-external-transport-failures)
identifies the retained pair as a Doka `BINARY(16)`/`byte[]` mapping defect and
a separate Connector GUID escaping defect. That checkpoint's six-profile result
contains six failures of each kind. Historical execution counts and outcomes below are
unchanged; correcting attribution does not close or turn either failure green.
The [November 21 dependency qualification](coverage.md#dependency-update-qualification-november-21-2026)
records the later Doka and Connector updates and their actual verification scope.

## Earlier repair dispositions

These rows preserve the earlier repair scope. The Review 04 follow-up below
records the current reopened and additional findings.

| Finding | Disposition and concrete owner | Confirmation and retained boundary |
| --- | --- | --- |
| R-01: Uncommitted work and temporary-only sources | The user requires a final personal review before selecting commits. Earlier recovery archives preserve their recorded source scope; product sources belong in this repository. Final repaired-source backup is a separate closure verification. | Retain that Git boundary; final source backup/index integrity is verified separately from runtime qualification. Same-disk archives are recovery copies, not independent off-site backup. |
| R-02: Broken solution build | The actual repaired Release solution build completed with zero warnings/errors. | Final Core 99,682/common 1,354 passed; exact native/portable functional and explicit scopes are tracked separately in coverage. |
| R-03: No usable SCIM consumer | The [public service](../samples/Doka.Graph.Scim.Consumer/ScimMembershipService.cs) and external consumer tests execute on native MySQL/MariaDB and the actual PostgreSQL/SQLite mapping. | All thirty-six public SCIM service cases and six footprint cases passed across the six portable targets, inside the final 1,558-case functional process. |
| R-04: Core capabilities without public consumers | Public costs, validity and journey terminals dispatch the Core engines; [routing](../samples/Doka.Graph.Routing.Consumer/README.md) demonstrates usage. | The completed Core/common/native/portable suites exercise the public consumers, including structural, cost, validity and journey behavior. |
| R-05: Transaction prerequisites surprise ordinary callers | [Provider setup](provider-quickstart.md#read-and-write-isolation) now states separate read/write levels and Host-owned transaction/retry behavior. | Public consumers use the documented adapter isolation levels; the completed native/portable suites retain their rejection and transaction semantics. |
| R-06: Documentation describes another source state | The [README](../README.md) is now an integration entry point; dated measurements remain in coverage. | Current source links and final executed scopes are reconciled; the original dated ledgers remain historical evidence. |
| R-07: Only MariaDB qualification | Primary PostgreSQL/SQLite and all six retained MySQL/MariaDB profiles have executed evidence in the baseline/re-review. | All six complete native processes and the six-target portable process qualified repaired paths. Native SQL Server remains unavailable in this ARM environment. |
| R-08: Mixed and disproportionate protection responsibilities | [Native index qualification](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphNativeIndexQualification.cs) and [parameter snapshots](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphNativeParameter.cs) now have independent owners. Lifecycle and generation evidence own their mutable state, native capture/validation and accounting. Lower-level reads/locators no longer depend on the write coordinator to qualify indexes. | Baseline/source review retained native guarantees and corrected two extraction-created lifecycle authority risks. Final six-engine native and six-target portable qualification retained only the twelve known transport failures; tests and smaller files alone do not establish the architectural result. |
| R-09: Version-specific runtime lists | MySqlGraphServerCapabilities parses server-reported version once; all native policies use genuine feature minima instead of test-image patch whitelists. Rollback classification retains execution, transaction and inactive-witness evidence. | Common/native capability and failure controls executed in the completed scopes; all six native profiles completed with only the known external controls. No rollback guarantee is inferred from a version string. |
| R-10: Proposed technical decisions and delivery bookkeeping | [Decision audit](decisions/decision-audit.md) now preserves 17 explicit user approvals and restores 48 unauthorized technical acceptances to proposed; D-066 remains proposed. | Current count: 17 accepted, 49 proposed. Original dates and incorrect historical acceptance entries remain, with explicit retraction; implementation authorization is not formal acceptance. |
| R-11: Error hierarchy described too broadly | [Failures](contracts.md#common-failures-and-completed-boundary-information) and architecture distinguish Graph-defined errors from original CLR, native and cancellation exceptions. | Exception identity and completed-boundary controls passed in their completed Core/common/native/portable scopes. |
| R-12: Runtime-DDL claim conflicts with execution | [Temporary workspace requirements](provider-quickstart.md#temporary-workspaces-and-permissions) explicitly cover create/index/drop during normal operations, privileges and read-only limits. | Native denied-right/read-only controls remain in the completed suites; durable installation still belongs to migrations. |
| R-13: Performance unproven at realistic size | The [shared large workload](performance/scalability.md) executes direct/adjacency public rebuild, reads, writes and tracked Host changes at 10k/100k edges. MariaDB 12.3 and PostgreSQL each passed all four selected cases. | The earlier all-engine large checkpoint passed 24 cases. Final explicit MariaDB 12.3 and PostgreSQL 18 selections passed their large cases; other explicit-profile repetitions retain their historical scope. Complete portable process passed all 1,902 cases. Native rows/transport and material process allocation costs are published without hardware-sensitive gates. |
| R-14: Tests do not exercise public consumer behavior | External SCIM tests cover alternatives, net effects, rollback, no-op and opaque identity; the public examples are compiled. | All six native external-consumer targets passed inside the 630-case public suite; all six portable public SCIM targets passed in the functional provider suite. Internal tests do not substitute for these consumers. |
| R-15: Forwarding-only mutation input wrapper | The Core [GraphValue](../src/Doka.Graph/Mutations/GraphValue.cs) is the single omitted/specified value contract; the redundant EF wrapper is removed by this repair. | Callers compile, and the complete common suite retains explicit-null/omitted, expression and generated-model controls. |
| R-16: Repeated native algorithms and lifetime handling | Mapped-value snapshots and unchanged diagnostic forwarding now have one definition. Shared adjacency maintenance removes duplicate ordering; distinct native observed-read and ordinary-read lifetimes retain their contracts. | Parameter/codec and index method bodies were compared against the preserved baseline. The native focused scope passed 419 cases; final broader native qualification completed with only the known external controls. |
| R-17: Diagnostics and delivery foundation | ActivitySource/Meter and public terminal tests exist. The authorized repository [MIT license](../LICENSE) is present; release/packability work remains explicitly deferred. | The approved license matches the reference repository, and diagnostic consumer controls executed. `IsPackable=false` is an unpublished delivery boundary, not a claim of a released package. |
| R-18: Opaque names and inflated summaries | StorageChecks names the complete retained storage constraint inventory. Selected XML summaries now identify borrowed mappings, native probes and proof ownership. Opaque proof/workstream abbreviations are expanded in the architecture and affected records. | No blanket word-count cleanup or semantic weakening. Internal naming has no serialized-format change; source links resolve and all changed content is ASCII. |
| R-19: Generated embedding caches in source tree | Partial: the recurrent cache was moved outside the product by identity-preserving relocation; owned invocations explicitly select an external cache directory. An uncovered session-start child-process path can still initialize a relative cache. The user declined the proposed global hook edit, so that host boundary is unchanged. | The recorded relocation retains 22 file identities and timestamps; source-tree absence was checked afterward. The exact historical creator is not proven. Neither relocation nor ignore rules establish prevention for future unconfigured host processes. |
| R-20: Repeated version concern | Merged into R-09. | No separate implementation or fabricated additional finding. |
| R-21: Adjacency with no reader | Productive native cursor, workset and result routes consume adjacency. | Direct/adjacency large cases and original-identity/eligibility controls executed in the completed native/portable scopes. |
| R-22: Broad MySQL protection without adjacency | [Lock-scope documentation](provider-quickstart.md#instance-anchors-and-lock-scope) states complete-scope/table consequences and existing instance-anchor mapping. | The 10k/100k local-write comparison and native concurrency controls executed. An anchor does not promise every native FK/range lock is local. |
| R-23: Parsers and framework internals | CHECK inventory now compiles expected predicates once and observes each catalog predicate once, preserving exact-before-fallback matching and shared string syntax. The isolated .NET 10 raw-zone adapter remains because public rule export loses required detail; no equivalent smaller-footprint replacement was established. | Focused native parser/parameter/schema/lifecycle scope passed 419 cases. Expected token lists now remain together: less repeated parsing does not establish universally lower peak memory. The six final native functional processes preserve only their known external controls. Provider convention ordering remains a single pinned integration boundary because Doka exposes no public ordering marker; provider upgrades require renewed qualification. |
| R-24: Production hooks used only by tests | GraphExecutionMetrics publishes one fixed logical-operation ledger selected only by execution-number listeners; public terminals consume completed work, ownership, capacity and numeric-magnitude measurements. | Actual public terminal proof, no disabled-path collector, no payloads/extra SQL, original errors preserved, comparison/ownership evidence retained. |
| R-25: Pre-release format compatibility | One complete manifest version 5 / storage format 4 grammar replaces conditional old readers/writers. | Generated/runtime parity and malformed/old-version rejection. No released-format compatibility is implied. |
| R-26: Duplicated model and recurrence rules | Canonical type/component/native tuple/nullability inspection now has one pure owner consumed by ordinary binding and generated-model reconstruction. Shared property selection, address layouts, owner-image rules and recurrence union remain authoritative; lifecycle-specific representations and finite/true-bound outputs remain distinct. | All 1,354 common cases passed, including nine new actual-model canonical cases and 53 shared maintenance cases. Initial malformed-model tests exposed shared fixture-model contamination; per-case model isolation fixed it without product-check changes or serialization. |
| R-27: Large mixed units, locking and cleanup literals | Owned gates replace self-locks. R-38 removed the independent fixed cleanup deadline; Host/native command policy remains. Source-capture/protection responsibilities now have independently consumed data/behavior owners. | Completed Core/common and MariaDB 12.3 controls retain cleanup ordering, cancellation and ownership. All six native profiles completed with only the known external controls; no public tuning knob was added. |
| R-28: Host save incompatible with adjacency | Coordinated Host saves consume the shared before-capture/withdrawal/verified-publication transition while retaining adapter-native commands and locks. Local point/incident changes maintain all relevant generations. | Native MariaDB 12.3 and selected portable Host/online/SCIM controls executed; the final portable functional process passed all 1,558 cases; explicit lanes are separately recorded. |
| R-29: Portable Host-save full population work | Portable Host saves use affected point/incident images for local changes. Only actual instance/nonlocal-dependency impacts retain complete suspension/repopulation; explicit maintenance retains full audit. Mutation-group delta admission is header-only; requested global deltas remain population-dependent. | Published SCIM mapping: PostgreSQL add/no-change/rollback counts 98/0/104 and SQLite 71/0/68 at both 8 and 40 background memberships. Large local layouts and affected-corruption/identity/online controls passed in selected scopes; complete portable matrix passed all 1,902 cases. |
| R-30: Duplicate adjacency semantic owners | [GraphAdjacencyMaintenance](../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencyMaintenance.cs) owns original and node publication/withdrawal ordering, generation participation, dependency retirement, scope fences and online admission. Native and portable physical backends both consume it; offline rebuild and retiring-node paths also use that owner. GraphHostAdjacencyTransition remains the separate outer Host phase owner. | Independent source review found no remaining alternate sequence in the inspected maintenance families. Strict protected-before/native readback and prepared after-Host cascade behavior remain explicit. Final native and portable qualification completed; explicit primary-profile comparisons also passed. |
| R-31: Undocumented provider isolation differences | The [exact matrix](provider-quickstart.md#read-and-write-isolation) states MySQL/MariaDB RepeatableRead writes versus Serializable on other adapters, separate read levels and retry ownership. Portable Validate/Plan protected inspection also requires mutation-qualified isolation; committed online inspection is a separate fresh observer. | Public PostgreSQL/SQLite workflows passed with their documented write levels; protected inspection and committed online observation remain distinct. |
| R-32: PostgreSQL source-table exclusive fallback | The [anchor guide](provider-quickstart.md#instance-anchors-and-lock-scope) documents `EXCLUSIVE` fallback on physical source/Host tables and its lifetime. | Portable instance-anchor controls executed; the guide retains bootstrap/absent-anchor limits and does not promise row-local locking for the unanchored fallback. |
| R-33: Additive changes without simplification | Removed duplicate maintenance sequences, mapped snapshot expressions, unchanged native forwarding overrides and high-level index qualification facades. Lifecycle/generation/parameter state moved with behavior and cleanup to their responsible owners; unnecessary publication async conversion wrappers removed. | Actual shared consumers and removed dependency cycles establish the source result. Overall line-count reduction is not claimed; interfaces, XML docs and regression cases add lines. Final execution is separately scoped in the current ledger; no additional failure was observed. |
| R-34: No portable SCIM consumer | The actual [public SCIM consumer](../samples/Doka.Graph.Scim.Consumer/ScimMembershipService.cs) executes on PostgreSQL and SQLite with published composite opaque IDs, converted scope, private proofs and compact nodes. | Thirty-six public service cases and six footprint cases passed on all six portable targets inside the complete process: alternatives, exact net effects, revision coordination, no-op, rollback and identity isolation. |
| R-35: Original obsolete snapshot assertion | The original private-proof bootstrap test now observes the actual session snapshot setting before beginning its transaction. Its original ON/OFF controls remain in place; no sibling test substitutes for it. | Original controls passed across the six completed native processes, including both old-snapshot branches on MariaDB 10.11/11.4. The failing original test was corrected, not replaced or hidden. |
| R-36: Process-order-dependent EF service creation | Assembly-owned compatible native EF roots preserve real native/Graph registrations, singleton observer identity and public service replacement behavior. Process-wide automatic-cache contracts remain engine-isolated; no warning suppression or cache disabling. | Final six-engine native functional qualification has only the twelve known transport failures. Portable functional 1,558, consumers 630 and coexistence 24 pass. Initial historical cache-profile failures remain in their dated evidence; they are not successful Graph executions. |

## Acceptance boundaries

The final repair compares current source owners with the executed scopes in the
current ledger. The six native functional processes retain exactly twelve known
transport failures and have no additional failures. Portable functional execution
passed 1,558 cases, with explicit primary-profile lanes qualified separately.
Counts from historical complete unfiltered runs are not today's selection.
Doka and MySqlConnector source are unchanged by this work.

Native SQL Server requires an x64 environment and remains secondary. Local
release-candidate package construction, inspection and isolated consumer checks
are now authorized; their execution proof is separate from tests. Publication,
release workflows, CI and commits remain outside this authorization. The
user's personal final review and chosen commit split are not replaced with a
fabricated SHA or approval status.

## Test execution follow-up: R-37, R-38 and R-41 (historical checkpoint)

The [execution guide](testing.md) and [current qualification](coverage.md#test-execution-repair-r-37-r-38-and-r-41-2026-11-03)
record the actual runner modes and retained boundaries. No older ADR is accepted
by this follow-up; [D-066](decisions/D-066-explicit-test-lanes-and-timeout-ownership.md)
is proposed for user review.

| Finding | Implemented change | Verification and boundary |
| --- | --- | --- |
| R-37: Incidental test deadlines | One shared test policy defaults ordinary commands to zero and adds no watchdog. All 29 incidental guards and the startup deadline use explicit policy/caller cancellation. Deliberate native timeout and virtual-clock contracts remain. | Policy tests and complete functional scopes pass except retained transport controls. No CPU, elapsed-time, allocation or RAM pass/fail gate. Native server/driver limits and Testcontainers' internal 15-second port-binding wait are documented external boundaries. |
| R-38: Fixed product cleanup deadline | Removed the independent 30-second cleanup policy and all consumers. Mandatory recovery remains independent of forward cancellation and honors Host/native per-command timeout, including explicit zero. | Six common cases and six native cases per engine cover null/zero/finite settings and ownership. The six common cases first failed against the old code; final common/native qualification passes. Existing primary-error/provenance/rollback assertions remain. |
| R-41: Test selection and execution | Thirty methods are explicit Load/Comparison/Study cases; small functional/online controls remain ordinary. Existing shared-server/per-case database fixtures use built-in All/conservative scheduling. Complete native matrix uses six engine processes with explicit CPU shares, preserving actual automatic-EF/public replacement contracts. | Final native full scopes: 20,007 passed, twelve known transport controls, no additional errors; 702 explicit cases not run. Portable functional 1,558 passed; selected explicit native 117 and portable 113 passed; public consumers 630 and coexistence 24 passed. Exact execution/binary scope is in coverage. Mixed-process cache coupling and oversubscribed diagnostic failures are not claimed as green runs. |

The source helper for compatible native EF roots preserves model/query service
sharing across databases, context-before-root disposal, singleton identity and
actual compiler dispatch. Individual case cancellation cannot cancel shared
startup; fixture teardown cancels its owned startup lifetime and drains servers.
No test, EF warning or retained transport control was suppressed or removed.
That earlier scoped follow-up did not close R-08, R-19, R-30 or R-39. The
complete-scope follow-up below and current row dispositions address them.

## Complete-scope follow-up (historical checkpoint)

R-39: the 48 unauthorized ADR acceptances are retracted; that checkpoint corpus was
17 accepted / 49 proposed. History and original user approvals are preserved.
R-40: incorrect structural/cache completion claims are corrected above. Historical
counts are labeled and current entry points reference the final source/binary
qualification. Cache claims apply to configured startup environments and the
verified directory state, not arbitrary external tools or already-running MCPs.

Final source confirmation: all 16 projects build without warnings/errors; Core 99,682,
common 1,354, native 20,193 plus 12 known failures, portable 1,558, consumers 630,
coexistence 24 and selected explicit 117 native / 167 portable. Exact selection and
non-executed repetitions are recorded in coverage. No commit, staging, dependency
change, Doka patch or MySqlConnector patch was introduced. R-01 Git finalization,
release/CI and native x64 SQL Server remain their existing user-controlled bounds.


## Review 03 follow-up

The independent complete-matrix review reports 124,499 executions, 124,487
passed and twelve known transport failures, including all Explicit lanes. These
are reviewer executions on the preceding source, not new runs by this repair.
They confirm R-37/R-38/R-41/R-19/R-39 for that source. Current changes require
new scoped qualification; the earlier green runs are not silently transferred.

R-08/R-16/R-30/R-33 remain subject to the current source and runtime checks.
This follow-up deletes the unreachable ordinary private-proof pipeline, reuses
existing operation-local immutable table descriptors, and centralizes actual
adjacency row encoding, shape caching and online tuple decoding. Necessary
native SQL/provenance and portable database operations remain distinct; package
line counts alone neither prove redundancy nor prove its absence.

R-42 introduces a separate BenchmarkDotNet project and removes one-shot test
GC/Stopwatch/RSS measurements. Correctness/structural comparisons remain in
Explicit lanes. R-43 restructures the solution/tooling/sample layout. R-44
introduces layered enforced analysis/audit/output settings. R-45 consolidates
approved dependencies, labeled compatibility ranges and private API baselines.
Source changes and an approved dependency list are not yet runtime confirmation.

All 49 existing proposed decisions remain proposed. D-067 records a separate
explicit user amendment: require controlled cancellation, redesign factory and
overload ownership, and retain exactly two CA1720 cost-selector exceptions.
It replaces the earlier twenty-seven-exception policy without accepting other
architecture proposals. Qualification of the amended source remains separate.


## Review 04 follow-up

The independent review dated 2026-11-04 reports 124,586 executions on the
preceding source: 124,574 passed and twelve known transport controls failed,
with no additional failures or nonexecuted cases. These are attributed reviewer
results, not executions performed by this repair. They close the prior
snapshot's reported matrix gap; they do not qualify the changed benchmark,
package, cache or constructor sources. The [independent baseline entry](coverage.md#independent-review-04-baseline-2026-11-04)
keeps that distinction explicit.

| Finding | Current disposition and responsible boundary | Required confirmation |
| --- | --- | --- |
| R-08 / R-30: Native protection and adjacency responsibilities | Partial source consolidation remains real: index, parameter, lifecycle and generation owners, shared maintenance sequencing, row encoding, shape and online tuple decoding have consumers. Native locking/provenance and portable physical IO remain separate. This repair does not claim that all physical storage or protection responsibilities have become one implementation. | Inspect actual responsibility/dependency changes and preserved adversarial contracts. Passing suites and line counts alone do not close the architecture findings. |
| R-19: Recreated embedding cache | Open: source-tree data was reversibly relocated and owned CLI invocations use an external cache setting, but another recurrence was observed during this repair. A session-start creation path remains uncovered; the user declined the proposed global hook change. No global configuration was changed. | Recorded file identity proves the first relocation, not future prevention. The later recurrence is retained as separate evidence. Historical PID attribution and prevention for unconfigured host processes remain open. |
| R-42 / R-46: Executable benchmark evidence | Implemented and executed: all 27 first-tuple methods across fourteen classes passed real Dry jobs. Core and MariaDB reference/candidate ShortRun pairs produced repeated results; PostgreSQL 18, SQLite memory and MySQL 8.4 structural pairs also passed Dry. | Twenty-eight cheap benchmark tests, thirty-three actual Dry reports and four measured ShortRun reports passed. Each measured case has three result samples. This does not qualify every parameter tuple/provider or choose a universal winner; no measurement becomes a test threshold. |
| R-47: Packability and private ABI dependency bounds | Implemented: all six `10.0.0-rc.1` libraries pack with metadata and exact private ABI dependency bounds. An isolated SDK 10.0.403 consumer restores, builds and registers all four packaged adapters. Both incompatible dependency controls report their exact-range conflict. | Six real artifact tests passed; compiler/build/test tooling did not enter shipping content or dependencies. Strict conflict restores fail as expected. Local artifacts claim no fabricated revision. Final locked restore and source integrity are recorded separately. |
| R-48: Noisy long-running diagnostics | Implemented: four native/public/coexistence assemblies link one shared runner configuration retaining their existing parallel settings and removing the implicit long-running signal. | All four effective output configurations match the shared file. Selected ordinary native, portable, consumer and coexistence runs contain no implicit long-running output. Diagnostic reporting remains explicitly selectable. |
| R-49: Current dependency descriptions | Corrected: the live provider inventory uses Doka 10.6.4; D-029 describes shipping driver bounds and nonshipping consumer-tree pinning. Historical 10.6.2 evidence and primary-source links remain unchanged. | Source/version/link audit. Package and runtime qualification remain separate, including the repaired fixed-binary controls and retained Connector escaping failure. |
| R-50: Missing prose separators | Corrected across owned Markdown, benchmark README and current source diagnostics. Identifiers, version values, code examples and URLs retain their meaning. | ASCII, protected-text, source-link and joined-word audits across all changed owners. No measurement result follows from prose cleanup. |
| R-51: Primary constructors against declared style | Implemented: 161 regular primary constructors became explicit constructors with preserved capture, initialization and value/readonly behavior. The 276 positional records remain unchanged. | Strict build and all twelve public API baselines remain clean. Core, common EF and selected native/portable/public consumer suites ran; ten SDK guard controls include the generated-build output-path regression. This is not a new full-provider/Explicit matrix claim. |

All 67 ADR approval and information-group fields retain their prior values:
18 accepted and 49 proposed. D-067 remains accepted on the user's explicit
mandatory-cancellation amendment. Its optional-token alternative is documented
as considered and rejected; this repair does not reopen that decision or
accept another proposed record.

## Review 04 repair qualification (2026-11-04)

The final nonincremental Release solution build includes twenty projects and
reports zero warnings/errors. Locked solution restore passed without changing
the six shipping lock files; seventeen existing lock files retained all external
resolved dependency values. Twelve public API baselines remained unchanged.

This repair executed 105,161 functional cases: 105,159 passed and only the two
known MariaDB transport controls failed. The scopes were Core, common EF,
benchmark policy/model tests, six real package artifacts, MariaDB 12.3 native,
PostgreSQL 18 plus SQLite memory, public consumers and NestedSet coexistence.
Ten separate SDK guard executions include eight repeated controls and two new
output-override controls; they are not an additional ten unique suite cases.
Unrequested Explicit cases remain explicitly not run. This is not another full
provider/Explicit matrix execution.

All six local package binaries match the final shipping build. An isolated
SDK 10.0.403 consumer used all four packaged adapter registrations, without
project references. Two synthetic incompatible-version controls retained their
NuGet diagnostics and failed when warnings were promoted to errors. No package
was published, no Git revision was fabricated and no commit or staging action
was performed.

R-19 remains open: a second source-tree cache appeared after the first
relocation. Both copies were preserved outside the product tree. The actual
producer PID is not established; a known uncovered host entry point is not
proof of attribution. The user declined global hook changes and those settings
remain untouched. R-08/R-30 architecture boundaries also remain as listed above.

The subsequent user request to require tokens on owned internal asynchronous
work, with deliberately uninterruptible cleanup excluded, is qualified
separately in the [owned asynchronous work ledger](coverage.md#owned-asynchronous-work-qualification-2026-11-04).
The preceding Review 04 results do not qualify that later source change.
The [engineering contract](engineering-standards.md#async-and-cancellation)
defines required token propagation and protected ownership completion; the
[testing guide](testing.md#owned-asynchronous-work-and-protected-cleanup)
describes the matching deterministic controls.

## Review 06 formatting follow-up

| Finding | Disposition | Evidence and remaining boundary |
| --- | --- | --- |
| R-54: Rider layout drift | The actual `Built-in: Custom` profile processed the C# solution sources; 1,228 changed files were applied after preview and source guards. | The [cleanup qualification](coverage.md#rider-cleanup-qualification-2026-11-05) separates actual builds/tests from static checks. Linked-source qualification and a field-only EF fixture were corrected without changing assertions or suppressing diagnostics. No permanent CLI dependency or personal settings were added. |
| R-52: Long lines | Ordinary C# code now has no line over 120 characters. | The raw count is 134: 70 documentation lines and 64 string-content lines intentionally retained by the selected profile. A physical-line rule covering those protected contents would require a distinct policy decision; it is not asserted satisfied. |
| R-55: Source provenance | The original source branch/HEAD and [provider formatting commit](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/commit/d036f4adf407a7c31554d57a418cf62158290d08) remain recorded. The current remote main is `65f9d9a58da0290b731cec6eb3c76908511c2d9c`. | A read-only remote-head check and immutable main-object file read prove byte equality after the single generated-model path adaptation. The original formatting commit is not a direct ancestor, so no particular merge strategy is inferred. Main equality is now verified. |

This formatting scope does not close the other Review 05 architecture, tooling,
release or decision items. ADR approval states, package versions and Git index
remain unchanged.

## Remaining review repairs (2026-11-05)

This section supersedes the earlier partial source dispositions for the findings
below. Dated execution results above remain historical evidence. Current runtime
qualification is recorded separately in [coverage](coverage.md#remaining-review-repair-qualification-2026-11-05).

| Finding | Current source disposition | Contract preserved |
| --- | --- | --- |
| R-08: Native protection responsibilities | The existing [diagnostic forwarder](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCommandDiagnosticsForwarder.cs) owns callback sequencing and settlement for both routes; duplicated concrete callbacks and settlement helpers are removed. One closed observation envelope replaces independent purpose/SQL fields. The source witness catalog owns guarded binding and frame-local physical-scope receipts. | Host-proof loans, native fault provenance, source/graph ownership, replacement rejection and uninterruptible cleanup remain distinct obligations. |
| R-30: Duplicate adjacency policy | One [shared maintenance owner](../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencyMaintenance.cs) supplies compact-reference allocation/correlation, original publication, complete contribution proof, exact/cascaded withdrawal, retirement, online generation allocation/transitions and bounded cleanup policy. Both native and portable consumers use it. | Provider SQL, native equality, protected reads, locking and actual tuple evidence remain provider responsibilities. Ordinary successful native inserts add no proof query; anomalous counts require actual readback. |
| R-33: Additive simplification | Removed the obsolete publication/withdrawal/retirement interfaces, duplicate semantic branches, concrete diagnostic callback bodies, global physical-scope flag and independent source-read memo. The SDK-coupled style task and its child-build harness are also removed. | Actual owner/consumer/deletion reconciliation is the criterion. No overall physical-line-count reduction or universal CPU/allocation improvement is inferred from extraction. |
| R-50: Prose and memory observations | Remaining joined prose is corrected. Host-specific KiB observations are removed from the identity/adjacency documents; retained schema, row and command counts are unchanged. | Identifiers, SQL, versions, fixtures and literal payloads retain their meaning. |
| R-51: Constructor style | The remaining 439 regular primary constructors in 263 test/sample files are explicit. The complete 1,321-file C# inventory has zero regular primary constructors and 524 positional records. | Capture mutability, constructor access, partial binding, five value types and nineteen dependent initializer sequences were checked. Positional records and embedded compiler inputs remain intentional. |
| R-52: Physical line length | Every owned C# source line is at most 120 characters, including documentation and embedded string contents. The actual Rider Custom pass is followed by exact-value protected-content wrapping. | XML, decoded strings, whole constant expressions, FormattableString arguments, custom handlers and embedded compiler-source bytes remain equivalent. |
| R-53: SDK-coupled style tooling | Removed the private MSBuild task project/import/reference, SDK Roslyn HintPaths and ten child-build guard cases. Existing SDK and public API analyzers remain, matching the sibling approach. | No additional analyzer dependency was authorized or added. PublicApiAnalyzers checks the public API; it does not enforce the constructor-style rule. No replacement compiler ban is claimed. |
| R-55: Provider configuration provenance | The current immutable MySQL-provider main object matches the Graph EditorConfig after its single declared generated-model path adaptation. | No sibling changes, merge operation or inferred merge strategy. The original formatting commit is not a direct ancestor of the checked main object. |

The D-067 spacing correction leaves its approved two CA1720 member exceptions
unchanged. All 67 ADRs retain their prior approval state: eighteen accepted and
forty-nine proposed, with the required informed maintainers. Implementation and
test execution do not accept the proposed decisions. No commits or staging are
part of these repairs.

## Review 07 focused follow-up (2026-11-05)

The independent Review 07 reports the preceding-source full matrix, including
Explicit lanes: 124,829 cases, with the twelve known transport failures plus
one isolated MariaDB 11.8 cleanup connection interruption. The affected class
and three single-case repetitions subsequently passed in that review. These
are attributed review observations, not a new complete matrix for this repair.

| Finding | Source disposition | Retained boundary |
| --- | --- | --- |
| R-56: Cleanup evidence lost with container removal | The shared native fixture saves timestamped, password-redacted container stdout/stderr before server teardown after an owned database cleanup failure. The exception reports the artifact path; failed capture remains a separate error after the original failures. | The original intermittent connection interruption is not reproduced or explained. No retry, deadline, warning suppression or passing-test reclassification is introduced. See [retained evidence](testing.md#native-cleanup-failure-evidence). |
| R-57: Test-only compact-reference wrapper | Removed `MySqlGraphCompactReferences.GetOriginalAsync`. Its catalog cancellation/disposal regression now invokes productive `MySqlGraphAdjacencyStore.RemoveOriginalAsync`, retaining the original error-identity, cleanup-order, no-DML and accounting assertions. | The shared withdrawal policy and `FindBeforeOriginalAsync` remain authoritative. No new public API or alternate removal implementation is introduced. |

Current focused execution is recorded in the [qualification ledger](coverage.md#review-07-focused-follow-up-2026-11-05).
The provider and Connector fixes remain separate from this source repair;
Graph's qualified dependency baseline is unchanged. ADR approvals and the
user's final-review-before-commits boundary remain unchanged.

## Doka 10.6.4 integration (2026-11-05)

The later user-approved provider update supersedes the earlier current-source
10.6.3 dependency and two-failure descriptions. It retains all dated execution
results above. Qualification and the shipping provider floor now select 10.6.4;
MySqlConnector remains 2.6.2, with the same driver compatibility range.

The old default-Binary16 failure characterization now requires exact host and
private-proof bytes under both tracking modes and direct/retry-buffered reads.
The Char36-model success expectation remains. A separate public composite
graph-instance-key scenario uses opaque bytes or a user GUID-to-bytes converter,
ordinary or generated models, and a mapped Host proof owner whose version is
advanced in the same EF save as the node. It does not claim private-proof Host
advancement, binary node/edge identities or compact-binary layout qualification.

The unprepared Connector escaping case remains an ordinary visible failure;
its prepared control remains required to pass. Exact current results and
package-consumer boundaries are in the [integration ledger](coverage.md#doka-1064-integration-2026-11-05).
No Graph reader workaround, new dependency, source change in either upstream,
ADR acceptance, staging or commit is part of this update.
