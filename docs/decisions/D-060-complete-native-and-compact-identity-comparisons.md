---
id: D-060
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "V01-V04 complete native and compact identity comparison qualification"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-060 -- Compare actual identity representations with the same protected public behavior

## Context and Problem Statement

The existing layout comparison deliberately retains narrow numeric physical
Host locators. Requesting compact references on those mappings correctly avoids
private maps. That result does not measure the cost of a real extra compact map
when every suitable physical Host locator is broad. Likewise, comparing an
unprotected native original insertion with a protected pair-guard writer would
confound identity representation and mutation safety.

V01-V04 require actual direct/native/compact operation consumers, complete native
identity, lifecycle behavior and total maintenance costs. Native table-local
uniqueness also has a physical boundary: it cannot by itself enforce a logical
simple-edge identity across independent original tables.

## Decision Drivers

- Compare the same complete public graph behavior and Host ownership boundaries.
- Preserve native converter, collation, family, scope and original identity.
- Exercise actual additional maps rather than configuration flags alone.
- Keep shared mapping, allocation, orientation and writer rules centrally owned.
- Include schema, original/derived rows, all indexes, IO, writes and rebuild.
- Preserve diagnostic measurements without hardware-dependent performance gates.
- State native execution and memory-attribution limits explicitly.

## Considered Options

- Compare existing narrow-locator mappings and infer broad-key behavior
- Compare protected complete native and compact representations through public consumers
- Replace Graph writer protection with a table-local canonical unique index

## Decision Outcome

Chosen option: "Compare protected complete native and compact representations through public consumers",
because it exposes actual mapping/allocation/maintenance costs while preserving
the accepted identity and transaction contracts.

Broad physical-key fixtures omit numeric node and original locators. They assert
the actual finalized compact table roles and execute the same complete public
workload through all five layouts. A separate canonical original fixture uses
full native generated endpoint tuple columns and an actual unique index, while
retaining the existing Graph protected writer. Its composite variant orders the
whole family/name tuple using native comparison. No hash, prefix identity,
client ordinal ordering or independently maintained graph semantics is added.

This native signature is qualified only for its actual physical original table
and native types. Cross-table logical identities still require a qualified
shared guard. The representation does not promise a narrower Graph lock scope
or become a new automatic production default.

### Consequences

- Good, because complete original witnesses, native aliases, scoped collisions,
  parallel relationships and lifecycle/rollback are verified through real APIs.
- Good, because the additional map/index/write/rebuild costs become observable
  instead of being hidden behind a compact-requested flag.
- Good, because native generated signatures retain their own explicit Host
  schema ownership and do not duplicate Graph orientation rules in a new solver.
- Bad, because a meaningful full comparison includes schema setup, several
  actual writers, retained generations and failure schedules rather than only
  one indexed lookup.
- Bad, because process-wide memory and native allocation metadata do not
  independently attribute every byte to Graph or establish universal rankings.
- Bad, because table-local signatures cannot cover every multi-source graph;
  their qualification boundary must remain visible.

### Confirmation

Build the actual .NET 10 solution, discover the selected native comparison cases
and execute the two comparison classes linked below. Run one MySQL/MariaDB
target per process and retain actual native version, case count and failures.

Expected positive evidence includes identical full original-key paths across
layouts, real compact map presence for broad keys, coordinated Graph/Host
changes, retained rebuild, correct alias/scope separation and complete table and
index inventories. The canonical and pair-guard representations must agree on
reversed and self identity, including equal native names in different families.

Negative evidence includes a reversed actual EF original rejected by the native
unique constraint, and real reversed public writers blocked behind the actual
first transaction. After first commit the contender reports already present;
after first rollback it creates the sole original. Pending writers are always
joined and cleaned up. No latency or allocation threshold decides success.

Source presence and this confirmation procedure are not execution evidence.
Current executed outcomes and remaining limits belong in the qualification
ledger and comparison report; no universal suitability is inferred from a
bounded successful run.

## Pros and Cons of the Options

### Compare existing narrow-locator mappings and infer broad-key behavior

- Good, because the existing matched workload already exercises productive
  public direct and adjacency consumers with useful native IO observations.
- Bad, because eligible numeric anchors avoid the private maps whose complete
  allocation, lookup, lifecycle and rebuild costs V03/V04 require comparing.
- Bad, because a compact-requested mapping can be physically identical to its
  native reference on those inputs.

### Compare protected complete native and compact representations through public consumers

- Good, because each representation is consumed by the actual public query and
  mutation routes with the same declared Host transaction semantics.
- Good, because full native values, all identity components, original witnesses
  and real derived storage remain visible in correctness and cost observations.
- Bad, because comparison fixtures require concrete native schema differences
  and cannot replace native qualification with one provider-neutral timing loop.
- Bad, because attribution and workload limits still require explicit reporting.

### Replace Graph writer protection with a table-local canonical unique index

- Good, because an actual native complete unique index independently prevents
  duplicate undirected pairs in its one physical original table.
- Bad, because it does not enforce one logical identity across separate physical
  original sources or satisfy all Host, node and retained-generation obligations.
- Bad, because dropping the existing protection would change the compared safety
  contract and turn a representation comparison into a concurrency redesign.

## More Information

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- A new Host mapping supplies a genuinely suitable narrow locator for a broad key.
- Native key limits, converter or collation changes affect a complete identity.
- A graph needs canonical native uniqueness across independent physical tables.
- Representative larger workloads or isolated memory evidence change the observed
  read/write/storage/maintenance tradeoff.
- A proposed production default depends on these bounded comparison outcomes.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Complete-identity comparison binding and native signature boundary documented.
- 2026-11-03: Native and portable executed comparison boundaries recorded, including full retained-map/index costs, configured Host-save qualification costs and the initial EF-only observation limit.
- 2026-11-03: Existing native connection probe confirms all six portable targets; shared prepared-before reuse removes a duplicate qualification scan while retaining invalid-before and failure controls. Native ADO/protocol observations and substantial residual Host/rebuild costs remain explicit.
- 2026-11-03: Normalized Sources to the repository MADR profile, preserving
  the author-recorded retrieval dates, source commentary and proposed status.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.
- 2026-11-29: Updated the link to the benchmark guide, which moved to
  `benchmarks/README.md`; the decision is unchanged.

### Implementation References

- [Full identity workloads and native constraints](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.Canonical.cs).
- [Composite native tuple identity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.CanonicalComposite.cs).
- [Actual concurrent reverse writers](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.CanonicalConcurrency.cs).
- [Broad physical keys, complete maps and lifecycle](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.Wide.cs).
- [Portable native operation comparisons](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderContract/ProviderAdjacencyComparisonTests.cs).
- [Measurement ownership and reproduction](../performance/identity-layouts.md).
- [Existing matched adjacency comparison](../performance/adjacency-layouts.md).

Evidence basis: Repository contracts, implementations and native tests only.

### Sources

- No external sources; repository evidence only.
