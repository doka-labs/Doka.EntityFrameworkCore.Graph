# Public behavior inventory

Status: 2026-11-03. This inventory expands the [delivery families](delivery-matrix.md)
without creating a new API design. Names from the checked API proposal
identify required behavior; exact spelling, overload count and generic
arity are not released compatibility obligations. Actual implemented
names are identified separately. A property-led operation is not omitted
because it has no method parentheses. The owners below
are implemented. The delivery matrix records actual public consumer proofs,
executed provider scopes and remaining qualification rather than treating API
presence as runtime evidence. The technical designs in
[D-050](decisions/D-050-public-relational-set-results.md) and
[D-051](decisions/D-051-public-atomic-mutations-and-effects.md) remain technical
proposals; implementation authorization does not constitute decision acceptance.
Their execution evidence remains separately scoped.

The acceptance rule for every row is a consumer outside friend assemblies
that compiles and executes the behavior using only public APIs, through
the actual mapped provider. Preserve positive/negative/no-op outcomes,
complete identity, applicable options, Host view, effective budgets and
ownership. Internal tests and builder declarations remain narrower evidence.

## Draft-name reconciliation

The original design names identify behavior. Before the first release, the
following differences are deliberate public representations rather than missing
operations. Do not add duplicate aliases or public result constructors merely to
improve a regex name count.

| Draft spelling or shape | Current public API | Preserved behavior |
| --- | --- | --- |
| Structural `Found(...)` subtype / `TryGetPath` | `GraphPathResult.Outcome` with `GraphPathOutcome.Found`, plus nullable typed `Path`. | Ordinary found/no-route result and owned original-edge witness. |
| `GraphNodeQuery`, `GraphPage`, `GraphStep` constructor names | Public result/query types; graph selection and terminal owners construct them. | Typed nodes, pages and oriented steps without caller-created invalid execution state. |
| `Availability()` | Public node/edge `Availability` property. | Explicit `ReplaceAsync`, `ExtendAsync` and `WithdrawAsync`. |
| Duration section `Linear` | `GraphDurationSection.Affine`. | Exact explicitly rational linear change with one final tick ceiling. |
| Duration profile `Piecewise(...)` | `GraphDurationProfile.Create(ReadOnlySpan<GraphDurationSection>, ...)`. | Validated union of finite constant/affine sections and optional FIFO requirement. |
| Cost mutation `GraphCostMutation` | Typed `GraphEdgeCostMutation<...>.SetAsync`, reached by `edge.WithCosts(handle)`. | Explicit long/decimal cost replacement with mapping, sign and atomicity checks. |
| Mapping input `GraphInput<T>` | Core `GraphValue.Omitted<T>()` / `GraphValue.Specified<T>(value)`. | Omission distinct from explicit null without a second forwarding value wrapper. |

The [compiled public examples](../README.md#examples-and-operational-guides)
and [qualification ledger](coverage.md) supply execution evidence; the table
alone does not qualify every provider/options combination.

Every controlled operation requires an explicit `CancellationToken`. Forward the
request or work-scope token; use `CancellationToken.None` deliberately when the
caller has no cancelable lifetime. Cancellation does not install a hidden
operation timeout. [D-067](decisions/D-067-targeted-public-api-analysis-exceptions.md)
records this API contract and the two retained cost-selector naming exceptions.

## Typed factory owners

Factories live on nongeneric owners and return typed values/comparers. Identity
key constraints and complete graph/node/edge equality domains remain intact.

| Owner and call | Typed result or distinction |
| --- | --- |
| `GraphReference.CreateComparer<TGraphKey>(graphComparer)` | Complete graph-reference equality. |
| `NodeReference.CreateComparer<TGraphKey,TNodeKey>(graphComparer, nodeComparer)` | Scoped node-reference equality. |
| `EdgeReference.CreateComparer<TGraphKey,TNodeKey,TEdgeKey>(graphComparer, edgeComparer)` | Scoped original-edge equality; all three type arguments are explicit because the node key is not inferred from inputs. |
| `SimpleEdgeKey.CreateComparer<TNodeKey>(nodeComparer)` | Simple-edge endpoint equality. |
| `GraphValue.Omitted<T>()`, `GraphValue.Specified<T>(value)` | Omission remains distinct from a specified null. |
| `GraphKey.Components<TKey,TParts>(split, compose)` | Explicit component mapping for one typed EF key. |

`GraphTimePolicy.ToUtc(DateTimeOffset)` is static. `policy.ToUtc(DateTime)`
remains an instance operation and applies the configured UTC interpretation.

## Query families

| Proposed owner / operation names | Behavior and distinctions retained | Current boundary / owner |
| --- | --- | --- |
| `Graph<TAccess>`, `InGraph`, `NodeKey`, typed `Reference` | Select access type, then complete instance; compose typed resource/node identity without compulsory wrapper types. | Present; F02/E02. |
| Scope `Structural`, `AsOf`, `WithQueryOptions` | Explicit view on a time-configured mapping; no hidden current time. | Present immutable Structural/AsOf selection and native temporal admission/result views; F12. |
| Scope `WhereTraversalNodes`, `WhereTraversalEdges`, `WhereTraversalNodeData`, `WhereTraversalEdgeData` | Admission conditions affect intermediate traversal, with stable captured dependencies during each call. | Present; F06/E06; [D-034](decisions/D-034-stable-traversal-predicate-dependencies.md). |
| Scope `ContainsNodeAsync`, `CanReachAsync`, `ReachabilityBetween` | Existence independent of traversal admission; exact/reflexive pair reachability in either direction. | Implemented native node/pair queries; public family-tree consumers exercise both directions and negative/reference cases; F02/F06/F10. |
| Scope `Nodes`, `Edges` | Public population results, including isolated nodes and complete original edge identity. | Implemented GraphScope populations; public SCIM/family-tree and native set consumers; F07/E07. Actual profiles are recorded in the current ledger. |
| `ReachableFrom`, `ReachableTo`, `ConnectionsFrom`, `ConnectionsTo` | Both reachability directions, selected multiple anchors and origin-preserving pairs. | Present GraphReachableQuery/GraphConnectionQuery and native multi-origin relations; F07/E07. |
| `OutgoingNeighborsOf`, `IncomingNeighborsOf`, `OutgoingEdgesOf`, `IncomingEdgesOf` | Direct neighbors deduplicate nodes; edge queries retain actual edge identity/orientation. | Implemented GraphScope neighbors and originals; OutgoingOrientedEdgesOf/IncomingOrientedEdgesOf additionally return GraphStep orientation; F07/E07. |
| Query `Where`, `Select`, `OrderBy`, `OrderByDescending`, ordered `ThenBy`, `ThenByDescending` | Deferred relational result composition, separate from admission, with required unique order completion for pages. | Present GraphQuery/GraphOrderedQuery and native result relations; F08/F09, E08/E09. |
| Query `WhereExists`, both graph and Host-query forms | Qualified graph-to-graph and graph-to-Host existence predicates share compatible read context, with no per-result N+1 loop. | Implemented graph/Host WhereExists composition; qualified reverse-existence and retained pair-reference comparisons are recorded under V16; F08/E08. |
| Query `Join` | Qualified Host IQueryable, explicit outer/inner keys and projection; preserve native comparison. | Present Join/HostJoin on qualified same-context Host sources; F08/E08. |
| Node query `Where`, `SelectEntities`; reachable query `IncludingAnchor`, `SelectConnections`; connection query `IncludingSelfPairs` | Typed references by default; explicit no-tracking Host projection; independently selected anchor/self-pair behavior and origin. | Present GraphNodeQuery, GraphReachableQuery and GraphConnectionQuery; F07/F08, E07/E08. |
| Query `ToListAsync`, `AsAsyncEnumerable`, `AnyAsync`, `LongCountAsync` | Owned list or bounded borrowed stream; exact existence/count where requested. | Present GraphQuery terminals with shared native read ownership; F07-F10/E07-E10. |
| Query `ToPageAsync`, `ImportPosition`; page `PositionAt`; position `Export`; offset/seek request forms | Forward/backward navigation, exact optional pre-slice total, unique native ordering and owned versioned UTF-8 JSON positions. | Implemented GraphQuery paging, GraphPageRequest and GraphPagePosition with native order/position controls; F09/E09. See the current profile ledger. |
| Query `ExploreAsync`, `ExplorePageAsync`, `InspectSupport` | Explicit set/page exploration with candidate/proof/stop distinction and exact combination inquiry. | Implemented GraphQuery set/page exploration and qualification, plus dedicated weighted/journey exploratory terminals; F10/F27, E09/E10. |
| Pair `ExecuteAsync`, `ExploreAsync`, `InspectSupport` | Exact or explicit exploratory pair reachability through one shared qualification. | Implemented native pair execution and inquiry, with public exact/exploratory consumers; F06/F10/F27. |
| Scope `PathsBetween`; path `FindAsync`, `ShortestAsync`, `ExploreFindAsync`, `ExploreShortestAsync`, `InspectSupport`; proposed result `TryGetPath` | One witness or fewest-edge witness; regular found/no-route outcomes and explicit proof-bearing exploration. | Implemented native structural pair/path execution with public find/shortest/exploration consumers; F06/F10. The actual result exposes `Outcome` and nullable `Path`, not `TryGetPath`; this is a representation difference. |
| Cost selection | Exact long/decimal and explicit sign. | Present; F11; see [exact costs](#exact-costs). |
| Cost terminals | Cost-then-hop optimum and explicit proof state. | Present; F11/F10/F27; see below. |
| Scope `JourneysBetween(source,target,durations,availability,waiting)` | Bind actual duration source, availability policy and waiting explicitly; mapped per-edge availability remains a supported selection. | Present GraphJourneyQuery and native mapped-feature adapter over Core search; F14/F15. |
| `JourneyWaiting.Forbidden`, `Allow(maximumPerStop,maximumTotal)` | Explicit no-wait or wait; two independently optional inclusive budgets, no numeric default. | Present public JourneyWaiting and native/Core request propagation; F15. |
| Departure `DepartAt`, `DepartNoEarlierThan`; journey `FirstDepartureNoLaterThan`, `ArrivalNoLaterThan` | Exact/no-earlier first departure and independent inclusive deadlines. | Present immutable GraphJourneyQuery selections with one mapped UTC interpretation; F15. |
| Journey `ExistsAsync`, `FindAsync`, `EarliestArrivalAsync`, `FastestAsync` | Existence, valid witness, earliest arrival or actual-travel-duration minimum, each preserving its distinct objective. | Present public terminals dispatching the shared Core engine through native reads; F15. |
| Journey `ExploreExistsAsync`, `ExploreFindAsync`, `ExploreEarliestArrivalAsync`, `ExploreFastestAsync`, `InspectSupport` | Explicit proof-bearing partial/complete journey answers and combination qualification. | Present exact/exploratory native dispatch and same-route inspection; F10/F15/F27. |

Journey result values retain reference time, optional actual first departure,
arrival, elapsed duration, wait accounting and timed/oriented edge steps.
Weighted and temporal regular negative outcomes are not generic exceptions.
An empty/filtered output or zero page size does not erase required-reference
validation or alter the query's meaning.

## Exact costs

`GraphCosts.Int64` and `GraphCosts.Decimal` create nonnegative long/decimal role
handles. `GraphCosts.SignedInt64` and `GraphCosts.SignedDecimal` create explicitly
signed handles. The scope's `WithCosts(handle).PathsBetween(source, target)`
selects the mapped role and preserves the shared Structural or explicit AsOf
request, admission and effective options. Construction performs no graph-data IO.

`MinimumAsync` proves the exact minimum cost, then minimum original-edge hops.
Nonnegative results expose Found or NoRoute; signed results additionally expose
NoFiniteMinimum for a source-reachable, target-relevant negative cycle. Both
`GraphCostPathResult` and `GraphSignedCostResult` provide `TryGetPath` for a finite
winner. `ExploreMinimumAsync` separates an optional owned candidate from its
optional completed `ProvenResult` and explicit stop reason. `InspectSupport`
accepts `CostQueryOperation.Minimum` or `ExploreMinimum` and qualifies the same
selected request that execution consumes.

Native adapters consume bounded original-edge feature pages and the existing
exact Core traversal. A participating source without the selected role retains
its edges with missing costs. NULL is missing, and negative values violate a
nonnegative handle; the library supplies no inferred zero or replacement value.
Before nonnegative optimization can finish early, a complete same-view scan
checks the admitted relation, including values outside the visited prefix.
Signed search instead validates the relevant encountered cost relation. Search,
qualification and witness ownership share the effective execution budget.

Mapping uses `EdgeBuilder.Costs` with `GraphCostBuilder.Read`, `Constant` and
optional `WriteTo`. A replacement for missing data exists only if the read
expression or constant explicitly declares it. Exact arithmetic preserves widened
intermediate values; an unrepresentable winning public cost raises
`GraphCostRangeException` without selecting a worse route.

`writer.Edge(key/reference).WithCosts(handle).SetAsync(value, cancellationToken)` returns a
`GraphChangeReceipt` with Changed or Unchanged. Existing simple-edge endpoint
addressing also reaches this setter. The actual original must declare the selected
typed writable role. The existing data mutation unit preserves reference and
version preconditions, native no-op comparison, protected final owner validation,
private versions, adjacency, proofs, rollback and grouped direct effects
(DataChanged for surviving originals).
The operation does not commit the Host transaction or synchronize tracked entities.

Executed evidence on MariaDB 12.3.3 contains nine native and six external public
cost cases, including precision, ties, relevant cycles, hidden invalid costs,
explicit fallbacks, partial-role sources, budgets, cancellation, setters, versions,
no-ops and rollback. This is the bounded cost evidence, separate from full temporal
and provider acceptance. See [D-052][cost-decision] and the [coverage ledger](coverage.md).

[cost-decision]: decisions/D-052-public-native-cost-execution.md

## Temporal validity and journeys

`scope.AsOf(instant)` applies one explicit instant to node/edge admission and
relational output, structural paths, costs and selected reachability deltas.
`scope.Structural()` clears that selection. Native request comparison preserves
.NET ticks; declared storage precision continues to govern persisted values.
Mapped conversion interprets supplied input once, with no implicit current time.

`scope.JourneysBetween(source, target, new GraphDurations(name), availability,
waiting)` binds duration and wait rules explicitly. Choose `DepartAt` or
`DepartNoEarlierThan` before a terminal. Optional inclusive first-departure and
arrival bounds remain independent. `JourneyWaiting.Allow` takes independently
optional per-visit and cumulative wait limits; `Forbidden` permits no intermediate
waiting. Mapped edge availability and node transfer/stay roles retain their
explicit authority. `FindAsync`, `EarliestArrivalAsync`, `FastestAsync` and their
exploratory variants return stable Core results; `ExistsAsync` returns bool.
The [routing example](../samples/Doka.Graph.Routing.Consumer/README.md) shows
actual public mapping and calls without a second graph engine.

Node/edge `Availability` writers expose Replace, Extend and Withdraw. Adjacent
and overlapping owned windows are canonicalized; independent Host contributions
cannot be silently rewritten. Empty coverage preserves the owner and its data.
Single-interval storage rejects an unrepresentable split distinctly. Recurrence
replacement follows its declared clear/delete/set policy; exceptions remain local
to their actual rule, and excluded occurrences do not refill a rule's count.

`edge.WithDurations(mapping).ReplaceAsync(duration, cancellationToken)` or
`ReplaceProfileAsync(profile, cancellationToken)` updates an explicitly
writable authority. The protected final owner includes unchanged contributions;
coverage, nonnegative values and explicitly required FIFO are checked through the
same Core preparation used for reads. Controlled `SaveGraphHostChangesAsync`
validates affected persisted Host contributions in the same rollback boundary.
The Host retains tracking recovery, transaction commit and retry ownership.

The runtime ledger distinguishes current tests from source wiring. A working
MariaDB default does not qualify other retained engines, provider adapters or
all optional mappings. Proposed [D-053](decisions/D-053-public-native-temporal-validity.md)
and [D-054](decisions/D-054-public-native-journeys.md) record these ownership seams.

## Mutation families

| Proposed owner / operation names | Behavior and distinctions retained | Current boundary / owner |
| --- | --- | --- |
| Scope/writer `Mutations`, `Edge(key/reference)`, `AddNamedEdgeAsync`, simple `AddEdgeAsync` / `RemoveEdgeAsync` conveniences | Full addressed simple/named edge identity; scope and writer conveniences preserve the same execution contract. | Present narrow writer/conveniences; F16/E16. |
| `GraphValue.Specified<T>`, `WithData`; plain/typed `EnsureAsync`, `RemoveAsync` | Distinguish omitted data from explicit null; supplied creation claims are checked on idempotent ensure. | Present local subset; F03/F16. Creation claims are not existing-data update. |
| Writer `CreateEdgeAsync`, typed-data equivalent | Explicit new independent multiedge with mapped generation and typed returned reference, separate from named/idempotent ensure. | Present plain/typed CreateEdgeAsync with qualified actual native output; F17/E17. Native generated-output support remains profile-specific. |
| Writer `AddNodeAsync(key/input)`, `Node(key/reference)`; node `EnsureAsync`, `WithData` | Host population versus explicit participation and isolated-node creation without full Host entity as mandatory input. | Present GraphNodeMutation/GraphNodeDataMutation and node writer entry points; F20/E20. |
| Node `RemoveAsync`, `DetachAsync`, `AddUsingHostAsync`, `RemoveUsingHostAsync`, `DetachUsingHostAsync` | Restrict by default, explicit atomic incident-edge removal and explicit Host callbacks. | Present node Restrict/Detach and explicit Host callback routes; F20/F22, E20/E22. |
| Writer `Instance`; instance `ClearEdgesAsync`, `EndAsync`, `EndUsingHostAsync` | Preserve nodes/instance on clear; separately coordinate explicit instance end with Host lifecycle. | Present GraphInstanceMutation; ending still requires an actual qualified instance lifetime; F20/E20. |
| Edge/node/instance `IfVersion`, `ReadVersionAsync`; each role's version `Export`; writer `ImportEdgeVersion`, `ImportNodeVersion`, `ImportInstanceVersion` | Typed role/address/version/incarnation-bound tokens, stale/ABA rejection and independent import/export. | Present typed role-bound version tokens, import/export and native precondition checks; F22/E22. |
| Edge `ReplaceWithNamedAsync`, `ReplaceWithNewAsync`; plain/typed `ReplaceWithAsync` convenience | Atomic relationship replacement; explicit named versus generated new identity and typed creation data. | Present plain/typed atomic named/generated replacement and simple conveniences; F17/E17. |
| Data `ReplaceAsync`, `UpdateAsync`; `GraphDataChanges.Set` | Explicit existing-data replacement/selected update with presence and Changed/Unchanged/conflict semantics. | Present GraphDataMutation and native edge/node data writers; F17/E17/E20. Cost/time mutations below remain separate. |
| Edge cost `SetAsync` | Exact value/sign, changed or unchanged. | Present; F11/F17; see [costs](#exact-costs). |
| Edge `WithDurations`; duration section `Constant`, `Affine`; profile `Create`; duration `ReplaceAsync`, `ReplaceProfileAsync` | Shared/per-edge and piecewise constant/linear data, complete configured coverage and FIFO validation. | Present WithDurations(mapping).ReplaceAsync(TimeSpan, token) and ReplaceProfileAsync(profile, token), native writer and affected-owner validation; F14/F17. |
| Node and edge `Availability`; window `ReplaceAsync`, `ExtendAsync`, `WithdrawAsync` | Explicit temporal set operations on both mapped roles; union/difference can split or remove all windows without deleting the owner. | Present Availability.ReplaceAsync/ExtendAsync/WithdrawAsync on node/edge writers and native owned-row operations; F12/F17. |
| Writer `EdgesWhere`; selection `WhereData`, `RemoveAsync` | Qualified selected deletion, distinct from addressed removal and from arbitrary output filtering. | Present GraphEdgeSelection and native captured selected deletion; F19/E19. |
| Writer/plain and typed-data `AddNamedEdges`, `CreateEdges`, `CreateCorrelatedEdges` | Preserve finite IEnumerable and IAsyncEnumerable forms for each family, with plain/typed creation data. | Present plain/typed finite sync/async descriptions and native bounded input capture; F18/E18. |
| Writer/plain and typed-data `AddNamedEdgesFrom`, `CreateEdgesFrom`, `CreateCorrelatedEdgesFrom` | Preserve distinct qualified IQueryable projection forms, including explicit correlation on DB-projected generated creation. | Present qualified DB projection forms and simple conveniences sharing the native bulk writer; F18/E18. |
| Simple `AddEdges` / `AddEdgesFrom` conveniences | Same sync/async/qualified projection source contracts, plain and typed-data variants; no second independent bulk semantics. | Present qualified DB projection forms and simple conveniences sharing the native bulk writer; F18/E18. |
| Bulk `ExecuteAsync`, `InspectSupport`; created-edge operation `ExecuteWithReferencesAsync`, `InspectReferencesSupport` | Ordinary execution versus explicit typed generated-reference publication and separately qualified correlation support. | Present GraphBulkMutation/GraphCreatedEdgesOperation with separate reference qualification and native correlated effects; F18/F27, E18. |
| Writer/capture `ExecuteAsync`, `WithReachabilityDelta`, `WithDirectChanges`, `InspectSupport` | Explicit atomic callback group and requested direct/net reachability effects under one boundary. | Present GraphMutationCapture and one shared native group boundary; F19/F25, E19/E25. |
| Writer `ReachabilityDelta`; delta request `WithQueryOptions`, `Structural`, `AsOf`, `Sources`, `Targets`, `IncludingSelfPairs` | Explicit scope/selection/time and one beginning-to-end exact relation; no unsolicited full closure. | Present GraphReachabilityDeltaRequest and native initial/final structural relations; F19/E19. Explicit AsOf selects the same instant for initial/final native relations. |
| Effect set `Where`, `Select`, `ReadBatchesAsync`, `ToListAsync`, `LongCountAsync` | Filter/project/count actual direct/gained/lost/generated-reference effects inside the handing work scope; owned copies remain usable. | Present GraphEffectSet and native direct/delta/correlated relations with handing-scope lifetime; F19/E19. |

Receipts retain operation/no-op counts and typed identities without claiming
the Host's outer commit. Named repeated insertion is not automatic delivery
deduplication for generated independent edges. Every successful no-op still
honors relevant caller preconditions and internal integrity.

## Mapping families

Mapping builders feed actual structural, cost, validity, journey, mutation and
maintenance consumers. A valid declaration alone still does not establish
every provider, native schema, Host view or operation/options combination.
The current family/provider ledger records those qualification boundaries.

Canonical key composition supports ordinary camelCase constructor parameters and
PascalCase readable members through unique ordinal case-insensitive name binding.
Case-fold collisions remain errors; tuple positions retain exact runtime names.
This name binding does not change persisted key equality or database collation.

| Proposed owner / operation names | Required distinctions | Actual owner / remaining acceptance |
| --- | --- | --- |
| `HasGraph`, `Graph`, parameterless/configured `UseGraphs` | Separate EF mapping, access type and provider registration; idempotent registration and configured callback overlays. | F02/F03/F26; real entry/builders/registration exist. |
| Definition `IsDirected`, `IsUndirected`, `IsMixed`, `IsMultigraph`, `AllowSelfEdges`, `HasIdentity` | Explicit stable kind, independent simple/parallel/self rules and complete definition identity. | GraphModelBuilder; F03/F05. |
| Definition `FixedInstance`, `Instances`, `Nodes`, `HostNodes`, `Edges`, `Time` | Fixed or Host-bound instance; participation versus Host population; explicit optional temporal policy. | GraphModelBuilder and role builders; F02/F03/F12. |
| `GraphKey.Components`; `HasGraphKey`, `HasNodeKey`, `HasSource`, `HasTarget`, `HasEdgeKey` | Mapped expression, property/shadow name and explicit component forms; typed wrappers/composite keys retain their complete native meaning. | Source/node/edge builders; F02/F03. |
| Source `HasVersion`, `HasIncarnation`, `WhereSource`, `HasData` | Mapped expression/property proof roles, declared participation and typed data source. | GraphSourceBuilder; F03/F22. |
| Instance `GraphOwned`; row `GraphOwnedRows` | Explicit lifecycle/write ownership, no implicit permission to delete Host resources. | Instance/window/duration builders; F03/F20. |
| Node `HasEntity`, `HasOptionalEntity`, `DefaultOrder`, `Validity`, `TransferRules` | Typed/optional Host projection, declared unique order and optional local temporal rules. | NodeBuilder; structural output and temporal/local-rule readers have public consumers; F08/F09/F12/F15. |
| Edge `HasSourceReference`, `HasTargetReference`, `HasKind` | Heterogeneous typed references; direct EdgeKind or qualified converted Host direction value. | EdgeBuilder; F03/F05. |
| Data `Map`, `MapOptional`, `Value`, `SetConstant` | Typed mapped assignments, presence and explicitly declared constants/defaults. | GraphDataBuilder/GraphValue; F03/F16/F17. |
| Order `Ascending`, `Descending` | Native order/null/comparison and automatic needed uniqueness components. | GraphOrderBuilder and GraphQuery paging consume mapped order, including actual native collation/converter/null-order controls; F09/E09. |
| Edge cost mapping | Explicit read, constant and write roles. | Present; F11; see [costs](#exact-costs). |
| Time `UseInputConverter`, `RejectPrecisionLoss` | Preserve both EF ValueConverter<DateTime,DateTime> and Func<DateTime,DateTime> forms; normal floor remains default, strict is explicit. | GraphTimeBuilder; F12. |
| Validity `SingleInterval`, `HasPresence`, `MultipleIntervals`, `Intervals`, `Recurring` | Simple/default interval versus explicit concrete/recurring window rows; no hidden multigraph change. | GraphValidityBuilder; native reads and atomic temporal operations consume these roles; F12/F13/F17. |
| Window row `HasNodeKey`, `HasEdgeKey`, `HasRuleKey`, `HasWindow` | Scalar/component row-owner/rule keys and window projection, preserving original source ownership. | GraphWindowRowBuilder; F03/F12. |
| Recurrence row `HasNodeKey`, `HasEdgeKey`, `HasRuleKey`, `OnClearDeleteRow`, `OnClearSet`, `Read`, `Exceptions` | Complete owner/rule keys, explicit clear behavior, structured UTC/calendar rules and exception sources. | GraphRecurrenceRowBuilder; bounded native rule/exception readers and temporal mutation consumers; F13. |
| Duration `Constant`, `Read`, `WriteTo`, `Segments`, `RequireFifo` | Distinct source/profile forms, writes and explicit stronger FIFO guarantee. | GraphDurationBuilder; F14. |
| Duration row `HasEdgeKey`, `HasWindow`, `HasKind`, `HasBaseDuration`, `HasLinearOrigin`, `HasLinearRate` | Component identity and exact finite constant/affine section definition. | GraphDurationRowBuilder; F14. |
| Options `QueryDefaults`, `QueryLimits` | Central optional defaults and hard Host ceilings, same dimension only, no invented numerical values. | GraphOptionsBuilder; F26. |
| `PrivateProofs`, `PrivateInstanceProofs`; proof `Version`, `Incarnation`, `ToTable` | Explicit missing-role/scope supplementation and schema ownership; suitable Host evidence preferred. | Private proof builders, explicit initialization, structural writer/version and coordinated Host-save consumers; F22/E22. Current profile limits remain explicit. |
| `Adjacency`, `ToTables`, `CompactNodeReferences`, `CompactOriginalReferences`, `EnableOnlineRebuild` | Explicit maintained storage, optional compact identities and separately selected durable online state. | GraphAdjacencyBuilder and actual read/write/Host/maintenance consumers; F21/F24; [layout comparisons](performance/identity-layouts.md). |
| `UseInstalledWorksets` | Explicit migration-managed operation workspaces, complete ownership and compatible Host transaction through cleanup. | GraphWorksetMappingExtensions and native workset/result/observed-source consumers; F07/F09/F26. |

Structured recurrence and duration record constructors are data forms, not
discardable implementation details. Preserve weekly/monthly/yearly and UTC
periodic forms, source-local exceptions and bounds, explicit zone/clock
policies, constant and linear sections, precision and coverage. Their complete
behavior is owned once by the linked contract/calendar records.

## Maintenance, Host and failure integration

| Proposed owner / operation names | Required behavior | Current boundary / owner |
| --- | --- | --- |
| Scope `Maintenance`, `ValidateAsync`, `PlanRebuildAsync`, `RebuildAsync` | Convenience calls use the same complete binding and maintenance executor. | Implemented shared maintenance entry and qualified native execution; public maintenance consumers preserve Host ownership; F23. |
| Maintenance `ValidateAsync` default/explicit options; `PlanRebuildAsync` default/explicit mode | Distinguish bounded report sample from inspected total; preview is not an execution permit. | Implemented native maintenance with public validation/preview/rebuild consumers; F23. |
| Maintenance `RebuildAsync` | Actual configured write-paused rebuild, requalifying current conditions. | Implemented native maintenance with public validation/preview/rebuild consumers; F23. |
| Maintenance `RebuildOnlineAsync`; Host phase `ExecuteAsync` | Awaited explicitly supplied Host phase runner with capture/build/activation/cleanup/abort and real commit visibility. | Implemented shared Host phase runner with durable capture, activation, bounded cleanup and commit observation; public maintenance and native failure/process consumers; F24. |
| Maintenance `InspectOnlineRebuildAsync`, `RecoverOnlineRebuildAsync` | Read-only committed recovery facts and explicit Host-committed recovery without replaying activation or exporting a job handle. | Implemented shared inspection/recovery and native providers; public interruption/recovery consumer; F24/F25. |
| Maintenance `InitializePrivateProofsAsync` | Explicit qualified initialization for existing state with an initialization receipt, not an ordinary version token. | Present GraphMaintenance.InitializePrivateProofsAsync and its initialization receipt/native writer; F22/E22. |
| Maintenance `InspectSupport` | Requested maintenance operation/options share execution qualification. | Implemented combination inquiry, including explicit online mapping/runtime prerequisites; F23/F24/F27. |
| Actual `SaveGraphHostChangesAsync` | Explicit Host-owned save callback, preserved returned value/token/tracking/commit ownership and selected proof coordination. | Implemented selected native save path, node/instance callbacks, retained-generation/proof upkeep, complete affected feature validation and requested direct effects; F22/E22. Current native/coexistence profiles are recorded separately. |
| `GraphFailures.Inspect` | Completed-boundary immutable facts on original exceptions, distinct rollback usability and online activation/recovery state. | Implemented common inspection and completed native mutation/group/Host-save/online publication with independent activation/recovery facts; F25/E25. |
| `GraphTelemetry.ActivitySourceName`, `MeterName` | Native logical-operation tracing and metrics, fixed non-payload categories, Host-owned collection/export and quiet disabled execution. | Implemented central observation owner across actual queries, mutations and maintenance; [diagnostics](diagnostics.md); F28. |

Ordinary report/receipt properties retain typed graph/issue targets, actual
requested/inspected coverage, bounded copied samples and complete known
counts, explicit unknown/estimated/exact accuracy, immutable result ownership,
original exception identity and independently stated online activation/recovery
facts. A declared property alone does not prove its producer or copy semantics.
