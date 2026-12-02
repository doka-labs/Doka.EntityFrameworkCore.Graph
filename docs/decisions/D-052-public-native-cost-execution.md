---
id: D-052
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Public exact-cost queries and typed setters through shared native execution owners"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-052 -- Reuse exact Core traversal for public native cost execution

## Context and Problem Statement

The mapping already declares named long and decimal costs with explicit signed or
nonnegative contracts, read expressions, constants and optional write destinations.
Core already owns exact weighted search, signed target relevance, cost-then-hop
ordering and stable path results. Public EF operations need to consume these
contracts through the real native identity, admission, read-view and mutation owners.

A second solver or numeric policy in the provider would create another authority
for overflow, decimal comparison and relevant negative cycles. An incident-edge
adapter alone also cannot justify nonnegative optimization: an invalid cost outside
the visited prefix can invalidate an early winner. Cost writes must preserve the
same protected original, version, no-op, rollback and effect rules as data updates.

## Decision Drivers

- Preserve exact long and decimal values, including widened intermediate arithmetic.
- Distinguish missing values, sign violations, no route and no finite signed minimum.
- Share required-reference inspection, native comparison, admission and immutable view selection.
- Complete the nonnegative cost contract before an optimizer can finish early.
- Keep feature projections bounded and activate cost reads only for selected cost operations.
- Use one effective execution budget and retain the existing reader and cleanup owners.
- Reuse the actual mutation unit for explicit typed setters and final owner validation.

## Considered Options

- Reuse exact Core traversal through bounded native adapters
- Implement weighted search and numeric semantics independently in the provider
- Materialize the complete graph into a client weighted snapshot per query

## Decision Outcome

Chosen option: "Reuse exact Core traversal through bounded native adapters", because
Core remains the single authority for weighted semantics while native adapters
retain the real relation, view, identity, projection and mutation responsibilities.

`WithCosts` selects a named `GraphCosts<TCost>` or `GraphSignedCosts<TCost>` role.
`PathsBetween` binds two required node keys. `MinimumAsync`,
`ExploreMinimumAsync` and `InspectSupport` consume the same selected request.
The supported numeric profiles are long and decimal; selecting a signed handle
changes the contract rather than silently switching algorithms after invalid data.

The native executor dispatches through `GraphCostTraversal.ForLong` or
`ForDecimal`. Core minimizes exact total cost, then the number of original edges.
It uses widened arithmetic for intermediate values and projects the proved winning
cost to the public numeric type. An unrepresentable winner raises
`GraphCostRangeException`; an overflowing losing or intermediate candidate does
not justify choosing a worse representable route.

Nonnegative results distinguish Found and NoRoute. Signed results additionally
report NoFiniteMinimum for a source-reachable, target-relevant negative cycle.
A negative cycle outside that relevance relation does not invalidate a finite
winner. Both result forms expose `TryGetPath` only for a finite winning path.

The cost request composes the selected role with the shared read description for
direction, effective options, admission expressions and the existing Structural or
explicit AsOf view. The cost adapter introduces no independent time flag or hidden
current instant. It borrows the real structural source/session and consumes
selected-role projections for actual bounded original-edge batches. It preserves original identity, orientation
and native endpoint admission rather than reading each edge cost separately.

A handle must match a declared role name, value type and sign contract on at least
one original source. An unknown handle is unsupported before data IO. A different
participating source without that selected role still contributes its structural
edges, with an explicitly missing cost. A database NULL likewise remains missing.
Only a fallback or constant explicitly declared in the mapping supplies a value.
No missing edge is dropped and no SQL double conversion supplies numeric semantics.

Before the nonnegative optimizer can return early, the native adapter scans all
participating original sources in bounded pages under the same read session and
execution scope. It evaluates actual endpoint and edge admission for the selected
view before validating the effective cost. Missing or negative admitted values
outside the search prefix therefore reject the request. Signed search instead
uses Core's target relevance and validates its encountered relevant costs.

Qualification, native candidate examination, search state and witness construction
consume one effective execution budget. Exact terminals require a completed proof.
Explicit exploration can return an already owned admissible candidate and a
separate proved result; an eligible incomplete stop leaves `ProvenResult` null.
Cancellation, native failures and cleanup failures do not become NoRoute or a
proved optimum. Ordinary structural operations do not activate the cost reader.

`Edge(...).WithCosts(handle).SetAsync(value, cancellationToken)` preserves the addressed edge and any
version preconditions. It requires an explicit matching mapped `WriteTo`
destination on the actual protected original and validates the supplied exact
value against the selected sign contract. The setter supplies scalar claims to
the existing native data mutation unit rather than creating a second writer.

That unit owns source protection, current version/incarnation checks, native no-op
comparison, authoritative update/readback, private-version maintenance, affected
owner validation, adjacency maintenance, proof verification and grouped direct
effects. A changed cost on a surviving original uses DataChanged. A source-filter
change that removes its participation retains the existing Removed effect.
Changed and Unchanged receipts do not imply Host commit. Graph does not
implicitly save Host entities, synchronize tracked values or commit the transaction.
The actual shared boundary determines rollback and cleanup after failure.

### Consequences

- Good, because all public cost routes consume the existing exact search and numeric authorities.
- Good, because native cost pages preserve missing values and actual same-view admission.
- Good, because typed setters share existing version, no-op, compensation and effect behavior.
- Bad, because complete nonnegative qualification can inspect every participating original before search succeeds.
- Bad, because qualification and weighted search share budget consumption, including repeated edge examinations.
- Bad, because native translation, dependency protection and temporal composition
  still require profile-specific evidence.

### Confirmation

Run the native cost cases with the explicitly selected database profile:

```sh
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet test \
  --project tests/Doka.EntityFrameworkCore.Graph.MySql.Tests \
  -c Release -- --filter-class "*GraphCostExecutionTests"
```

Run the external public cost consumer independently:

```sh
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet test \
  --project tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests \
  -c Release -- --filter-class "*RoutingCostConsumerTests"
```

The bounded executed evidence on 2026-11-02 contains nine passing native cost
cases and six passing external public cost cases on MariaDB 12.3.3. These cases
check exact long/decimal winners, cost-then-hop ties, widened intermediate sums,
winning range failures, relevant cycles, hidden missing/negative values, explicit
fallbacks, heterogeneous sources, qualification, budgets, cancellation, setters,
versions, no-ops and rollback. The native cases additionally check cancellation
after actual cost projection, original incarnation reuse and direct group effects.

These slices do not establish complete temporal/journey integration or
acceptance of other provider profiles. Broader source, view, mutation, adjacency
and full regression results are the TRX results of the CI and release runs.
Implementation and passing slices do not establish broader runtime qualification
or replace personal source review.

## Pros and Cons of the Options

### Reuse exact Core traversal through bounded native adapters

- Good, because numeric rules, relevance, tie ordering and result ownership have one semantic authority.
- Good, because each native adapter reuses the real read and mutation boundaries.
- Bad, because bounded projection, admission and qualification still require coordinated native integration.

### Implement weighted search and numeric semantics independently in the provider

- Good, because a provider could execute a weighted plan close to its persisted relation.
- Bad, because it must independently preserve widened arithmetic, signed cycles, tie ordering and budget semantics.
- Bad, because changing shared behavior would require reconciling two semantic implementations.

### Materialize the complete graph into a client weighted snapshot per query

- Good, because a complete snapshot makes all original cost values directly available to a client search.
- Bad, because it retains and transfers the complete relation even when search visits only a small portion.
- Bad, because snapshot capture must still preserve native identity, admission, the actual view and budget accounting.

## More Information

This decision composes existing cost mapping and Core search with the public
read and mutation boundaries. It does not change the meaning of Structural,
AsOf, declared role expressions, native identity or Host transaction ownership.
D-051 describes the broader public mutation composition; this record adds its
cost-specific binding without claiming that every other feature has passed.

A writable role is optional per original source. Metadata qualification can
identify a potentially writable role, but only the protected actual original can
establish whether this particular addressed setter has that destination. A setter
cannot use a destination belonging to a different physical source or alter the
edge's structural identity.

### Re-evaluation Triggers

- A new provider supplies a weighted execution plan with equivalent exact arithmetic and result semantics.
- A qualified same-view integrity proof can replace the complete nonnegative scan without trusting visited edges alone.
- A new numeric profile is requested with an explicit representability, ordering and range contract.
- An actual mapping or Host write pattern cannot retain the affected owner's feature protection and rollback boundary.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Nine native and six external public cost cases passed on MariaDB 12.3.3.
- 2026-11-03: Updated implementation references to the existing shared relational owners;
  technical behavior, recording date and proposed status remain unchanged.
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
- 2026-11-29: Confirmed by the Release runs of this date with SDK 10.0.404 and
  runtime 10.0.15 on the committed code: all ten test projects in default
  selection with no failures; the explicit Load, Comparison, Study and
  ContainerStartup lanes (117 native and 350 portable cases) with no failures;
  the native suite in six engine processes on MariaDB 10.11, 11.4, 11.8 and 12.3
  and MySQL 8.4 and 9.7 with no failures; all six portable targets with no
  failures; a JetBrains inspection run with no findings; and a package audit
  with no known vulnerable packages. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Wrote the reproduction commands for the Microsoft Testing Platform;
  the decision is unchanged.
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Cost selectors and mappings](../../src/Doka.EntityFrameworkCore.Graph/Costs/GraphCosts.cs).
- [Public cost scope selection](../../src/Doka.EntityFrameworkCore.Graph/Costs/GraphScope.Costs.cs).
- [Public cost requests and qualification](../../src/Doka.EntityFrameworkCore.Graph/Costs/GraphCostRequest.cs).
- [Public nonnegative terminals](../../src/Doka.EntityFrameworkCore.Graph/Costs/GraphCostQuery.cs).
- [Public signed terminals](../../src/Doka.EntityFrameworkCore.Graph/Costs/GraphSignedCostQuery.cs).
- [Exact traversal dispatch and coordination](../../src/Doka.Graph/Paths/GraphCostTraversal.cs).
- [Exact numeric authorities](../../src/Doka.Graph/Costs/IGraphCostArithmetic.cs).
- [Native selected-cost source](../../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/Features/GraphRelationalCostReadSource.cs).
- [Shared bounded native feature projection][cost-ref-1].
- [Typed public setter](../../src/Doka.EntityFrameworkCore.Graph/Costs/GraphEdgeMutation.Costs.cs).
- [Native scalar assignment adapter][cost-setter-adapter].
- [Shared native data mutation unit][cost-ref-2].
- [Native cost acceptance](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphCostExecutionTests.cs).
- [External public cost acceptance][cost-ref-3].
- [Public routing integration](../../samples/Doka.Graph.Routing.Consumer/RoutingService.cs).

[cost-ref-1]: ../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphFeatureReadSource.cs
[cost-ref-2]: ../../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphEdgeWriter.Data.cs
[cost-ref-3]: ../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingCostConsumerTests.cs

[cost-setter-adapter]: ../../src/Doka.EntityFrameworkCore.Graph.MySql/Costs/MySqlGraphEdgeWriter.Costs.cs

### Sources

- No external sources; repository evidence only.
