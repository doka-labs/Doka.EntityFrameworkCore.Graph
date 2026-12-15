---
id: D-079
status: implemented
date: 2026-12-13
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Choose bounded relational execution under the existing public operation contracts"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-079 -- Qualified relational execution

## Context and Problem Statement

Repeated reads of the same protected sources make the number of statements
depend on every input row. An exact query can also rescan all costs, restart
at the first index entry or reread a duration profile on each arrival.
A different plan can change the order of errors or exhaust a Host budget.

## Decision Drivers

- Preserve native equality, diagnostic order, transaction boundaries and receipts.
- Avoid additional persistent structures for ordinary graphs.
- Keep provider-specific IO separate from shared eligibility and result rules.
- Allow deterministic comparison with reference execution.

## Considered Options

- Always use the individual execution path
- Select bounded operations from proven capabilities

## Decision Outcome

Chosen option: "Select bounded operations from proven capabilities", because the
operation can check its mapping, source shape, session and effective limits
before selecting a more specific execution plan.

### Consequences

- Good, because page-level staging, validation and publication can amortize
  IO without changing input order.
- Good, because direct lookups and bounded index windows can avoid rescanning
  previously returned rows.
- Bad, because each eligibility boundary needs negative tests and both
  executions must retain the same public behavior.

### Confirmation

Exercise a second-page failure, duplicate keys, graph isolation, rollback,
missing endpoints and changed payloads. Compare explicit references with
ordinary requests. Verify recursion at an insufficient session limit.
Measure commands, allocation and retained records independently. No elapsed
time threshold decides test success. Native SQL Server qualification is pending.

## Pros and Cons of the Options

### Always use the individual execution path

- Good, because each operation can use its existing validation and error ordering.
- Bad, because identical source proofs and lookups recur even within a protected group.

### Select bounded operations from proven capabilities

- Good, because complete native rows and stable identities can be checked in pages.
- Bad, because some shapes require a catalog check or an extra existence query
  before selecting the execution path.

## More Information

The MySQL family can reuse the first protected envelope for additions only
after checking every planned entry against the same physical mapping,
write mask and exact graph key. Mixed domains retain per-entry preparation.
Even one addition can share verification with direct publication. For a
single deletion without adjacency or proof dependencies, read the original
and its canonical principals under the existing locks. Missing principals
retain individual diagnostics. Verify the physical deletion separately.
Neither path infers the full reachability delta from tracked Host entries.

A page of staged input is independent of permission to batch original writes.
The latter requires a separate independence proof. Native response counts and
stored values remain part of verification. No failed write is retried as a
different plan. Index generations remain immutable. A bounded read window
changes the number of reads without authorizing in-place publication.

For unrestricted static pair searches, disjoint closed radii establish the
lower bound on the next intersection. Signed cost relaxation retains reverse
relevance and negative-cycle detection. A SQL cost proof applies only to
eligible simple columns and the same read view. Suspicious values use ordered
diagnostics. An interval predicate must preserve normalized boundaries and the
invalid-window check. Reuse of a profile requires matching locators, direction,
canonical targets and admission within one session.

A coordinated Host save can borrow the group inspection's physical range
and column evidence only in the same live frame, for the same binding and
immutable scalar coordinates. Custom splitting or conversion, guarded
sources and structural budgets retain independent acquisition. Current row
values, participation and final write verification remain local to the child.
The group owns disposal of its column observations. No lock or metadata
authority is cached across transactions.

The immutable model selection owns the order of its properties. Each entry
keeps independent proposed and original values, write flags and comparer
snapshots. A frozen admission owns its own reference-keyed map. Its keys
also define the permitted write set. The Host can still invalidate admission
by changing values, state, entry identity or sharing before execution.

The MySQL family verifies bounded Host additions with a native values
relation. Each row keeps its ordinal, typed parameters and native collation.
The writer checks selected payload against the original mapped parameters.
Only internal, unconverted sequence numbers use invariant integer literals.

A protected range chooses its native index once before acquisition and
verifies it independently under the metadata lock. For a MariaDB scope-only
update barrier without limits, observations or additional comparisons, use
`COUNT(*) ... FOR UPDATE` on the same index and predicate. Validate the single
native result and drain to completion. This reduces transport, not lock scope.
Test an update, insertion next to an existing edge and insertion into an
empty range on independent connections, isolating edge locks from FK waits.
Other ranges charge and check cancellation on every lock row.
A synchronous unobserved drain
revalidates ownership at suspension boundaries and completion. Clock,
observation and structural budgets retain per-row verification.
An unfiltered current carrier can apply the page limit in its complete
physical primary-key order when it already expresses the entire membership
predicate. Filtered, literal, converted-key and page-dependent membership
still require the separate entity predicate.

### Re-evaluation Triggers

- A provider changes its native comparison, locking, row-count or warning semantics.
- A supported source acquires a side effect that can make independent writes ordered.
- A complete transactional change feed becomes available for immutable index renewal.

### Decision History

- 2026-12-13: Decision recorded with status proposed.
- 2026-12-13: Status changed from proposed to accepted.
- 2026-12-13: Status changed from accepted to implemented.

### Implementation References

- [Independent edge ownership](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphIndependentEdgePlan.cs)
- [Host verification](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.HostBatch.cs)
- [Workload boundaries](../performance/scalability.md)
- [Weighted search](../performance/weighted-searches.md)
- [Structural search](../performance/structural-search-candidates.md)
- [Host regression cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphDirectHostBatchTests.cs)

### Sources

- No external sources; repository evidence only.
