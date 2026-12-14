---
id: D-081
status: implemented
date: 2026-12-13
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Verify new nodes and their edges in one MySQL-family Host save"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-081 -- Mixed Host insert verification

## Context and Problem Statement

A group creation can add a principal and thousands of edges in one save.
Requiring every entry to be an edge sent the entire save through individual
locator and payload checks. The cost grew with the number of edges even
when the database could verify all of them in bounded pages.

## Decision Drivers

- Preserve the original Host callback, transaction, operation numbers and
  exact stored effects, including changes made by database triggers.
- Avoid allocating a second copy of the input or building unbounded SQL.
- Keep provider-specific collation and principal checks authoritative.

## Considered Options

- Check every row individually
- Split the Host save into multiple writes
- Verify eligible edges in pages alongside individual node proofs

## Decision Outcome

Chosen option: "Verify eligible edges in pages alongside individual node proofs",
because it preserves Host behavior and reuses the established edge checks.

### Consequences

- Good, because a contiguous edge block requires just its offset and count.
  Interleaved nodes use an ordinal array only when necessary.
- Good, because each node retains lifecycle validation even when no edge
  references it. A failure anywhere rolls back the group.
- Bad, because mixed admission must prove every entry belongs to the same
  physical scope. Unknown coordinates or unsupported changes still need
  individual verification.

### Confirmation

Run GraphDirectHostBatchTests on MySQL and MariaDB. Verify one save,
complete canonical receipts across page boundaries, the original operation
index, rollback on a rewritten node or last edge, and no open reader.
Repeat with direct and retained adjacency layouts. Use command shape and
counts for regression checks without imposing wall-clock thresholds.

## Pros and Cons of the Options

### Check every row individually

- Good, because it supports heterogeneous shapes.
- Bad, because a single added principal forces repeated edge lookups.

### Split the Host save into multiple writes

- Good, because a later edge-only save qualifies for existing batching.
- Bad, because extra saves change interceptor calls and intermediate
  database effects. Graph cannot silently change the Host contract.

### Verify eligible edges in pages alongside individual node proofs

- Good, because each proof remains with its existing owner.
- Bad, because interleaved rows require additional indexing.

## More Information

Batch verification works independently of the optional change journal.
The journal limits comparison of unrelated graph components. Verification
still checks the actual rows written by the Host.

### Re-evaluation Triggers

Revisit admission before adding generated identities, additional sources,
different payload shapes or multiple graph domains to the same batch.

### Decision History

- 2026-12-13: Decision recorded with status proposed.
- 2026-12-13: Status changed from proposed to accepted.
- 2026-12-13: Status changed from accepted to implemented.

### Implementation References

- [Admission](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.HostBatch.cs)
- [Verification](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.HostBatch.Read.cs)
- [Mixed tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphDirectHostBatchTests.Mixed.cs)
- [Host save and journal qualification](../performance/scalability.md#operation-shapes-and-limits)

### Sources

- No external sources; repository evidence only.
