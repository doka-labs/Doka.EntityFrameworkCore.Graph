---
id: D-080
status: proposed
date: 2026-12-13
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Optional transactional change capture for local structural mutations"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-080 -- Transactional change capture for structural deltas

## Context and Problem Statement

An open Host callback can change edges outside the EF change tracker. Even a
typed operation can have indirect database effects. Two complete captures
protect the result but read unrelated components on every local change.

## Decision Drivers

- Preserve native equality, positive self-reachability, rollback and direct receipts.
- Keep additional persistent objects optional and provider-specific.
- Bound work by actual changes and affected paths where the database can prove coverage.

## Considered Options

- Capture both complete relations
- Infer effects from the requested writes
- Verify a transactional change journal

## Decision Outcome

Chosen option: "Verify a transactional change journal" for eligible MariaDB
operations. Retain complete comparison for other mappings and operations.
Typed mutations and open callbacks share the same admission and effect rules.

### Consequences

- A qualified writer locks the instance exclusively. Triggers on node and edge
  writes require a shared instance lock even for nonparticipating clients.
  Independent instances can progress. Same-instance writes can block or deadlock.
- Installation adds trigger work to all writers. Captured changes require
  transactional storage. There is no background consumer.
- First images restore original membership for touched pairs. The final graph
  supplies unchanged edges. Seed both searches from sources whose membership
  changed and their final predecessors. A changed path has a first changed
  edge. Its prefix exists on both sides, so this covers losses as well as gains.
- Visited pairs distinguish both sides and exclude zero-hop seeds. A cycle
  returning to its origin remains a positive witness. Compare the completed
  sets before emitting effects. Dense affected components can still be quadratic.
- After admission a lost registration or invalid transaction fails the group.
  Never replay the callback or switch to an incomplete comparison.

- Batch both walks in one MariaDB compound statement. Read the transition
  count and warning count together before another iteration. The number of
  server iterations still depends on the affected component.
- Keep the post-lock locator check and post-insert address comparison. Only
  an exact match to the held directed principal pair allows a typed receipt
  to borrow the original principal spelling.

### Confirmation

Exercise installation drift, alternate writes, old read views, concurrent
deletion, canonical spelling, rollback, payload updates and cyclic net effects.
Compare observed pairs with the reference and measure unrelated populations
separately from work inside the affected component.

## Pros and Cons of the Options

### Capture both complete relations

- Good, because it requires no additional Host objects.
- Bad, because unrelated components contribute to both reads and locks.

### Infer effects from the requested writes

- Good, because requested coordinates are readily available.
- Bad, because indirect or untracked writes can invalidate the result.

### Verify a transactional change journal

- Good, because first-touch images and the barrier cover actual writes.
- Bad, because installation, metadata visibility and ongoing DML costs are required.

## More Information

### Re-evaluation Triggers

Requalify before supporting additional schema shapes, referential actions,
providers, budgets or changes to the lock protocol.

### Decision History

- 2026-12-13: Decision recorded with status proposed.

### Implementation References

- [Operation and deployment](../performance/scalability.md#optional-mariadb-journal)
- [Admission](../../src/Doka.EntityFrameworkCore.Graph.MySql/Journal/MySqlGraphJournalLease.Admission.cs)
- [Traversal](../../src/Doka.EntityFrameworkCore.Graph.MySql/Journal/MySqlGraphJournalWalk.cs)
- [Reference comparison](D-078-operation-local-delta-frontiers.md)

### Sources

- Repository implementation and integration tests.
