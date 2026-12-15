---
id: D-080
status: implemented
date: 2026-12-14
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Optional transactional change capture for local structural mutations"
supersedes: []
superseded-by: []
amends: []
amended-by: ["D-082"]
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

Chosen option: "Verify a transactional change journal", because only verified
capture can include indirect writes while limiting the search to changed sources.
Use trigger capture for eligible MariaDB and MySQL operations. Retain complete comparison for other mappings and operations.
Typed mutations and open callbacks share the same admission and effect rules.
A single explicit declaration on the graph selects both migration ownership
and runtime qualification. Persist the nine physical identifiers as a primitive
snapshot annotation and the stable graph identity as a separate owner. Resolve
the identifiers from the final EF model. Reuse only immutable mapping metadata
across context rentals. The former explicit operations remain available for
existing installations. Conflicting definitions cannot override the model.

The portable preference selects native capture only on a qualified mapping.
The same mutation facade supplies the required host isolation and exposes
migration ownership independently of operation eligibility. The original
MariaDB requirement still fails on other engines. A preference cannot
override it or mask a conflicting physical owner.

The MySQL adapter decorates the existing migrations differ. This keeps the
provider in charge of host DDL. Journal removal precedes changes to the
originals. Installation follows them. An unchanged mapping and schema need
no journal operations. A separate per-lease opt-in would duplicate the
mapping decision and risk missing a pooled rental. Automatic installation
on first write would require schema privileges in the runtime and could
implicitly commit host work. Both alternatives are rejected.

Version the physical annotation independently of the graph name. The first
revision stores the nine identifiers alone. Revision two prefixes them with
`v2:`. This gives EF an observable difference even for an unchanged host
schema and lets Down reproduce the original SQL. Validate each trigger
against its exact legacy and current fingerprints. Unknown revisions fail
model validation.

In the revised node and edge triggers the shared anchor lock and the
connection registration lookup use one current read. Evaluate both images
in the inventory's native comparison domain. Lock both anchors for a move
between distinct scopes. Capture at most one event per changed row through
`INSERT ... VALUES`. The previous `INSERT ... SELECT` could acquire a table
auto-increment lock ahead of a wait on the owner index. Index gaps and
same-instance serialization remain possible.

The MySQL snapshot uses `mysql-v2:` for its own installation and rollback.
Each transition stages candidates in a second relation before publishing
new pairs. This avoids reopening the same MySQL temporary table. Both engines
use a connection-private event table during enrolled operations to avoid
the shared event index gap. Only Graph may create or remove that temporary
role. Cleanup verifies its ownership and checks the persistent event table
before releasing the registration. The registration and instance lock still
serialize writers to the same graph.

### Guarded migration integration

The [optional companion](../guides/migrations.md#guarded-journal-integration) binds typed journal
operations to the published SafeMigrations extension contract.
[D-082](D-082-bundled-safemigrations-journal-companion.md) decides how it ships.
Resolve one known handler type once per loaded provider assembly. Cache
only the stateless handler or its absence. Select operations from the
current context options and services, even with a shared service provider.
Require matching engine revisions, owner evidence, complete
trigger definitions, prerequisites and postconditions. Use the published 10.8.0 contract.
Keep the rejection of unguarded SQL when the companion is absent.

### Image-based capture

For a compatible portable mapping, derive a net journal from both protected
images using two directional SQL set differences. Compare directed endpoint
tuples before projecting affected origins. A parallel removal changes no
membership until the final witness disappears. Use the actual source for
each side of each walk to preserve principal spelling. If either endpoint
probe fails, retain the normal ordered integrity path.

An image journal exchanges full grouping for native set difference. It
preserves the full read cost of the rollback image, avoids trigger privileges
and needs no registration or migration objects. This covers final changes
outside EF, even when a server would omit a trigger event. The compiled
profile persists the preference only when selected. Existing profiles
retain their original grammar.

### Consequences

- A qualified writer locks the instance exclusively. Triggers on node and edge
  writes require a shared instance lock even for nonparticipating clients.
  Same-instance writes can block or deadlock. Disjoint instances may still
  share an InnoDB key gap. Current reads must see commits that predate
  admission even when the host already holds an older read view.
- Bad, because installation adds trigger work to all writers. Captured changes require
  transactional storage. There is no background consumer.
- Good, because first images restore original membership for touched pairs. The final graph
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

Verify initial scaffolding, upgrade, reversal, changed physical names and
an empty second migration. Observe registration inside the callback, then
verify that completion removes it. Check rejection of a MariaDB-only mapping on MySQL and
rejection of raw SQL before schema changes. With the companion, verify typed
installation, replay, drift refusal and retirement. Repeat the grouped save
with an unrelated adjacent key range, including the first insert after
the last key.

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
- 2026-12-13: Status changed from proposed to accepted.
- 2026-12-13: Status changed from accepted to implemented.
- 2026-12-14: Amended by D-082, which delivers the guarded migration integration as a bundled companion.

### Implementation References

- [Image comparison](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetProducer.Origins.cs)
- [Image preference round trip](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Design/GraphImageJournalManifestTests.cs)

- [Model opt-in](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelBuilder.cs)
- [Provider migration differ](../../src/Doka.EntityFrameworkCore.Graph.MySql/Journal/MySqlGraphJournalMigrationsDiffer.cs)
- [Deployment and reversal](../guides/migrations.md#automatic-change-journal)
- [Operation and deployment](../performance/scalability.md#optional-change-journal)
- [Admission](../../src/Doka.EntityFrameworkCore.Graph.MySql/Journal/MySqlGraphJournalLease.Admission.cs)
- [Traversal](../../src/Doka.EntityFrameworkCore.Graph.MySql/Journal/MySqlGraphJournalWalk.cs)
- [Reference comparison](D-078-operation-local-delta-frontiers.md)
- [Provider restrictions and primary references](../performance/scalability.md#journal-provider-support)

### Sources

- No external sources; repository evidence only.
