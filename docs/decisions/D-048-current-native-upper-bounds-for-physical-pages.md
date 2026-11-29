---
id: D-048
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Current physical page continuation within an already protected native prefix"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-048 -- Bound physical pages with a fresh current native upper key

## Context and Problem Statement

The physical source reader already acquires and drains its complete requested native range.
An additional open-ended continuation query with ORDER BY, LIMIT and FOR UPDATE can nevertheless
lock the next graph prefix's first parent record. On MariaDB 12.3.3, the reproduced ALPHA/BETA
case blocked a BETA window update through its parent foreign-key check. The complete ALPHA
range control did not produce that foreign record wait. Simplifying the continuation's OR
expression did not remove the observed lock.

The page reader must retain current native semantics, complete scoped protection, original
provider values and finite buffers. A cached row count or maximum must not hide changes already
executed by the same host transaction. Repeating a full prefix scan for each page would introduce
a separate scan-volume cost that does not satisfy the resource goals.

## Decision Drivers

- Preserve current reads and the host's transaction and isolation ownership.
- Keep native comparison, raw key representation and complete locator semantics together.
- Avoid open-ended suffix probes crossing the requested graph prefix.
- Keep page buffers bounded and avoid a full prefix scan for every returned page.
- Expose additional database work instead of claiming an unmeasured performance improvement.

## Considered Options

- Keep the open-ended locking suffix
- Drain the complete prefix again for every page
- Use a fresh current native maximum with a strict interval and an exact upper point

## Decision Outcome

Chosen option: "Use a fresh current native maximum with a strict interval and an exact upper point",
because it removes the reproduced MariaDB suffix lock without replacing current reads with an older host
snapshot or repeating the complete prefix drain for each page.

Each active page demand first reads one current native maximum under the same acquired prefix.
The native result also compares that maximum with the preceding position. An advancing demand
reads a strict interval below that actual maximum and its separate exact upper point, with a
bounded final page. A nonadvancing or empty result ends the cursor. Terminal EOF stays terminal;
this mechanism does not introduce a tail-following iterator.

The maximum is borrowed only while the dependent statement needs it. It supplies original provider
operands rather than decoded and re-encoded model keys. Existing frame, range, locator, input,
reader and cleanup ownership remain required. The maximum is not cached across demands.

This record is proposed for final review. Code and focused passing tests do not constitute an
operator acceptance or complete qualification of every supported database profile.

### Consequences

- Good, because the reproduced MariaDB neighboring-prefix lock is avoided while ALPHA exclusion remains.
- Good, because live same-transaction changes can affect the next active demand or a new cursor.
- Good, because raw locators do not require a model converter roundtrip to become upper bounds.
- Bad, because each active demand adds one native maximum lookup and its temporary retained row.
- Bad, because SQL plans, raw carrier shapes and cancellation cleanup require provider qualification.
- Bad, because this does not reduce the initial protection range or every other mutation lock footprint.

### Confirmation

Focused Debug execution on MariaDB 12.3.3 passed the native SQL probe and nine integrated cases.
The integrated cases cover foreign parent share/exclusive progress, same-prefix write exclusion,
empty-prefix insertion exclusion, short and multiple pages, exhausted cursors, live inserts/deletes,
new cursors, terminal EOF and balanced retained records/readers. Recorded peak retained records
in the six cursor cases were six through ten. These are case-specific observations, not a global
memory ceiling or a latency benchmark.

Broader raw binary, supplementary-character, converted-key, discriminator, reader-origin and
cleanup regressions must accompany the final Release verification. Other native profiles and
query plans require their own evidence; results from an earlier SQL shape do not qualify this one.

### MySQL covering-profile re-evaluation

The retained MySQL 8.4 and 9.7 profile triggers re-evaluation. After the Host inserts
two additional ALPHA rows, the fresh maximum still avoids a BETA record lock, but
the bounded strict arm acquires one. The complete optimizer trace considers the
correct two-row native range and rejects it on cost: 0.71 versus 0.675 for the
four-row covering index scan. Neither trace is truncated or privilege-limited.
These are optimizer estimates, not measured execution costs or a speed comparison.

Separating JOIN and ORDER BY hints did not remove the covering-access choice;
the disproved policies are absent from the product. Rewriting already-normalized
scope predicates is not evidence of a fix. Current rows, raw bounds, own-write
visibility and exclusion of conflicting ALPHA writes remain distinct from the
unqualified foreign-progress property. D-035 does not promise bounded native lock
ranges.

An independent direct-ADO control on the identical schema, population, own writes
and RepeatableRead isolation reproduces the foreign PRIMARY parent-record wait
on both retained MySQL profiles. MySQL 8.4 also waits while updating the dependent
window; MySQL 9.7 completes that update but waits on the direct parent update.
The earlier control checked only the window before release, which did not test
the operation actually blocking under 9.7. Both controls require the original
native error1205, actual PRIMARY/BETA record-wait evidence and successful window
and parent updates after the test explicitly rolls back its Host transaction.

The MySQL profile therefore qualifies correct current data, own-write visibility,
protected ALPHA exclusion, finite cursor ownership and release behavior. It does
not qualify pre-Host-completion foreign-parent progress for this covering profile.
Graph does not commit or change Host isolation to hide the native footprint.
MariaDB and the other retained cursor cases keep their original pre-Host-completion
foreign-progress assertions. The test records the actual window outcome separately
from parent blocking; an arbitrary exception or timeout is not an accepted proof.

## Pros and Cons of the Options

### Keep the open-ended locking suffix

- Good, because it needs no additional upper lookup.
- Bad, because the actual neighboring-prefix record wait remains reproducible.

### Drain the complete prefix again for every page

- Good, because it can reuse the known complete-prefix locking predicate.
- Bad, because repeated full scans increase database work with both scope size and page count.

### Use a fresh current native maximum with a strict interval and an exact upper point

- Good, because native bounds and comparisons remain current with finite returned buffers.
- Bad, because an additional lookup and stricter native result/lifetime checks are required.

## More Information

### Re-evaluation Triggers

- A qualified provider plan demonstrates lower database work with the same comparison and lock contract.
- A native profile produces an additional foreign record lock for the bounded form.
- A carrier, converter or discriminator combination fails the raw-bound or current-read contract.
- Measurements identify the maximum lookup as a material component of total execution cost.

### Decision History

- 2026-11-01: Decision recorded with status proposed.
- 2026-11-01: Recording context: Recorded as proposed with implementation and focused MariaDB 12.3.3 evidence;
  final Release and broader profile qualification remain separate.
- 2026-11-02: MySQL covering-index costs trigger the explicit native-profile re-evaluation;
  independent native parent controls reproduce both profiles and successful release.
  No universal foreign-progress qualification is inferred from the MariaDB result.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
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

- [Native protection reads](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphNativeProtectionRead.cs).
- [Physical sources and cursor lifetimes](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphPhysicalSource.cs).
- [Scoped locking and cursor regressions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Maintenance/GraphGuardCoverageTests.cs).
- [Raw carrier and cleanup regressions](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphNativePhysicalSourceTests.cs).

Evidence basis: The specific lock observations and regression contracts are repository evidence.

### Sources

- No external sources; repository evidence only.
