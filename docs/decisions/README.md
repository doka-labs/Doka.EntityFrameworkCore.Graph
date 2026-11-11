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

Seventeen records retain their original explicit user-contract approval and
status `accepted`. Forty-eight technical records were incorrectly promoted without decision-maker approval
on 2026-11-03; their current status is restored to `proposed`, and the
incorrect acceptance entries remain visibly retracted in their histories.
D-066 is also proposed. D-067 records the user's explicit API amendment on
2026-11-04: required controlled cancellation and exactly two CA1720 cost-selector
exceptions, replacing the earlier twenty-seven-exception policy. D-068 remains
proposed. The corpus currently contains 18 accepted records and 52 proposed
records; the amendment accepted none of those technical proposals.
Implementation authorization does not constitute the user's formal acceptance.
The [per-record decision audit](decision-audit.md) distinguishes those origins.

An accepted decision is binding; it does not mean every native combination is
runtime-qualified or that the user's final source review is complete. Runtime
evidence and external limits remain in the [coverage ledger](../coverage.md).
The `implemented` status requires its own suitable confirmation; it is not used
here to imply full qualification. Original recording dates and explicit approval
histories are retained, including the incorrect acceptance and its explicit retraction.

Release/CI, personal source review, formatting and commit selection remain
separate user-controlled steps. The audit records evidence; only an explicit decision-maker approval changes a
technical proposal to accepted.

## Decision index

| Record | Status | Decision |
| --- | --- | --- |
| [D-001](D-001-mapping-metadata-ownership-and-lifetimes.md) | proposed | Model-bound mapping metadata and separate binding/execution ownership. |
| [D-002](D-002-shared-search-resource-accounting.md) | proposed | One logical execution-time, transition-work and retained-record account. |
| [D-003](D-003-bounded-input-and-command-batches.md) | proposed | Bounded input/command preparation preserving the atomic mutation contract. |
| [D-004](D-004-maintainability-review-of-candidates.md) | proposed | Manual maintenance and whole-footprint rubric for all 18 comparison families. |
| [D-005](D-005-contract-and-acceptance-case-traceability.md) | proposed | Independent acceptance cases for the embedded 127 accepted contract groups. |
| [D-006](D-006-calendar-nonexistent-local-times.md) | accepted | Explicit per-rule choice among four local-time gap strategies. |
| [D-007](D-007-calendar-window-boundary-composition.md) | accepted | Explicit local-boundary and start-plus-elapsed-duration window forms. |
| [D-008](D-008-unusable-generated-calendar-windows.md) | accepted | Explicit per-rule omission/error policy for unusable generated windows. |
| [D-009](D-009-calendar-ambiguous-local-times.md) | accepted | Explicit earlier/later/both/error fold policy. |
| [D-010](D-010-calendar-ambiguous-boundary-pairing.md) | accepted | Explicit outer-window or corresponding-candidate boundary pairing. |
| [D-011](D-011-calendar-missing-target-days.md) | accepted | Explicit skip/last-valid-day/error without pattern drift. |
| [D-012](D-012-recurrence-occurrence-counting.md) | accepted | Count valid logical occurrences before exceptions and clipping; no refill. |
| [D-013](D-013-recurrence-end-bounds.md) | accepted | Separate inclusive original-start limit and exclusive availability end. |
| [D-014](D-014-framework-and-ef-core-baseline.md) | accepted | Sole initial .NET 10/EF Core 10 line and EF-free semantics. |
| [D-015](D-015-secondary-sql-server-investment.md) | accepted | Bounded secondary SQL Server adaptations without limiting primary providers. |
| [D-016](D-016-structural-identity-and-graph-rules.md) | accepted | Full scoped identity and explicit structural graph semantics. |
| [D-017](D-017-project-and-testing-baseline.md) | accepted | Central initial build/version configuration and explicitly approved xUnit v3 tests. |
| [D-018](D-018-utc-and-interval-validity.md) | accepted | Separate UTC input, stored precision and canonical half-open availability. |
| [D-019](D-019-shared-search-budget-execution.md) | proposed | Concrete shared execution of optional time, work and retained-record budgets. |
| [D-020](D-020-exact-cost-arithmetic.md) | accepted | Exact long/decimal arithmetic with a losslessly widening candidate comparison. |
| [D-021](D-021-structural-traversal-and-read-ownership.md) | proposed | Shared structural expansion with bounded read ownership and stable results. |
| [D-022](D-022-exact-static-cost-search.md) | proposed | Qualified nonnegative and signed exact static path references. |
| [D-023](D-023-utc-recurrence-and-coverage.md) | proposed | Exact UTC recurrence selection with bounded contributions and honest coverage. |
| [D-024](D-024-exact-duration-profiles.md) | proposed | Exact duration sections, complete coverage and discrete FIFO qualification. |
| [D-025](D-025-calendar-clock-map-and-recurrence-execution.md) | proposed | Exact BCL clock-map inversion and complete typed calendar recurrence. |
| [D-026](D-026-typed-ef-roles-and-model-qualification.md) | proposed | Typed graph roles bound to the existing host model with explicit qualification. |
| [D-027](D-027-model-index-ownership-and-schema-reconciliation.md) | proposed | Ownership-safe index, key and constraint planning with native integrity obligations. |
| [D-028](D-028-runtime-and-generated-graph-model-metadata.md) | proposed | Closed primitive manifests and separate runtime/generated model bindings. |
| [D-029](D-029-native-driver-security-floor-and-locked-restore.md) | proposed | Scoped native driver security floor and reproducible audited dependency resolution. |
| [D-030](D-030-native-structural-reads-and-host-view-ownership.md) | proposed | Ordinary EF source translation and operation-owned leases on the borrowed host read view. |
| [D-031](D-031-typed-worksets-and-session-lifetimes.md) | proposed | Typed DB frontier/visited worksets with temporary default and explicitly installed storage. |
| [D-032](D-032-native-reachability-path-qualification.md) | proposed | Complete-operation qualification for native recursive, workset and direct structural routes. |
| [D-033](D-033-testcontainers-and-local-mariadb-default.md) | accepted | Assembly-owned test containers, per-test databases and a local MariaDB 12.3 LTS default. |
| [D-034](D-034-stable-traversal-predicate-dependencies.md) | accepted | Caller-stable traversal predicate dependencies during a call and fresh values between completed executions. |
| [D-035](D-035-native-writer-read-basis-qualification.md) | proposed | Native writer read-basis and transaction-lifetime protection qualification before productive mutation. |
| [D-036](D-036-exact-journey-search-and-source-proofs.md) | proposed | One exact lifted journey engine, qualified reductions, temporal source proofs and shared resource ownership. |
| [D-037](D-037-common-failures-and-boundary-metadata.md) | proposed | One Code hierarchy, exact effective budget limits and original-exception metadata published by completed productive boundaries. |
| [D-038](D-038-shared-native-session-lifetime.md) | proposed | One native lease over captured rentals, strict read adapters and serialized close/disposal, shared by actual reader/writer/proof consumers. |
| [D-039](D-039-qualified-graph-reference-comparison.md) | proposed | Complete definition/store domains and one qualified converted-key equality/hash authority with explicit generated-model evidence limits. |
| [D-040](D-040-positive-native-compact-identities.md) | proposed | Legal native compact allocation, positive usable-ID producers/decoders and ordinary reference constraints; arbitrary allocator writes remain a separate corruption boundary. |
| [D-041](D-041-finite-host-read-proof-coverage.md) | proposed | Explicit finite source/dependency domains over existing proof owners, shared mapping and generated-model contracts; native C/B qualification remains required. |
| [D-042](D-042-explicit-host-save-coordination.md) | proposed | Optional explicit Host-save coordination over shared admission, capture and native baseline/progress ownership; actual producer qualification remains required. |
| [D-043](D-043-retained-native-creation-facts.md) | proposed | Proof-independent retained insertion facts, closed generated transport and explicit native default/identity qualification. |
| [D-044](D-044-native-protection-before-savepoint.md) | proposed | Actual required native protection precedes the one rollback marker; all mutation effects consume the same qualified boundary. |
| [D-045](D-045-authoritative-native-read-inputs-and-results.md) | proposed | Shared native input sealing and original result provenance preserve one conversion, cleanup ownership and bounded physical pages. |
| [D-046](D-046-host-physical-mapping-stability.md) | accepted | Host mapping stability and native catalog limits. |
| [D-047](D-047-current-source-and-host-read-views.md) | proposed | Actual current-source authority, ordinary Host read views and original streamed failure ownership. |
| [D-048](D-048-current-native-upper-bounds-for-physical-pages.md) | proposed | Fresh native upper bounds for physical pages; scoped locking, raw operands and additional lookup cost. |
| [D-049](D-049-integrated-adjacency-reads-and-host-writes.md) | proposed | Productive adjacency readers and atomic local/Host-save upkeep, explicit activation and matched total-cost comparison. |
| [D-050](D-050-public-relational-set-results.md) | proposed | Public native result relations, relational composition, typed projections and owned page positions. |
| [D-051](D-051-public-atomic-mutations-and-effects.md) | proposed | Shared atomic mutation units, explicit scoped effects, typed sources, versions and Host lifecycle. |
| [D-052](D-052-public-native-cost-execution.md) | proposed | Typed public costs, native bounded facts and shared exact Core solvers. |
| [D-053](D-053-public-native-temporal-validity.md) | proposed | Shared explicit temporal views, bounded availability facts and atomic owner validation. |
| [D-054](D-054-public-native-journeys.md) | proposed | Public journey objectives over native mapped facts and existing complete-state search. |
| [D-055](D-055-qualified-journey-continuation-pruning.md) | proposed | Exact necessary-continuation evidence skips proved impossible no-wait arrival ranges. |
| [D-056](D-056-qualified-journey-target-arrival-bound.md) | proposed | Qualified target-arrival evidence floors every ordered work priority while preserving exact hop ties. |
| [D-057](D-057-shared-relational-provider-execution.md) | proposed | Shared relational execution retains native session, equality, generation, protection and rollback evidence. |
| [D-058](D-058-native-logical-operation-telemetry.md) | proposed | Shared native logical-operation telemetry with bounded dimensions and Host-owned collection. |
| [D-059](D-059-online-rebuild-capture-set.md) | proposed | Durable target capture, committed Host phases and explicit online recovery. |
| [D-060](D-060-complete-native-and-compact-identity-comparisons.md) | proposed | Complete protected native/compact identity and canonical-original comparisons. |
| [D-061](D-061-exact-weighted-comparison-paths.md) | proposed | Qualified exact weighted search, relevance, arithmetic and frontier candidates. |
| [D-062](D-062-qualified-existential-and-result-basis-candidates.md) | proposed | Native existential and shared result-basis qualification and reference fallbacks. |
| [D-063](D-063-qualified-bulk-and-delta-representations.md) | proposed | Complete bounded bulk capture, generated readback and old-view reconstruction. |
| [D-064](D-064-dynamic-reachability-study-outcome.md) | proposed | Dynamic reachability study outcome and explicit native freshness/footprint limits. |
| [D-065](D-065-request-local-structural-comparison-routes.md) | proposed | Request-local structural, prefetch and journey comparison routes. |
| [D-066](D-066-explicit-test-lanes-and-timeout-ownership.md) | proposed | Explicit qualification lanes, shared-engine parallel cases and explicit timeout ownership. |
| [D-067](D-067-targeted-public-api-analysis-exceptions.md) | accepted | Explicit cancellation and exactly two cost-selector naming exceptions. |
| [D-068](D-068-journey-interval-dominance.md) | proposed | Retire complete rounded-affine departure families only under the shared R2 simulation proof. |
| [D-069](D-069-responsibility-decomposition-and-migration-qualification.md) | proposed | Decompose actual rule and execution responsibilities and qualify complete migration chains with optional SafeMigrations. |
| [D-070](D-070-optional-node-index-ownership.md) | proposed | Explicit optional node indexes, generation ownership, native comparison, and shared protected publication. |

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
