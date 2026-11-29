---
id: D-044
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "One qualified native protection and rollback boundary before all graph mutation effects"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-044 -- Establish native protection before the rollback marker

## Context and Problem Statement

A SQL transaction can exist before InnoDB participates in it. MariaDB's savepoint coordinator sends
a full engine rollback to engines first registered after the marker. Native tests demonstrate that
an unchanged SQL transaction object, active transaction status and successful marker rollback can
therefore coexist with lost range locks. Graph must preserve actual protection rather than infer
it from transaction activity.

## Decision Drivers

- Preserve earlier Host work and the complete protected prefix on qualified local compensation.
- Keep one rollback and effect-admission owner for local writes, Host saves and maintenance.
- Use already-required protection reads, with no synthetic writes or unrelated hot-row locks.
- Distinguish completed protection, attempted marker creation and possible dispatched effects.
- Preserve original failures, ordered cleanup and conservative outcomes when evidence is missing.

## Considered Options

- Create a marker on frame entry and infer retained locks from later transaction activity
- Establish one marker after genuine required native protection and before every rollbackable effect
- Create an early marker and replace it after native protection

## Decision Outcome

Chosen option: "Establish one marker after genuine required native protection and before every
rollbackable effect", because this orders actual engine participation before the marker without
changing the Host transaction or adding unrelated work.

Frame entry acquires and validates its existing native lease but creates no early marker. A successful
actual locking read of a qualified InnoDB table supplies a producer-owned completion receipt only
after required consumption and reader cleanup. Empty protected ranges remain valid real reads.
Catalog metadata, a caller boolean, suppressed results, failed readers and cached diagnostics cannot
produce this receipt. It is bound to the original scope, connection, transaction and native session.

The shared Scope consumes that receipt to establish its one rollback marker through the existing
marker-observation path. A central effect barrier then governs original rows, private headers/maps,
derived generations, proof changes and lent EF children. In particular, initial missing-header
creation must follow its genuine header-range read and the established marker. Successful later
protection reads reuse the boundary rather than create per-source markers.

The same boundary provenance governs retained-lock and restored-prefix outcomes. Fresh final Host
activity and identity checks remain necessary. They cannot replace proof of marker ordering.
Before any marker attempt and without effects or provisional progress, clean actual no-op cleanup
may preserve the Host. Attempted, suppressed or ambiguously completed marker creation confers no
local rollback readiness. Graph neither falls back to an older marker nor reacquires protection
after an unprotected gap.

The accepted qualified fallback without savepoints remains available: failures require the Host to
abort its complete unit of work. Graph does not perform an implicit Host rollback. That fallback
cannot claim local restoration or retained-prefix usability from a missing marker.

### Consequences

- Good, because all producers share one actual protection and effect boundary.
- Good, because required native reads establish participation without dummy DML or contention probes.
- Bad, because every first-effect route must consume the same qualified boundary.
- Bad, because ambiguous callbacks or lost native provenance require conservative failure outcomes.

### Confirmation

Run identical untouched-Host and genuinely pre-enlisted controls on every qualified native profile.
Assert real competing inserts remain blocked after failed-unit compensation and succeed after Host
release. Cover existing and absent headers, empty ranges, compact allocation, retained generations,
coordinated Host saves, prior Host sentinels, suppressed reads, read/disposal/cancellation failures,
marker callback failures, native aborts and the qualified no-savepoint fallback. Verify actual marker
ordering before the first original or private DML and no leaked reader, reference or gate. Source
review and a callback's reported order do not substitute for native lock and persisted-row oracles.

## Pros and Cons of the Options

### Create a marker on frame entry and infer retained locks from later transaction activity

- Good, because marker ownership begins at one early point.
- Bad, because late engine registration can invalidate the retained-lock claim while SQL stays active.

### Establish one marker after genuine required native protection and before every rollbackable effect

- Good, because actual protection and marker order establish the required engine boundary.
- Bad, because first-effect admission must cover all productive paths.

### Create an early marker and replace it after native protection

- Good, because it preserves an early marker handle.
- Bad, because failed replacement leaves an unsafe older marker whose rollback can discard protection.

## More Information

This technical candidate preserves the accepted Host transaction, savepoint and full-abort contracts.
It adds no public flag, implicit transaction, retry, diagnostic polling or permanent Graph storage.

### Re-evaluation Triggers

- A provider cannot establish native engine participation through its required protection reads.
- An effect route bypasses the shared boundary or native compensation releases required protection.
- Actual marker suppression or callback behavior prevents reliable completion evidence.

### Decision History

- 2026-10-31: Decision recorded with status proposed.
- 2026-10-31: Recording context: Record the technical candidate after native lock-loss and paired participation controls.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: Reverified the existing primary sources and recorded actual retrieval dates;
  preserved the technical decision and original recording/approval history.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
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

### Implementation References

- [Native scope](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphMutationScope.cs).
- [Boundary runner](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphMutationBoundaryRunner.cs).
- [Host protection](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphHostDomainProtection.cs).

### Sources

- [MariaDB 12.3.3 savepoint dispatch](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/sql/handler.cc#L3344) (primary source; retrieved 2026-11-03)
- [MariaDB 12.3.3 marker engine-list capture](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/sql/handler.cc#L3419) (primary source; retrieved 2026-11-03)
- [MariaDB 12.3.3 InnoDB rollback](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/storage/innobase/trx/trx0roll.cc#L95) (primary source; retrieved 2026-11-03)
