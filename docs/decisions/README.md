# Architecture decision records

The corpus follows [MADR 4.0.0 with Doka Enterprise Profile 1.0](MADR-PROFILE.md).
The [full template](adr-template.md) defines new records. Each record owns
its current status, decision history, alternatives, consequences,
confirmation requirements and accessible sources.

`accepted` means a decision is binding; it does not imply implemented or
runtime-qualified behavior. `proposed` technical refinements remain
proposals even when they include earlier accepted source contracts.
Repository integration, a compiler result and the implementation order
do not silently change those statuses. The
[coverage ledger](../coverage.md) records implementation evidence.

## Approval and implementation status

Each record's frontmatter is authoritative for its current status and
relationships. Existing approval events, invalid acceptance claims, and their
retractions remain in the records and the [approval audit](decision-audit.md).
Implementation and runtime qualification remain separately scoped in the
[coverage ledger](../coverage.md). Neither passing tests nor implementation
or commit authorization accepts a proposed technical record.

## Decision index

| Record | Decision |
| --- | --- |
| [D-001](D-001-mapping-metadata-ownership-and-lifetimes.md) | Model-bound mapping metadata and separate binding/execution ownership. |
| [D-002](D-002-shared-search-resource-accounting.md) | One logical execution-time, transition-work and retained-record account. |
| [D-003](D-003-bounded-input-and-command-batches.md) | Bounded input/command preparation preserving the atomic mutation contract. |
| [D-004](D-004-maintainability-review-of-candidates.md) | Manual maintenance and whole-footprint rubric for all 18 comparison families. |
| [D-005](D-005-contract-and-acceptance-case-traceability.md) | Independent acceptance cases for the embedded 127 accepted contract groups. |
| [D-006](D-006-calendar-nonexistent-local-times.md) | Explicit per-rule choice among four local-time gap strategies. |
| [D-007](D-007-calendar-window-boundary-composition.md) | Explicit local-boundary and start-plus-elapsed-duration window forms. |
| [D-008](D-008-unusable-generated-calendar-windows.md) | Explicit per-rule omission/error policy for unusable generated windows. |
| [D-009](D-009-calendar-ambiguous-local-times.md) | Explicit earlier/later/both/error fold policy. |
| [D-010](D-010-calendar-ambiguous-boundary-pairing.md) | Explicit outer-window or corresponding-candidate boundary pairing. |
| [D-011](D-011-calendar-missing-target-days.md) | Explicit skip/last-valid-day/error without pattern drift. |
| [D-012](D-012-recurrence-occurrence-counting.md) | Count valid logical occurrences before exceptions and clipping; no refill. |
| [D-013](D-013-recurrence-end-bounds.md) | Separate inclusive original-start limit and exclusive availability end. |
| [D-014](D-014-framework-and-ef-core-baseline.md) | Sole initial .NET 10/EF Core 10 line and EF-free semantics. |
| [D-015](D-015-secondary-sql-server-investment.md) | Bounded secondary SQL Server adaptations without limiting primary providers. |
| [D-016](D-016-structural-identity-and-graph-rules.md) | Full scoped identity and explicit structural graph semantics. |
| [D-017](D-017-project-and-testing-baseline.md) | Central initial build/version configuration and explicitly approved xUnit v3 tests. |
| [D-018](D-018-utc-and-interval-validity.md) | Separate UTC input, stored precision and canonical half-open availability. |
| [D-019](D-019-shared-search-budget-execution.md) | Concrete shared execution of optional time, work and retained-record budgets. |
| [D-020](D-020-exact-cost-arithmetic.md) | Exact long/decimal arithmetic with a losslessly widening candidate comparison. |
| [D-021](D-021-structural-traversal-and-read-ownership.md) | Shared structural expansion with bounded read ownership and stable results. |
| [D-022](D-022-exact-static-cost-search.md) | Qualified nonnegative and signed exact static path references. |
| [D-023](D-023-utc-recurrence-and-coverage.md) | Exact UTC recurrence selection with bounded contributions and honest coverage. |
| [D-024](D-024-exact-duration-profiles.md) | Exact duration sections, complete coverage and discrete FIFO qualification. |
| [D-025](D-025-calendar-clock-map-and-recurrence-execution.md) | Exact BCL clock-map inversion and complete typed calendar recurrence. |
| [D-026](D-026-typed-ef-roles-and-model-qualification.md) | Typed graph roles bound to the existing host model with explicit qualification. |
| [D-027](D-027-model-index-ownership-and-schema-reconciliation.md) | Ownership-safe index, key and constraint planning with native integrity obligations. |
| [D-028](D-028-runtime-and-generated-graph-model-metadata.md) | Closed primitive manifests and separate runtime/generated model bindings. |
| [D-029](D-029-native-driver-security-floor-and-locked-restore.md) | Scoped native driver security floor and reproducible audited dependency resolution. |
| [D-030](D-030-native-structural-reads-and-host-view-ownership.md) | Ordinary EF source translation and operation-owned leases on the borrowed host read view. |
| [D-031](D-031-typed-worksets-and-session-lifetimes.md) | Typed DB frontier/visited worksets with temporary default and explicitly installed storage. |
| [D-032](D-032-native-reachability-path-qualification.md) | Complete-operation qualification for native recursive, workset and direct structural routes. |
| [D-033](D-033-testcontainers-and-local-mariadb-default.md) | Assembly-owned test containers, per-test databases and a local MariaDB 12.3 LTS default. |
| [D-034](D-034-stable-traversal-predicate-dependencies.md) | Caller-stable traversal predicate dependencies during a call and fresh values between completed executions. |
| [D-035](D-035-native-writer-read-basis-qualification.md) | Native writer read-basis and transaction-lifetime protection qualification before productive mutation. |
| [D-036](D-036-exact-journey-search-and-source-proofs.md) | One exact lifted journey engine, qualified reductions, temporal source proofs and shared resource ownership. |
| [D-037](D-037-common-failures-and-boundary-metadata.md) | One Code hierarchy, exact effective budget limits and original-exception metadata published by completed productive boundaries. |
| [D-038](D-038-shared-native-session-lifetime.md) | One native lease over captured rentals, strict read adapters and serialized close/disposal, shared by actual reader/writer/proof consumers. |
| [D-039](D-039-qualified-graph-reference-comparison.md) | Complete definition/store domains and one qualified converted-key equality/hash authority with explicit generated-model evidence limits. |
| [D-040](D-040-positive-native-compact-identities.md) | Legal native compact allocation, positive usable-ID producers/decoders and ordinary reference constraints; arbitrary allocator writes remain a separate corruption boundary. |
| [D-041](D-041-finite-host-read-proof-coverage.md) | Explicit finite source/dependency domains over existing proof owners, shared mapping and generated-model contracts; native C/B qualification remains required. |
| [D-042](D-042-explicit-host-save-coordination.md) | Optional explicit Host-save coordination over shared admission, capture and native baseline/progress ownership; actual producer qualification remains required. |
| [D-043](D-043-retained-native-creation-facts.md) | Proof-independent retained insertion facts, closed generated transport and explicit native default/identity qualification. |
| [D-044](D-044-native-protection-before-savepoint.md) | Actual required native protection precedes the one rollback marker; all mutation effects consume the same qualified boundary. |
| [D-045](D-045-authoritative-native-read-inputs-and-results.md) | Shared native input sealing and original result provenance preserve one conversion, cleanup ownership and bounded physical pages. |
| [D-046](D-046-host-physical-mapping-stability.md) | Host mapping stability and native catalog limits. |
| [D-047](D-047-current-source-and-host-read-views.md) | Actual current-source authority, ordinary Host read views and original streamed failure ownership. |
| [D-048](D-048-current-native-upper-bounds-for-physical-pages.md) | Fresh native upper bounds for physical pages; scoped locking, raw operands and additional lookup cost. |
| [D-049](D-049-integrated-adjacency-reads-and-host-writes.md) | Productive adjacency readers and atomic local/Host-save upkeep, explicit activation and matched total-cost comparison. |
| [D-050](D-050-public-relational-set-results.md) | Public native result relations, relational composition, typed projections and owned page positions. |
| [D-051](D-051-public-atomic-mutations-and-effects.md) | Shared atomic mutation units, explicit scoped effects, typed sources, versions and Host lifecycle. |
| [D-052](D-052-public-native-cost-execution.md) | Typed public costs, native bounded facts and shared exact Core solvers. |
| [D-053](D-053-public-native-temporal-validity.md) | Shared explicit temporal views, bounded availability facts and atomic owner validation. |
| [D-054](D-054-public-native-journeys.md) | Public journey objectives over native mapped facts and existing complete-state search. |
| [D-055](D-055-qualified-journey-continuation-pruning.md) | Exact necessary-continuation evidence skips proved impossible no-wait arrival ranges. |
| [D-056](D-056-qualified-journey-target-arrival-bound.md) | Qualified target-arrival evidence floors every ordered work priority while preserving exact hop ties. |
| [D-057](D-057-shared-relational-provider-execution.md) | Shared relational execution retains native session, equality, generation, protection and rollback evidence. |
| [D-058](D-058-native-logical-operation-telemetry.md) | Shared native logical-operation telemetry with bounded dimensions and Host-owned collection. |
| [D-059](D-059-online-rebuild-capture-set.md) | Durable target capture, committed Host phases and explicit online recovery. |
| [D-060](D-060-complete-native-and-compact-identity-comparisons.md) | Complete protected native/compact identity and canonical-original comparisons. |
| [D-061](D-061-exact-weighted-comparison-paths.md) | Qualified exact weighted search, relevance, arithmetic and frontier candidates. |
| [D-062](D-062-qualified-existential-and-result-basis-candidates.md) | Native existential and shared result-basis qualification and reference fallbacks. |
| [D-063](D-063-qualified-bulk-and-delta-representations.md) | Complete bounded bulk capture, generated readback and old-view reconstruction. |
| [D-064](D-064-dynamic-reachability-study-outcome.md) | Dynamic reachability study outcome and explicit native freshness/footprint limits. |
| [D-065](D-065-request-local-structural-comparison-routes.md) | Request-local structural, prefetch and journey comparison routes. |
| [D-066](D-066-explicit-test-lanes-and-timeout-ownership.md) | Explicit qualification lanes, shared-engine parallel cases and explicit timeout ownership. |
| [D-067](D-067-targeted-public-api-analysis-exceptions.md) | Explicit cancellation and exactly two cost-selector naming exceptions. |
| [D-068](D-068-journey-interval-dominance.md) | Retire complete rounded-affine departure families only under the shared R2 simulation proof. |
| [D-069](D-069-responsibility-decomposition-and-migration-qualification.md) | Decompose actual rule and execution responsibilities and qualify complete migration chains with optional SafeMigrations. |
| [D-070](D-070-optional-node-index-ownership.md) | Explicit optional node indexes, generation ownership, native comparison, and shared protected publication. |

The complete contract remains in the repository: D-005 embeds the
original accepted group text; the later records carry their own accepted
additions. No access to a private planning environment is needed to read
or assess a decision. External claims cite direct public primary sources
under each record's Sources section. Actual code/test links belong under
Implementation References and are added as those artifacts are verified.

New relevant decisions are documented with their change. IDs are stable,
contiguous and never reused after integration into the repository history.
Ordinary related-subject links do not manufacture an `amends` or
`supersedes` relationship. No generator, JSON index, validator framework
or automatic CI gate is required by this documentation convention.
