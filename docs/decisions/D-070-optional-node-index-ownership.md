---
id: D-070
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Optional node-index ownership, native qualification, and generation publication"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-070 -- Optional node-index ownership

## Context and Problem Statement

Graph references can benefit from spatial search and ordered lookup without
making search partitions or balancing operations part of the business graph.
The established product contract selects optional named indexes, both explicit
storage forms, both explicit visibility forms, and read-only spatial inspection.
This record documents the technical integration; implementation authorization
does not formally accept this proposed record.

## Decision Drivers

- Preserve business-node, edge, reference, and Host ownership contracts.
- Keep unconfigured graphs free of index payload and index IO.
- Share rules across storage and provider adapters rather than duplicate policy.
- Preserve exact distance ranking, native sort semantics, and explicit nulls.
- Publish complete generations and keep rollback and cleanup failures observable.
- Include construction, native commands, maintenance, and memory in comparisons.

## Considered Options

- Business tree rows
- Automatic hybrid
- Explicit reference indexes
- In-place published payload

## Decision Outcome

Chosen option: "Explicit reference indexes", because search storage and business
relationships have different identities, lifetimes, and mutation responsibilities.

The Core package owns exact k-d algorithms and the managed ordered structure.
The latter reuses the .NET balanced collection, with node identity breaking
equal-key ties. EF mapping owns declarations, native facets, and migration tables.
The existing source and identity authorities own actual participation, canonical
representatives, physical-claim conflicts, and native comparison qualification.
The generation store owns parameterized typed IO, not transaction or Host saves.
Existing mutation owners retain the only protection and rollback authority.

Storage and visibility are explicit per named definition. There is no background
refresh or automatic hybrid. A synchronous process index has a transactional
revision owner, containing no persisted index payload, to detect rollback and
other coordinated writers. Data stays local to the actual context rental.

Published payload is generation-owned. Database publication uses an expected
active-generation comparison inside the protected Host transaction. Process
publication retains a lazy before-image journal until final validation and
cleanup succeed. Child publications can see their own executed changes while
failed outer boundaries restore previous owners and invalidate failed readers.

Native and portable Host saves consume one affected-index selection and one
publication owner. Direct node/lifecycle mutations use that same owner.
Unrelated fields, edge-only changes, fixed-index inputs, and uninitialized
publications do not trigger synchronous generation construction.

Managed sort profiles must prove their relationship to the mapped native values.
Database ordering uses native mapped columns. No current-culture comparison or
approximate replacement for an unknown collation is inferred. Native identity
resolution remains in source SQL; it does not add a query per node.

### Consequences

- Good, because algorithm, mapping, identity, IO, protection, and Host responsibilities
  retain separate owners, including shared cleanup and telemetry contracts.
- Good, because k-d traversal uses compact topology and conservative bounds with an
  exact fallback. Persistent searches do not reload a complete process index.
- Good, because native ordered singleton operations and bounded projection batches
  preserve native comparison without a SQL call per comparison or reference.
- Good, because same-rental reader pins reject premature generation deletion; other
  work units keep their native view for an active stream/page operation.
- Bad, because complete-generation renewal and synchronous maintenance consume work
  proportional to the affected selected population. This is an explicit cost,
  not a logarithmic EF update claim.
- Good, because publication reclaims unretained obsolete generations in bounded batches
  within its protected transaction. Local reader pins preserve needed generations.
- Bad, because retained old generations consume storage until readers are disposed and
  a later publication or explicit retirement removes them. Include that cost in
  operational usage and measurements.
- Bad, because an unqualified native codec or comparison profile cannot be replaced
  with a superficially convenient CLR comparer.

### Confirmation

- Independent exact-distance and mutation/reference oracles verify both engines.
- Public provider and consumer tests exercise activation, queries, changes,
  generation retention, missing current Host references, and rollback.
- Failure injection occurs after actual construction/publication as well as
  during source reads. Primary and cleanup exception identities remain visible.
- Observation tests require balanced aggregate and per-role ownership ledgers.
- No-index controls verify absence of index metadata/IO in ordinary usage.
- BenchmarkDotNet workloads execute real jobs, including native maintenance;
  CPU and wall-clock results remain diagnostic, with no pass/fail thresholds.
- The test names distinguish native execution from model-only checks.

## Pros and Cons of the Options

### Business tree rows

- Good, because applications needing durable partitions could address those entities.
- Bad, because balancing would alter business topology and introduce a second identity
  contract without such a product requirement.

### Automatic hybrid

- Good, because it could hide an initial storage choice from the caller.
- Bad, because it makes cache visibility, commit, recovery, and memory ownership implicit.

### Explicit reference indexes

- Good, because it preserves selected storage, visibility, typed references, and Host control.
- Good, because normal graph operations acquire no optional payload when unconfigured.
- Bad, because qualification and resource lifetimes must remain explicit at the API.

### In-place published payload

- Good, because it can avoid copying unchanged payload on a small mutation.
- Bad, because without a separate version/retention mechanism, old readers can observe
  new values under an old generation identity. It is not equivalent to the
  selected immutable-generation contract.

## More Information

### Re-evaluation Triggers

- A reproducible exact-reference disagreement invalidates a pruning or order rule.
- A provider changes native encoding, comparison, isolation, or command behavior.
- Complete-generation maintenance dominates the total footprint for a qualified
  workload; compare versioned sharing or specialized incremental representations
  while preserving reader, rollback, identity, and cleanup contracts.
- An explicit product requirement introduces addressable editable partitions.

### Decision History

- 2026-11-11: Decision recorded with status proposed.

- 2026-11-19: Aligned exact option names and consequence/option rationale phrasing with the profile.
  Implementation authorization does not formally accept this proposal.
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

### Implementation References

- [Public contract and usage](../guides/node-indexes.md).
- [Core k-d implementation](../../src/Doka.Graph/SpatialIndexes/GraphKdIndex.cs).
- [Core ordered implementation](../../src/Doka.Graph/OrderedIndexes/GraphOrderedIndex.cs).
- [Generation construction](../../src/Doka.EntityFrameworkCore.Graph/NodeIndexes/Access/GraphNodeIndexGenerationBuilder.cs).
- [Shared mutation publication](../../src/Doka.EntityFrameworkCore.Graph/NodeIndexes/Maintenance/GraphNodeIndexMaintenance.cs).
- [Parameterized generation store](../../src/Doka.EntityFrameworkCore.Graph/NodeIndexes/Storage/GraphNodeIndexGenerationStore.cs).

### Sources

- [.NET 10 SortedSet source](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Collections/src/System/Collections/Generic/SortedSet.cs)
  (primary source; retrieved 2026-11-10).
- [SQLite isolation](https://www.sqlite.org/isolation.html)
  (primary source; retrieved 2026-11-10).
- [PostgreSQL 18 transaction isolation](https://www.postgresql.org/docs/18/transaction-iso.html)
  (primary source; retrieved 2026-11-10).
