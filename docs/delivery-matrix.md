# Binding delivery matrix

Status: 2026-11-03. This is the complete delivery target and a source-based
inventory, not a release or a statement that every feature is available.
The accepted scope remains unchanged. Doka.Scim is the first consumer;
its first usable scenario does not replace the general graph contract.

## Optional node-index extension

The separately selected [node indexes](node-indexes.md) extend the delivery
contract with k-d spatial search and an ordered reference index. Each supports
explicit process/database storage and fixed/synchronous visibility. The
[qualification ledger](coverage.md#optional-node-index-qualification-november-11-2026)
records executed provider, lifecycle, consumer, numerical and benchmark scopes.
These indexes do not replace business edges or enable each other implicitly.

## Authority and use

- [Contracts](contracts.md), the 127 embedded accepted groups in
  [D-005](decisions/D-005-contract-and-acceptance-case-traceability.md),
  and later accepted decisions define behavior. Proposed technical ADRs
  retain their proposal status; existing implementation does not accept them.
- [Contract crosswalk](delivery-contracts.md) assigns every original group
  and interaction case to the delivery families below. That file preserves
  their exact identifiers and owning contract links without duplicating rules.
- [Provider and comparison matrix](delivery-providers.md) preserves every
  provider input, operation family, optional productive path, comparison
  and feasibility-study obligation.
- [Public behavior inventory](delivery-api.md) retains operation and overload
  distinctions, including property-led access and result contracts.
- C# names below identify current code or illustrate a planned operation.
  The draft API's exact spelling, generic arity and overload count are not
  released compatibility promises. Equivalent behavior counts; a renamed
  method cannot compensate for a missing behavior.
- A family closes only when its public operation, required mappings,
  productive execution, option combinations and qualification all meet its
  acceptance criterion. Internal algorithms, declared builders, compiler
  examples and historical passing matrices each prove only their own scope.

The status vocabulary is deliberately separate from public capability enums:

| State | Meaning |
| --- | --- |
| Integrated subset | A public entry reaches actual execution for named operations; the rest of the family or its qualification is open. |
| Substrate | Metadata, an internal algorithm or supporting protocol exists; required public/provider consumers are not complete. |
| Missing | No productive implementation of the named operation/project was found. |
| Open qualification | Code exists, but the named complete acceptance has not been demonstrated. |
| Preserved policy | An explicit boundary/default remains required; it is not a reason to drop adjacent functionality. |

No full-family completion percentage is inferred from source lines, method
counts or aggregate test counts.

## Evidence boundary

The [qualification ledger](coverage.md#current-verification-entry-point)
separates current source work, latest completed scopes and historical runs.
The complete-scope structural source repair and final qualification are recorded
there; runtime evidence does not substitute for source responsibility review.

The [latest completed remediation](coverage.md#complete-review-remediation-2026-11-04)
records Core 99,682/common 1,354 passing cases; six native functional processes
record 20,193 passed and twelve known transport failures. Portable functional
execution passed 1,558, public consumers 630 and NestedSet coexistence 24. Separate
explicit lanes passed 117 on MariaDB 12.3 and 167 on PostgreSQL 18/SQLite file/memory.
The final portfolio totals 123,737 executions, with 123,725 passed and 12 known failures.
Other explicit-profile repetitions remain separately unexecuted; complete counts,
source/binary boundaries and selection are in the ledger. Earlier unfiltered
step-7 runs remain historical evidence, not current test counts.

The current source uses Doka 10.6.5, retaining the fixed-binary mapping
repair. The direct-ADO unprepared GUID limitation has an exact rejection control
on unchanged MySqlConnector 2.6.2, alongside prepared exact-byte success.
The [current transport status](testing.md#known-external-transport-failures)
and [focused integration](coverage.md#doka-1064-integration-2026-11-05) preserve
all historical results; no skip, suppression or Graph workaround counts as a fix.

Proposed technical ADRs retain their recorded status. Implementation and test
results do not imply operator approval or automatically accept a proposal.

## Delivery families

The source references E01-E30 below identify actual owners and seams.
For each acceptance criterion, the complete mapped identity, configured
graph rules, coherent Host view, effective budgets, cancellation and owned
resource cleanup remain part of the operation. A passing happy path alone
does not close a family. Each current family proof is linked from the
[thirty-family ledger](coverage.md#step-7-current-qualification).
The current cells below name implemented consumers and their proof owner;
older step-2 missing-feature findings are retained only in the explicitly
historical crosswalk column. Current run/target limitations are governed by
that ledger, rather than by stale blanket gaps. This inventory is not thirty
unchecked family passes, native SQL Server qualification or unconditional
support for the characterized Connector transport limitation.

| ID | Binding deliverable | Current implementation and qualification proof | Concrete acceptance |
| --- | --- | --- | --- |
| F01 | Separate graph core, validity, journeys, EF and provider responsibilities; share authoritative rules. | Shared Core/EF/provider owners preserve structural isolation from optional validity/journeys; E01/E02/E11-E15. [Current proof](coverage.md#f01-current-proof). | Structural-only mappings execute without reading time/profile/calendar data or activating converters; optional consumers reuse the same identity, arithmetic and Host rules. Review responsibilities, dependency direction and ownership against [architecture](architecture.md). |
| F02 | Typed `Graph<TAccess>()`, separate instance binding, full node/edge/store/resource identity, mapped population or explicit participation, isolated nodes and optional ID wrappers. | Typed access/instance binding, full native/composite identity and isolated participation have public consumers; E02. [Current proof](coverage.md#f02-current-proof). | A consumer using public APIs binds native, composite and wrapped keys; colliding local IDs across scopes/types do not merge. Missing required endpoints produce reference errors; existing disconnected/excluded nodes produce ordinary negative results. |
| F03 | Explicit graph roles reuse mapped/shadow/field/component values, converters, typed creation data, presence, version/incarnation and optional feature roles. | Explicit mapped/compiled roles feed actual structural, cost, temporal, duration, recurrence and mutation consumers; E03. [Current proof](coverage.md#f03-current-proof). | Positive and negative ordinary/generated models preserve actual EF facets and ownership. Required roles cannot be guessed; omitted values differ from explicit null. Each optional builder has its real read/write consumer before that feature closes. |
| F04 | Automatic applicable provider-optimized index/constraint metadata, suitable Host path reuse and ordinary migration integration. | Common index/constraint planning and reconciliation feed native conventions, migrations and actual schema/index controls; E04. [Current proof](coverage.md#f04-current-proof). | Finalize, migrate and finalize/diff again: no phantom changes, duplicate suitable indexes or Host-object removal. Native DDL/index/plan checks cover both directions, logical identity and configured optional paths. |
| F05 | Explicit stable directed/undirected/mixed kind, reverse access, reflexivity, optional self-loops, simple set semantics, true multiedges and mixed coexistence. | Directed/undirected/mixed and simple/multiedge/self-edge rules feed native writers and new public kind consumers; E05/E16. [Current proof](coverage.md#f05-current-proof). | `A->B`, `B->A` and `A--B` retain independent identity where applicable. Reversed undirected insertion is idempotent; parallel edges retain separate identities/data. Removing one does not erase another relationship or an alternative path. |
| F06 | Public node existence, pair reachability, a witness and minimum-edge path, both directions and explicit traversal conditions. | Public existence, reachability, witness, shortest and exploration terminals execute native sources; the external family/path consumer and V06 candidate are implemented; E06. [Current proof](coverage.md#f06-current-proof). | An external consumer exercises positive/negative/reflexive/cyclic cases, both directions and required-reference errors. Query inspection and execution use the same qualifying rules. Qualified bidirectional implementations and their separate V06 comparison scope are recorded in the current ledger. |
| F07 | Public node/edge populations, direct neighbors/edges, reachable sets, multiple anchors and origin-preserving connection pairs in both directions. | Public populations, direct/oriented edges, reachable sets and origin-preserving connections feed native result relations and qualified V16 evaluation; E07. [Current proof](coverage.md#f07-current-proof). | Public queries return complete deduplicated reachable members/groups, preserve edge/origin identity and explicit anchor/self-pair choices, terminate on cycles and keep isolated nodes. No internal/test-only call substitutes for consumer delivery. |
| F08 | Deferred relational result filtering, projection, joins and existence predicates; typed references by default, explicit no-tracking entities/projections. | Public deferred filtering/projection/joins/existence and explicit no-tracking Host entities execute through native relations; E08. [Current proof](coverage.md#f08-current-proof). | Traversal exclusion changes the search; an output filter only changes returned rows. Real EF SQL composition preserves complete native identity/comparison, avoids N+1 execution and returns explicit Host entities without tracking. |
| F09 | Unique mapped default order, automatic tie components, offset and forward/backward seek, requested exact count, pure count, owned versioned UTF-8 JSON positions. | Native offset/seek pages, exact requested totals/counts and owned positions execute through direct/shared V17 result bases; E09. [Current proof](coverage.md#f09-current-proof). | Count the filtered identity-deduplicated set before slicing, even for an empty page; no unsolicited count. Both seek directions handle ties/null/native order. Invalid/cross-binding/version/shape/value positions fail distinctly; exported bytes remain owned. Respect Live or a compatible bound Host view. |
| F10 | Exact queries by default; explicit explorative outcomes with proven/unknown completeness and optimality, one answer per independent call. | Structural pair/path/set/page and weighted/journey exact/exploratory terminals preserve explicit validity and proof status; E10. [Current proof](coverage.md#f10-current-proof). | A budget stop never becomes a false exact success or false negative. Candidate validity and proof status stay separate from failure/cancellation. No public resume/session or incremental-progress protocol is required. |
| F11 | Exact typed long/decimal weighted paths, nonnegative including zero by default and explicit signed costs, cost-then-hop optimum and relevant negative-cycle outcome. | Public long/decimal cost scopes, native bounded readers and setters consume shared exact solvers and V06-V10 candidates; E11. [Current proof](coverage.md#f11-current-proof). | Public mapped/native queries agree with independent exact oracles; no implicit missing-weight fallback, saturation, epsilon or double conversion. Only the winning result's representability determines range failure. Relevant and irrelevant negative cycles are distinguished. |
| F12 | UTC DateTime/TimeSpan axis, compatible input forms and per-mapping converter, MariaDB DATETIME(6) floor/strict policy, half-open unbounded validity, single/multiple windows and explicit structural/AsOf views. | Explicit Structural/AsOf and native availability mutation owners consume shared UTC/converter/precision/window rules; E12. [Current proof](coverage.md#f12-current-proof). | Ordinary UTC/Host-converted inputs work without caller precision preparation. Empty/reversed input and normalization collapse are distinct errors. Merge overlap/touch without erasing gaps; no windows retains edge identity/data but no temporal usability. No hidden Now or ignored temporal mapping. |
| F13 | Optional typed UTC-periodic/calendar sources, exceptions, rule-global count and separate start/end bounds; all explicit calendar strategies. | Bounded native recurrence/exception readers feed temporal reads, atomic mutations and journeys through shared Core engines; E13. [Current proof](coverage.md#f13-current-proof). | All 107 calendar cases retain their scope. Gap/fold/pairing/missing-day/invalid-window policies are explicit; logical count precedes exceptions/clipping/union, with no refill. Expansion coverage cannot falsely prove absence of future occurrences. Native and atomic portions remain required. |
| F14 | Shared/per-edge constant and finite piecewise constant/affine duration profiles, nonnegative zero-inclusive values, exact tick arithmetic, coverage and explicit FIFO proof. | Mapped constants/profiles, setters and controlled Host saves consume common duration preparation, coverage and FIFO proofs; E14. [Current proof](coverage.md#f14-current-proof). | Every available start has one nonnegative duration, with permitted gaps only outside availability. No implicit interpolation/fallback. Round an affine duration upward once per traversal; general non-FIFO remains allowed and FIFO is checked rather than assumed. |
| F15 | Public temporal existence/witness/earliest-arrival/fastest journeys with every accepted time, wait, repeat, condition and tie option. | Public exact/exploratory journey terminals use native feature sources and the shared conservative/R1-R6-qualified search; E15. [Current proof](coverage.md#f15-current-proof). | Exact and no-earlier departures; independent inclusive first-departure/arrival bounds; explicit wait/no-wait with independent per-visit/total budgets; start-only/throughout availability; repeat/zero-cycle handling; time-then-hop optimum and stable finite witness. Fastest excludes initial delay, includes intermediate waits. Already-at-target has no actual departure. |
| F16 | Public idempotent single-edge ensure/remove, named parallel edges, explicit typed creation claims and small operation receipts. | Public ensure/remove, typed claims and named parallel identities execute original/proof/adjacency mutations atomically; E16. [Current proof](coverage.md#f16-current-proof). | Added/AlreadyPresent/Removed/Absent are distinguishable; absent creation data preserves existing values and supplied conflicting data rejects. No-op still checks preconditions. Original/derived/proof changes are atomic, with authoritative identity retained. |
| F17 | Existing data changes, atomic relationship replacement, independent generated multiedge creation, cost/duration and replace/extend/withdraw availability mutations. | Public data, replacement, generated creation and cost/duration/availability setters compose native mutation boundaries; E17/E20. [Current proof](coverage.md#f17-current-proof). | Explicit Changed/Unchanged/conflict results, original/parallel identity and typed returned generated references. Replacement is atomic. Window withdrawal may split/remove all windows without deleting the edge. Validate configured final cost/duration/time state. |
| F18 | Typed collection/sync/async and qualified DB-projection mutation inputs, bounded sequential capture, DB staging reference, complete small-input direct path and generated-key correlation. | Plain/typed sync/async/qualified query inputs feed bounded capture, direct/staged execution and qualified V12/V13 attribution; E18. [Current proof](coverage.md#f18-current-proof). | Enumerate once per attempt; late failure/cancellation rolls back the whole unit. Bounded Graph input buffers, actual retained-state accounting and unambiguous row-to-result correspondence. Host owns whole-unit retries; no rowwise partial success. Retain both comparison routes and their current qualified fallback boundaries. |
| F19 | Explicit atomic mutation groups, selected direct changes and exact reachability net deltas, selected deletion and scoped effect consumption. | Public groups, selection and scoped effects consume exact initial/final relations or qualified V14 reconstruction; E19. [Current proof](coverage.md#f19-current-proof). | Delta is between group beginning/end, including alternative paths and neutral intermediate changes. Selection, origin, AsOf and callbacks retain the declared scope. No permanent delta store; borrowed sources reject use after scope, owned copies survive. Compare captured R0 with old-view reconstruction. |
| F20 | Isolated-node participation, Restrict removal by default, explicit atomic Detach, edge clearing versus ending an instance and explicit Host lifecycle coordination. | Public participation, Restrict/Detach, node data, Clear/End and explicit Host lifecycle callbacks have native consumers; E20. [Current proof](coverage.md#f20-current-proof). | Detach removes all incident relationships atomically or rolls back. Clear preserves nodes/instance; End is separately explicit. No implicit Host-resource deletion, substitute edges or global registry requirement; participation withdrawal is not inferred solely from a surviving FK row. |
| F21 | Authoritative Host edges plus preferred maintained adjacency candidate, complete simple-pair/multiedge-owner guard, optional compact full identities and atomic upkeep. | Productive adjacency reads, original/guard/arc upkeep, compact identities and direct/canonical layout comparisons execute through shared owners; E21/E22. [Current proof](coverage.md#f21-current-proof). | Implement the read consumer as well as write cost. Preserve full tuple equality, original provenance, one self arc, exact compact lookup and no write-on-read. Original/guard/arc/owner changes and rebuild coverage remain atomic. Compare complete layouts before choosing the productive default. |
| F22 | Fine-grained local protection, stronger connected/lifecycle coordination, Host or explicit private version/incarnation proofs, public optimistic tokens and explicit Host-save composition. | Public version transport, private-proof initialization and coordinated Host saves close selected definitions before native effects; E22. [Current proof](coverage.md#f22-current-proof). | Every relevant writer maintains/invalidate proofs and generations atomically; stale/ABA/no-op races reject correctly. Bound Host saves preserve actual generated outputs, callbacks and tracker ownership. Preserve the integrated adjacency/save producer; qualify initialization and public lifecycle across required profiles; arbitrary privileged Host manipulation is bounded by D-046. |
| F23 | Separate validation, optional non-mutating preview and explicit write-paused rebuild with bounded owned reports and explicit count accuracy. | Public Validate/PlanRebuild/Rebuild and external maintenance consumers execute native validation, preview and write-paused rebuild; E23. [Current proof](coverage.md#f23-current-proof). | Report actual requested/inspected scope, bounded samples and complete known totals without inventing exactness. Preview reserves nothing; execution rechecks current state. Rebuild repairs only configured derived structures under continuous scope protection. |
| F24 | Explicit qualified online rebuild using Host phases, durable capture/activation/recovery state and safe cleanup; no silent write-pause fallback. | Public Host phases, durable capture/build/activation/commit proof, retirement, cleanup/abort and recovery are implemented; E24. [Current proof](coverage.md#f24-current-proof). | PrepareCapture/Build/Activate/Cleanup/Abort preserve complete binding, required isolation, Host commits and continuous guard coverage. Callback return is not commit proof. Recover process loss, old readers/generations and unknown outcomes without a general scheduler or public resume handle. |
| F25 | Machine-readable Graph failures, ordinary negative/optimization outcomes, unchanged native/cancellation identity, qualified savepoint rollback or required whole-Host abort. | Single/group/online native boundaries publish actual failure, rollback, cleanup and cancellation evidence; E25. [Current proof](coverage.md#f25-current-proof). | Distinguish scope rollback/Host usability, Host rollback required/already performed and unknown state only from actual evidence. Keep primary and cleanup failures, token/stack and original exception identity. A caught inner error is not a completed rollback. |
| F26 | Independent optional elapsed-time/work/retained-state budgets, central defaults and non-bypassable Host limits, bounded buffers and explicit resource ownership. | Shared effective options and execution owners account preparation/search/output/native cleanup with one operation budget; E26. [Current proof](coverage.md#f26-current-proof). | One budget covers preparation, search, output ownership and consumer pauses from actual execution start. No default numbers, per-subcall reset, fake hard RAM bound or capacity-as-live-state accounting. Release owned readers/states on success/failure/cancel. |
| F27 | Optional precise provider/mapping/operation/options capability inquiry using the same qualification as execution. | Capability inquiry and execution share provider/mapping/operation gates, including qualified reference fallbacks; E27. [Current proof](coverage.md#f27-current-proof). | Inquiry does not change DB state or require every caller to preflight. Unsupported/missing-prerequisite are distinguishable before unsafe effects; declared support cannot skip runtime prerequisites or imply future execution success. |
| F28 | Graph-native ActivitySource and Meter, Host collection/export, bounded categories and quiet disabled path. | Central ActivitySource/Meter instrument real public operations; all 36 telemetry controls pass in the complete common run; E28. [Current proof](coverage.md#f28-current-proof). | Verify traces/metrics for real operations without payloads/IDs, extra SQL, exporter setup or normal-path retained instrumentation state when disabled. Listener ownership remains with the Host. |
| F29 | Public/helpful XML docs, non-obvious WHY comments, user formatting/AAA rules, vertical slices, functional/data-oriented ownership, efficient Span/Memory/loops/extensions and self-contained MADR 4 documentation/examples. | Engineering standards, XML/MADR docs and public SCIM, routing and common-only family-tree examples are implemented; E29. [Current proof](coverage.md#f29-current-proof). | Apply [engineering standards](engineering-standards.md) in each delivered slice. Validate meaningful positive/negative tests and public SCIM/family-tree/cost/temporal examples. No private source links, duplicated semantic authorities, whitespace formatter or hardware-dependent performance gates. |
| F30 | EF-free core, shared EF core, one Doka MySql adapter for MySQL/MariaDB, separate Postgres/Sqlite and bounded secondary SqlServer adapters. | All six product projects and native bindings exist; MySQL/MariaDB share one Doka adapter, while SQL Server retains D-015 scope; E30. [Current proof](coverage.md#f30-current-proof). | Preserve [all provider inputs and operation families](delivery-providers.md). Reuse common semantics; qualify native DDL, SQL, equality/order, transactions, resource limits and cleanup. SQL Server does not limit primary providers; its scope follows D-015 rather than automatic full parity. |

## Verified source seams

These are inspected implementation references, not full-family pass labels.
Tests named here indicate relevant existing controls; the current execution
boundary remains the one stated above.

| Ref | Actual source and consumer boundary |
| --- | --- |
| E01 | [Core rules](../src/Doka.Graph/Structure/GraphRules.cs), [structural scope](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Structural.cs), [temporal isolation tests](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalStructuralIsolationTests.cs). |
| E02 | [Generic entry](../src/Doka.EntityFrameworkCore.Graph/Access/GraphContextExtensions.Access.cs), [access types](../src/Doka.EntityFrameworkCore.Graph/Access/GraphAccess.cs), [scope](../src/Doka.EntityFrameworkCore.Graph/Access/GraphScope.cs), [reference binding](../src/Doka.EntityFrameworkCore.Graph/Access/GraphReferenceBinding.cs). |
| E03 | [Definition builder](../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelBuilder.cs), [source roles](../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphSourceBuilder.cs), [nodes](../src/Doka.EntityFrameworkCore.Graph/Nodes/NodeBuilder.cs), [edges](../src/Doka.EntityFrameworkCore.Graph/Edges/EdgeBuilder.cs), [compiled metadata](../src/Doka.EntityFrameworkCore.Graph/Design/GraphCompiledModelBindings.cs). |
| E04 | [Index planner](../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexPlanner.cs), [index reconciliation](../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexReconciler.cs), [constraint reconciliation](../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphConstraintReconciler.cs), [index tests](../tests/Doka.EntityFrameworkCore.Graph.Tests/Indexes/GraphIndexAcceptanceTests.cs). |
| E05 | [Rules](../src/Doka.Graph/Structure/GraphRules.cs), [arc projection](../src/Doka.Graph/Mutations/GraphArcSet.cs), [simple identity](../src/Doka.Graph/Identity/SimpleEdgeKey.cs). |
| E06 | [Public structural operations](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Structural.cs), [path terminals](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphPathQuery.cs), [native executor](../src/Doka.EntityFrameworkCore.Graph.MySql/Reachability/MySqlGraphQueryExecutor.cs). |
| E07 | [Public set entry points](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Sets.cs), [node/reachable/connection queries](../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphNodeQuery.cs), [native set executor](../src/Doka.EntityFrameworkCore.Graph.MySql/Queries/Results/MySqlGraphQueryExecutor.Sets.cs), [native set controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphSetQueryIntegrationTests.cs). |
| E08 | [Relational GraphQuery](../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphQuery.cs), [Host query composition](../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphHostQueryExtensions.cs), [native result relation](../src/Doka.EntityFrameworkCore.Graph.MySql/Queries/Results/MySqlGraphSetRelation.cs), [public-only query consumer](../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicQueryContractTests.cs). |
| E09 | [Public paging terminals](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQuery.Paging.cs), [page requests](../src/Doka.EntityFrameworkCore.Graph/Queries/Paging/GraphPageRequest.cs), [owned position codec](../src/Doka.EntityFrameworkCore.Graph/Queries/Paging/GraphPagePosition.cs), [native paging controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphPagingIntegrationTests.cs). |
| E10 | [Pair exploration](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphReachabilityQuery.cs), [path exploration](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphPathQuery.cs), [set exploration](../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphQuery.cs), [page exploration](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQuery.Paging.cs), [public failure/ownership controls](../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicQueryFailureTests.cs). |
| E11 | [Internal weighted traversal](../src/Doka.Graph/Paths/GraphCostTraversal.cs), [Bellman-Ford](../src/Doka.Graph/Paths/BellmanFordSearch.cs), [exact arithmetic](../src/Doka.Graph/Costs/ExactInteger.cs), [mapped costs](../src/Doka.EntityFrameworkCore.Graph/Costs/GraphCostBuilder.cs). [Public cost terminal](../src/Doka.EntityFrameworkCore.Graph/Costs/GraphCostQuery.cs), [native adapter](../src/Doka.EntityFrameworkCore.Graph.MySql/Costs/MySqlGraphQueryExecutor.Costs.cs) and [public cost consumer](../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingCostConsumerTests.cs). |
| E12 | [Time policy](../src/Doka.Graph/Validity/GraphTimePolicy.cs), [window algebra](../src/Doka.Graph/Validity/GraphWindowSet.cs), [time mapping](../src/Doka.EntityFrameworkCore.Graph/Validity/GraphTimeBuilder.cs), [validity mapping](../src/Doka.EntityFrameworkCore.Graph/Validity/GraphValidityBuilder.cs). |
| E13 | [Recurrence preparation](../src/Doka.Graph/Recurrences/GraphRecurrencePreparation.cs), [calendar preparation](../src/Doka.Graph/Recurrences/CalendarRecurrencePreparation.cs), [recurrence mapping](../src/Doka.EntityFrameworkCore.Graph/Recurrences/GraphRecurrenceRowBuilder.cs). |
| E14 | [Duration mapping](../src/Doka.EntityFrameworkCore.Graph/Durations/GraphDurationBuilder.cs), [duration tests](../tests/Doka.Graph.Tests/Durations/GraphDurationProfileTests.cs), [coverage tests](../tests/Doka.Graph.Tests/Durations/GraphDurationCoverageTests.cs). |
| E15 | [Internal journey traversal](../src/Doka.Graph/Journeys/GraphJourneyTraversal.cs), [complete search](../src/Doka.Graph/Journeys/GraphJourneySearch.cs), [dominance](../src/Doka.Graph/Journeys/GraphJourneyDominance.cs), [journey comparison tests](../tests/Doka.Graph.Tests/Journeys/GraphJourneyComparisonTests.cs). [Public journey terminal](../src/Doka.EntityFrameworkCore.Graph/Journeys/GraphJourneyQuery.cs), [native adapter](../src/Doka.EntityFrameworkCore.Graph.MySql/Journeys/MySqlGraphQueryExecutor.Journeys.cs) and [public journey consumer](../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingJourneyConsumerTests.cs). |
| E16 | [Public writer](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationWriter.cs), [simple conveniences](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationExtensions.cs), [registered executor](../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphMutationExecutor.cs), [original DML and atomic arc calls](../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphEdgeWriter.cs), [local tests](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphLocalEdgeMutationTests.cs). |
| E17 | [Typed existing-data operations](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphDataMutation.cs), [selected data changes](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphDataChanges.cs), [atomic exchange](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationWriter.Exchange.cs), [generated creation](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationWriter.GeneratedEdges.cs), [native extended controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphExtendedEdgeMutationTests.cs). [Temporal mutations](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphTemporalMutation.cs) and native cost/temporal writers reuse the same boundary. |
| E18 | [Plain bulk entries](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationWriter.Bulk.cs), [typed bulk entries](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationWriter.BulkData.cs), [bulk execution/reference contracts](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphBulkMutation.cs), [native bounded input stage](../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphBulkInputStage.cs), [public-only mutation consumer](../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicMutationContractTests.cs). |
| E19 | [Public atomic groups](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationGroups.cs), [delta selection](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphReachabilityDeltaRequest.cs), [scoped effects](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationEffects.cs), [selected deletion](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationWriter.Selection.cs), [native group controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphMutationGroupTests.cs). |
| E20 | [Public node lifecycle](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphNodeMutation.cs), [node data](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphNodeDataMutation.cs), [instance lifecycle](../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphInstanceMutation.cs), [native lifecycle controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphNodeLifecycleTests.cs), [Host birth controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphHostNodeBirthTests.cs). |
| E21 | [Adjacency store](../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyStore.cs), [productive adjacency reader](../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyRead.cs), [compact references](../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphCompactReferences.cs), [shared traversal selection](../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphReadSource.cs), [public workload comparison](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.cs). |
| E22 | [Public versions](../src/Doka.EntityFrameworkCore.Graph/Mutations/Versioning/GraphMutationVersions.cs), [owned version transport](../src/Doka.EntityFrameworkCore.Graph/Mutations/Versioning/GraphVersionTransport.cs), [private initialization](../src/Doka.EntityFrameworkCore.Graph/Maintenance/GraphAdjacencyMaintenance.PrivateProofs.cs), [native initialization](../src/Doka.EntityFrameworkCore.Graph.MySql/PrivateProofInitialization/MySqlGraphPrivateProofInitialization.cs), [Host save](../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostSaveExtensions.cs), [version controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphPublicVersionTests.cs), [requested Host edge effects](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphHostEdgeEffectTests.cs), [multi-definition and read-eligibility proof](coverage.md#multi-definition-host-save-proof). |
| E23 | [Public maintenance and reports](../src/Doka.EntityFrameworkCore.Graph/Maintenance/GraphMaintenanceResults.cs), [actual native rebuild](../src/Doka.EntityFrameworkCore.Graph.MySql/Maintenance/MySqlGraphAdjacencyRebuild.cs), [native maintenance tests](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Maintenance/GraphAdjacencyRebuildTests.cs), [external public maintenance proof](coverage.md#public-maintenance-proof). |
| E24 | [Public phase runner and recovery](../src/Doka.EntityFrameworkCore.Graph/Maintenance/GraphMaintenance.Online.cs), [native phases](../src/Doka.EntityFrameworkCore.Graph.MySql/Maintenance/MySqlGraphAdjacencyRebuild.Online.cs), [portable phases](../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/Adjacency/GraphRelationalAdjacencyState.Online.cs), [operational guide](online-rebuild.md). |
| E25 | [Common failure inspection](../src/Doka.Graph/Failures/GraphFailures.cs), [rollback disposition](../src/Doka.Graph/Failures/GraphRollbackDisposition.cs), [native mutation boundary](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphMutationBoundaryRunner.cs), [shared native group](../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphMutationGroup.cs). |
| E26 | [Execution scope](../src/Doka.Graph/Execution/GraphExecutionScope.cs), [effective options](../src/Doka.Graph/Execution/GraphQueryOptions.cs), [Host defaults/limits](../src/Doka.EntityFrameworkCore.Graph/Infrastructure/GraphOptionsBuilder.cs). |
| E27 | [Common qualification](../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQueryQualification.cs), [native qualification](../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphOperationQualification.cs), [mutation and maintenance qualification](../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphMutationExecutor.cs). |
| E28 | [Native source](../src/Doka.EntityFrameworkCore.Graph/Diagnostics/GraphTelemetry.cs), [shared operation owner](../src/Doka.EntityFrameworkCore.Graph/Diagnostics/GraphOperationDiagnostics.cs), [actual public controls](../tests/Doka.EntityFrameworkCore.Graph.Tests/Diagnostics/GraphTelemetryPublicTests.cs), [diagnostic contract](diagnostics.md). |
| E29 | [Engineering standards](engineering-standards.md), [architecture](architecture.md), [MADR profile](decisions/MADR-PROFILE.md), [contract corpus](contracts.md), [public family-tree proof](coverage.md#family-tree-public-proof). |
| E30 | [Actual solution](../Doka.EntityFrameworkCore.Graph.slnx), [core](../src/Doka.Graph/Doka.Graph.csproj), [common EF](../src/Doka.EntityFrameworkCore.Graph/Doka.EntityFrameworkCore.Graph.csproj), [shared MySql adapter](../src/Doka.EntityFrameworkCore.Graph.MySql/Doka.EntityFrameworkCore.Graph.MySql.csproj). |

## First public consumer acceptance

The [public SCIM example](../samples/Doka.Graph.Scim.Consumer/ScimMembershipService.cs)
maps Subject -> Group: the complete member resource is the source and its
containing Group is the target. Its default direct groups view uses outgoing
neighbors. Transitive groups are explicitly requested through ReachableFrom,
deduplicated with direct-membership precedence. Reverse member queries use
the corresponding incoming direction. The
[public consumer fixture](../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/ScimMembershipConsumerTests.cs)
contains multiple resource kinds with colliding opaque local keys, two graph
instances, an isolated node, nested groups, multiple parents, a diamond and
a cycle. The former raw resource-kind wire failure was corrected and the public SCIM
consumer has retained native acceptance; its final current rerun is separately
recorded in the qualification ledger.

Using only public APIs, it must:

1. Bind the definition/instance and create/remove relationships through the
   controlled mutation route without implicit SaveChanges or Host commit.
2. Retrieve direct members/neighbors, all reached groups and reverse members;
   deduplicate results, distinguish direct from transitive relationships
   where requested, and preserve complete resource/instance identity.
3. Compose native result filters, existence conditions and Host projections,
   request exact counts and navigate offset/seek pages in both directions.
4. Remove one diamond edge while preserving reachability through the other;
   request an exact group net delta and consume it inside its work scope.
5. Exercise absent required references, traversal versus output filtering,
   conflicts, rollback and cancellation, with no internal/friend-assembly
   access standing in for the public consumer.

This is a first acceptance slice across F02-F10 and F16-F22, not a cut of
cost, time, provider, maintenance or comparison obligations. The routing consumer supplies exact-cost and temporal examples. The general
[family-tree example](../samples/Doka.Graph.FamilyTree.Consumer/FamilyTreeService.cs)
and its public consumer are source-present; final execution is recorded separately.

## Integration order and closure

The completion order is: secured/buildable current state; this full matrix;
coherent storage/read/write/Host-save integration; complete public graph
operations; complete retained cost/time/journey provider qualification; remaining providers
and crosscutting features; whole-matrix acceptance. Step 3 now composes
adjacency reads, writer/rebuild integrity and selected Host saves with the
bounded [reference comparison](performance/adjacency-layouts.md). Step 4 adds
the public structural operations and mutation/lifecycle surface described
above. Finish their remaining native/public-consumer qualification before
closing that slice. Step 6 now supplies retained native provider/public acceptance in the
[provider ledger](coverage.md#remaining-provider-integration); SQL Server native x64
evidence remains separate. Step 7 adds online phases/recovery, Graph telemetry
and productive reference/candidate/study consumers; current qualification is recorded by exact assembly/target/option scope,
with the two known external transport failures and SQL Server native limitation
kept visible. No winner is selected in advance.

For each family, record actual public consumer, implementation owner,
configured variants/providers, source identity, command/result and any
remaining limitation. For studies, record every candidate and a bounded
result, including unsuccessful integration. Preserve failures until resolved.
The full product is complete only when every required family and retained
acceptance/comparison obligation has its own sufficient evidence.

CI, release, publication and workflow frameworks stay after implementation.
No intermediate commit is authorized. Final user review/formatting precedes
the eventual agreed commit split; a formal tool gate must not invent a SHA.
