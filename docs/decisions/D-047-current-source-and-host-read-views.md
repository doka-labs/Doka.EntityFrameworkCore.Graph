---
id: D-047
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Current protected source reads and ordinary Host read-view semantics"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-047 -- Bind protected current sources to their actual native read view

## Context and Problem Statement

A Host transaction can already have an ordinary InnoDB repeatable-read view when a protected Graph
operation needs current physical rows. A locking subquery does not by itself establish that another
plain source alias, carrier projection or model join reads that same current population. Otherwise a
current native source can expose a committed key while its later carrier or model lookup reports no
row from the older Host view.

MariaDB snapshot-isolation behavior is a separate native condition. A qualifying locking read under
an old view can fail after ExecuteReader has returned, while the original reader advances. Capturing
only command dispatch and ExecuteReader failure omits that native origin from the completed boundary.

## Decision Drivers

- Preserve ordinary Host read views and the accepted explicit Host isolation contract.
- Keep physical keys, source participation, typed model conversion and current points on one source.
- Preserve original error identity and independent cleanup without assuming a rollback outcome.
- Share existing native lifetime and input authorities; avoid a parallel observer or snapshot service.

## Considered Options

- Compose a plain source and model join around a locking existence subquery
- Carry the genuine current source through raw, model and point reads
- Change Host session isolation defaults or retry the operation implicitly

## Decision Outcome

Chosen option: "Carry the genuine current source through raw, model and point reads", because each
current consumer must observe the population protected by that source rather than an unrelated alias.

The privately constructed current-source authority retains its actual source occurrence, definition,
frame, captured scope, native input recipe, transaction and lifetime. Raw carriers, model lookup and
point validation consume that authority. Original source conditions, intrinsic participation, literal
semantics, converters and native comparison domains remain applicable. Disposed or foreign source
pages cannot grant a new dependent read.

This stronger route is used where the operation requires a protected current source. Ordinary Host
queries keep their own read view. Graph adds no session-wide isolation change, automatic snapshot,
blanket Host lock or implicit retry to make an incompatible view appear compatible.

Original native stream advancement shares the existing protection reader's pending producer and
cleanup owner. Only the captured original driver's ReadAsync or NextResultAsync await contributes
native failure evidence. Host getters, model conversion and independent cleanup do not become native
stream origins. When the captured lease identity remains valid, the original exception and actual EF
command identity are recorded before cleanup. Optional evidence cannot replace the original primary
when that identity has changed. A native exception code alone grants no server-packet or transaction-
rollback conclusion.

### Consequences

- Good, because a stale plain alias cannot erase a row already observed by the protected current source.
- Good, because ordinary queries retain their intended Host view and current proofs remain scoped.
- Good, because late native failures keep their identity beside ordered cleanup failures.
- Bad, because a native isolation conflict may require Host abort instead of returning a Graph result.
- Bad, because every source-dependent carrier and point consumer must preserve the actual authority.

### Confirmation

Keep fresh-view and preopened-RR controls with an external committed insertion. Verify the ordinary
Host count, independent original current key, Graph raw/model row and dependent point separately.
Exercise both values of innodb_snapshot_isolation on the supported MariaDB matrix. For the native
conflict schedule, verify original primary identity, stream-origin identity, actual transaction
activity and ordered cleanup outcomes. Do not generalize one schedule's rollback observation to every
1020 error. Retain Host interception, cancellation, foreign/disposed source and exact resource-budget
counterexamples. Full public mutation and maintenance integration remains a separate acceptance gate.

## Pros and Cons of the Options

### Compose a plain source and model join around a locking existence subquery

- Good, because it reuses a simple translated existence shape.
- Bad, because the separate plain aliases can retain an older ordinary view.

### Carry the genuine current source through raw, model and point reads

- Good, because all current consumers share the actual captured source and lifetime.
- Bad, because source-dependent transports require explicit native qualification.

### Change Host session isolation defaults or retry the operation implicitly

- Good, because some native conflicts could be avoided under a different execution context.
- Bad, because this changes Host consistency and transaction ownership without the caller's request.

## More Information

MariaDB implements separate ordinary and locking read paths. The versioned snapshot-isolation check
can report a changed record when a committed modification is invisible to an already open read view.
A documented locking read is not a general guarantee about every independently translated alias.
Native execution, source provenance and boundary failure handling remain governed by
[D-045](D-045-authoritative-native-read-inputs-and-results.md). Host physical mapping stability remains
[D-046](D-046-host-physical-mapping-stability.md).

### Re-evaluation Triggers

- A provider changes alias read-view behavior, snapshot-isolation checks or original stream error delivery.
- A new current-source projection or model transport cannot retain its exact native source authority.
- A qualified native combination requires a different explicit Host isolation contract.

### Decision History

- 2026-10-31: Decision recorded with status proposed.
- 2026-10-31: Recording context: Recorded as proposed during current-source and stream-origin implementation qualification.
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

- [Source query shaping](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphSourceQuery.cs).
- [Original protection reader](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphNativeProtectionRead.cs).
- [Current-view counterexamples](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Proofs/GraphCurrentPointVisibilityTests.cs).
- [Native-origin counterexamples](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Proofs/GraphNativeFaultOriginTests.cs).
- Full public integration and final repository acceptance remain pending.

### Sources

- [MariaDB transaction isolation reference](https://mariadb.com/docs/server/reference/sql-statements/transactions/set-transaction) (primary source; retrieved 2026-11-03)
- [MariaDB innodb_snapshot_isolation reference](https://mariadb.com/docs/server/server-usage/storage-engines/innodb/innodb-system-variables#innodb_snapshot_isolation) (primary source; retrieved 2026-11-03)
- [MariaDB 12.3.3 current and ordinary read paths](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/storage/innobase/row/row0sel.cc) (primary source; retrieved 2026-11-03)
- [MariaDB 12.3.3 record-change check](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/storage/innobase/lock/lock0lock.cc) (primary source; retrieved 2026-11-03)
- [MariaDB 12.3.3 read-view lifetime](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/storage/innobase/read/read0read.cc) (primary source; retrieved 2026-11-03)
