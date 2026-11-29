---
id: D-040
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Positive usable compact identities in the MariaDB/MySQL native adapter"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-040 -- Qualify positive native compact identities

## Context and Problem Statement

Optional compact node/original references use private Graph storage and
native unsigned generated identities. A usable compact identity must be
positive and belong to its complete scoped generation and current protected
operation. A number alone is no existence, incarnation or coverage proof.
Direct qualified narrow Host keys remain usable without this allocation.

The first native compact-schema controls exposed an invalid combination:
`AUTO_INCREMENT` columns were referenced by positive-value CHECK constraints.
MariaDB 12.3.3 and MySQL prohibit that expression. A generated mirror column
does not provide a portable solution. Offline model/DDL generation therefore
did not establish native schema feasibility.

Unsigned storage permits zero. In particular, `NO_AUTO_VALUE_ON_ZERO` can
preserve an explicitly inserted zero. A foreign key to a compact map does
not reject an isolated zero-valued map row. These facts must remain distinct
from the protocol followed by Graph's own generator and consumers.

## Decision Drivers

- Preserve positive usable identities, full unsigned values, scoped native
  uniqueness and the complete original/endpoint witness foreign keys.
- Keep optional compact storage legal on both MariaDB and MySQL.
- Keep generation, native reference constraints and corruption detection at
  their actual owners, with no duplicated validity rule in each writer.
- Preserve Host migration/transaction ownership and avoid runtime DDL,
  implicit SQL-mode changes or extra mandatory stores.
- Include allocation, lookup, retained generations and maintenance in the
  footprint; qualify real native DDL and behavior independently of metadata.

## Considered Options

- Native allocation with checked Graph producers, consumers and validation
- Native allocation with database triggers guarding allocator values
- Separate allocation into a regular positive-CHECK identity column

## Decision Outcome

Chosen option: "Native allocation with checked Graph producers, consumers
and validation", because it preserves the positive usable-ID contract at
the private-storage boundary while retaining native allocation and legal
reference constraints without installing another coordination mechanism.

This technical refinement distinguishes the native guarantees; it does not
claim equivalence to a database-wide positive allocator-PK constraint against
arbitrary SQL. Graph producers, consumers and explicit maintenance checks retain
their obligations and native regression qualification. This technical choice
remains proposed after retraction of the invalid acceptance; implementation does not
prove that every native input has been executed.

### Consequences

- Good, because native allocation, complete tuple keys and witness foreign
  keys remain available for all selected compact layouts.
- Good, because ordinary consumer columns can enforce positive references
  without referring to an `AUTO_INCREMENT` column in their CHECK.
- Good, because no extra allocator table, trigger/definer lifecycle or
  mandatory per-allocation serialization is introduced by this correction.
- Bad, because allocator-PK positivity is a producer/decoder invariant;
  arbitrary manual writes can still corrupt private map rows.
- Bad, because inspection must check isolated map rows as well as references.
  Merely following foreign keys cannot establish complete validity.

### Confirmation

Execute native DDL and storage controls for every selected layout on all
qualified MariaDB patches and the later MySQL profiles. Require successful
schema creation, complete scoped keys/foreign keys, positive ordinary
reference constraints and actual generated-model/snapshot parity.

Exercise omitted and NULL-generated identities with and without
`NO_AUTO_VALUE_ON_ZERO`. Verify actual unsigned readback and current scoped
row correlation. Include values above `long.MaxValue`, capacity exhaustion,
failed statements, rollback, stale handles and repeated internal numbers.
Do not infer row identity from a previous connection scalar or batch order.

Insert/update zero directly only in isolated corruption controls. A zero
ordinary reference must fail its native CHECK even if a zero map row exists.
A zero map row must be reported by validation and cannot become a usable
identity or pass complete rebuild activation, including when unreferenced.
Distinguish this later detection from preventing the direct allocator write.

Current qualification is incomplete. Native compact creation failed before
this refinement; the corrective schema, producers and validators must pass
their actual gates before support is claimed. The existing noncompact
native baseline is not evidence for these additional paths.

## Pros and Cons of the Options

### Native allocation with checked Graph producers, consumers and validation

- Good, because native generation and scoped unique lookup retain one
  allocation authority without an additional runtime coordination store.
- Good, because invalid identities are rejected before they are published or
  used in Graph's derived structures, with native consumer constraints.
- Bad, because private map corruption remains detectable rather than
  universally prevented at the allocator column by the database.

### Native allocation with database triggers guarding allocator values

- Good, because qualified AFTER INSERT/UPDATE guards can reject zero after
  the actual generated value is available, including manual writes.
- Bad, because migrations, permissions, definers, ordering, backup/restore and
  inspection must own additional database objects. BEFORE INSERT does not
  yet observe the final generated identity.

### Separate allocation into a regular positive-CHECK identity column

- Good, because a non-auto-increment identity can carry a direct native
  positive CHECK and retain ordinary keys/foreign keys.
- Bad, because an actual atomic allocator adds coordination, overflow,
  rollback/incarnation and migration obligations. Its reads, writes and
  contention change the selected storage candidate's total footprint.

## More Information

| Owner | Required guarantee |
| --- | --- |
| Native schema | Legal unsigned generated allocator PK, complete scoped uniqueness and witness foreign keys. Positive CHECKs on every ordinary compact reference actually used by arcs/owners. No assertion that the generated PK has its own positive CHECK. |
| Compact producer | Omit the generated identity or use native NULL allocation. Resolve the actual current row by its complete scoped unique tuple, decode unsigned, and reject zero before publishing/maintaining dependents. Preserve original failures and transaction ownership. |
| Compact reader/protection | Reject zero and incompatible shape/generation before treating a decoded identity as usable. A bare number is insufficient authority. |
| Validation/rebuild | Inspect complete map populations, including isolated rows, and prevent invalid mappings from obtaining validated coverage or activation. |
| Captured storage shape | Include the actual relocated CHECKs in the complete storage document and generated-model parity. An old self-consistent digest is insufficient. |

Native generation need not produce every representable `ulong` value.
MariaDB uses the maximum unsigned value as a generation-error sentinel.
Exhaustion must fail without wrapping, clamping or reseeding. Positive
values above `long.MaxValue` remain valid where actually stored/generated.
`MySqlCommand.LastInsertedId` is signed and first-row-only; it cannot narrow
the internal unsigned contract or establish correlation for all batch rows.

Normal operation does not repair private rows through hidden DDL, rewrite
Host SQL modes, add triggers or make every graph use compact storage.
Corruption detection belongs to the explicit integrity/maintenance contract.
Host commit and the existing mutation-failure scope remain separate from
allocation and successful readback.

### Re-evaluation Triggers

- A public requirement explicitly permits arbitrary independent SQL writers
  to private compact maps and requires database-boundary prevention.
- A native allocator changes its range, NULL/zero or transaction behavior.
- Native qualification finds a valid consumer that bypasses the shared
  positive-identity check or an isolated invalid map that passes activation.

These triggers require review of the enforcement design; they do not defer
the current producer, consumer or complete-validation obligations.

### Decision History

- 2026-10-30: Decision recorded with status proposed.
- 2026-10-30: Recording context: Proposed after actual native compact-schema creation failures
  and verification against exact MariaDB source and MySQL primary manuals.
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

- [Shared adjacency requirements](../../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencyDescriptor.cs)
  and [native schema policy](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyModelPolicy.cs).
- [Captured storage checks](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphManifestCodeGenerator.cs)
  and [common schema controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Adjacency/GraphAdjacencySchemaTests.cs).
- [Native protection](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphWriteProtection.cs)
  and [native protection controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphPairGuardConcurrencyTests.cs).
  These paths are being qualified; links do not claim complete productive
  compact-store or maintenance implementation.

### Sources

- [Exact MariaDB 12.3.3 CHECK regression](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/mysql-test/main/check_constraint.result#L143) (primary source; retrieved 2026-11-03)
- [Exact MariaDB 12.3.3 native allocation](https://github.com/MariaDB/server/blob/83e909fc2a0dbc394b4b683fb3fa2d7dcf26cc5e/sql/handler.cc#L4526) (primary source; retrieved 2026-11-03)
- [MySQL 8.4 CHECK restrictions](https://dev.mysql.com/doc/refman/8.4/en/create-table-check-constraints.html) (primary source; retrieved 2026-11-03)
- [MySQL 8.4 generated-column restrictions](https://dev.mysql.com/doc/refman/8.4/en/create-table-generated-columns.html) (primary source; retrieved 2026-11-03)
- [MySQL 9.7 automatic allocation](https://dev.mysql.com/doc/refman/9.7/en/example-auto-increment.html) (primary source; retrieved 2026-11-03)
- [MySqlConnector LastInsertedId](https://mysqlconnector.net/api/mysqlconnector/mysqlcommand/lastinsertedid/) (primary source; retrieved 2026-11-03)
- [MariaDB transactional trigger behavior](https://mariadb.com/docs/server/server-usage/triggers-events/triggers/trigger-overview) (primary source; retrieved 2026-11-03)
